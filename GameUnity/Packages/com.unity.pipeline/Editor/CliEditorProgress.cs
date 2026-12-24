using UnityEditor;

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// Drop-in replacements for <see cref="EditorUtility"/>'s progress-bar calls that also report to a connected CLI.
    /// </summary>
    public static class CliEditorProgress
    {
        /// <summary>Same as <see cref="EditorUtility.DisplayProgressBar"/>, plus CLI reporting.</summary>
        /// <param name="title">Short title for the operation.</param>
        /// <param name="info">Detail text (e.g. current step).</param>
        /// <param name="progress">Progress in [0, 1].</param>
        public static void DisplayProgressBar(string title, string info, float progress)
        {
            CliProgress.Report(title, info, progress: progress);
            EditorUtility.DisplayProgressBar(title, info, progress);
        }

        /// <summary>Same as <see cref="EditorUtility.DisplayCancelableProgressBar"/>, plus CLI reporting.</summary>
        /// <param name="title">Short title for the operation.</param>
        /// <param name="info">Detail text (e.g. current step).</param>
        /// <param name="progress">Progress in [0, 1].</param>
        /// <returns>True if the user clicked Cancel.</returns>
        public static bool DisplayCancelableProgressBar(string title, string info, float progress)
        {
            CliProgress.Report(title, info, progress: progress);
            return EditorUtility.DisplayCancelableProgressBar(title, info, progress);
        }

        /// <summary>Same as <see cref="EditorUtility.ClearProgressBar"/>, plus clearing the CLI report.</summary>
        public static void ClearProgressBar()
        {
            CliProgress.Clear();
            EditorUtility.ClearProgressBar();
        }
    }
}
