// The built-in Terrain module (com.unity.modules.terrain) is not a package dependency; the
// PIPELINE_HAS_TERRAIN_MODULE symbol comes from the asmdef versionDefines and is only set when the
// module is enabled in the project. The commands use the Terrain module's editing API
// (UnityEditor.TerrainTools.TerrainEditUtility), so they also need an Editor that has it:
// PIPELINE_HAS_TERRAIN_EDIT_API, from the Unity version. Without either, the commands do not exist.
#if PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Pipeline.Commands;
using UnityEditor.TerrainTools;

namespace Unity.Pipeline.Editor.Commands.Terrains
{
    /// <summary>
    /// The statistics behind <c>terrain measure</c>: heights, slopes, layer coverage, trees and details inside a shape, and
    /// the grade along a path. Positions follow the engine: the window of a shape comes from
    /// <see cref="TerrainEditUtility.GetHeightmapWeights"/> and <see cref="TerrainEditUtility.GetAlphamapWeights"/>, heightmap
    /// sample and alphamap texel i lie at i * size / (resolution - 1), detail cells at their centers, and a slope is the angle
    /// of the height gradient from one heightmap cell away on each side, as the engine's slopeRange rule reads it.
    /// </summary>
    internal static class TerrainStatistics
    {
        // Heights are stored as whole steps of size.y / 32766.
        internal const int HeightStorageSteps = 32766;

        internal static readonly float[] SlopeBinEdges = { 0f, 5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 45f, 60f, 90f };

        internal sealed class Values
        {
            public int Count;
            public float Min, Max, Mean, StandardDeviation, Median, Percentile90;
            public float[] BinEdges;
            public int[] BinCounts;
        }

        internal sealed class Band
        {
            public float MinHeight, MaxHeight;
            public int Texels;
            public float[] Coverage;
        }

        internal sealed class Detail
        {
            public int Prototype, Cells, CellsWithDetail;
            public float MeanDensity;
        }

        internal sealed class Path
        {
            public float Length, MaxGrade, Grade95, MaxCrossSlope, Rise;
            public float[] CenterLineCoverage;
        }

        internal sealed class Measurement
        {
            public float Area;
            public Values Heights, Slopes;
            public int Texels;
            public float[] Coverage;
            public Band[] Bands;
            public int[] TreesByPrototype;
            public Detail[] Details;
            public Path AlongPath;
        }

        // The angle in degrees of a height gradient, as the engine computes it for slopeRange.
        internal static float SlopeDegrees(float dx, float dz) => MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * Mathf.Rad2Deg;

        internal static int StorageStep(float normalizedHeight) => Mathf.FloorToInt(normalizedHeight * HeightStorageSteps + 0.5f);

        /// <summary>Meters between neighboring points (x, z) of a grid of 'resolution' points per side whose edge points lie on
        /// the terrain's edges: the heightmap's samples and the alphamap's texels.</summary>
        internal static Vector2 Spacing(Vector3 size, int resolution) => new Vector2(size.x / (resolution - 1), size.z / (resolution - 1));

        internal static float[] Shares(int[] counts, int total)
        {
            var shares = new float[counts.Length];
            if (total > 0)
                for (int i = 0; i < counts.Length; i++)
                    shares[i] = counts[i] / (float)total;
            return shares;
        }

        /// <summary>Shares per layer slot as layer name to share (rounded to 4 places), leaving out empty shares. A name that
        /// two slots share gets its slot index, "Rock (2)", so neither share hides the other.</summary>
        internal static Dictionary<string, float> CoverageByName(TerrainData data, float[] shares)
        {
            var layers = data.terrainLayers ?? Array.Empty<TerrainLayer>();
            string Raw(int l) => l < layers.Length && layers[l] != null ? layers[l].name : $"layer {l}";
            var counts = new Dictionary<string, int>();
            for (int l = 0; l < shares.Length; l++)
                counts[Raw(l)] = counts.TryGetValue(Raw(l), out var n) ? n + 1 : 1;
            var coverage = new Dictionary<string, float>();
            for (int l = 0; l < shares.Length; l++)
                if (shares[l] > 0f)
                    coverage[counts[Raw(l)] > 1 ? $"{Raw(l)} ({l})" : Raw(l)] = (float)Math.Round(shares[l], 4);
            return coverage;
        }

