using Unity.Pipeline.Commands;
using UnityEditor;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Editor.Authoring
{
    /// <summary>Saves edits made to an asset (a .asset file or a prefab asset) rather than to a scene object.</summary>
    static class AssetTargets
    {
        static bool s_Saved;

        /// <summary>Set by the batch command while it runs a transactional batch.</summary>
        internal static bool InTransactionalBatch { get; set; }

        /// <summary>Why <paramref name="command"/> may not edit and save the asset <paramref name="target"/>, or null when it may (or when it isn't an asset).</summary>
        internal static string Refusal(string command, Object target)
        {
            if (!EditorUtility.IsPersistent(target))
                return null;

            var path = AssetDatabase.GetAssetPath(target);
            if (!ProjectPaths.IsUnderAuthoringRoot(path))
                return $"'{path}' is outside the authoring root '{ProjectPaths.AuthoringRoot}', so {command} cannot save it. " +
                    $"Widen the root with {CommandNames.AuthoringSetRoot} to edit it.";

            if (InTransactionalBatch)
                return $"Command '{command}' is not batchable in a transactional batch on an asset (not_batchable_transactional): " +
                    "it saves the asset to disk, so a rollback could not revert it. Run the batch with transactional:false, " +
                    "or call the command standalone.";

            return null;
        }

        /// <summary>Saves the asset file holding <paramref name="target"/>. A scene object is left for its scene's save.</summary>
        internal static void SaveIfAsset(Object target)
        {
            if (!EditorUtility.IsPersistent(target))
                return;
            AssetDatabase.SaveAssetIfDirty(target);
            s_Saved = true;
        }

        /// <summary>Whether <see cref="SaveIfAsset"/> saved anything since the last call, and resets it.</summary>
        internal static bool TakeSaved()
        {
            var saved = s_Saved;
            s_Saved = false;
            return saved;
        }
    }
}
