using System;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands.Animation
{
    /// <summary>
    /// Reports whether the optional com.unity.timeline package is loaded; cached for the domain's lifetime.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class TimelineGuard
    {
        /// <summary>The package id, surfaced in the not-installed error message.</summary>
        public const string PackageId = "com.unity.timeline";

        /// <summary>Assembly-qualified name of the package's root asset type.</summary>
        public const string TimelineAssetTypeName = "UnityEngine.Timeline.TimelineAsset, Unity.Timeline";

        private static bool? s_Installed;

        /// <summary>
        /// True when the Timeline package is installed (its <c>TimelineAsset</c> type resolves).
        /// </summary>
        public static bool IsInstalled()
        {
            if (s_Installed.HasValue)
                return s_Installed.Value;

            s_Installed = ResolveTimelineAssetType() != null;
            return s_Installed.Value;
        }

        /// <summary>
        /// The <c>UnityEngine.Timeline.TimelineAsset</c> <see cref="Type"/>, or null if the package is
        /// absent. Callers use this as the entry point for further reflection.
        /// </summary>
        public static Type ResolveTimelineAssetType() => Type.GetType(TimelineAssetTypeName, throwOnError: false);

        /// <summary>
        /// The error every Timeline command logs, exiting <c>ExitCode.Failed</c>, when
        /// <see cref="IsInstalled"/> is false.
        /// </summary>
        public const string NotInstalledMessage = PackageId + " is not installed. Add it with the Package Manager to use the Timeline commands.";
    }
}