        internal static int DominantLayer(float[,,] maps, int z, int x, int layerCount)
        {
            int best = 0;
            for (int l = 1; l < layerCount; l++)
                if (maps[z, x, l] > maps[z, x, best])
                    best = l;
            return best;
        }

        public static Measurement Measure(TerrainData data, TerrainShape shape, int bins, float[] bands)
        {
            if (bands != null)
            {
                bands = (float[])bands.Clone();
                foreach (var b in bands)
                    if (!float.IsFinite(b))
                        throw new InvalidUsageException("'height-bands' must be finite heights in meters.");
                Array.Sort(bands);
            }
            var region = shape.Region;
            var size = data.size;
            var result = new Measurement();

            // Heights and slopes at the heightmap samples in the region.
            int res = data.heightmapResolution;
            float cellX = size.x / (res - 1), cellZ = size.z / (res - 1);
            var inSamples = Inside(data, shape, res, Mathf.Max(cellX, cellZ), true, out var samples);
            int count = CollectSamples(data, inSamples, samples, out var heightSteps, out var slopes);
            if (count > 0)
            {
                result.Heights = HeightStatistics(heightSteps, count, size.y / HeightStorageSteps, bins);
                result.Slopes = SlopeStatistics(slopes, count);
            }

            // Area in heightmap cells whose centers lie in the region; those cells lie between the samples of the window.
            int cellCount = 0;
            if (shape.IsWhole)
                cellCount = (res - 1) * (res - 1);
            else
                for (int z = samples.y; z < samples.yMax - 1; z++)
                    for (int x = samples.x; x < samples.xMax - 1; x++)
                        if (region.Contains(new Vector2((x + 0.5f) * cellX, (z + 0.5f) * cellZ)))
                            cellCount++;
            result.Area = cellCount * cellX * cellZ;

            // Dominant layer coverage at the alphamap texels in the region, optionally per height band.
            int layerCount = data.alphamapLayers;
            var total = new int[layerCount];
            int inside = 0;
            float[,,] maps = null;
            RectInt texels = default;
            if (layerCount > 0)
            {
                int ares = data.alphamapResolution;
                float texelX = size.x / (ares - 1), texelZ = size.z / (ares - 1);
                var inTexels = Inside(data, shape, ares, Mathf.Max(texelX, texelZ), false, out texels);
                maps = data.GetAlphamaps(texels.x, texels.y, texels.width, texels.height);
                int[][] perBand = null;
                int[] bandTexels = null;
                HeightRow bandHeights = null;
                if (bands != null)
                {
                    perBand = new int[bands.Length + 1][];
                    for (int b = 0; b <= bands.Length; b++)
                        perBand[b] = new int[layerCount];
                    bandTexels = new int[bands.Length + 1];
                    bandHeights = new HeightRow(data, texels.x, texels.width, texelX);
                }
                for (int z = 0; z < texels.height; z++)
                {
                    bandHeights?.ReadRow((texels.y + z) * texelZ);
                    for (int x = 0; x < texels.width; x++)
                    {
                        if (inTexels != null && !inTexels[z, x])
                            continue;
                        int best = DominantLayer(maps, z, x, layerCount);
                        total[best]++;
                        inside++;
                        if (perBand != null)
                        {
                            float height = bandHeights.Height(x);
                            int b = 0;
                            while (b < bands.Length && height >= bands[b])
                                b++;
                            perBand[b][best]++;
                            bandTexels[b]++;
                        }
                    }
                }
                if (perBand != null)
                {
                    result.Bands = new Band[bands.Length + 1];
                    for (int b = 0; b <= bands.Length; b++)
                        result.Bands[b] = new Band
                        {
                            MinHeight = b == 0 ? float.NegativeInfinity : bands[b - 1],
                            MaxHeight = b == bands.Length ? float.PositiveInfinity : bands[b],
                            Texels = bandTexels[b],
                            Coverage = Shares(perBand[b], bandTexels[b]),
                        };
                }
            }
            result.Texels = inside;
            result.Coverage = Shares(total, inside);

            // Trees in the region.
            var trees = data.treeInstances;
            int prototypeCount = data.treePrototypes.Length;
            foreach (var t in trees)
                prototypeCount = Mathf.Max(prototypeCount, t.prototypeIndex + 1);
            result.TreesByPrototype = new int[prototypeCount];
            foreach (var t in trees)
                if (t.prototypeIndex >= 0 && region.Contains(new Vector2(t.position.x * size.x, t.position.z * size.z)))
                    result.TreesByPrototype[t.prototypeIndex]++;

            // Detail coverage at the detail cell centers in the region. The cells cover the meters of the sample window.
            int detailPrototypes = data.detailPrototypes.Length, dres = data.detailResolution;
            result.Details = new Detail[dres > 0 ? detailPrototypes : 0];
            if (result.Details.Length > 0)
            {
                float cellDX = size.x / dres, cellDZ = size.z / dres;
                int x0 = Mathf.Clamp(Mathf.FloorToInt(samples.x * cellX / cellDX), 0, dres - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt(samples.y * cellZ / cellDZ), 0, dres - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt((samples.xMax - 1) * cellX / cellDX), x0 + 1, dres);
                int z1 = Mathf.Clamp(Mathf.CeilToInt((samples.yMax - 1) * cellZ / cellDZ), z0 + 1, dres);
                int w = x1 - x0, h = z1 - z0;
                var cellInside = new bool[h, w];
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        cellInside[z, x] = region.Contains(new Vector2((x0 + x + 0.5f) * cellDX, (z0 + z + 0.5f) * cellDZ));
                for (int l = 0; l < detailPrototypes; l++)
                {
                    var layer = data.GetDetailLayer(x0, z0, w, h, l);
                    int n = 0, withDetail = 0;
                    long sum = 0;
                    for (int z = 0; z < h; z++)
                        for (int x = 0; x < w; x++)
                        {
                            if (!cellInside[z, x])
                                continue;
                            n++;
                            int d = layer[z, x];
                            if (d > 0)
                            {
                                withDetail++;
                                sum += d;
                            }
                        }
                    result.Details[l] = new Detail
                    {
                        Prototype = l,
                        Cells = n,
                        CellsWithDetail = withDetail,
                        MeanDensity = withDetail > 0 ? (float)(sum / (double)withDetail) : 0f,
                    };
                }
            }

            if (shape.Name == "path")
                result.AlongPath = PathProfile(data, shape, maps, texels);
            return result;
        }

