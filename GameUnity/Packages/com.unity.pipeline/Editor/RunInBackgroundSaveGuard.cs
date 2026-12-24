using System;
using UnityEditor;

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// Restores the project's own Run In Background value before ProjectSettings.asset is saved and
    /// re-applies the override on the next update.
    /// </summary>
    class RunInBackgroundSaveGuard : AssetModificationProcessor
    {
        internal const string ProjectSettingsAssetPath = "ProjectSettings/ProjectSettings.asset";

        internal static string[] OnWillSaveAssets(string[] paths)
        {
            if (Array.Exists(paths, p => string.Equals(p, ProjectSettingsAssetPath, StringComparison.OrdinalIgnoreCase))
                && PipelineServerStartup.RestoreProjectRunInBackground())
            {
                EditorApplication.delayCall += ReapplyAfterSave;
            }

            return paths;
        }

        internal static void ReapplyAfterSave() =>
            PipelineServerStartup.ReconcileRunInBackground(EditorApplication.isPlayingOrWillChangePlaymode);
    }
}
