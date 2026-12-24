using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Pipeline.Commands;

namespace Unity.Pipeline.Editor.Commands.Profiling
{
    internal enum FrameSort
    {
        Cpu,
        Gc,
        Gpu,
        Main,
        Render
    }

    /// <summary>Ranking and hiccup rules for <see cref="ProfilerSummaryCommands"/>; pure.</summary>
    internal static class FrameRanking
    {
        /// <summary>The value a frame is ranked by. Null drops the frame; a frame without GC allocation has no GC key.</summary>
        internal static double? Key(FrameTiming t, FrameSort sort)
        {
            switch (sort)
            {
                case FrameSort.Cpu: return t.CpuMs;
                case FrameSort.Gc: return t.GcAllocBytes.HasValue && t.GcAllocBytes.Value > 0 ? t.GcAllocBytes.Value : (double?)null;
                case FrameSort.Gpu: return t.GpuMs;
                case FrameSort.Main: return t.MainActiveMs;
                case FrameSort.Render: return t.RenderActiveMs;
                default: return null;
            }
        }

        internal const string GpuMarkerRankingNote = "No frame has a GPU Frame Time counter, so frames are ranked by their GPU marker time.";

        /// <summary>
        /// When no frame has a GPU Frame Time counter, the frames with their GPU marker time as GPU time, so they can
        /// still be ranked by GPU time.
        /// </summary>
        internal static bool TryUseMarkerGpuTime(IReadOnlyList<FrameTiming> frames, IReadOnlyDictionary<int, double> markerMs, out List<FrameTiming> withMarkerGpu)
        {
            withMarkerGpu = null;
            if (markerMs == null)
                return false;
            foreach (var t in frames)
            {
                if (t.GpuMs.HasValue)
                    return false;
            }

            withMarkerGpu = new List<FrameTiming>(frames.Count);
            foreach (var t in frames)
            {
                withMarkerGpu.Add(new FrameTiming(t.Frame, t.CpuMs, t.MainActiveMs, t.RenderActiveMs,
                    markerMs.TryGetValue(t.Frame, out var ms) && ms > 0 ? ms : (double?)null, t.GcAllocBytes));
            }
            return true;
        }

        /// <summary>Frames with a key, largest key first, earlier frame on ties.</summary>
        internal static List<FrameTiming> Rank(IEnumerable<FrameTiming> frames, FrameSort sort, int limit)
        {
            var max = Math.Max(0, limit);
            var top = new List<(FrameTiming t, double key)>();
            foreach (var t in frames)
            {
                var key = Key(t, sort);
                if (!key.HasValue)
                    continue;

                var pos = top.Count;
                while (pos > 0 && (key.Value > top[pos - 1].key || (key.Value == top[pos - 1].key && t.Frame < top[pos - 1].t.Frame)))
                    pos--;
                if (pos >= max)
                    continue;

                top.Insert(pos, (t, key.Value));
                if (top.Count > max)
                    top.RemoveAt(top.Count - 1);
            }

            var ranked = new List<FrameTiming>(top.Count);
            foreach (var p in top)
                ranked.Add(p.t);
            return ranked;
        }

        internal static bool IsHiccup(double cpuMs, double medianCpuMs, double factor)
        {
            return medianCpuMs > 0 && cpuMs >= medianCpuMs * factor;
        }
    }

    static class ProfilerSummaryCommands
    {
        const string Group = "diagnostics";

