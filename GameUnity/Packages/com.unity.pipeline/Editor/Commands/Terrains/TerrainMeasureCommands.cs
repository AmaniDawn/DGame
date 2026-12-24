// The built-in Terrain module (com.unity.modules.terrain) is not a package dependency; the
// PIPELINE_HAS_TERRAIN_MODULE symbol comes from the asmdef versionDefines and is only set when the
// module is enabled in the project. The commands use the Terrain module's editing API
// (UnityEditor.TerrainTools.TerrainEditUtility), so they also need an Editor that has it:
// PIPELINE_HAS_TERRAIN_EDIT_API, from the Unity version. Without either, the commands do not exist.
#if PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using Unity.Pipeline.Models;
using UnityEngine;
using UnityEditor.TerrainTools;

namespace Unity.Pipeline.Editor.Commands.Terrains
{
    /// <summary>
    /// <c>terrain measure</c>: read-only statistics inside a shape, and what changed inside and outside it since a
    /// snapshot. Agents check their own terrain edits constantly (height statistics, "nothing else changed", layer
    /// coverage, slopes, tree counts, path grade) and write the same checks again as C# every time; this is one call for
    /// them. The engine has no such read: its editing API only writes.
    /// </summary>
    static class TerrainMeasureCommands
    {
        const string Group = "terrain";

