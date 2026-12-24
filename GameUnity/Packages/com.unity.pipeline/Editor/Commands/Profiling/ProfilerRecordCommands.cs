using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using Unity.Profiling;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands.Profiling
{
    /// <summary>
    /// Records Profiler frames from whatever the Editor's Profiler connection points at and saves them
    /// to a <c>.data</c> file. Start and stop run on the main thread, like the update pump, so the
    /// state below has a single writer. A domain reload ends a recording as <c>interrupted</c>.
    /// </summary>
    [InitializeOnLoad]
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class ProfilerRecordCommands
    {
        const string Group = "diagnostics";
        const string StatusFile = "Temp/pipeline_profiler_record_status.json";
        const string FallbackFolder = "ProfilerCaptures";
        const string CaptureExtension = ".data";

        const int DefaultFrames = 300;
        const double DefaultTimeoutSeconds = 300;
        const double DefaultStallSeconds = 30;
        const double StatusWriteIntervalSeconds = 0.5;

        const string InterruptedMessage =
            "A domain reload (a script change, or entering Play mode with domain reload enabled) ended the recording. Run " + CommandNames.DiagnosticsProfilerRecord + " again.";

        const string PlayerRecordingNote =
            "Recording a Player: the Editor sends the requested areas and callstacks to it but cannot confirm the Player applied them. A capture with no GPU samples is inconclusive: the Player may not have enabled GPU, or its graphics API may not support GPU recording (SystemInfo.supportsGpuRecorder).";

        enum State
        {
            Idle,

            // Waiting for script compilation or a fresh profiler_connect to settle.
            Pending,
            Recording
        }

        static State s_State;

        internal static Func<double> Clock = () => EditorApplication.timeSinceStartup;
        static double Now => Clock();

        static string s_CaptureId;
        static string s_Path;
        static ProfilerTarget s_Target;
        static int s_RequestedFrames;
        static bool s_RequestedDeepProfile;
        static double s_RequestedTimeout;
        static double s_RequestedStallSeconds;
        static List<ProfilerArea> s_RequestedAreas;
        static ProfilerMemoryRecordMode? s_RequestedCallstacks;

        static double s_StartTime;
        static double s_LastStatusWrite;
        static int s_BaselineFrameIndex;
        static FrameArrival s_Arrival;
        static string s_RecordingNote;
        static string[] s_RecordedAreas;
        static string[] s_RecordedCallstacks;

        // What StartRecording changed, so Release can put it back. Only set once recording started:
        // a request that fails before then has touched nothing.
        static bool s_Started;
        static bool s_PriorEnabled;
        static bool s_PriorProfileEditor;
        static List<(ProfilerArea Area, bool Enabled)> s_PriorAreas = new List<(ProfilerArea Area, bool Enabled)>();
        static ProfilerMemoryRecordMode s_PriorMemoryRecordMode;
        static RecordingAutoTick s_AutoTick;

        static ProfilerRecordCommands()
        {
            ReconcileAfterReload();

            // A subscription left across a reload pins the old AssemblyLoadContext.
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
        }

        /// <summary>A recording is queued or running, so the live Profiler history belongs to it.</summary>
        internal static bool IsActive => s_State != State.Idle;

        [CliGroupCommand(Group, "Record Unity Profiler frames from whatever the Editor's Profiler is connected to (see " + CommandNames.DiagnosticsProfilerConnect + ") and save them to a .data file. Returns immediately; poll " + CommandNames.DiagnosticsProfilerRecordStatus + " until status is 'completed', then read the path.", Tags = new[] { "observability/profiling" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode ProfilerRecord(CommandContext cmd,
            [CliArg("frames", "Number of frames to record before stopping and saving. Use 0 to record until " + CommandNames.DiagnosticsProfilerRecordStop + ". Default 300. The Profiler keeps a bounded history (Preferences > Analysis > Profiler > Frame Count, 300 by default), so a longer recording drops its earliest frames: the status reports framesSaved alongside framesRecorded.")] int frames = DefaultFrames,
            [CliArg("output-path", "Output .data path (absolute or relative to the project root). Defaults to <Profiler capture folder>/<product-name>_<timestamp>_<captureId>.data. Always written on the Editor machine, even when recording a Player.")] string output = "",
            [CliArg("deep-profile", "Whether this is a deep-profiling recording. Must match the Profiler's Deep Profile setting, which this command does not change: turn it on or off in the Profiler window first (for the Editor that reloads scripts). A Player must be a development build with Deep Profiling Support (see " + CommandNames.DiagnosticsProfilerTargets + ").")] bool deepProfile = false,
            [CliArg("timeout-seconds", "Stop and save what was recorded after this long. Default 300.")] double timeoutSeconds = DefaultTimeoutSeconds,
            [CliArg("areas", "Comma-separated Profiler modules to turn on for this recording, as in the Profiler window: CPU, GPU, Rendering, Memory, Audio, Video, Physics, Physics2D, NetworkMessages, NetworkOperations, UI, UIDetails, GlobalIllumination, VirtualTexturing. GPU records per-sample GPU time. Modules not listed stay as they are; the listed ones go back to their previous setting when the recording ends.")] string areas = "",
            [CliArg("callstacks", "Comma-separated allocation call stacks to record, as in the Profiler window's Call Stacks menu: GCAlloc, UnsafeUtilityMalloc, JobHandleComplete, NativeAlloc, or none. Empty leaves the setting as it is; it goes back to its previous value when the recording ends.")] string callstacks = "",
            [CliArg("stall-seconds", "Stop when no new frame has arrived for this long: fail if none arrived at all, otherwise save what was recorded. 0 waits for timeout-seconds instead. Default 30.")] double stallSeconds = DefaultStallSeconds)
        {
            if (frames < 0)
            {
                cmd.Log.Error("frames must be zero (record until " + CommandNames.DiagnosticsProfilerRecordStop + ") or greater.");
                return ExitCode.InvalidUsage;
            }

            if (timeoutSeconds <= 0)
            {
                cmd.Log.Error("timeout-seconds must be greater than zero.");
                return ExitCode.InvalidUsage;
            }

            if (stallSeconds < 0)
            {
                cmd.Log.Error("stall-seconds must be zero (no stall check) or greater.");
                return ExitCode.InvalidUsage;
            }

            if (!TryParseAreas(areas, out var requestedAreas, out var optionError)
                || !TryParseCallstacks(callstacks, out var requestedCallstacks, out optionError))
            {
                cmd.Log.Error(optionError);
                return ExitCode.InvalidUsage;
            }

            var busy = ProfilerTargetCommands.BusyMessage();
            if (busy != null)
            {
                cmd.Log.Error(busy);
                return ExitCode.Failed;
            }

            var target = ProfilerTarget.Current();
            var deepProfileError = DeepProfileError(target, deepProfile);
            if (deepProfileError != null)
            {
                cmd.Log.Error(deepProfileError);
                return ExitCode.Failed;
            }

            s_CaptureId = Guid.NewGuid().ToString("N").Substring(0, 8);
            s_Path = CaptureOutput.ResolvePath(output, ProfilerCaptureFolder.Resolve(), FallbackFolder, s_CaptureId, CaptureExtension);
            s_Target = target;
            s_RequestedFrames = frames;
            s_RequestedDeepProfile = deepProfile;
            s_RequestedTimeout = timeoutSeconds;
            s_RequestedStallSeconds = stallSeconds;
            s_RequestedAreas = requestedAreas;
            s_RequestedCallstacks = requestedCallstacks;
            s_RecordedAreas = null;
            s_RecordedCallstacks = null;
            s_State = State.Pending;

            WriteStatus(new ProfilerRecordStatus
            {
                Status = "queued",
                CaptureId = s_CaptureId,
                Path = s_Path,
                Target = target.Name,
                TargetIsEditor = target.IsEditor,
                FramesRequested = frames,
                DeepProfile = deepProfile
            });
            SubscribeUpdate();

            cmd.Log.Info("Recording queued. Poll " + CommandNames.DiagnosticsProfilerRecordStatus + " until status is 'completed'.");
            cmd.Result.Write(new
            {
                status = "queued",
                captureId = s_CaptureId,
                path = s_Path,
                target = target.Name
            });
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Stop the Profiler recording early and save the frames recorded so far. Returns the final status.", Tags = new[] { "observability/profiling" }, Effect = CommandEffect.Additive)]
        internal static ExitCode ProfilerRecordStop(CommandContext cmd)
        {
            ProfilerRecordStatus status;
            switch (s_State)
            {
                case State.Pending:
                    status = Fail("Stopped by " + CommandNames.DiagnosticsProfilerRecordStop + " before recording started, so no frames were captured.");
                    break;
                case State.Recording:
                    status = Finish(RecordedFrames(), "Stopped by " + CommandNames.DiagnosticsProfilerRecordStop + ".");
                    break;
                default:
                    cmd.Log.Warning("No Profiler recording is queued or running.");
                    cmd.Result.Write(new { status = "idle" });
                    return ExitCode.Success;
            }

            if (status.Error != null)
            {
                cmd.Log.Error(status.Error);
                return ExitCode.Failed;
            }

            cmd.Result.Write(status);
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Get the status of the last Profiler recording: idle | queued | recording | completed | failed | interrupted, or unreadable | malformed when the status file could not be read.", MainThreadRequired = false, Tags = new[] { "observability/profiling" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode ProfilerRecordStatus(CommandContext cmd)
        {
            cmd.Result.Write(StatusFileReader.ReadOrIdle(StatusFile));
            return ExitCode.Success;
        }

        static void SubscribeUpdate()
        {
            EditorApplication.update -= OnUpdate;
            EditorApplication.update += OnUpdate;
        }

        static void UnsubscribeUpdate() => EditorApplication.update -= OnUpdate;

        internal static void OnUpdate()
        {
            if (s_State == State.Recording)
            {
                PollRecording();
                return;
            }

            if (s_State != State.Pending)
                return;

            if (EditorApplication.isCompiling || !ProfilerTargetCommands.IsConnectionSettled)
                return;

            try
            {
                StartRecording();
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }
        }

        /// <summary>
        /// Null when the recording can be labelled with the requested mode. The Editor's Deep Profile
        /// setting only takes effect through a script reload, and a reload ends a recording, so the
        /// setting is the caller's to change beforehand rather than this command's.
        /// </summary>
        static string DeepProfileError(ProfilerTarget target, bool deepProfile)
        {
            if (deepProfile != ProfilerDriver.deepProfiling)
            {
                return deepProfile
                    ? "deep-profile=true, but the Profiler's Deep Profile setting is off. Turn on Deep Profile in the Profiler window (for the Editor this reloads scripts), then run this again."
                    : "The Profiler's Deep Profile setting is on, so this recording would be a deep-profiling one. Pass deep-profile=true, or turn Deep Profile off in the Profiler window first.";
            }

            // The Editor accepts deep profiling for a Player that cannot honour it and reads it back as
            // enabled, so an unchecked recording would be labelled deep with no deep samples.
            if (deepProfile && !target.DeepProfilingSupported)
            {
                return $"Target '{target.Name}' was not built with deep profiling support, so it would ignore " +
                    "deep profiling and return an ordinary recording. Rebuild the Player with Deep Profiling Support " +
                    "(a development build option).";
            }

            return null;
        }

        /// <summary>Parses a comma-separated list of <see cref="ProfilerArea"/> names, ignoring case and repeats. Empty text is an empty list.</summary>
        internal static bool TryParseAreas(string text, out List<ProfilerArea> areas, out string error)
        {
            areas = new List<ProfilerArea>();
            error = null;
            foreach (var entry in (text ?? "").Split(','))
            {
                var name = entry.Trim();
                if (name.Length == 0)
                    continue;

                if (!Enum.TryParse(name, true, out ProfilerArea area) || !Enum.IsDefined(typeof(ProfilerArea), area))
                {
                    error = $"Unknown area '{name}'. Use: {string.Join(", ", Enum.GetNames(typeof(ProfilerArea)))}.";
                    return false;
                }

                if (!areas.Contains(area))
                    areas.Add(area);
            }

            return true;
        }

        /// <summary>
        /// Parses a comma-separated list of <see cref="ProfilerMemoryRecordMode"/> flags, ignoring case.
        /// Empty text is null (leave the setting); <c>none</c> alone is <see cref="ProfilerMemoryRecordMode.None"/>.
        /// </summary>
        internal static bool TryParseCallstacks(string text, out ProfilerMemoryRecordMode? mode, out string error)
        {
            mode = null;
            error = null;
            var combined = ProfilerMemoryRecordMode.None;
            var entries = 0;
            var sawNone = false;
            foreach (var entry in (text ?? "").Split(','))
            {
                var name = entry.Trim();
                if (name.Length == 0)
                    continue;

                if (!Enum.TryParse(name, true, out ProfilerMemoryRecordMode flag) || !Enum.IsDefined(typeof(ProfilerMemoryRecordMode), flag))
                {
                    var names = new List<string>();
                    foreach (ProfilerMemoryRecordMode v in Enum.GetValues(typeof(ProfilerMemoryRecordMode)))
                    {
                        if (v != ProfilerMemoryRecordMode.None)
                            names.Add(v.ToString());
                    }
                    error = $"Unknown callstack mode '{name}'. Use none, or: {string.Join(", ", names)}.";
                    return false;
                }

                entries++;
                if (flag == ProfilerMemoryRecordMode.None)
                    sawNone = true;
                combined |= flag;
            }

            if (entries == 0)
                return true;

            if (sawNone && entries > 1)
            {
                error = "callstacks 'none' cannot be combined with other modes.";
                return false;
            }

            mode = combined;
            return true;
        }

        /// <summary>The Profiler category of an area, mirroring the Editor's own area-to-category map. Null when the area has no category.</summary>
        internal static string ProfilerCategoryName(ProfilerArea area)
        {
            switch (area)
            {
                case ProfilerArea.CPU: return ProfilerCategory.Scripts.Name;
                // ProfilerCategory.GPU is internal to the engine, so its registered name is spelled out.
                case ProfilerArea.GPU: return "GPU";
                case ProfilerArea.Rendering: return ProfilerCategory.Render.Name;
                case ProfilerArea.Memory: return ProfilerCategory.Memory.Name;
                case ProfilerArea.Audio: return ProfilerCategory.Audio.Name;
                case ProfilerArea.Video: return ProfilerCategory.Video.Name;
                case ProfilerArea.Physics:
                case ProfilerArea.Physics2D: return ProfilerCategory.Physics.Name;
                case ProfilerArea.NetworkMessages:
                case ProfilerArea.NetworkOperations: return ProfilerCategory.Network.Name;
                case ProfilerArea.UI:
                case ProfilerArea.UIDetails: return ProfilerCategory.Gui.Name;
                case ProfilerArea.GlobalIllumination: return ProfilerCategory.Lighting.Name;
                case ProfilerArea.VirtualTexturing: return ProfilerCategory.VirtualTexturing.Name;
                default: return null;
            }
        }

        static void StartRecording()
        {
            s_Target.VerifyStillSelected();

            // Checked again: the Profiler window may have changed it since the request was accepted.
            var deepProfileError = DeepProfileError(s_Target, s_RequestedDeepProfile);
            if (deepProfileError != null)
                throw new InvalidOperationException(deepProfileError);
            ProfilerCategoryToggle.Require();

            CaptureOutput.EnsureDirectory(s_Path);

            s_PriorEnabled = ProfilerDriver.enabled;
            s_PriorProfileEditor = ProfilerDriver.profileEditor;
            s_Started = true;

            // An unfocused Editor ticks slowly, and it only takes in frames, its own or a Player's, as it ticks.
            s_AutoTick = RecordingAutoTick.Acquire();

            // Only the requested modules are touched, and only those are put back afterwards. Every prior
            // state is read before any change, because areas can share a category.
            s_PriorAreas.Clear();
            foreach (var area in s_RequestedAreas)
                s_PriorAreas.Add((area, ProfilerDriver.IsAreaEnabled(area)));

            foreach (var area in s_RequestedAreas)
            {
                ProfilerDriver.SetAreaEnabled(area, true);
                // SetAreaEnabled changes only the Editor's categories. A connected Player is sent the set that
                // SetCategoryEnabled maintains; without these categories it turns the module off again.
                var category = ProfilerCategoryName(area);
                if (category != null)
                    ProfilerCategoryToggle.Set(category, true);
            }

            if (s_RequestedCallstacks.HasValue)
            {
                s_PriorMemoryRecordMode = ProfilerDriver.memoryRecordMode;
                ProfilerDriver.memoryRecordMode = s_RequestedCallstacks.Value;
            }

            // The Editor's own module flags. A Player does not confirm what it applied, so for a Player the
            // requested areas are reported instead: they are what the Editor sent to it.
            var recordedAreas = new List<string>();
            if (s_Target.IsEditor)
            {
                foreach (ProfilerArea a in Enum.GetValues(typeof(ProfilerArea)))
                {
                    if (ProfilerDriver.IsAreaEnabled(a))
                        recordedAreas.Add(a.ToString());
                }
            }
            else
            {
                foreach (var a in s_RequestedAreas)
                    recordedAreas.Add(a.ToString());
            }
            s_RecordedAreas = recordedAreas.ToArray();
            var memoryMode = ProfilerDriver.memoryRecordMode;
            var recordedCallstacks = new List<string>();
            foreach (ProfilerMemoryRecordMode m in Enum.GetValues(typeof(ProfilerMemoryRecordMode)))
            {
                if (m != ProfilerMemoryRecordMode.None && memoryMode.HasFlag(m))
                    recordedCallstacks.Add(m.ToString());
            }
            s_RecordedCallstacks = recordedCallstacks.ToArray();

            // Without this an Editor target only records while in Play mode.
            if (s_Target.IsEditor)
                ProfilerDriver.profileEditor = true;

            // SaveProfile writes the entire history, so start from an empty one.
            ProfilerDriver.ClearAllFrames();
            s_BaselineFrameIndex = ProfilerDriver.lastFrameIndex;
            s_StartTime = Now;
            s_Arrival = new FrameArrival(s_BaselineFrameIndex, s_StartTime);
            s_RecordingNote = !s_Target.IsEditor ? PlayerRecordingNote : null;
            s_State = State.Recording;

            ProfilerDriver.enabled = true;
            WriteRecordingStatus(0);
        }

        static void PollRecording()
        {
            var recorded = RecordedFrames();

            try
            {
                // Every poll: the Profiler window drives the same global connection, and the counts and
                // the save read a history that would by then belong to another process.
                s_Target.VerifyStillSelected();

                if (s_RequestedFrames > 0 && recorded >= s_RequestedFrames)
                {
                    Finish(recorded, null);
                    return;
                }

                var now = Now;
                s_Arrival.Observe(ProfilerDriver.lastFrameIndex, now);
                if (s_Arrival.IsStalled(now, s_RequestedStallSeconds))
                {
                    if (recorded == 0)
                        Fail(StallError(s_RequestedStallSeconds, s_Target.IsEditor));
                    else
                        Finish(recorded, FormattableString.Invariant($"No new frames for {s_RequestedStallSeconds:0.#}s, so the recording stopped with {recorded} of {s_RequestedFrames} frames; saved what was recorded."));
                    return;
                }

                if (Now - s_StartTime > s_RequestedTimeout)
                {
                    Finish(recorded, FormattableString.Invariant($"Timed out after {s_RequestedTimeout:0}s with {recorded} of {s_RequestedFrames} frames; saved what was recorded."));
                    return;
                }

                if (Now - s_LastStatusWrite >= StatusWriteIntervalSeconds)
                    WriteRecordingStatus(recorded);
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }
        }

        static ProfilerRecordStatus Finish(int recorded, string message)
        {
            ProfilerDriver.enabled = false;

            // What the file will hold, which is not what the recording observed: the Profiler keeps a
            // bounded history, so a long recording has already dropped its earliest frames and
            // SaveProfile writes only what is left. Read after recording stops, so it cannot move.
            var saved = RetainedFrames();
            if (saved <= 0)
            {
                return Fail("No Profiler frames were recorded, so there is nothing to save. For a Player target check it is " +
                    "still connected (" + CommandNames.DiagnosticsProfilerTargets + ").");
            }

            if (saved < recorded)
            {
                var dropped = $"Recorded {recorded} frames, but the Profiler history holds {saved}: " +
                    $"the earliest {recorded - saved} were dropped before the save. Raise Preferences > " +
                    "Analysis > Profiler > Frame Count to keep more, or record fewer frames.";
                message = string.IsNullOrEmpty(message) ? dropped : $"{message} {dropped}";
            }

            bool written;
            try
            {
                // Immediately before the write: SaveProfile dumps the global history, so a connection
                // moved since the last poll would put another process's frames in this file.
                s_Target.VerifyStillSelected();
#if UNITY_6000_3_OR_NEWER
                written = ProfilerDriver.SaveProfile(s_Path);
#else
                // Returns void before 6000.3. The file is overwritten either way, so removing a stale
                // one first lets its presence afterwards stand in for the result.
                if (File.Exists(s_Path))
                    File.Delete(s_Path);
                ProfilerDriver.SaveProfile(s_Path);
                written = File.Exists(s_Path);
#endif
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }

            if (!written)
                return Fail($"ProfilerDriver.SaveProfile failed for '{s_Path}'. Check the Editor log.");

            var status = BaseStatus("completed");
            status.FramesRecorded = recorded;
            status.FramesSaved = saved;
            status.ElapsedSeconds = Now - s_StartTime;
            status.SizeBytes = CaptureOutput.SizeOf(s_Path);
            status.Message = message;
            WriteStatus(status);

            Release();
            return status;
        }

        static ProfilerRecordStatus Fail(string error)
        {
            var status = BaseStatus("failed");
            status.Error = error;
            WriteStatus(status);

            Release();
            return status;
        }

        /// <summary>Puts back the Profiler state <see cref="StartRecording"/> changed and goes idle.</summary>
        static void Release()
        {
            if (s_Started)
            {
                ProfilerDriver.enabled = s_PriorEnabled;
                if (s_Target.IsEditor)
                    ProfilerDriver.profileEditor = s_PriorProfileEditor;
                foreach (var prior in s_PriorAreas)
                    ProfilerDriver.SetAreaEnabled(prior.Area, prior.Enabled);
                // A connected Player is sent the category set, so the categories this recording enabled are
                // removed again. Areas that share a category keep it on if any of them was on before.
                var categories = new List<string>();
                var categoryEnabled = new Dictionary<string, bool>();
                foreach (var prior in s_PriorAreas)
                {
                    var category = ProfilerCategoryName(prior.Area);
                    if (category == null)
                        continue;
                    if (categoryEnabled.TryGetValue(category, out var enabled))
                        categoryEnabled[category] = enabled || prior.Enabled;
                    else
                    {
                        categories.Add(category);
                        categoryEnabled.Add(category, prior.Enabled);
                    }
                }
                foreach (var category in categories)
                    ProfilerCategoryToggle.Set(category, categoryEnabled[category]);
                s_PriorAreas.Clear();
                if (s_RequestedCallstacks.HasValue)
                    ProfilerDriver.memoryRecordMode = s_PriorMemoryRecordMode;
                s_AutoTick?.Restore();
                s_AutoTick = null;
                s_Started = false;
            }

            s_State = State.Idle;
            UnsubscribeUpdate();
        }

        /// <summary>
        /// Ends a queued or running recording as interrupted while the prior Profiler switches still
        /// exist: they do not survive the reload, and <see cref="ReconcileAfterReload"/> could only
        /// disable recording, not restore what the user had.
        /// </summary>
        internal static void OnBeforeReload()
        {
            if (s_State == State.Idle)
                return;

            try
            {
                var status = BaseStatus("interrupted");
                status.Message = InterruptedMessage;
                WriteStatus(status);
            }
            finally
            {
                Release();
            }
        }

        static ProfilerRecordStatus BaseStatus(string status)
        {
            return new ProfilerRecordStatus
            {
                Status = status,
                CaptureId = s_CaptureId,
                Path = s_Path,
                Target = s_Target?.Name,
                TargetIsEditor = s_Target?.IsEditor,
                FramesRequested = s_RequestedFrames,
                DeepProfile = s_RequestedDeepProfile,
                Areas = s_RecordedAreas,
                Callstacks = s_RecordedCallstacks
            };
        }

        internal static void ReportArrival(ProfilerRecordStatus status, int recorded, FrameArrival arrival, double now)
        {
            status.FramesReceived = recorded;
            status.SecondsSinceLastFrame = arrival?.SecondsSinceLastFrame(now);
        }

        static void WriteRecordingStatus(int recorded)
        {
            var status = BaseStatus("recording");
            status.FramesRecorded = recorded;
            ReportArrival(status, recorded, s_Arrival, Now);
            // Frames still in the history, so a caller watching a long recording sees the bounded
            // history biting rather than discovering it only in the completed status.
            status.FramesSaved = RetainedFrames();
            status.ElapsedSeconds = Now - s_StartTime;
            status.Message = s_RecordingNote;
            WriteStatus(status);
            s_LastStatusWrite = Now;
        }

        /// <summary>Why a recording that received no frame within <paramref name="stallSeconds"/> failed.</summary>
        internal static string StallError(double stallSeconds, bool targetIsEditor)
        {
            var cause = targetIsEditor
                ? "The Editor is not producing Profiler frames: check it is not paused or blocked."
                : "The Player is probably not connected, or connected but not sending: check " + CommandNames.DiagnosticsProfilerTargets +
                  ", reconnect with " + CommandNames.DiagnosticsProfilerConnect + " (relaunch the Player if needed), then record again.";
            return FormattableString.Invariant($"No Profiler frames arrived for {stallSeconds:0.#}s after recording started. {cause}");
        }

        internal static int RecordedFrames() => RecordedFrames(ProfilerDriver.lastFrameIndex, s_BaselineFrameIndex);

        static int RetainedFrames() =>
            RetainedFrames(ProfilerDriver.firstFrameIndex, ProfilerDriver.lastFrameIndex, s_BaselineFrameIndex);

        /// <summary>Frames recorded since <paramref name="baseline"/>, the last index before recording
        /// started. Indices only grow, so this stays correct once the history drops old frames.</summary>
        internal static int RecordedFrames(int last, int baseline) => last < 0 ? 0 : last - baseline;

        /// <summary>
        /// Frames of this recording the Profiler still holds, which is what SaveProfile writes. The
        /// history is bounded by the Profiler's frame count, so this falls behind RecordedFrames once a
        /// recording outruns it; indices at or below <paramref name="baseline"/> belong to whatever ran
        /// before.
        /// </summary>
        internal static int RetainedFrames(int first, int last, int baseline)
        {
            if (last < 0 || first < 0)
                return 0;

            return Math.Max(0, last - Math.Max(first - 1, baseline));
        }

        /// <summary>
        /// The state that would stop and save a recording does not survive a domain reload, so one
        /// that was queued or running is reported as interrupted. Recording is stopped too, because
        /// nothing is left to save it and it would otherwise run on unseen.
        /// </summary>
        static void ReconcileAfterReload()
        {
            if (!File.Exists(StatusFile))
                return;

            ProfilerRecordStatus prior;
            try
            {
                prior = JsonConvert.DeserializeObject<ProfilerRecordStatus>(File.ReadAllText(StatusFile));
            }
            catch
            {
                return;
            }

            if (prior == null || (prior.Status != "queued" && prior.Status != "recording"))
                return;

            if (prior.Status == "recording")
                ProfilerDriver.enabled = false;

            WriteStatus(new ProfilerRecordStatus
            {
                Status = "interrupted",
                CaptureId = prior.CaptureId,
                Path = prior.Path,
                Target = prior.Target,
                Message = InterruptedMessage
            });
        }

        static void WriteStatus(ProfilerRecordStatus status)
        {
            try
            {
                File.WriteAllText(StatusFile, JsonConvert.SerializeObject(status));
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[ProfilerRecord] Failed to write status file: {ex.Message}");
            }
        }
    }

    /// <summary>When the Profiler last received a new frame, from its last frame index sampled over time.</summary>
    sealed class FrameArrival
    {
        int m_LastIndex;
        double m_LastArrival;

        public FrameArrival(int baselineIndex, double now)
        {
            m_LastIndex = baselineIndex;
            m_LastArrival = now;
        }

        public void Observe(int lastFrameIndex, double now)
        {
            if (lastFrameIndex <= m_LastIndex)
                return;

            m_LastIndex = lastFrameIndex;
            m_LastArrival = now;
        }

        public double SecondsSinceLastFrame(double now) => now - m_LastArrival;

        /// <summary>Never true for a zero <paramref name="limitSeconds"/>.</summary>
        public bool IsStalled(double now, double limitSeconds) => limitSeconds > 0 && SecondsSinceLastFrame(now) >= limitSeconds;
    }

    /// <summary>
    /// Keeps the Editor ticking for one recording, then puts auto-tick back as it was. Never persisted,
    /// so after a domain reload the user's own auto-tick choice applies again.
    /// </summary>
    sealed class RecordingAutoTick
    {
        readonly bool m_Changed;

        RecordingAutoTick(bool changed) => m_Changed = changed;

        /// <summary>Leaves auto-tick alone when it is already on, so its interval is kept.</summary>
        public static RecordingAutoTick Acquire()
        {
            if (AutoTickCommand.IsEnabled)
                return new RecordingAutoTick(false);

            // On failure the recording still runs; if the Editor then stalls, the stall check ends it.
            return new RecordingAutoTick(AutoTickCommand.Set(true, AutoTickCommand.DefaultIntervalMs, persist: false, out _));
        }

        public void Restore()
        {
            if (m_Changed)
                AutoTickCommand.Set(false, AutoTickCommand.DefaultIntervalMs, persist: false, out _);
        }
    }

    /// <summary>The Profiler's configured capture folder, which is internal API. Null when absent.</summary>
    static class ProfilerCaptureFolder
    {
        static PropertyInfo s_Property;
        static bool s_Resolved;

        public static string Resolve()
        {
            try
            {
                if (!s_Resolved)
                {
                    s_Resolved = true;
                    // Not a sweep of AppDomain.GetAssemblies(), which trips the UAC0005 analyzer.
                    var type = typeof(ProfilerDriver).Assembly.GetType("UnityEditor.Profiling.ProfilerUserSettings");
                    s_Property = type?.GetProperty("AbsoluteProfilerCaptureStoragePath", BindingFlags.Public | BindingFlags.Static);
                }

                return s_Property?.GetValue(null) as string;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Enables or disables a Profiler category by name. <c>ProfilerDriver.SetAreaEnabled</c> changes only the
    /// Editor's own categories; a connected Player is sent the set that <c>SetCategoryEnabled</c> maintains.
    /// That method is internal, so it is reached by reflection, as <see cref="ProfilerCaptureFolder"/> does.
    /// </summary>
    static class ProfilerCategoryToggle
    {
        static MethodInfo s_SetCategoryEnabled;
        static bool s_Resolved;

        /// <summary>Throws when this Editor lacks the method, so a recording fails before it changes anything.</summary>
        public static void Require()
        {
            if (!s_Resolved)
            {
                s_Resolved = true;
                // Not a sweep of AppDomain.GetAssemblies(), which trips the UAC0005 analyzer.
                s_SetCategoryEnabled = typeof(ProfilerDriver).GetMethod("SetCategoryEnabled",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string), typeof(bool) }, null);
            }

            if (s_SetCategoryEnabled == null)
                throw new InvalidOperationException("This Editor does not provide ProfilerDriver.SetCategoryEnabled, so Profiler categories cannot be sent to a Player.");
        }

        public static void Set(string categoryName, bool enabled)
        {
            Require();
            s_SetCategoryEnabled.Invoke(null, new object[] { categoryName, enabled });
        }
    }

    sealed class ProfilerRecordStatus
    {
        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("captureId", NullValueHandling = NullValueHandling.Ignore)]
        public string CaptureId { get; set; }

        [JsonProperty("path", NullValueHandling = NullValueHandling.Ignore)]
        public string Path { get; set; }

        [JsonProperty("target", NullValueHandling = NullValueHandling.Ignore)]
        public string Target { get; set; }

        [JsonProperty("targetIsEditor", NullValueHandling = NullValueHandling.Ignore)]
        public bool? TargetIsEditor { get; set; }

        [JsonProperty("framesRequested", NullValueHandling = NullValueHandling.Ignore)]
        public int? FramesRequested { get; set; }

        /// <summary>Frames the recording observed, which is what the request's frame count is
        /// measured against.</summary>
        [JsonProperty("framesRecorded", NullValueHandling = NullValueHandling.Ignore)]
        public int? FramesRecorded { get; set; }

        /// <summary>Frames in the file, fewer than framesRecorded once a recording outruns the
        /// Profiler's bounded history.</summary>
        [JsonProperty("framesSaved", NullValueHandling = NullValueHandling.Ignore)]
        public int? FramesSaved { get; set; }

        /// <summary>Frames the Editor has received since recording started, while recording. Same as framesRecorded.</summary>
        [JsonProperty("framesReceived", NullValueHandling = NullValueHandling.Ignore)]
        public int? FramesReceived { get; set; }

        /// <summary>Seconds since the last new frame arrived, or since recording started when none has, while recording.</summary>
        [JsonProperty("secondsSinceLastFrame", NullValueHandling = NullValueHandling.Ignore)]
        public double? SecondsSinceLastFrame { get; set; }

        [JsonProperty("deepProfile", NullValueHandling = NullValueHandling.Ignore)]
        public bool? DeepProfile { get; set; }

        /// <summary>The Profiler modules on while recording. Absent until recording starts.</summary>
        [JsonProperty("areas", NullValueHandling = NullValueHandling.Ignore)]
        public string[] Areas { get; set; }

        /// <summary>The allocation call stacks on while recording, empty when none. Absent until recording starts.</summary>
        [JsonProperty("callstacks", NullValueHandling = NullValueHandling.Ignore)]
        public string[] Callstacks { get; set; }

        [JsonProperty("elapsedSeconds", NullValueHandling = NullValueHandling.Ignore)]
        public double? ElapsedSeconds { get; set; }

        [JsonProperty("sizeBytes", NullValueHandling = NullValueHandling.Ignore)]
        public long? SizeBytes { get; set; }

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public string Error { get; set; }

        [JsonProperty("message", NullValueHandling = NullValueHandling.Ignore)]
        public string Message { get; set; }
    }
}