        [CliGroupCommand(Group, "Summarize a capture session over a frame range: frame-time and GC statistics, frames over budget, hiccups (frames far above the median CPU time), the median frame, and the frames ranked by CPU, GC, GPU or thread active time. Break one down with " + CommandNames.DiagnosticsProfilerFrame + ".", Tags = new[] { "observability/profiling" }, Effect = CommandEffect.Idempotent)]
        internal static async Task<ExitCode> ProfilerSummary(CommandContext cmd,
            [CliArg("session", "A sessionId from " + CommandNames.DiagnosticsProfilerSession + ".", Required = true)] string session = "",
            [CliArg("first-frame", "First frame to analyze. Defaults to the capture's second frame, because the first is usually partial.")] int firstFrame = -1,
            [CliArg("last-frame", "Last frame to analyze. Defaults to the capture's last frame.")] int lastFrame = -1,
            [CliArg("target-frame-ms", "Frame budget in ms. 0 uses the Profiler's Target FPS (60 when unavailable).")] double targetFrameMs = 0,
            [CliArg("spikes", "How many frames to list, ranked by sort. Default 5.")] int spikes = 5,
            [CliArg("sort", "Rank the listed frames by: cpu (default) | gc | gpu | main | render.")] string sort = "cpu",
            [CliArg("hiccup-factor", "A frame is a hiccup when its CPU time is at least this many times the median. Default 2.")] double hiccupFactor = 2.0)
        {
            var sortBy = FrameSort.Cpu;
            var known = false;
            foreach (var candidate in (FrameSort[])Enum.GetValues(typeof(FrameSort)))
            {
                if (string.Equals(candidate.ToString(), sort, StringComparison.OrdinalIgnoreCase))
                {
                    sortBy = candidate;
                    known = true;
                }
            }

            if (!known)
            {
                cmd.Log.Error($"Unknown sort '{sort}'. Use cpu, gc, gpu, main or render.");
                return ExitCode.InvalidUsage;
            }

            var s = ProfilerCaptureSessions.Require(session, out var error);
            if (s == null)
                return error.Report(cmd);

            var generation = s.LoadGeneration;
            if (!s.TryResolveRange(firstFrame, lastFrame, out var first, out var last, out var note, out error))
                return error.Report(cmd);

            // Created before the first await: it captures the execution context, only set until then.
            var slicer = new AnalysisSlicer(s);
            try
            {
                if (note != null)
                    cmd.Log.Info(note);

                var target = targetFrameMs > 0 ? targetFrameMs : 1000.0 / ProfilerAnalysisMath.TargetFrameRate();
                var series = await s.TimingsAsync(first, last, slicer);
                if (series.Error != null)
                    return series.Error.Report(cmd);

                var timings = series.Timings;
                if (series.Skipped > 0)
                    cmd.Log.Warning($"{series.Skipped} frames had no data and were skipped.");
                if (timings.Count == 0)
                {
                    cmd.Log.Error($"No frame in {first}..{last} has data.");
                    return ExitCode.Failed;
                }

                var isEditor = s.IsEditorCapture(out error);
                if (error != null)
                    return error.Report(cmd);

                var ordered = new int[timings.Count];
                for (var i = 0; i < ordered.Length; i++)
                    ordered[i] = i;
                Array.Sort(ordered, (a, b) =>
                {
                    var byCpu = timings[a].CpuMs.CompareTo(timings[b].CpuMs);
                    return byCpu != 0 ? byCpu : a.CompareTo(b);
                });
                var median = timings[ordered[(int)((ordered.Length - 1) * 0.5)]];
                var over = CountWhere(timings, t => t.CpuMs > target);
                var medianCpu = median.CpuMs;
                var gpuMarkers = await s.GpuMarkerMsAsync(first, last, slicer);
                if (gpuMarkers.Error != null)
                    return gpuMarkers.Error.Report(cmd);

                var notes = new List<object>();
                var ranked = timings;
                if (sortBy == FrameSort.Gpu)
                {
                    if (FrameRanking.TryUseMarkerGpuTime(timings, gpuMarkers.Ms, out var withMarkerGpu))
                    {
                        ranked = withMarkerGpu;
                        cmd.Log.Info(FrameRanking.GpuMarkerRankingNote);
                        notes.Add(new { level = "info", code = "gpu_ranked_by_marker_time", text = FrameRanking.GpuMarkerRankingNote });
                    }
                    if (!ranked.Exists(t => t.GpuMs.HasValue))
                        cmd.Log.Warning("No frame has GPU timing. Record with the GPU Usage module enabled; a capture's last 3 or 4 frames never have a GPU value.");
                }

                GpuFrameCheck.Result gpuCheck = null;
                if (gpuMarkers.Ms != null)
                {
                    var gpuFrames = new List<(double?, double, bool)>(timings.Count);
                    foreach (var t in timings)
                        gpuFrames.Add((t.GpuMs, gpuMarkers.Ms.TryGetValue(t.Frame, out var ms) ? ms : 0, s.Last - t.Frame >= ProfilerCaptureSession.DefaultGpuFrameDelay));
                    gpuCheck = GpuFrameCheck.Check(gpuFrames);
                    foreach (var gpuNote in gpuCheck.Notes)
                    {
                        if (gpuNote.Warning)
                            cmd.Log.Warning(gpuNote.Text);
                        else
                            cmd.Log.Info(gpuNote.Text);
                        notes.Add(new { level = gpuNote.Warning ? "warning" : "info", code = "gpu_detail", text = gpuNote.Text });
                    }
                }

                var gpuTrust = gpuCheck == null ? null : GpuTrust.AssessFrame(gpuCheck, timings.Count, medianCpu, s.GpuTiled(first, last));
                if (gpuTrust != null)
                {
                    foreach (var n in gpuTrust.Notes)
                        notes.Add(n.ToJson());
                }

                var spikeJson = new List<object>();
                foreach (var t in FrameRanking.Rank(ranked, sortBy, spikes))
                    spikeJson.Add(SpikeJson(t, target, medianCpu, hiccupFactor));

                cmd.Result.Write(new
                {
                    sessionId = s.Id,
                    capture = s.Path,
                    loaded = s.LoadGeneration != generation,
                    captureKind = isEditor ? "editor" : "player",
                    frameRange = new { first = s.First, last = s.Last, count = s.FrameCount },
                    analyzedRange = new { first, last, count = timings.Count },
                    sort = sortBy.ToString().ToLowerInvariant(),
                    cpuFrameMs = SeriesStats.From(Values(timings, t => t.CpuMs))?.ToJson(),
                    mainActiveMs = SeriesStats.From(Values(timings, t => t.MainActiveMs))?.ToJson(),
                    renderActiveMs = SeriesStats.From(Values(timings, t => t.RenderActiveMs))?.ToJson(),
                    gpuFrameMs = SeriesStats.From(Values(timings, t => t.GpuMs))?.ToJson(),
                    gpuMarkerMs = gpuCheck?.MarkerMs?.ToJson(),
                    gpuFrames = gpuCheck?.MarkerMs == null ? null : new { withData = gpuCheck.FramesWithGpuData, withoutData = gpuCheck.FramesWithoutGpuData },
                    gpuMissing = gpuTrust?.GpuMissing,
                    gpuValid = gpuTrust?.GpuValid,
                    tiledGpu = s.GpuTiled(first, last),
                    gpuTrust = gpuTrust?.TrustJson(),
                    notes,
                    gcAllocBytes = SeriesStats.From(Values(timings, t => t.GcAllocBytes))?.ToJson(0),
                    budget = new
                    {
                        targetFrameMs = Math.Round(target, 3),
                        framesOverBudget = over,
                        percentOverBudget = Math.Round(100.0 * over / timings.Count, 1)
                    },
                    medianFrame = median.Frame,
                    hiccupFrames = CountWhere(timings, t => FrameRanking.IsHiccup(t.CpuMs, medianCpu, hiccupFactor)),
                    gcFrames = CountWhere(timings, t => t.GcAllocBytes.HasValue && t.GcAllocBytes.Value > 0),
                    spikes = spikeJson
                });
                return ExitCode.Success;
            }
            catch (AnalysisInterruptedException ex)
            {
                cmd.Log.Error(ex.Message);
                return ExitCode.Failed;
            }
        }