        [CliGroupCommand(Group,
            "Read-only statistics of a terrain inside a rectangle, a disc or a path corridor (default the whole terrain): heights (meters above the terrain's base, histogram), slopes (degrees, histogram), dominant-layer coverage (optionally per height band), trees and grass details. For a path also the grade along it, the cross slope and the layers along the centre line. With against=<snapshot name> also what changed since that snapshot inside the shape and outside it (largest height change, changed texels, trees added, removed and changed, changed detail cells), to check that an edit stayed where it should. Positions in meters from the terrain's south-west corner, or 0..1 of the terrain with units=normalized. Changes nothing.",
            Tags = new[] { "terrain" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Measure(CommandContext cmd,
            [CliArg("terrain", TerrainArgs.Terrain, Required = true)] ObjectRef terrain,
            [CliArg("region", TerrainArgs.Region)] float[] region = null,
            [CliArg("circle", TerrainArgs.Circle)] float[] circle = null,
            [CliArg("path", TerrainArgs.Path)] float[][] path = null,
            [CliArg("width", TerrainArgs.Width)] float width = 0f,
            [CliArg("units", "meters (default) or normalized (0..1 of the terrain size and height) for the shape. Heights and distances in the result are always meters.")] string units = null,
            [CliArg("against", "Snapshot name (" + CommandNames.TerrainSnapshot + ") to compare with: reports changes inside the shape and outside it.")] string against = null,
            [CliArg("height-bands", "Height breakpoints in meters above the terrain's base, e.g. [2200, 2450]: dominant-layer coverage is also reported per band.")] float[] heightBands = null,
            [CliArg("bins", "Number of height histogram bins. Default 10.")] int bins = 10,
            [CliArg("timeout", TerrainArgs.Timeout)] double timeoutInSeconds = 120)
        {
            var code = TerrainCommandUtility.ResolveTerrain(cmd, terrain, "terrain", out var component, out var data);
            if (code != ExitCode.Success)
                return code;
            if (bins < 1 || bins > 100)
                throw new InvalidUsageException($"'bins' must be within 1..100; got {bins}.");
            var size = data.size;
            var shape = TerrainShape.Parse(region, circle, path, width, size, units);
            var result = new MeasureTerrainResult { TerrainData = ObjectResolver.Describe(data), ShapeMeters = shape.DescribeMeters(size) };
            TerrainCommandUtility.SetIdentity(result, component, data);
            var notes = new List<string>();
            if (shape.UnitsNote != null)
                notes.Add(shape.UnitsNote);

            var m = TerrainStatistics.Measure(data, shape, bins, heightBands);

            // ---- heights and slopes
            result.AreaSquareMeters = (float)Math.Round(m.Area, 1);
            result.HeightSamples = m.Heights?.Count ?? 0;
            if (m.Heights != null)
            {
                var h = m.Heights;
                result.Heights = new MeasureStats
                {
                    Min = R(h.Min), Max = R(h.Max), Mean = R(h.Mean), Sd = R(h.StandardDeviation),
                    Edges = Array.ConvertAll(h.BinEdges, e => (float)Math.Round(e, 2)), Counts = h.BinCounts,
                };
                var sl = m.Slopes;
                result.Slopes = new MeasureStats
                {
                    Min = R(sl.Min), Max = R(sl.Max), Mean = R(sl.Mean), P50 = R(sl.Median), P90 = R(sl.Percentile90),
                    Edges = sl.BinEdges, Counts = sl.BinCounts,
                };
            }

            // ---- dominant-layer coverage, optionally per height band
            int L = data.alphamapLayers;
            if (L > 0)
            {
                result.Texels = m.Texels;
                result.Coverage = TerrainStatistics.CoverageByName(data, m.Coverage);
                if (m.Bands != null)
                {
                    result.CoverageByHeightBand = new List<MeasureBand>(m.Bands.Length);
                    foreach (var b in m.Bands)
                    {
                        result.CoverageByHeightBand.Add(new MeasureBand
                        {
                            From = float.IsInfinity(b.MinHeight) ? (float?)null : b.MinHeight,
                            To = float.IsInfinity(b.MaxHeight) ? (float?)null : b.MaxHeight,
                            Texels = b.Texels,
                            Coverage = TerrainStatistics.CoverageByName(data, b.Coverage),
                        });
                    }
                }
            }

            // ---- trees and details
            var treeTotal = 0;
            result.TreesByPrototype = new Dictionary<string, int>();
            for (var i = 0; i < m.TreesByPrototype.Length; i++)
            {
                treeTotal = checked(treeTotal + m.TreesByPrototype[i]);
                if (m.TreesByPrototype[i] > 0)
                    result.TreesByPrototype.Add(i.ToString(), m.TreesByPrototype[i]);
            }
            result.Trees = treeTotal;
            if (m.Details.Length > 0)
            {
                result.Details = new List<MeasureDetail>(m.Details.Length);
                foreach (var d in m.Details)
                {
                    result.Details.Add(new MeasureDetail
                    {
                        Prototype = d.Prototype, Cells = d.Cells, CellsWithDetail = d.CellsWithDetail, MeanDensity = (float)Math.Round(d.MeanDensity, 2),
                    });
                }
            }

            // ---- along a path
            if (m.AlongPath != null)
            {
                var p = m.AlongPath;
                result.AlongPath = new MeasurePath
                {
                    LengthMeters = R(p.Length), MaxGradeDegrees = R(p.MaxGrade), P95GradeDegrees = R(p.Grade95),
                    MaxCrossSlopeDegrees = R(p.MaxCrossSlope), RiseMeters = R(p.Rise),
                    LayersAlongCentreLine = p.CenterLineCoverage.Length > 0 ? TerrainStatistics.CoverageByName(data, p.CenterLineCoverage) : null,
                };
            }

            if (!string.IsNullOrWhiteSpace(against))
            {
                code = CompareWithSnapshot(cmd, data, shape, against, result, notes);
                if (code != ExitCode.Success)
                    return code;
            }
            result.Notes = notes.Count > 0 ? notes : null;
            cmd.Result.Write(result);
            return ExitCode.Success;
        }

        // What changed since a snapshot, inside the shape and outside it. Inside is where an edit of the same shape through
        // the engine's editing API (and terrain restore) writes: the engine's heightmap and alphamap weights, with narrow
        // shapes widened to the grid as those edits widen them. Detail cells (at their centers) and trees go by the shape
        // itself. A tree is the same tree when it stands within about 5 cm of where it stood, of the same prototype, and
        // changed when it is the same tree with another scale, rotation or color.
        static ExitCode CompareWithSnapshot(CommandContext cmd, TerrainData data, TerrainShape shape, string against, MeasureTerrainResult result, List<string> notes)
        {
            var code = TerrainSnapshotCommands.LoadSnapshot(cmd, data, against, out var snap, out var snapName);
            if (code != ExitCode.Success)
                return code;
            var size = data.size;
            result.Against = snapName;
            result.ChangedInside = new MeasureChange();
            result.ChangedOutside = shape.IsWhole ? null : new MeasureChange();

            int res = data.heightmapResolution;
            var heightWeights = TerrainEditUtility.GetHeightmapWeights(data, shape.Region, 0f, out var heightRect);
            var now = data.GetHeights(0, 0, res, res);
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    var c = Bucket(result, heightWeights, heightRect, x, z);
                    if (c == null)
                        continue;
                    float d = Mathf.Abs(now[z, x] - snap.Heights[z, x]) * size.y;
                    c.Samples++;
                    if (d > 0.01f)
                        c.HeightSamplesChanged++;
                    if (d > c.MaxHeightChangeMeters)
                        c.MaxHeightChangeMeters = d;
                }

            int ar = data.alphamapResolution, L = data.alphamapLayers;
            var texelWeights = TerrainEditUtility.GetAlphamapWeights(data, shape.Region, 0f, out var texelRect);
            var alphas = data.GetAlphamaps(0, 0, ar, ar);
            for (int z = 0; z < ar; z++)
                for (int x = 0; x < ar; x++)
                {
                    var c = Bucket(result, texelWeights, texelRect, x, z);
                    if (c == null)
                        continue;
                    for (int l = 0; l < L; l++)
                        if (Mathf.Abs(alphas[z, x, l] - snap.Alphas[z, x, l]) > 0.02f)
                        {
                            c.TexelsChanged++;
                            break;
                        }
                }

            MeasureChange ByPosition(float x, float z) => shape.Region.Contains(new Vector2(x, z)) ? result.ChangedInside : result.ChangedOutside;
            var trees = data.treeInstances ?? Array.Empty<TreeInstance>();
            var before = new Dictionary<long, (float, float, float, float, float, int, int, int)>();
            foreach (var t in snap.Trees)
                before[TerrainSnapshotCommands.TreeKey(t, size)] = TerrainSnapshotCommands.TreeState(t);
            var after = new HashSet<long>();
            foreach (var t in trees)
                after.Add(TerrainSnapshotCommands.TreeKey(t, size));
            foreach (var t in trees)
            {
                bool existed = before.TryGetValue(TerrainSnapshotCommands.TreeKey(t, size), out var was);
                if (existed && was.Equals(TerrainSnapshotCommands.TreeState(t)))
                    continue;
                var c = ByPosition(t.position.x * size.x, t.position.z * size.z);
                if (c == null)
                    continue;
                if (existed)
                    c.TreesChanged++;
                else
                    c.TreesAdded++;
            }
            foreach (var t in snap.Trees)
                if (!after.Contains(TerrainSnapshotCommands.TreeKey(t, size)))
                {
                    var c = ByPosition(t.position.x * size.x, t.position.z * size.z);
                    if (c != null)
                        c.TreesRemoved++;
                }

            if (!snap.DetailsMatch)
                notes.Add($"The terrain's detail prototypes changed since snapshot '{snapName}'; details were not compared.");
            int dres = data.detailResolution;
            for (int l = 0; l < snap.DetailLayers.Length; l++)
            {
                var cells = data.GetDetailLayer(0, 0, dres, dres, l);
                for (int z = 0; z < dres; z++)
                    for (int x = 0; x < dres; x++)
                    {
                        if (cells[z, x] == snap.DetailLayers[l][z, x])
                            continue;
                        var c = ByPosition((x + 0.5f) * size.x / dres, (z + 0.5f) * size.z / dres);
                        if (c != null)
                            c.DetailCellsChanged++;
                    }
            }
            foreach (var c in new[] { result.ChangedInside, result.ChangedOutside })
                if (c != null)
                    c.MaxHeightChangeMeters = R(c.MaxHeightChangeMeters);
            return ExitCode.Success;
        }

        // Inside when the engine's weight at grid point (x, z) is above zero; points outside the weights' window are outside.
        static MeasureChange Bucket(MeasureTerrainResult result, float[,] weights, RectInt window, int x, int z)
        {
            int wx = x - window.x, wz = z - window.y;
            bool inside = wx >= 0 && wz >= 0 && wx < window.width && wz < window.height && weights[wz, wx] > 0f;
            return inside ? result.ChangedInside : result.ChangedOutside;
        }

        static float R(float v) => (float)Math.Round(v, 3);
        static float R(double v) => (float)Math.Round(v, 3);
    }

    [Serializable]
    class MeasureTerrainResult : AuthoringResult
    {
        [JsonProperty("terrainData")] public AuthoringResult TerrainData { get; set; }
        [JsonProperty("shapeMeters")] public string ShapeMeters { get; set; }
        [JsonProperty("areaSquareMeters")] public float AreaSquareMeters { get; set; }
        [JsonProperty("heightSamples")] public int HeightSamples { get; set; }
        /// <summary>Meters above the terrain's base.</summary>
        [JsonProperty("heights", NullValueHandling = NullValueHandling.Ignore)] public MeasureStats Heights { get; set; }
        /// <summary>Degrees.</summary>
        [JsonProperty("slopes", NullValueHandling = NullValueHandling.Ignore)] public MeasureStats Slopes { get; set; }
        [JsonProperty("texels")] public int Texels { get; set; }
        /// <summary>Share of the shape's texels by dominant layer.</summary>
        [JsonProperty("coverage", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, float> Coverage { get; set; }
        [JsonProperty("coverageByHeightBand", NullValueHandling = NullValueHandling.Ignore)] public List<MeasureBand> CoverageByHeightBand { get; set; }
        [JsonProperty("trees")] public int Trees { get; set; }
        [JsonProperty("treesByPrototype", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, int> TreesByPrototype { get; set; }
        [JsonProperty("details", NullValueHandling = NullValueHandling.Ignore)] public List<MeasureDetail> Details { get; set; }
        [JsonProperty("alongPath", NullValueHandling = NullValueHandling.Ignore)] public MeasurePath AlongPath { get; set; }
        [JsonProperty("against", NullValueHandling = NullValueHandling.Ignore)] public string Against { get; set; }
        [JsonProperty("changedInside", NullValueHandling = NullValueHandling.Ignore)] public MeasureChange ChangedInside { get; set; }
        /// <summary>Everything outside the shape (absent when the shape is the whole terrain).</summary>
        [JsonProperty("changedOutside", NullValueHandling = NullValueHandling.Ignore)] public MeasureChange ChangedOutside { get; set; }
        [JsonProperty("notes", NullValueHandling = NullValueHandling.Ignore)] public List<string> Notes { get; set; }
    }

    [Serializable]
    class MeasureStats
    {
        [JsonProperty("min")] public float Min { get; set; }
        [JsonProperty("max")] public float Max { get; set; }
        [JsonProperty("mean")] public float Mean { get; set; }
        [JsonProperty("sd", NullValueHandling = NullValueHandling.Ignore)] public float? Sd { get; set; }
        [JsonProperty("p50", NullValueHandling = NullValueHandling.Ignore)] public float? P50 { get; set; }
        [JsonProperty("p90", NullValueHandling = NullValueHandling.Ignore)] public float? P90 { get; set; }
        /// <summary>Histogram bin edges; counts[i] covers [edges[i], edges[i + 1]).</summary>
        [JsonProperty("edges")] public float[] Edges { get; set; }
        [JsonProperty("counts")] public int[] Counts { get; set; }
    }

    [Serializable]
    class MeasureBand
    {
        [JsonProperty("from")] public float? From { get; set; }
        [JsonProperty("to")] public float? To { get; set; }
        [JsonProperty("texels")] public int Texels { get; set; }
        [JsonProperty("coverage")] public Dictionary<string, float> Coverage { get; set; }
    }

    [Serializable]
    class MeasureDetail
    {
        [JsonProperty("prototype")] public int Prototype { get; set; }
        [JsonProperty("cells")] public int Cells { get; set; }
        [JsonProperty("cellsWithDetail")] public int CellsWithDetail { get; set; }
        [JsonProperty("meanDensity")] public float MeanDensity { get; set; }
    }

    [Serializable]
    class MeasurePath
    {
        [JsonProperty("lengthMeters")] public float LengthMeters { get; set; }
        /// <summary>Along the centre line, over stretches of about one heightmap cell.</summary>
        [JsonProperty("maxGradeDegrees")] public float MaxGradeDegrees { get; set; }
        [JsonProperty("p95GradeDegrees")] public float P95GradeDegrees { get; set; }
        /// <summary>Between the two corridor edges, perpendicular to the centre line.</summary>
        [JsonProperty("maxCrossSlopeDegrees")] public float MaxCrossSlopeDegrees { get; set; }
        [JsonProperty("riseMeters")] public float RiseMeters { get; set; }
        [JsonProperty("layersAlongCentreLine", NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, float> LayersAlongCentreLine { get; set; }
    }

    [Serializable]
    class MeasureChange
    {
        [JsonProperty("samples")] public int Samples { get; set; }
        [JsonProperty("maxHeightChangeMeters")] public float MaxHeightChangeMeters { get; set; }
        /// <summary>Heightmap samples that moved by more than 1 cm.</summary>
        [JsonProperty("heightSamplesChanged")] public int HeightSamplesChanged { get; set; }
        /// <summary>Alphamap texels where any layer weight moved by more than 0.02.</summary>
        [JsonProperty("texelsChanged")] public int TexelsChanged { get; set; }
        [JsonProperty("treesAdded")] public int TreesAdded { get; set; }
        [JsonProperty("treesRemoved")] public int TreesRemoved { get; set; }
        /// <summary>Trees still standing where they stood, of the same prototype, with another scale, rotation or color.</summary>
        [JsonProperty("treesChanged")] public int TreesChanged { get; set; }
        [JsonProperty("detailCellsChanged")] public int DetailCellsChanged { get; set; }
    }
}
#endif // PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