        // The grid points of the shape's window that lie in the shape, or null for the whole terrain (all of them). The window
        // comes from the engine. Where the engine edits the shape as given, its weights say which points lie in the shape; a
        // shape narrower than a cell, which the engine would widen, is measured as given with Contains.
        static bool[,] Inside(TerrainData data, TerrainShape shape, int resolution, float cell, bool heightmap, out RectInt window)
        {
            if (shape.IsWhole)
            {
                window = new RectInt(0, 0, resolution, resolution);
                return null;
            }
            var weights = heightmap
                ? TerrainEditUtility.GetHeightmapWeights(data, shape.Region, 0f, out window)
                : TerrainEditUtility.GetAlphamapWeights(data, shape.Region, 0f, out window);
            var inside = new bool[window.height, window.width];
            if (ReferenceEquals(shape.CoveringCells(cell), shape))
            {
                for (int z = 0; z < window.height; z++)
                    for (int x = 0; x < window.width; x++)
                        inside[z, x] = weights[z, x] > 0f;
                return inside;
            }
            var size = data.size;
            float spacingX = size.x / (resolution - 1), spacingZ = size.z / (resolution - 1);
            for (int z = 0; z < window.height; z++)
                for (int x = 0; x < window.width; x++)
                    inside[z, x] = shape.Region.Contains(new Vector2((window.x + x) * spacingX, (window.y + z) * spacingZ));
            return inside;
        }

