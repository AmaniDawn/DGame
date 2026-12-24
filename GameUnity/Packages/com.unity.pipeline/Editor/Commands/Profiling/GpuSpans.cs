using System;
using System.Collections.Generic;

namespace Unity.Pipeline.Editor.Commands.Profiling
{
    /// <summary>
    /// GPU time per hierarchy item for captures whose GPU times do not add up into parents, as on tile-based GPUs.
    /// There samples overlap, so a parent without its own GPU sample takes its longest child's time, not their sum.
    /// </summary>
    static class GpuSpans
    {
        /// <summary>
        /// Null when the capture is not <paramref name="tiled"/>, since parents then already hold their children's time.
        /// Otherwise each item with GPU time below it maps to its own time, or to its longest child's when it has none.
        /// </summary>
        internal static Dictionary<int, float> Compute(int root, bool tiled, Func<int, float> total, Action<int, List<int>> children)
        {
            if (!tiled)
                return null;

            var spans = new Dictionary<int, float>();
            var ids = new List<int> { root };
            var parents = new List<int> { -1 };
            var kids = new List<int>();
            for (var i = 0; i < ids.Count; i++)
            {
                kids.Clear();
                children(ids[i], kids);
                foreach (var kid in kids)
                {
                    ids.Add(kid);
                    parents.Add(i);
                }
            }

            // Children follow their parent in the list, so walking backwards sees every child first.
            var longestChild = new float[ids.Count];
            for (var i = ids.Count - 1; i >= 0; i--)
            {
                var ms = total(ids[i]);
                if (ms <= 0)
                    ms = longestChild[i];
                if (ms <= 0)
                    continue;

                spans[ids[i]] = ms;
                if (parents[i] >= 0 && ms > longestChild[parents[i]])
                    longestChild[parents[i]] = ms;
            }

            return spans;
        }

        /// <summary>A root's GPU time, which on a tiled capture is its span when the root has none of its own.</summary>
        internal static double RootMs(int root, bool tiled, Func<int, float> total, Action<int, List<int>> children)
        {
            var spans = Compute(root, tiled, total, children);
            return spans == null ? Math.Max(0, total(root)) : spans.TryGetValue(root, out var ms) ? ms : 0;
        }

        /// <summary>
        /// Adds an instance's GPU time to a marker's time in one frame. Overlapping instances can't be added, so the
        /// longest one is kept.
        /// </summary>
        internal static double Combine(double accumulatedMs, double ms, bool overlapping) =>
            overlapping ? Math.Max(accumulatedMs, ms) : accumulatedMs + ms;

        /// <summary>
        /// A frame's GPU time from its threads' root GPU times. Worker GPU work runs inside the Main or Render Thread's
        /// GPU scopes, so workers are added only when those threads have no GPU time.
        /// </summary>
        internal static double FrameMs(IReadOnlyList<(string Thread, double Ms)> roots, bool tiled)
        {
            var hasFrameThreadGpuTime = false;
            foreach (var root in roots)
                hasFrameThreadGpuTime |= IsFrameThread(root.Thread) && root.Ms > 0;

            var ms = 0.0;
            foreach (var root in roots)
                if (!hasFrameThreadGpuTime || IsFrameThread(root.Thread))
                    ms = Combine(ms, root.Ms, tiled);
            return ms;
        }

        internal static bool IsFrameThread(string thread) => thread == "Main Thread" || thread == "Render Thread";
    }
}
