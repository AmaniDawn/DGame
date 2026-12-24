using System.Collections.Generic;

namespace Unity.Pipeline.Editor.Commands.Profiling
{
    /// <summary>
    /// How far a capture's GPU numbers can be trusted, as a label (measured, estimated, unavailable) with reason codes.
    /// </summary>
    static class GpuTrust
    {
        internal const string Measured = "measured";
        internal const string Estimated = "estimated";
        internal const string Unavailable = "unavailable";

        /// <summary>A marker holding at least this share of all GPU self time leaves nothing to rank its siblings by.</summary>
        const double CollapsedSelfPercent = 90;

        internal static readonly Dictionary<string, string> ReasonText = new Dictionary<string, string>
        {
            ["no_gpu_samples"] = "No frame has GPU marker time, so GPU cost was not measured. Record with the GPU area enabled.",
            ["gpu_time_above_frame_time"] = "GPU time is larger than the frame time, so the GPU data is invalid.",
            ["frame_gpu_counter_missing"] = "The GPU Frame Time counter is 0 or missing; the frame total comes from the GPU marker roots (source marker_root).",
            ["counter_marker_mismatch"] = "The GPU Frame Time counter and the GPU marker time disagree by more than 1.5x.",
            ["frames_without_gpu_data"] = "Some frames have no GPU marker time and are left out of the GPU statistics.",
            ["tiled_gpu"] = "Tile-based GPU: marker GPU times overlap, so they are spans, not costs that add up.",
            ["pass_time_collapsed"] = "One marker holds almost all GPU time and the passes inside it show near 0 ms: per-pass GPU cost was not measured."
        };

        internal sealed class Note
        {
            public string Level;
            public string Code;
            public string Text;

            internal object ToJson() => new { level = Level, code = Code, text = Text };
        }

        internal sealed class Assessment
        {
            public bool GpuMissing;
            public bool GpuValid;
            public string Level;
            /// <summary>counter, marker_root, or null when no frame GPU time exists.</summary>
            public string Source;
            public int FramesWithGpuData;
            public int FramesWithoutGpuData;
            public readonly List<string> Reasons = new List<string>();
            public readonly List<Note> Notes = new List<Note>();

            internal object TrustJson() => new { level = Level, source = Source, reasons = Reasons };
        }

        /// <param name="tiled">Whether the Editor flagged the capture as tile-based; null when it cannot tell.</param>
        /// <param name="cpuFrameMedianMs">The median CPU frame time of the analyzed range, the ceiling for a valid GPU time.</param>
        internal static Assessment AssessFrame(GpuFrameCheck.Result check, int framesAnalyzed, double cpuFrameMedianMs, bool? tiled)
        {
            var a = new Assessment
            {
                FramesWithGpuData = check.FramesWithGpuData,
                FramesWithoutGpuData = check.FramesWithoutGpuData
            };

            if (check.MarkerMs == null)
            {
                a.GpuMissing = true;
                a.Level = Unavailable;
                Add(a, "no_gpu_samples", "warning");
                return a;
            }

            var useCounter = !check.CounterMissing && check.CounterMedianMs.HasValue;
            a.Source = useCounter ? "counter" : "marker_root";
            var frameMs = useCounter ? check.CounterMedianMs.Value : check.MarkerMs.Median;

            if (!useCounter)
                Add(a, "frame_gpu_counter_missing", "info");
            if (check.FramesWithoutGpuData > 0)
                Add(a, "frames_without_gpu_data", "info");
            if (tiled == true)
                Add(a, "tiled_gpu", "info");

            if (cpuFrameMedianMs > 0 && frameMs > cpuFrameMedianMs)
            {
                a.GpuValid = false;
                a.Level = Unavailable;
                Add(a, "gpu_time_above_frame_time", "warning");
                return a;
            }

            a.GpuValid = true;
            a.Level = Measured;
            return a;
        }

