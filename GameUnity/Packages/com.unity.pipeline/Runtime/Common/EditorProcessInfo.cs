#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.MPE;

namespace Unity.Pipeline
{
    /// <summary>
    /// Facts about the current Editor process. In the Runtime assembly so runtime code running in the
    /// Editor can use them too.
    /// </summary>
    static class EditorProcessInfo
    {
        /// <summary>
        /// Whether this is the Editor process that owns the project, as opposed to an asset import
        /// worker or another secondary process.
        /// </summary>
        /// <returns>True in the main Editor process.</returns>
        internal static bool IsMainProcess()
        {
            // A read-only or virtual project clone (e.g. Multiplayer Play Mode) owns its own project.
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (arg == "-readonly" || arg == "--virtual-project-clone")
                    return true;
            }

            if (AssetDatabase.IsAssetImportWorkerProcess())
                return false;

            return ProcessService.level == ProcessLevel.Main;
        }

        /// <summary>Whether this Editor is a virtual project clone, which must not bind the main Editor's HTTP port.</summary>
        internal static bool IsVirtualProjectClone()
        {
#if UNITY_6000_5_OR_NEWER
            return !Unity.Multiplayer.PlayMode.CurrentPlayer.IsMainEditor;
#else
            return IsVirtualProjectClone(Environment.GetCommandLineArgs());
#endif
        }

        /// <summary>
        /// Command-line fallback for <see cref="IsVirtualProjectClone()"/> before 6000.5, where
        /// <c>CurrentPlayer</c> throws when Multiplayer Play Mode has no player data.
        /// </summary>
        /// <param name="commandLineArgs">The process's command line arguments.</param>
        /// <returns>True if <c>--virtual-project-clone</c> is one of them.</returns>
        internal static bool IsVirtualProjectClone(string[] commandLineArgs)
        {
            foreach (var arg in commandLineArgs)
            {
                if (arg == "--virtual-project-clone")
                    return true;
            }
            return false;
        }

        /// <summary>Whether <paramref name="commandLineArgs"/> contains <c>-automated</c>.</summary>
        internal static bool IsAutomated(string[] commandLineArgs)
        {
            foreach (var arg in commandLineArgs)
            {
                if (arg == "-automated")
                    return true;
            }
            return false;
        }
    }
}
#endif
