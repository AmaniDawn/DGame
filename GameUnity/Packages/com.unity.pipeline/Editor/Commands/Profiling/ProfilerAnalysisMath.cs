using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditorInternal;

namespace Unity.Pipeline.Editor.Commands.Profiling
{
    /// <summary>Per-frame timings of one frame, as the Profiler's Bottlenecks view defines them.</summary>
    readonly struct FrameTiming
    {
        public readonly int Frame;
        public readonly double CpuMs;
        public readonly double? MainActiveMs;
        public readonly double? RenderActiveMs;
        public readonly double? GpuMs;
        public readonly long? GcAllocBytes;

        public FrameTiming(int frame, double cpuMs, double? mainActiveMs, double? renderActiveMs, double? gpuMs, long? gcAllocBytes)
        {
            Frame = frame;
            CpuMs = cpuMs;
            MainActiveMs = mainActiveMs;
            RenderActiveMs = renderActiveMs;
            GpuMs = gpuMs;
            GcAllocBytes = gcAllocBytes;
        }
    }

    /// <summary>min / p25 / median / p75 / p95 / max / mean of a series, following Profile Analyzer's conventions.</summary>
    sealed class SeriesStats
    {
        public double Min, P25, Median, P75, P95, Max, Mean;

        public static SeriesStats From(IEnumerable<double> values)
        {
            var sorted = new List<double>(values);
            if (sorted.Count == 0)
                return null;
            sorted.Sort();

            double sum = 0;
            foreach (var v in sorted)
                sum += v;

            return new SeriesStats
            {
                Min = sorted[0],
                P25 = ProfilerAnalysisMath.Percentile(sorted, 0.25),
                Median = ProfilerAnalysisMath.Percentile(sorted, 0.5),
                P75 = ProfilerAnalysisMath.Percentile(sorted, 0.75),
                P95 = ProfilerAnalysisMath.Percentile(sorted, 0.95),
                Max = sorted[sorted.Count - 1],
                Mean = sum / sorted.Count
            };
        }

        public object ToJson(int digits = 3)
        {
            return new
            {
                min = Math.Round(Min, digits),
                p25 = Math.Round(P25, digits),
                median = Math.Round(Median, digits),
                p75 = Math.Round(P75, digits),
                p95 = Math.Round(P95, digits),
                max = Math.Round(Max, digits),
                mean = Math.Round(Mean, digits)
            };
        }
    }

    static class ProfilerAnalysisMath
    {
        const double FallbackTargetFps = 60;

        static PropertyInfo s_TargetFpsProperty;
        static bool s_TargetFpsResolved;

        /// <summary>Profile Analyzer's percentile: the lower index, no interpolation.</summary>
        internal static double Percentile(IReadOnlyList<double> sorted, double p)
        {
            if (sorted.Count == 0)
                return 0;
            return sorted[(int)((sorted.Count - 1) * p)];
        }

        /// <summary>
        /// Resolves the analyzed frame range. A capture's first frame is usually partial, so it is skipped
        /// by default when the capture has more than one frame.
        /// </summary>
        internal static bool TryResolveRange(int requestedFirst, int requestedLast, int historyFirst, int historyLast,
            out int first, out int last, out string note, out string error)
        {
            note = null;
            error = null;
            last = requestedLast < 0 ? historyLast : requestedLast;

            if (requestedFirst >= 0)
                first = requestedFirst;
            else if (historyLast > historyFirst)
            {
                first = historyFirst + 1;
                note = $"Skipped frame {historyFirst}, the capture's first frame, which is usually partial. Pass first-frame={historyFirst} to include it.";
            }
            else
                first = historyFirst;

            if (first < historyFirst || last > historyLast || first > last)
            {
                error = $"Frame range {first}..{last} is outside the capture's {historyFirst}..{historyLast}.";
                return false;
            }

            return true;
        }

        /// <summary>"gpu", "cpu", "none", or "unknown" when neither CPU active time was recorded.</summary>
        internal static string Bottleneck(FrameTiming t, double targetMs)
        {
            if (!t.MainActiveMs.HasValue && !t.RenderActiveMs.HasValue)
                return "unknown";

            var cpu = Math.Max(t.MainActiveMs ?? 0, t.RenderActiveMs ?? 0);
            if (t.GpuMs.HasValue && t.GpuMs.Value > targetMs && t.GpuMs.Value >= cpu)
                return "gpu";
            if (cpu > targetMs)
                return "cpu";
            return "none";
        }