        /// <summary>A GPU marker name with the self time it recorded.</summary>
        internal readonly struct MarkerSelf
        {
            public readonly string Name;
            public readonly double SelfMs;

            public MarkerSelf(string name, double selfMs)
            {
                Name = name;
                SelfMs = selfMs;
            }
        }

        internal sealed class MarkerTrust
        {
            public string Level;
            public bool Collapsed;
            public readonly List<string> Reasons = new List<string>();

            internal object ToJson() => new { level = Level, collapsed = Collapsed, reasons = Reasons };
        }

        internal sealed class PassAssessment
        {
            public bool Collapsed;
            public string Level;
            public readonly List<string> Reasons = new List<string>();
            readonly bool? m_Tiled;
            readonly HashSet<string> m_Boundary;

            internal PassAssessment(bool? tiled, HashSet<string> boundary)
            {
                m_Tiled = tiled;
                m_Boundary = boundary;
            }

            internal object ToJson() => new { level = Level, collapsed = Collapsed, reasons = Reasons };

            /// <summary>
            /// The label of one marker's GPU time. Whole-frame and render-pass markers are measured; the rest of a collapsed
            /// capture is unavailable, and on other tiled captures an overlapping span.
            /// </summary>
            internal MarkerTrust TrustFor(string name)
            {
                var trust = new MarkerTrust();
                var measured = IsPassScope(name) || (Collapsed && m_Boundary.Contains(name)) || m_Tiled == false;
                if (m_Tiled == true)
                    trust.Reasons.Add("tiled_gpu");

                if (measured)
                {
                    trust.Level = Measured;
                    return trust;
                }

                if (Collapsed)
                {
                    trust.Level = Unavailable;
                    trust.Collapsed = true;
                    if (m_Tiled != true)
                        trust.Reasons.Add("tiled_gpu");
                    trust.Reasons.Add("pass_time_collapsed");
                    return trust;
                }

                trust.Level = m_Tiled == true ? Estimated : Measured;
                return trust;
            }
        }

        /// <summary>
        /// A render-pass scope the engine records outside the pass, named "Pass 1440x1584 MSAA2 D": its time is the pass's
        /// own, even on a tile-based GPU.
        /// </summary>
        internal static bool IsPassScope(string name) => name != null && PassScopeName.IsMatch(name);

        static readonly System.Text.RegularExpressions.Regex PassScopeName =
            new System.Text.RegularExpressions.Regex(@"^Pass \d+x\d+ MSAA\d+( D)?$|\[Pass \d+x\d+ MSAA\d+( D)?\]$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <param name="markers">Every GPU marker of the range or frame with its self time.</param>
        internal static PassAssessment AssessPasses(bool? tiled, IReadOnlyList<MarkerSelf> markers)
        {
            var boundary = new HashSet<string>();
            var total = 0.0;
            var top = -1.0;
            string topName = null;
            foreach (var m in markers)
            {
                total += m.SelfMs;
                if (m.SelfMs > top)
                {
                    top = m.SelfMs;
                    topName = m.Name;
                }
            }

            if (topName != null)
                boundary.Add(topName);
            var boundaryMs = top < 0 ? 0 : top;
            foreach (var m in markers)
            {
                if (IsPassScope(m.Name) && boundary.Add(m.Name))
                    boundaryMs += m.SelfMs;
            }

            var p = new PassAssessment(tiled, boundary);
            if (tiled == true)
                p.Reasons.Add("tiled_gpu");

            if (tiled != false && total > 0 && 100.0 * boundaryMs / total >= CollapsedSelfPercent)
            {
                p.Collapsed = true;
                p.Level = Unavailable;
                if (tiled != true)
                    p.Reasons.Add("tiled_gpu");
                p.Reasons.Add("pass_time_collapsed");
                return p;
            }

            p.Level = tiled == true ? Estimated : Measured;
            return p;
        }

        static void Add(Assessment a, string code, string level)
        {
            a.Reasons.Add(code);
            a.Notes.Add(new Note { Level = level, Code = code, Text = ReasonText[code] });
        }
    }
}
