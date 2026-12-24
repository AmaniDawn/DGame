// The built-in Terrain module (com.unity.modules.terrain) is not a package dependency; the
// PIPELINE_HAS_TERRAIN_MODULE symbol comes from the asmdef versionDefines and is only set when the
// module is enabled in the project. The commands use the Terrain module's editing API
// (UnityEditor.TerrainTools.TerrainEditUtility), so they also need an Editor that has it:
// PIPELINE_HAS_TERRAIN_EDIT_API, from the Unity version. Without either, the commands do not exist.
#if PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using Unity.Pipeline.Models;
using UnityEditor;
using UnityEngine;
using UnityEditor.TerrainTools;

namespace Unity.Pipeline.Editor.Commands.Terrains
{
    /// <summary>
    /// Snapshots of a terrain's state (heights, textures, trees, grass details), stored in the project's Library per
    /// TerrainData, so part of a terrain can be put back as it was before a change even after later edits, which the
    /// Editor's linear Undo cannot do once other operations follow. The engine has no such operation.
    ///
    /// A snapshot is named after the time it was taken unless the caller names it, and a name is never reused: agents take
    /// a snapshot before every edit and tend to give each one the same name ("before"), which would otherwise replace the
    /// state they need to go back to. Nothing deletes them but <c>terrain delete_snapshots</c>; <c>terrain snapshot</c>
    /// reports how much space the terrain's snapshots take, and says so once that passes <see cref="k_SpaceNoteBytes"/>.
    /// </summary>
    static class TerrainSnapshotCommands
    {
        const string Group = "terrain";

        // Version 2 stores the terrain layers' GUIDs, so a restore cannot put weights back onto other layers. Version 3 also
        // stores the tree and detail prototypes' assets, so trees come back as the same prefabs when the slots have moved,
        // and grass is not put back onto other prototypes.
        const int k_FormatVersion = 3;

        static readonly string[] k_Parts = { "heights", "textures", "trees", "details" };

        // Above this much space for one terrain's snapshots, terrain snapshot suggests deleting the ones no longer needed.
        const long k_SpaceNoteBytes = 1L << 30;

        // ------------------------------------------------------------------------------------------------ snapshots

