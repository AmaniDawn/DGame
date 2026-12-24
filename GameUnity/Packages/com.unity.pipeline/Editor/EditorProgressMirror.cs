using UnityEditor;

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// Advances only while the main thread pumps; a blocking task must call <see cref="CliProgress.Report"/> directly.
    /// </summary>
    [InitializeOnLoad]
    internal static class EditorProgressMirror
    {
        static EditorProgressMirror()
        {
            Progress.added += OnProgressChanged;
            Progress.updated += OnProgressChanged;
            Progress.removed += OnProgressChanged;
        }

        static void OnProgressChanged(Progress.Item[] items)
        {
            Refresh();
        }

        static void Refresh()
        {
            // Ambient UnityEditor.Progress is a live-editor-wide concept, not per-test-server —
            // target the live server explicitly so a test server's CliProgress never receives it
            // (and vice versa). No-op while the live server isn't running.
            var server = PipelineServerStartup.Server;
            if (server == null)
                return;

            // Mirror the most recently ADDED running item (enumeration is registration order,
            // so the last running one wins) — for nested/sequential operations that is the one
            // a user watching the Editor would consider "current".
            Progress.Item best = null;
            foreach (var item in Progress.EnumerateItems())
            {
                if (item.running)
                {
                    best = item;
                }
            }

            if (best == null)
            {
                server.Progress.ClearAmbient();
                return;
            }

            server.Progress.ReportAmbient(
                best.name,
                best.description,
                best.currentStep > 0 ? best.currentStep : (long?)null,
                best.totalSteps > 0 ? best.totalSteps : (long?)null,
                !best.indefinite && best.progress >= 0f ? (double?)best.progress : null);
        }
    }
}