        // The heights of the heightmap samples of the window inside the region, counted per storage step, and their slopes.
        // The window is read one sample wider on every side for the slopes; the samples it adds lie outside the region, so a
        // sample inside it only lacks a neighbor at the edge of the Terrain.
        static int CollectSamples(TerrainData data, bool[,] inside, RectInt samples, out int[] heightSteps, out float[] slopes)
        {
            var size = data.size;
            int res = data.heightmapResolution;
            float cellX = size.x / (res - 1), cellZ = size.z / (res - 1);
            int wx0 = Math.Max(samples.x - 1, 0), wz0 = Math.Max(samples.y - 1, 0);
            int wx1 = Math.Min(samples.xMax, res - 1), wz1 = Math.Min(samples.yMax, res - 1);
            int w = wx1 - wx0 + 1, h = wz1 - wz0 + 1, count = 0;
            var heights = data.GetHeights(wx0, wz0, w, h);
            heightSteps = new int[HeightStorageSteps + 1];
            slopes = new float[samples.width * samples.height];
            for (int z = samples.y - wz0; z < samples.yMax - wz0; z++)
            {
                int za = Math.Max(z - 1, 0), zb = Math.Min(z + 1, h - 1);
                float scaleZ = zb > za ? size.y / ((zb - za) * cellZ) : 0f;
                for (int x = samples.x - wx0; x < samples.xMax - wx0; x++)
                {
                    if (inside != null && !inside[wz0 + z - samples.y, wx0 + x - samples.x])
                        continue;
                    int xa = Math.Max(x - 1, 0), xb = Math.Min(x + 1, w - 1);
                    float dx = xb > xa ? (heights[z, xb] - heights[z, xa]) * size.y / ((xb - xa) * cellX) : 0f;
                    float dz = (heights[zb, x] - heights[za, x]) * scaleZ;
                    heightSteps[StorageStep(heights[z, x])]++;
                    slopes[count++] = SlopeDegrees(dx, dz);
                }
            }
            return count;
        }

        // Statistics of heights counted per storage step, 'step' meters each. Exact, and without sorting the heights.
        static Values HeightStatistics(int[] steps, int count, float step, int binCount)
        {
            int lo = 0, hi = steps.Length - 1;
            while (steps[lo] == 0)
                lo++;
            while (steps[hi] == 0)
                hi--;
            double sum = 0;
            for (int q = lo; q <= hi; q++)
                sum += (double)q * steps[q];
            double mean = sum / count, squares = 0;
            for (int q = lo; q <= hi; q++)
                squares += steps[q] * (q - mean) * (q - mean);
            float min = lo * step, max = hi * step;
            var edges = new float[binCount + 1];
            for (int i = 0; i <= binCount; i++)
                edges[i] = min + (max - min) * i / binCount;
            var counts = new int[binCount];
            for (int q = lo; q <= hi; q++)
                counts[hi > lo ? Math.Min((q - lo) * binCount / (hi - lo), binCount - 1) : 0] += steps[q];
            return new Values
            {
                Count = count, Min = min, Max = max, Mean = (float)(mean * step), StandardDeviation = (float)(Math.Sqrt(squares / count) * step),
                Median = StepAt(steps, lo, count / 2) * step, Percentile90 = StepAt(steps, lo, (int)(0.9f * (count - 1))) * step,
                BinEdges = edges, BinCounts = counts,
            };
        }

