using System.Collections.Generic;
using Unity.Pipeline.Commands;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Telemetry
{
    /// <summary>
    /// Curated, heuristic map from an API fingerprint to the command name that would cover it. A
    /// mapped command counts only when it is in the live catalog, so an entry can name a command
    /// that does not exist yet. Kept deliberately small — a hint layer, not an exhaustive registry.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class EvalCoverageMap
    {
        public static readonly IReadOnlyDictionary<string, string> Default = new Dictionary<string, string>
        {
            { "PlayerSettings.SetScriptingBackend", CommandNames.SettingsPlayerSet },
            { "PlayerSettings.GetScriptingBackend", CommandNames.SettingsPlayerGet },
            { "AssetDatabase.Refresh", CommandNames.AssetRefresh },
            // editor save_project calls AssetDatabase.SaveAssets. Not editor save_all: that saves open
            // scenes only and never persists dirty non-scene assets.
            { "AssetDatabase.SaveAssets", CommandNames.EditorSaveProject },
        };
    }
}