        internal static string SnapshotDir(TerrainData data)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data));
            if (string.IsNullOrEmpty(guid))
                guid = "unsaved-" + PipelineUtils.GetObjectId(data);
            return Path.Combine(ProjectPaths.ProjectRoot, "Library", "Pipeline", "TerrainSnapshots", guid);
        }

        static string SnapshotName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidUsageException("'name' is required.");
            var n = name.Trim();
            if (n.Length > 64 || HasInvalidNameChar(n))
                throw new InvalidUsageException($"'name' may use letters, digits, '-', '_' and '.', up to 64 characters; got '{name}'.");
            return n;
        }

        static bool HasInvalidNameChar(string name)
        {
            foreach (var c in name)
            {
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'))
                    return true;
            }
            return false;
        }

        [CliGroupCommand(Group,
            "Store the terrain's current state (heights, textures, trees, grass details) and return the snapshot's name, to restore all or part of it later with " + CommandNames.TerrainRestore + " or compare with it in " + CommandNames.TerrainMeasure + ", even after other edits. Named after the time it was taken unless a name is given; a name the terrain already has a snapshot under is refused, so an earlier snapshot is never lost. Stored in the project's Library, per TerrainData, until deleted with " + CommandNames.TerrainDeleteSnapshots + "; the result says how many the terrain has and how much space they take. " + CommandNames.TerrainListSnapshots + " lists them.",
            Tags = new[] { "terrain" }, Effect = CommandEffect.Additive)]
        internal static ExitCode Snapshot(CommandContext cmd,
            [CliArg("terrain", TerrainArgs.Terrain, Required = true)] ObjectRef terrain,
            [CliArg("name", "Optional snapshot name (letters, digits, '-', '_', '.'), not yet used for this terrain. Default: the time, e.g. 2026-11-05_13-43-12.")] string name = null)
        {
            var code = TerrainCommandUtility.ResolveTerrain(cmd, terrain, "terrain", out var component, out var data);
            if (code != ExitCode.Success)
                return code;
            var dir = SnapshotDir(data);
            var result = new TerrainSnapshotResult { TerrainData = ObjectResolver.Describe(data) };
            TerrainCommandUtility.SetIdentity(result, component, data);
            var n = string.IsNullOrWhiteSpace(name) ? GeneratedName(dir) : SnapshotName(name);
            var path = SnapshotFile(dir, n);
            if (File.Exists(path))
                throw new InvalidUsageException(
                    $"This terrain already has a snapshot '{n}'; a snapshot is never overwritten. Choose another name, or leave the name out to get one from the time. Its snapshots: {string.Join(", ", Names(ListFiles(dir)))}.");
            Directory.CreateDirectory(dir);
            int res = data.heightmapResolution, ar = data.alphamapResolution, layerCount = data.alphamapLayers;
            int dres = data.detailResolution, detailCount = data.detailPrototypes.Length;
            // Written next to its final name and moved there once complete, so a failed write leaves no partial snapshot
            // that would hold the name.
            var partial = path + ".partial";
            using (var writer = new BinaryWriter(File.Create(partial)))
            {
                writer.Write(k_FormatVersion);
                writer.Write(res);
                writer.Write(ar);
                writer.Write(layerCount);
                writer.Write(dres);
                WriteStrings(writer, LayerGuids(data));
                WriteStrings(writer, TreePrototypeIds(data));
                WriteStrings(writer, DetailPrototypeIds(data));
                WriteArray(writer, data.GetHeights(0, 0, res, res));
                WriteArray(writer, data.GetAlphamaps(0, 0, ar, ar));
                for (int l = 0; l < detailCount; l++)
                    WriteArray(writer, data.GetDetailLayer(0, 0, dres, dres, l));
                var trees = data.treeInstances;
                writer.Write(trees.Length);
                foreach (var t in trees)
                    WriteTree(writer, t);
            }
            File.Move(partial, path);
            result.Name = n;
            result.Bytes = new FileInfo(path).Length;
            result.Trees = data.treeInstanceCount;
            var all = ListFiles(dir);
            result.Snapshots = all.Count;
            result.SnapshotBytes = TotalBytes(all);
            if (result.SnapshotBytes > k_SpaceNoteBytes)
                result.Notes = new List<string>
                {
                    $"This terrain's {all.Count} snapshots take {result.SnapshotBytes / (1 << 20)} MB in the project's Library. Delete the ones no longer needed with {CommandNames.TerrainDeleteSnapshots}.",
                };
            cmd.Result.Write(result);
            return ExitCode.Success;
        }

        [CliGroupCommand(Group,
            "Restore a snapshot taken with " + CommandNames.TerrainSnapshot + ", whole or inside region / circle / path (region and circle together = their intersection), for the chosen parts (heights, textures, trees, details). Heights and textures cover the same samples and texels as an edit of the same shape through the engine's terrain editing API, which widens a shape narrower than a cell; trees and detail cells go by the shape as given. Trees inside the shape are replaced by the snapshot's trees there, of the same prefabs even if the tree prototypes moved to other slots. Outside the shape nothing changes; with falloff, heights and textures blend at the edge. Without a shape the whole terrain is restored. When the chosen parts already match the snapshot nothing is written (applied: false). Undoable; saved unless save=false.",
            Tags = new[] { "terrain" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode Restore(CommandContext cmd,
            [CliArg("terrain", TerrainArgs.Terrain, Required = true)] ObjectRef terrain,
            [CliArg("name", "Snapshot name given to " + CommandNames.TerrainSnapshot + ".", Required = true)] string name,
            [CliArg("parts", "Which parts to restore: any of heights, textures, trees, details. Default all four.")] string[] parts = null,
            [CliArg("region", "Rectangle, two corners [x0, z0, x1, z1] in meters from the terrain's south-west corner (or [u0, v0, u1, v1] with units=normalized). Default the whole terrain.")] float[] region = null,
            [CliArg("circle", "Disc [x, z, radius] in meters (or [u, v, radius] with units=normalized, the radius as a fraction of the terrain width). With region, only their intersection is restored.")] float[] circle = null,
            [CliArg("path", "Polyline [[x, z], ...] in meters (or [[u, v], ...] with units=normalized); with width, the corridor along it. Exclusive with region and circle.")] float[][] path = null,
            [CliArg("width", "Full corridor width in meters for path.")] float width = 0f,
            [CliArg("units", TerrainArgs.Units)] string units = null,
            [CliArg("falloff", "0..1: fraction of the shape over which heights and textures blend at its edge. Default 0 = hard edge.")] float falloff = 0f,
            [CliArg("save", "Persist the TerrainData asset after the restore. Default true.")] bool save = true,
            [CliArg("dry-run", "If true, validate and report what would be restored (samples, texels, cells and trees that would change) without writing anything.")] bool dryRun = false,
            [CliArg("timeout", TerrainArgs.Timeout)] double timeoutInSeconds = 120)
        {
            var code = TerrainCommandUtility.ResolveTerrain(cmd, terrain, "terrain", out var component, out var data);
            if (code != ExitCode.Success)
                return code;
            var want = ParseParts(parts);
            if (!(falloff >= 0f && falloff <= 1f))
                throw new InvalidUsageException($"'falloff' must be within 0..1; got {falloff}.");
            code = LoadSnapshot(cmd, data, name, out var snap, out var cleanName, requireDetails: want.Contains("details"));
            if (code != ExitCode.Success)
                return code;
            var size = data.size;
            var notes = new List<string>();
            var shape = RestoreRegion(region, circle, path, width, size, units, data, notes);

            var result = new TerrainSnapshotResult
            {
                TerrainData = ObjectResolver.Describe(data),
                Name = cleanName,
                Parts = SortedParts(want),
                Applied = false,
            };
            TerrainCommandUtility.SetIdentity(result, component, data);

            // Heights and textures use the engine's weights for the shape, so a restore covers the same samples and texels
            // as an edit of that shape through the engine's editing API, narrow shapes widened to the grid in the same way.
            float[,] heights = null;
            RectInt heightRect = default;
            if (want.Contains("heights"))
            {
                var weights = TerrainEditUtility.GetHeightmapWeights(data, shape, falloff, out heightRect);
                var current = data.GetHeights(heightRect.x, heightRect.y, heightRect.width, heightRect.height);
                int inShape = 0, changed = 0;
                for (int z = 0; z < heightRect.height; z++)
                    for (int x = 0; x < heightRect.width; x++)
                    {
                        float f = weights[z, x];
                        if (f <= 0f)
                            continue;
                        inShape++;
                        float v = Mathf.Lerp(current[z, x], snap.Heights[heightRect.y + z, heightRect.x + x], f);
                        if (v == current[z, x])
                            continue;
                        current[z, x] = v;
                        changed++;
                    }
                result.HeightSamples = inShape;
                result.HeightSamplesChanged = changed;
                if (changed > 0)
                    heights = current;
            }

            float[,,] alphas = null;
            RectInt texelRect = default;
            if (want.Contains("textures"))
            {
                var weights = TerrainEditUtility.GetAlphamapWeights(data, shape, falloff, out texelRect);
                var current = data.GetAlphamaps(texelRect.x, texelRect.y, texelRect.width, texelRect.height);
                int layerCount = snap.Layers, inShape = 0, changed = 0;
                for (int z = 0; z < texelRect.height; z++)
                    for (int x = 0; x < texelRect.width; x++)
                    {
                        float f = weights[z, x];
                        if (f <= 0f)
                            continue;
                        inShape++;
                        bool texelChanged = false;
                        for (int l = 0; l < layerCount; l++)
                        {
                            float v = Mathf.Lerp(current[z, x, l], snap.Alphas[texelRect.y + z, texelRect.x + x, l], f);
                            if (v == current[z, x, l])
                                continue;
                            current[z, x, l] = v;
                            texelChanged = true;
                        }
                        if (texelChanged)
                            changed++;
                    }
                result.TextureTexels = inShape;
                result.TexelsChanged = changed;
                if (changed > 0)
                    alphas = current;
            }

            // Details and trees go by the shape's weight at the detail cell's center or the tree's position, as their own
            // grids do not have the heightmap's edge points.
            float Weight(float x, float z) => shape.GetWeight(new Vector2(x, z), falloff);

            var detailLayers = new List<(int layer, int[,] cells)>();
            if (want.Contains("details"))
            {
                int dres = snap.Dres, changed = 0;
                for (int l = 0; l < snap.DetailLayers.Length; l++)
                {
                    var cells = data.GetDetailLayer(0, 0, dres, dres, l);
                    int before = changed;
                    for (int z = 0; z < dres; z++)
                        for (int x = 0; x < dres; x++)
                        {
                            if (Weight((x + 0.5f) * size.x / dres, (z + 0.5f) * size.z / dres) <= 0.5f)
                                continue;
                            int v = snap.DetailLayers[l][z, x];
                            if (cells[z, x] == v)
                                continue;
                            cells[z, x] = v;
                            changed++;
                        }
                    if (changed > before)
                        detailLayers.Add((l, cells));
                }
                result.DetailCellsChanged = changed;
            }

            TreeInstance[] trees = null;
            if (want.Contains("trees"))
            {
                bool Inside(TreeInstance t) => Weight(t.position.x * size.x, t.position.z * size.z) > 0.5f;
                int prototypes = data.treePrototypes.Length;
                var current = data.treeInstances;
                var keep = new List<TreeInstance>();
                var insideNow = new List<TreeInstance>();
                foreach (var t in current)
                {
                    if (Inside(t))
                        insideNow.Add(t);
                    else
                        keep.Add(t);
                }
                var fromSnapshot = new List<TreeInstance>();
                var add = new List<TreeInstance>();
                foreach (var t in snap.Trees)
                {
                    if (!Inside(t))
                        continue;
                    fromSnapshot.Add(t);
                    if (t.prototypeIndex >= 0 && t.prototypeIndex < prototypes)
                        add.Add(t);
                }
                int dropped = fromSnapshot.Count - add.Count;
                if (dropped > 0)
                    notes.Add($"{dropped} snapshot trees use a tree prototype the terrain no longer has; they were not restored.");
                bool same = SameTrees(insideNow, add);
                result.TreesRestored = same ? 0 : add.Count;
                result.TreesRemoved = same ? 0 : insideNow.Count;
                result.Trees = same ? current.Length : keep.Count + add.Count;
                if (!same)
                {
                    keep.AddRange(add);
                    trees = keep.ToArray();
                }
            }

            bool changes = heights != null || alphas != null || detailLayers.Count > 0 || trees != null;
            if (dryRun)
            {
                notes.Add("dry-run: the counts are what the restore would change; nothing was written.");
                result.Notes = notes;
                cmd.Result.Write(result);
                return ExitCode.Success;
            }
            if (!changes)
            {
                notes.Add("Inside the shape the chosen parts already match the snapshot; nothing was written.");
                result.Notes = notes;
                cmd.Result.Write(result);
                return ExitCode.Success;
            }

            using (new AuthoringUndoScope("Restore Terrain"))
            {
                Undo.RegisterCompleteObjectUndo(data, "Restore Terrain");
                if (alphas != null)
                    Undo.RegisterCompleteObjectUndo(data.alphamapTextures, "Restore Terrain");
                if (heights != null)
                    data.SetHeights(heightRect.x, heightRect.y, heights);
                if (alphas != null)
                    data.SetAlphamaps(texelRect.x, texelRect.y, alphas);
                foreach (var (layer, cells) in detailLayers)
                    data.SetDetailLayer(0, 0, layer, cells);
                if (trees != null)
                    data.SetTreeInstances(trees, true);
            }
            if (component != null)
                component.Flush();
            result.Applied = true;
            result.Notes = notes.Count > 0 ? notes : null;
            result.Saved = TerrainCommandUtility.Persist(data, save);
            cmd.Result.Write(result);
            return ExitCode.Success;
        }

        static HashSet<string> ParseParts(string[] parts)
        {
            var want = new HashSet<string>();
            foreach (var p in parts ?? k_Parts)
                want.Add((p ?? "").Trim().ToLowerInvariant());
            foreach (var p in want)
                if (Array.IndexOf(k_Parts, p) < 0)
                    throw new InvalidUsageException($"'parts' may contain heights, textures, trees, details; got '{p}'.");
            return want;
        }

        static List<string> SortedParts(HashSet<string> want)
        {
            var sorted = new List<string>(want);
            sorted.Sort();
            return sorted;
        }

        // The restore's shape: one of region, circle or path, or region and circle together for their intersection.
        static TerrainRegion RestoreRegion(float[] region, float[] circle, float[][] path, float width, Vector3 size, string units, TerrainData data, List<string> notes)
        {
            if (region != null && circle != null)
            {
                if (path != null)
                    throw new InvalidUsageException("'path' is exclusive with region and circle.");
                if (width > 0f)
                    throw new InvalidUsageException("'width' only applies together with 'path'.");
                var rect = TerrainShape.Parse(region, null, null, 0f, size, units);
                var disc = TerrainShape.Parse(null, circle, null, 0f, size, units);
                return TerrainRegion.Intersect(rect.Region, disc.Region);
            }
            var shape = TerrainShape.Parse(region, circle, path, width, size, units);
            var spacing = TerrainStatistics.Spacing(size, data.heightmapResolution);
            float cell = Mathf.Max(spacing.x, spacing.y);
            var grow = shape.GrowNote(shape.CoveringCells(cell), "heightmap", cell);
            if (grow != null)
                notes.Add(grow + " Heights and textures are restored over that; trees and detail cells only inside the shape as given.");
            if (shape.UnitsNote != null)
                notes.Add(shape.UnitsNote);
            return shape.Region;
        }

        [CliGroupCommand(Group,
            "List the terrain's snapshots, oldest first, one record each: name, when it was taken, size, and whether it still matches the terrain (the same resolutions and terrain layers), which " + CommandNames.TerrainRestore + " and " + CommandNames.TerrainMeasure + " need. Changes nothing.",
            Tags = new[] { "terrain" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode ListSnapshots(CommandContext cmd,
            [CliArg("terrain", TerrainArgs.Terrain, Required = true)] ObjectRef terrain)
        {
            var code = TerrainCommandUtility.ResolveTerrain(cmd, terrain, "terrain", out _, out var data);
            if (code != ExitCode.Success)
                return code;
            foreach (var file in ListFiles(SnapshotDir(data)))
            {
                var info = new TerrainSnapshotInfo
                {
                    Name = file.Name,
                    TakenAt = new DateTimeOffset(file.TakenAt).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
                    Bytes = file.Bytes,
                };
                using (var reader = new BinaryReader(File.OpenRead(file.Path)))
                {
                    var header = SnapshotHeader.Read(reader);
                    var mismatch = header.Mismatch(data);
                    info.Matches = mismatch == null;
                    if (mismatch != null)
                        info.Note = "it " + mismatch;
                    else if (!header.DetailsMatch(data))
                        info.Note = "it was taken with other detail prototypes than the terrain has now, so its details cannot be restored";
                }
                cmd.Result.WriteRecord(info);
            }
            return ExitCode.Success;
        }

        [CliGroupCommand(Group,
            "Delete snapshots of the terrain taken with " + CommandNames.TerrainSnapshot + ", by name or all of them, to free the space they take in the project's Library. A deleted snapshot cannot be brought back: requires confirm=true, and dry-run reports what would be deleted. " + CommandNames.TerrainListSnapshots + " lists them with their sizes.",
            Tags = new[] { "terrain" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode DeleteSnapshots(CommandContext cmd,
            [CliArg("terrain", TerrainArgs.Terrain, Required = true)] ObjectRef terrain,
            [CliArg("names", "Names of the snapshots to delete. Exclusive with all.")] string[] names = null,
            [CliArg("all", "Delete every snapshot of the terrain. Exclusive with names.")] bool all = false,
            [CliArg("confirm", "Delete the snapshots. Without it the call is refused.")] bool confirm = false,
            [CliArg("dry-run", "Report what would be deleted without deleting anything.")] bool dryRun = false)
        {
            var code = TerrainCommandUtility.ResolveTerrain(cmd, terrain, "terrain", out var component, out var data);
            if (code != ExitCode.Success)
                return code;
            bool named = names != null && names.Length > 0;
            if (named == all)
                throw new InvalidUsageException("Pass the snapshots' 'names', or all=true to delete every snapshot of the terrain.");
            var files = ListFiles(SnapshotDir(data));
            var chosen = files;
            if (named)
            {
                var wanted = new HashSet<string>();
                var missing = new List<string>();
                foreach (var n in names)
                {
                    var snapshotName = SnapshotName(n);
                    if (wanted.Add(snapshotName) && !files.Exists(f => f.Name == snapshotName))
                        missing.Add(snapshotName);
                }
                if (missing.Count > 0)
                {
                    cmd.Log.Error($"No snapshot {string.Join(", ", missing.ConvertAll(n => $"'{n}'"))} for this terrain; nothing was deleted. Its snapshots: {(files.Count > 0 ? string.Join(", ", Names(files)) : "none")}.");
                    return ExitCode.NotFound;
                }
                chosen = files.FindAll(f => wanted.Contains(f.Name));
            }

            var result = new TerrainSnapshotDeleteResult
            {
                TerrainData = ObjectResolver.Describe(data),
                Deleted = Names(chosen),
                Bytes = TotalBytes(chosen),
                Remaining = files.Count - chosen.Count,
                RemainingBytes = TotalBytes(files) - TotalBytes(chosen),
                Applied = false,
            };
            TerrainCommandUtility.SetIdentity(result, component, data);
            if (dryRun)
            {
                result.Notes = new List<string> { "dry-run: these snapshots would be deleted; nothing was deleted." };
                cmd.Result.Write(result);
                return ExitCode.Success;
            }
            if (!confirm)
            {
                cmd.Log.Error($"Refusing to delete {chosen.Count} snapshots ({result.Bytes / (1 << 20)} MB); a deleted snapshot cannot be brought back. Pass confirm=true to delete them, or dry-run=true to preview.");
                return ExitCode.InvalidUsage;
            }
            foreach (var f in chosen)
                File.Delete(f.Path);
            result.Applied = true;
            cmd.Result.Write(result);
            return ExitCode.Success;
        }

        static string SnapshotFile(string dir, string name) => Path.Combine(dir, name + ".tsnap");

        // The terrain's snapshot files, oldest first. A snapshot file is never written again after it is complete, so its
        // write time is when the snapshot was taken.
        static List<(string Name, string Path, DateTime TakenAt, long Bytes)> ListFiles(string dir)
        {
            var files = new List<(string Name, string Path, DateTime TakenAt, long Bytes)>();
            if (!Directory.Exists(dir))
                return files;
            foreach (var f in Directory.GetFiles(dir, "*.tsnap"))
            {
                if (f.EndsWith(".tsnap", StringComparison.Ordinal))
                    files.Add((Path.GetFileNameWithoutExtension(f), f, File.GetLastWriteTime(f), new FileInfo(f).Length));
            }
            files.Sort((a, b) =>
            {
                var byTime = a.TakenAt.CompareTo(b.TakenAt);
                return byTime != 0 ? byTime : StringComparer.Ordinal.Compare(a.Name, b.Name);
            });
            return files;
        }

        static List<string> Names(List<(string Name, string Path, DateTime TakenAt, long Bytes)> files)
        {
            var names = new List<string>(files.Count);
            foreach (var f in files)
                names.Add(f.Name);
            return names;
        }

        static long TotalBytes(List<(string Name, string Path, DateTime TakenAt, long Bytes)> files)
        {
            long total = 0;
            foreach (var f in files)
                total = checked(total + f.Bytes);
            return total;
        }

        // The time, to the second, with -2, -3, ... when the terrain already has a snapshot of that name.
        static string GeneratedName(string dir)
        {
            var name = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
            if (!File.Exists(SnapshotFile(dir, name)))
                return name;
            int n = 2;
            while (File.Exists(SnapshotFile(dir, $"{name}-{n}")))
                n++;
            return $"{name}-{n}";
        }

        /// <summary>The start of a snapshot file: its format and the terrain layout it was taken with.</summary>
        sealed class SnapshotHeader
        {
            public int Version, Res, Ar, Layers, Dres;
            public string[] Guids, TreeIds, DetailIds;

            public static SnapshotHeader Read(BinaryReader reader)
            {
                var h = new SnapshotHeader { Version = reader.ReadInt32() };
                if (h.Version != k_FormatVersion)
                    return h;
                h.Res = reader.ReadInt32();
                h.Ar = reader.ReadInt32();
                h.Layers = reader.ReadInt32();
                h.Dres = reader.ReadInt32();
                h.Guids = ReadStrings(reader);
                h.TreeIds = ReadStrings(reader);
                h.DetailIds = ReadStrings(reader);
                return h;
            }

            /// <summary>Whether the terrain still has the snapshot's detail prototypes: the same assets in the same slots,
            /// which its detail layers are stored by.</summary>
            public bool DetailsMatch(TerrainData data) => SameStrings(DetailIds, DetailPrototypeIds(data));

            /// <summary>For each of the snapshot's tree prototypes, the terrain's slot of the same prefab now, or -1 when the
            /// terrain no longer has it. A prefab in several slots is matched in slot order.</summary>
            public int[] TreeSlots(TerrainData data)
            {
                var free = new Dictionary<string, Queue<int>>();
                var now = TreePrototypeIds(data);
                for (int i = 0; i < now.Length; i++)
                {
                    if (!free.TryGetValue(now[i], out var slots))
                        free[now[i]] = slots = new Queue<int>();
                    slots.Enqueue(i);
                }
                var result = new int[TreeIds.Length];
                for (int i = 0; i < TreeIds.Length; i++)
                    result[i] = free.TryGetValue(TreeIds[i], out var queue) && queue.Count > 0 ? queue.Dequeue() : -1;
                return result;
            }

            /// <summary>Why the snapshot can no longer be compared with or restored onto the terrain, or null when it can.
            /// Worded to follow "Snapshot 'name' ".</summary>
            public string Mismatch(TerrainData data)
            {
                if (Version != k_FormatVersion)
                    return $"was written by an older version of {CommandNames.TerrainSnapshot}; take it again";
                if (Res != data.heightmapResolution || Ar != data.alphamapResolution || Dres != data.detailResolution)
                    return $"was taken with other resolutions than the terrain has now (heightmap {Res}, alphamap {Ar}, detail {Dres}), so it cannot be compared or restored";
                var now = LayerGuids(data);
                if (Layers != data.alphamapLayers || !SameStrings(Guids, now))
                    return $"was taken with other terrain layers than the terrain has now ({Guids.Length} then, {now.Length} now, or in another order), " +
                        "so its textures cannot be compared or restored. Take a new snapshot after changing the layers";
                return null;
            }
        }

        /// <summary>Trees are the same tree when they have the same prototype and stand within about 5 cm of each other.</summary>
        internal static long TreeKey(TreeInstance t, Vector3 size)
        {
            long x = Mathf.RoundToInt(t.position.x * size.x * 20f), z = Mathf.RoundToInt(t.position.z * size.z * 20f);
            return (x << 36) ^ (z << 8) ^ (uint)t.prototypeIndex;
        }

        /// <summary>Whether two sets of trees are the same, in every field a snapshot stores but the height, which follows
        /// the heightmap.</summary>
        static bool SameTrees(List<TreeInstance> a, List<TreeInstance> b)
        {
            if (a.Count != b.Count)
                return false;
            var count = new Dictionary<(float, float, float, float, float, int, int, int), int>();
            foreach (var t in a)
            {
                var key = TreeState(t);
                count[key] = count.TryGetValue(key, out var n) ? n + 1 : 1;
            }
            foreach (var t in b)
            {
                var key = TreeState(t);
                if (!count.TryGetValue(key, out var n) || n == 0)
                    return false;
                count[key] = n - 1;
            }
            return true;
        }

        /// <summary>Every field of a tree a snapshot stores but the height, which follows the heightmap.</summary>
        internal static (float, float, float, float, float, int, int, int) TreeState(TreeInstance t) =>
            (t.position.x, t.position.z, t.widthScale, t.heightScale, t.rotation, t.prototypeIndex, Packed(t.color), Packed(t.lightmapColor));

        static int Packed(Color32 c) => c.r | c.g << 8 | c.b << 16 | c.a << 24;

        static bool SameStrings(string[] a, string[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        static string[] LayerGuids(TerrainData data)
        {
            var layers = data.terrainLayers ?? Array.Empty<TerrainLayer>();
            return Array.ConvertAll(layers, l => l != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(l)) : "");
        }

        static string[] TreePrototypeIds(TerrainData data) =>
            Array.ConvertAll(data.treePrototypes ?? Array.Empty<TreePrototype>(), p => AssetId(p.prefab));

        static string[] DetailPrototypeIds(TerrainData data) =>
            Array.ConvertAll(data.detailPrototypes ?? Array.Empty<DetailPrototype>(),
                p => p.usePrototypeMesh ? "mesh " + AssetId(p.prototype) : "texture " + AssetId(p.prototypeTexture));

        // An asset (or an object inside one) by its GUID and file ID; an object that is not saved, by its instance, which
        // holds only while the Editor runs.
        static string AssetId(UnityEngine.Object o)
        {
            if (o == null)
                return "";
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string guid, out long fileId)
                ? guid + ":" + fileId
                : "instance " + PipelineUtils.GetObjectId(o);
        }

        /// <summary>A stored snapshot, read back whole (terrain restore, terrain measure against=).</summary>
        internal sealed class SnapshotData
        {
            public int Res, Ar, Layers, Dres;
            public float[,] Heights;
            public float[,,] Alphas;
            public int[][,] DetailLayers;

            /// <summary>Their prototype indices are the terrain's slots of the same prefabs now, -1 for a prefab the terrain
            /// no longer has.</summary>
            public TreeInstance[] Trees;

            /// <summary>False when the terrain's detail prototypes no longer match the snapshot's; DetailLayers is then empty.</summary>
            public bool DetailsMatch;
        }

        /// <summary>
        /// Read snapshot 'name' of this terrain. Logs why and returns the exit code to end with when it is missing
        /// (<see cref="ExitCode.NotFound"/>), or was written by an older version or its layout no longer matches the terrain
        /// (<see cref="ExitCode.Failed"/>): resolutions,
        /// terrain layers (same assets in the same slots) and, with <paramref name="requireDetails"/>, detail prototypes
        /// (likewise). Without it, details are compared or restored only when those still match. Trees are matched to the
        /// terrain's tree prototypes by prefab.
        /// </summary>
        internal static ExitCode LoadSnapshot(CommandContext cmd, TerrainData data, string name, out SnapshotData snapshot, out string cleanName, bool requireDetails = false)
        {
            snapshot = null;
            cleanName = SnapshotName(name);
            var file = SnapshotFile(SnapshotDir(data), cleanName);
            if (!File.Exists(file))
            {
                cmd.Log.Error($"No snapshot '{cleanName}' for this terrain; {CommandNames.TerrainListSnapshots} lists its snapshots.");
                return ExitCode.NotFound;
            }
            using (var reader = new BinaryReader(File.OpenRead(file)))
            {
                var header = SnapshotHeader.Read(reader);
                var mismatch = header.Mismatch(data);
                if (mismatch != null)
                {
                    cmd.Log.Error($"Snapshot '{cleanName}' {mismatch}.");
                    return ExitCode.Failed;
                }
                int res = header.Res, ar = header.Ar, layerCount = header.Layers, dres = header.Dres, detailCount = header.DetailIds.Length;
                bool detailsMatch = header.DetailsMatch(data);
                if (requireDetails && !detailsMatch)
                {
                    cmd.Log.Error($"Snapshot '{cleanName}' was taken with other detail prototypes than the terrain has now ({detailCount} then, {data.detailPrototypes.Length} now, or other assets or another order), so its details cannot be restored. Leave details out of 'parts'.");
                    return ExitCode.Failed;
                }

                snapshot = new SnapshotData
                {
                    Res = res,
                    Ar = ar,
                    Layers = layerCount,
                    Dres = dres,
                    Heights = ReadArray<float[,]>(reader, new float[res, res]),
                    Alphas = ReadArray<float[,,]>(reader, new float[ar, ar, layerCount]),
                };
                var detailLayers = new int[detailCount][,];
                for (int l = 0; l < detailCount; l++)
                    detailLayers[l] = ReadArray<int[,]>(reader, new int[dres, dres]);
                snapshot.DetailsMatch = detailsMatch;
                snapshot.DetailLayers = detailsMatch ? detailLayers : Array.Empty<int[,]>();
                var treeSlots = header.TreeSlots(data);
                snapshot.Trees = new TreeInstance[reader.ReadInt32()];
                for (int i = 0; i < snapshot.Trees.Length; i++)
                {
                    var t = ReadTree(reader);
                    t.prototypeIndex = t.prototypeIndex >= 0 && t.prototypeIndex < treeSlots.Length ? treeSlots[t.prototypeIndex] : -1;
                    snapshot.Trees[i] = t;
                }
                return ExitCode.Success;
            }
        }

        static void WriteArray(BinaryWriter writer, Array array)
        {
            var bytes = new byte[Buffer.ByteLength(array)];
            Buffer.BlockCopy(array, 0, bytes, 0, bytes.Length);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        static void WriteStrings(BinaryWriter writer, string[] strings)
        {
            writer.Write(strings.Length);
            foreach (var s in strings)
                writer.Write(s);
        }

        static string[] ReadStrings(BinaryReader reader)
        {
            var strings = new string[reader.ReadInt32()];
            for (int i = 0; i < strings.Length; i++)
                strings[i] = reader.ReadString();
            return strings;
        }

        static T ReadArray<T>(BinaryReader reader, T array) where T : class
        {
            int n = reader.ReadInt32();
            var bytes = reader.ReadBytes(n);
            Buffer.BlockCopy(bytes, 0, (Array)(object)array, 0, n);
            return array;
        }

        // Colors are Color32: four bytes each for color and lightmapColor.
        static void WriteTree(BinaryWriter writer, TreeInstance t)
        {
            writer.Write(t.position.x);
            writer.Write(t.position.y);
            writer.Write(t.position.z);
            writer.Write(t.widthScale);
            writer.Write(t.heightScale);
            writer.Write(t.rotation);
            writer.Write(t.prototypeIndex);
            Color32 c = t.color, lc = t.lightmapColor;
            writer.Write(new[] { c.r, c.g, c.b, c.a, lc.r, lc.g, lc.b, lc.a });
        }

        static TreeInstance ReadTree(BinaryReader reader)
        {
            var t = new TreeInstance
            {
                position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                widthScale = reader.ReadSingle(),
                heightScale = reader.ReadSingle(),
                rotation = reader.ReadSingle(),
                prototypeIndex = reader.ReadInt32(),
            };
            var b = reader.ReadBytes(8);
            t.color = new Color32(b[0], b[1], b[2], b[3]);
            t.lightmapColor = new Color32(b[4], b[5], b[6], b[7]);
            return t;
        }
    }

    /// <summary>A record of terrain list_snapshots.</summary>
    [Serializable]
    class TerrainSnapshotInfo
    {
        [JsonProperty("name")] public string Name { get; set; }
        /// <summary>Local time with its offset, e.g. 2026-11-05T13:43:12+09:00.</summary>
        [JsonProperty("takenAt")] public string TakenAt { get; set; }
        [JsonProperty("bytes")] public long Bytes { get; set; }
        /// <summary>True when the terrain still has the snapshot's resolutions and terrain layers, so it can be restored and compared.</summary>
        [JsonProperty("matches")] public bool Matches { get; set; }
        [JsonProperty("note", NullValueHandling = NullValueHandling.Ignore)] public string Note { get; set; }
    }

    /// <summary>Result of terrain snapshot and terrain restore.</summary>
    [Serializable]
    class TerrainSnapshotResult : AuthoringResult
    {
        [JsonProperty("terrainData")] public AuthoringResult TerrainData { get; set; }
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("bytes")] public long Bytes { get; set; }
        /// <summary>terrain snapshot: how many snapshots the terrain has now, and the space they take.</summary>
        [JsonProperty("snapshots", NullValueHandling = NullValueHandling.Ignore)] public int? Snapshots { get; set; }
        [JsonProperty("snapshotBytes", NullValueHandling = NullValueHandling.Ignore)] public long? SnapshotBytes { get; set; }
        [JsonProperty("parts")] public List<string> Parts { get; set; }
        [JsonProperty("heightSamples")] public int HeightSamples { get; set; }
        [JsonProperty("textureTexels")] public int TextureTexels { get; set; }
        [JsonProperty("trees")] public int Trees { get; set; }
        [JsonProperty("treesRestored")] public int TreesRestored { get; set; }
        [JsonProperty("treesRemoved")] public int TreesRemoved { get; set; }
        /// <summary>terrain restore: heightmap samples, alphamap texels and detail cells the restore changed (or would change, for dry-run).</summary>
        [JsonProperty("heightSamplesChanged", NullValueHandling = NullValueHandling.Ignore)] public int? HeightSamplesChanged { get; set; }
        [JsonProperty("texelsChanged", NullValueHandling = NullValueHandling.Ignore)] public int? TexelsChanged { get; set; }
        [JsonProperty("detailCellsChanged", NullValueHandling = NullValueHandling.Ignore)] public int? DetailCellsChanged { get; set; }
        [JsonProperty("notes", NullValueHandling = NullValueHandling.Ignore)] public List<string> Notes { get; set; }
        /// <summary>terrain restore: true when the terrain was written; false for dry-run and when the chosen parts already
        /// matched the snapshot inside the shape (then nothing is saved or undoable either).</summary>
        [JsonProperty("applied", NullValueHandling = NullValueHandling.Ignore)] public bool? Applied { get; set; }
        [JsonProperty("saved")] public bool Saved { get; set; }
    }

    /// <summary>Result of terrain delete_snapshots.</summary>
    [Serializable]
    class TerrainSnapshotDeleteResult : AuthoringResult
    {
        [JsonProperty("terrainData")] public AuthoringResult TerrainData { get; set; }
        /// <summary>The snapshots deleted, or that would be for dry-run.</summary>
        [JsonProperty("deleted")] public List<string> Deleted { get; set; }
        [JsonProperty("bytes")] public long Bytes { get; set; }
        /// <summary>How many snapshots the terrain keeps, and the space they take.</summary>
        [JsonProperty("remaining")] public int Remaining { get; set; }
        [JsonProperty("remainingBytes")] public long RemainingBytes { get; set; }
        /// <summary>False for dry-run.</summary>
        [JsonProperty("applied")] public bool Applied { get; set; }
        [JsonProperty("notes", NullValueHandling = NullValueHandling.Ignore)] public List<string> Notes { get; set; }
    }
}
#endif // PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