        static int StepAt(int[] steps, int lo, int k)
        {
            int q = lo, seen = steps[lo];
            while (seen <= k)
                seen += steps[++q];
            return q;
        }

        // Min, max, mean, standard deviation and the fixed slope histogram in one pass; median and 90th percentile by selection.
        static Values SlopeStatistics(float[] values, int count)
        {
            float min = float.MaxValue, max = float.MinValue;
            double sum = 0;
            var counts = new int[SlopeBinEdges.Length - 1];
            for (int i = 0; i < count; i++)
            {
                float v = values[i];
                min = Mathf.Min(min, v);
                max = Mathf.Max(max, v);
                sum += v;
                int bin = 0;
                while (bin < counts.Length - 1 && v >= SlopeBinEdges[bin + 1])
                    bin++;
                counts[bin]++;
            }
            double mean = sum / count, squares = 0;
            for (int i = 0; i < count; i++)
                squares += (values[i] - mean) * (values[i] - mean);
            return new Values
            {
                Count = count, Min = min, Max = max, Mean = (float)mean, StandardDeviation = (float)Math.Sqrt(squares / count),
                Median = Select(values, count, count / 2), Percentile90 = Select(values, count, (int)(0.9f * (count - 1))),
                BinEdges = (float[])SlopeBinEdges.Clone(), BinCounts = counts,
            };
        }

        // The k-th smallest of the first 'count' values (quickselect, reorders them). Average O(count).
        internal static float Select(float[] values, int count, int k)
        {
            int lo = 0, hi = count - 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                float a = values[lo], b = values[mid], c = values[hi];
                float pivot = a < b ? (b < c ? b : (a < c ? c : a)) : (a < c ? a : (b < c ? c : b));
                int i = lo, j = hi;
                while (i <= j)
                {
                    while (values[i] < pivot)
                        i++;
                    while (values[j] > pivot)
                        j--;
                    if (i <= j)
                    {
                        float t = values[i];
                        values[i] = values[j];
                        values[j] = t;
                        i++;
                        j--;
                    }
                }
                if (k <= j)
                    hi = j;
                else if (k >= i)
                    lo = i;
                else
                    return values[k];
            }
            return values[k];
        }