        /// <summary>The Profiler's Target FPS (internal API), or 60.</summary>
        internal static double TargetFrameRate()
        {
            try
            {
                if (!s_TargetFpsResolved)
                {
                    s_TargetFpsResolved = true;
                    var type = typeof(ProfilerDriver).Assembly.GetType("UnityEditor.Profiling.ProfilerUserSettings");
                    s_TargetFpsProperty = type?.GetProperty("targetFramesPerSecond", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                }

                if (s_TargetFpsProperty?.GetValue(null) is IConvertible value)
                {
                    var fps = value.ToDouble(System.Globalization.CultureInfo.InvariantCulture);
                    if (fps > 0)
                        return fps;
                }
            }
            catch (Exception)
            {
            }

            return FallbackTargetFps;
        }
    }

    /// <summary>
    /// Compares the GPU Frame Time counter with the GPU time the frame's markers recorded, and finds frames whose
    /// GPU timing the Profiler dropped.
    /// </summary>
    static class GpuFrameCheck
    {
        // A frame has GPU data when its marker time is at least this share of the median frame's; dropped frames
        // keep only a few microseconds of worker samples.
        const double DataShareOfMedian = 0.1;
        const double MismatchRatio = 1.5;

        internal sealed class Result
        {
            /// <summary>Marker time over the frames with GPU data. Null when no frame has any.</summary>
            public SeriesStats MarkerMs;
            public int FramesWithGpuData;
            public int FramesWithoutGpuData;
            /// <summary>True when most frames with GPU marker time have no GPU Frame Time counter value.</summary>
            public bool CounterMissing;
            /// <summary>Median counter value over frames that have one; null when none does.</summary>
            public double? CounterMedianMs;
            public readonly List<(bool Warning, string Text)> Notes = new List<(bool Warning, string Text)>();
        }

        /// <param name="frames">
        /// Per analyzed frame: the GPU Frame Time counter, the GPU time of its thread roots summed, and whether the
        /// counter can be read at all (false for the last frames, whose counter lies beyond the capture).
        /// </param>
        internal static Result Check(IReadOnlyList<(double? CounterMs, double MarkerMs, bool CounterReadable)> frames)
        {
            var result = new Result();
            var positive = new List<double>();
            foreach (var f in frames)
            {
                if (f.MarkerMs > 0)
                    positive.Add(f.MarkerMs);
            }
            if (positive.Count == 0)
                return result;

            positive.Sort();
            var threshold = ProfilerAnalysisMath.Percentile(positive, 0.5) * DataShareOfMedian;
            var withData = new List<(double? CounterMs, double MarkerMs, bool CounterReadable)>();
            var withDataMarkerMs = new List<double>();
            foreach (var f in frames)
            {
                if (f.MarkerMs >= threshold)
                {
                    withData.Add(f);
                    withDataMarkerMs.Add(f.MarkerMs);
                }
            }
            result.FramesWithGpuData = withData.Count;
            result.FramesWithoutGpuData = frames.Count - withData.Count;
            result.MarkerMs = SeriesStats.From(withDataMarkerMs);
            var markerMedian = result.MarkerMs.Median;

            if (result.FramesWithoutGpuData > 0)
            {
                result.Notes.Add((false, $"{result.FramesWithoutGpuData} of {frames.Count} frames have no GPU marker time: the Profiler " +
                    $"dropped their GPU timing. Average GPU time over the {result.FramesWithGpuData} frames with data (gpuMarkerMs)."));
            }

            var readableCount = 0;
            var counters = new List<double>();
            foreach (var f in withData)
            {
                if (!f.CounterReadable)
                    continue;
                readableCount++;
                if (f.CounterMs.HasValue && f.CounterMs.Value > 0)
                    counters.Add(f.CounterMs.Value);
            }
            if (readableCount == 0)
                return result;

            counters.Sort();
            var counterMissing = readableCount - counters.Count;
            if (counters.Count > 0)
                result.CounterMedianMs = ProfilerAnalysisMath.Percentile(counters, 0.5);
            if (counterMissing * 2 > readableCount)
            {
                result.CounterMissing = true;
                result.Notes.Add((true, FormattableString.Invariant(
                    $"gpuFrameMs is 0 or missing on {counterMissing} of {readableCount} frames that have GPU marker time, so this target does not report GPU Frame Time. Use gpuMarkerMs (median {Math.Round(markerMedian, 3)} ms) for GPU frame time.")));
                return result;
            }

            var counterMedian = ProfilerAnalysisMath.Percentile(counters, 0.5);
            var ratio = counterMedian / markerMedian;
            if (ratio > MismatchRatio || ratio < 1 / MismatchRatio)
            {
                result.Notes.Add((true, FormattableString.Invariant(
                    $"gpuFrameMs median {Math.Round(counterMedian, 3)} ms differs from the GPU marker time median {Math.Round(markerMedian, 3)} ms. ") +
                    "The counter covers all GPU work in the frame (in the Editor, every window); markers cover only instrumented work. Check which one the question needs."));
            }

            return result;
        }
    }
}
