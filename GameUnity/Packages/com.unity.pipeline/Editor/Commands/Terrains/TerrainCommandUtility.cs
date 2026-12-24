// The built-in Terrain module (com.unity.modules.terrain) is not a package dependency; the
// PIPELINE_HAS_TERRAIN_MODULE symbol comes from the asmdef versionDefines and is only set when the
// module is enabled in the project. The commands use the Terrain module's editing API
// (UnityEditor.TerrainTools.TerrainEditUtility), so they also need an Editor that has it:
// PIPELINE_HAS_TERRAIN_EDIT_API, from the Unity version. Without either, the commands do not exist.
#if PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
using System;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using Unity.Pipeline.Models;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Editor.Commands.Terrains
{
    /// <summary>
    /// What the terrain commands share: resolving the <c>terrain</c> argument, the identity a result reports, and saving
    /// the TerrainData asset after a change.
    ///
    /// The namespace is plural (<c>Terrains</c>, like <c>Materials</c> / <c>Prefabs</c> / <c>Scenes</c>) so the
    /// <see cref="Terrain"/> type is not shadowed by a namespace segment.
    /// </summary>
    static class TerrainCommandUtility
    {
        internal const string Group = "terrain";

        /// <summary>
        /// Resolve a handle to the Terrain component and its TerrainData. Accepts the Terrain GameObject, the Terrain
        /// component, or the TerrainData asset. For a TerrainData handle, the component is the first active scene terrain
        /// using that data, or null when none does. Logs why and returns the exit code to end with when it can't.
        /// </summary>
        internal static ExitCode ResolveTerrain(CommandContext cmd, ObjectRef handle, string argName, out Terrain terrain, out TerrainData data)
        {
            terrain = null;
            data = null;
            if (!ObjectResolver.TryResolve(handle, out var obj, out var error))
            {
                cmd.Log.Error($"'{argName}' could not be resolved: {error}");
                return ExitCode.NotFound;
            }

            switch (obj)
            {
                case GameObject go:
                    terrain = go.GetComponent<Terrain>();
                    if (terrain == null)
                    {
                        cmd.Log.Error($"GameObject '{go.name}' has no Terrain component.");
                        return ExitCode.InvalidUsage;
                    }
                    break;
                case Terrain t:
                    terrain = t;
                    break;
                case TerrainData d:
                    data = d;
                    terrain = Array.Find(Terrain.activeTerrains, t => t.terrainData == d);
                    return ExitCode.Success;
                default:
                    cmd.Log.Error($"'{argName}' resolved to a {obj.GetType().Name}; expected a Terrain GameObject, a Terrain component, or a TerrainData asset.");
                    return ExitCode.InvalidUsage;
            }

            data = terrain.terrainData;
            if (data == null)
            {
                cmd.Log.Error($"Terrain '{terrain.name}' has no TerrainData assigned.");
                return ExitCode.InvalidUsage;
            }
            return ExitCode.Success;
        }

        /// <summary>The result's identity: the Terrain GameObject when there is one, otherwise the TerrainData asset, so
        /// the result can be passed back as the <c>terrain</c> argument of a follow-up command.</summary>
        internal static void SetIdentity(AuthoringResult result, Terrain component, TerrainData data)
        {
            var from = ObjectResolver.Describe(component != null ? (Object)component.gameObject : data);
            result.GlobalId = from.GlobalId;
            result.AssetPath = from.AssetPath;
            result.Guid = from.Guid;
            result.FileId = from.FileId;
            result.InstanceId = from.InstanceId;
            result.HierarchyPath = from.HierarchyPath;
            result.Type = from.Type;
        }

        /// <summary>Mark the TerrainData dirty and, with <paramref name="save"/>, write it to disk. Returns whether it was
        /// saved: false without <paramref name="save"/>, and for a TerrainData that is not an asset, which has no file to
        /// write.</summary>
        internal static bool Persist(TerrainData data, bool save)
        {
            EditorUtility.SetDirty(data);
            if (!save || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(data)))
                return false;
            AssetDatabase.SaveAssetIfDirty(data);
            return true;
        }
    }
}
#endif // PIPELINE_HAS_TERRAIN_MODULE && PIPELINE_HAS_TERRAIN_EDIT_API