        static List<double> Values(List<FrameTiming> frames, Func<FrameTiming, double?> select)
        {
            var values = new List<double>(frames.Count);
            foreach (var t in frames)
            {
                var value = select(t);
                if (value.HasValue)
                    values.Add(value.Value);
            }
            return values;
        }

        static int CountWhere(List<FrameTiming> frames, Func<FrameTiming, bool> match)
        {
            var count = 0;
            foreach (var t in frames)
            {
                if (match(t))
                    count++;
            }
            return count;
        }

        static object SpikeJson(FrameTiming t, double target, double medianCpu, double hiccupFactor)
        {
            return new
            {
                frame = t.Frame,
                cpuMs = Math.Round(t.CpuMs, 3),
                mainActiveMs = Round(t.MainActiveMs),
                renderActiveMs = Round(t.RenderActiveMs),
                gpuMs = Round(t.GpuMs),
                gcAllocBytes = t.GcAllocBytes,
                bottleneck = ProfilerAnalysisMath.Bottleneck(t, target),
                overBudget = t.CpuMs > target,
                hiccup = FrameRanking.IsHiccup(t.CpuMs, medianCpu, hiccupFactor)
            };
        }

        internal static double? Round(double? value) => value.HasValue ? Math.Round(value.Value, 3) : (double?)null;
    }
}