        // The profile along the center line of a path, sampled every half heightmap cell. 'maps' holds the alphamaps of the
        // texel window of the path (null without layers).
        static Path PathProfile(TerrainData data, TerrainShape shape, float[,,] maps, RectInt texels)
        {
            var size = data.size;
            int res = data.heightmapResolution;
            float step = Mathf.Max(Mathf.Min(size.x, size.z) / (res - 1), 1e-6f) * 0.5f;
            var points = shape.Points;
            var samples = new List<Vector2>();
            // Repeated points (allowed by TerrainRegion.Path) add segments of no length; they add no samples either.
            for (int k = 0; k + 1 < points.Length; k++)
            {
                var a = points[k];
                var b = points[k + 1];
                if ((b - a).sqrMagnitude < 1e-12f)
                    continue;
                int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / step));
                for (int s = 0; s < n; s++)
                    samples.Add(Vector2.Lerp(a, b, s / (float)n));
            }
            samples.Add(points[points.Length - 1]);

            var one = new float[1, 1];
            float HeightAt(Vector2 p)
            {
                data.GetInterpolatedHeights(one, 0, 0, p.x / size.x, p.y / size.z, 1, 1, 0f, 0f);
                return one[0, 0];
            }
            var heights = new float[samples.Count];
            float lowest = float.MaxValue, highest = float.MinValue;
            for (int j = 0; j < samples.Count; j++)
            {
                heights[j] = HeightAt(samples[j]);
                lowest = Mathf.Min(lowest, heights[j]);
                highest = Mathf.Max(highest, heights[j]);
            }

            // Grade over stretches of about one heightmap cell, so the noise of single samples does not dominate.
            var grades = new List<float>();
            float stretch = step * 2f, along = 0f;
            int start = 0;
            for (int j = 1; j < samples.Count; j++)
            {
                along += Vector2.Distance(samples[j], samples[j - 1]);
                if (along >= stretch || j == samples.Count - 1)
                {
                    if (along > 1e-3f)
                        grades.Add(SlopeDegrees(Mathf.Abs(heights[j] - heights[start]) / along, 0f));
                    start = j;
                    along = 0f;
                }
            }
            grades.Sort();

            float half = shape.PathWidth * 0.5f, maxCross = 0f;
            for (int j = 0; j < samples.Count; j++)
            {
                var dir = samples[Mathf.Min(j + 1, samples.Count - 1)] - samples[Mathf.Max(j - 1, 0)];
                if (dir.sqrMagnitude < 1e-6f)
                    continue;
                var normal = new Vector2(-dir.y, dir.x).normalized * half;
                float rise = Mathf.Abs(HeightAt(samples[j] + normal) - HeightAt(samples[j] - normal));
                maxCross = Mathf.Max(maxCross, SlopeDegrees(rise / (2f * half), 0f));
            }

            // Each sample stands for the length of the center line half way to its neighbors, so the shares are shares of length.
            var lengths = new double[maps != null ? maps.GetLength(2) : 0];
            double total = 0;
            if (lengths.Length > 0)
            {
                float texelX = size.x / (data.alphamapResolution - 1), texelZ = size.z / (data.alphamapResolution - 1);
                for (int j = 0; j < samples.Count; j++)
                {
                    var s = samples[j];
                    double span = 0.5 * ((j > 0 ? Vector2.Distance(s, samples[j - 1]) : 0f) + (j + 1 < samples.Count ? Vector2.Distance(s, samples[j + 1]) : 0f));
                    int x = Mathf.Clamp(Mathf.RoundToInt(s.x / texelX) - texels.x, 0, texels.width - 1);
                    int z = Mathf.Clamp(Mathf.RoundToInt(s.y / texelZ) - texels.y, 0, texels.height - 1);
                    lengths[DominantLayer(maps, z, x, lengths.Length)] += span;
                    total += span;
                }
            }
            var coverage = new float[lengths.Length];
            for (int l = 0; l < coverage.Length && total > 0; l++)
                coverage[l] = (float)(lengths[l] / total);

            return new Path
            {
                Length = shape.PathLength,
                MaxGrade = grades.Count > 0 ? grades[grades.Count - 1] : 0f,
                Grade95 = grades.Count > 0 ? grades[(int)(0.95f * (grades.Count - 1))] : 0f,
                MaxCrossSlope = maxCross,
                Rise = highest - lowest,
                CenterLineCoverage = coverage,
            };
        }
    }

    /// <summary>
    /// Heights in meters at a row of evenly spaced positions, read from the heightmap with
    /// <see cref="TerrainData.GetInterpolatedHeights(float[,], int, int, float, float, int, int, float, float)"/> (bilinear).
    /// </summary>
    internal sealed class HeightRow
    {
        readonly TerrainData m_Data;
        readonly float m_FirstU, m_StepU, m_SizeZ;
        readonly float[,] m_Heights;

        // 'count' positions 'spacing' meters apart along x, from 'first' * spacing.
        public HeightRow(TerrainData data, int first, int count, float spacing)
        {
            m_Data = data;
            m_StepU = spacing / data.size.x;
            m_FirstU = first * m_StepU;
            m_SizeZ = data.size.z;
            m_Heights = new float[1, count];
        }

        public void ReadRow(float z) => m_Data.GetInterpolatedHeights(m_Heights, 0, 0, m_FirstU, z / m_SizeZ, m_Heights.GetLength(1), 1, m_StepU, 0f);

        public float Height(int i) => m_Heights[0, i];
    }
}
#endif // PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
