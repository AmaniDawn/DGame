using System;
using System.IO;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using UnityEditor;
using static Unity.Pipeline.Editor.Commands.CommandFailure;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands.Build
{
    /// <summary>
    /// SwitchActiveBuildTarget blocks the main thread and reloads the domain, so the switch is queued
    /// and its status kept in a Temp file that survives the reload.
    /// </summary>
    [InitializeOnLoad]
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class SwitchBuildTargetCommand
    {
        const string Group = "build.target";
        const string StatusFile = "Temp/pipeline_switch_target_status.json";

        static readonly object s_Lock = new object();
        static bool s_Pending;
        static bool s_Switching;
        static BuildTarget s_PendingTarget;
        static BuildTarget s_FromTarget;

        static SwitchBuildTargetCommand()
        {
            EditorApplication.update += OnUpdate;
            RecoverInterruptedOperation();
        }

        [CliGroupCommand(Group,
            "Switch the active build target (destructive, long-running: triggers a full reimport + domain " +
            "reload). Requires confirm=true. Returns immediately; poll " + CommandNames.BuildTargetSwitchStatus + ".",
            MainThreadRequired = false,
            Tags = new[] { "build/targets" },
            Effect = CommandEffect.Destructive, MayReloadDomain = true)]
        internal static ExitCode Switch(CommandContext cmd,
            [CliArg("target", "BuildTarget name to switch to (must be installed; see " + CommandNames.BuildTargetList + ").", Required = true)] string target = "",
            [CliArg("confirm", "Apply the switch. Without it the call is refused.")] bool confirm = false,
            [CliArg("timeout", "Seconds to wait for the switch to be validated and queued (poll " + CommandNames.BuildTargetSwitchStatus + ").")] double timeoutInSeconds = 60)
        {
            if (string.IsNullOrWhiteSpace(target))
                return Fail(cmd, ExitCode.InvalidUsage, "A 'target' is required.");

            if (!TryParseTarget(target, out var buildTarget))
                return Fail(cmd, ExitCode.InvalidUsage, $"Unknown BuildTarget '{target}'. Use a name from {CommandNames.BuildTargetList}.");

            // A running switch holds the main thread, so the busy check runs here first, or a second
            // switch would wait out the first and then queue. The rest touches Unity APIs, so it runs
            // on the main thread.
            if (IsBusy())
                return Fail(cmd, ExitCode.Failed, BusyMessage);
            return RunOnMain(() => ValidateAndQueue(cmd, buildTarget, confirm), PipelineTimeout.FromSeconds(timeoutInSeconds));
        }

        const string BusyMessage = "A target switch is already queued or in progress. Poll " + CommandNames.BuildTargetSwitchStatus + ".";

        static bool IsBusy()
        {
            lock (s_Lock)
                return s_Pending || s_Switching;
        }

        /// <summary>Test-only: marks a switch as running, so the update pump leaves it alone.</summary>
        internal static void SetSwitchingForTests(bool switching)
        {
            lock (s_Lock)
                s_Switching = switching;
        }

        static ExitCode ValidateAndQueue(CommandContext cmd, BuildTarget target, bool confirm)
        {
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                return Fail(cmd, ExitCode.Failed, $"Build target '{target}' is not installed (isInstalled=false in {CommandNames.BuildTargetList}).");

            var from = EditorUserBuildSettings.activeBuildTarget;
            if (target == from)
            {
                cmd.Log.Info($"Already on build target '{from}'.");
                cmd.Result.Write(new { status = "completed", activeBuildTarget = from.ToString() });
                return ExitCode.Success;
            }

            if (IsBusy())
                return Fail(cmd, ExitCode.Failed, BusyMessage);

            // Confirm gate. The queue below only sets pending state; the switch runs on the next tick.
            if (!confirm)
                return Fail(cmd, ExitCode.InvalidUsage,
                    "Refused: switching the build target triggers a full reimport + domain reload. Pass confirm=true to apply.");

            lock (s_Lock)
            {
                s_FromTarget = from;
                s_PendingTarget = target;
                s_Pending = true;
            }
            WriteStatusJson(new
            {
                status = "switching",
                fromTarget = from.ToString(),
                toTarget = target.ToString(),
                startedAt = DateTime.UtcNow.ToString("o")
            });

            cmd.Log.Info($"Switching to '{target}'. Poll {CommandNames.BuildTargetSwitchStatus}.");
            cmd.Result.Write(new { status = "switching", fromTarget = from.ToString(), toTarget = target.ToString() });
            return ExitCode.Success;
        }


        [CliGroupCommand(Group,
            "Status of the last target switch: idle | switching | completed (with success + activeBuildTarget).",
            MainThreadRequired = false,
            Tags = new[] { "build/targets" },
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode SwitchStatus(CommandContext cmd)
        {
            cmd.Result.Write(StatusFileReader.ReadOrIdle(StatusFile));
            return ExitCode.Success;
        }

        /// <summary>Main-thread pump: performs the queued switch. Blocks the main thread until it returns.</summary>
        static void OnUpdate()
        {
            BuildTarget target;
            BuildTarget from;
            lock (s_Lock)
            {
                if (!s_Pending || s_Switching)
                    return;
                s_Pending = false;
                s_Switching = true;
                target = s_PendingTarget;
                from = s_FromTarget;
            }

            try
            {
                var group = BuildPipeline.GetBuildTargetGroup(target);

                // Synchronous and may trigger a domain reload on success — in which case the code below
                // never runs and RecoverInterruptedOperation finalizes the status after the reload.
                // (SwitchActiveBuildTarget moved from BuildPipeline to EditorUserBuildSettings in Unity 6.)
                var ok = EditorUserBuildSettings.SwitchActiveBuildTarget(group, target);

                if (ok)
                    WriteStatusJson(new
                    {
                        status = "completed",
                        success = true,
                        activeBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString()
                    });
                else
                    WriteStatusJson(new
                    {
                        status = "completed",
                        success = false,
                        target = target.ToString(),
                        errors = new[] { new { message = $"Failed to switch build target to '{target}'." } }
                    });
            }
            catch (Exception ex)
            {
                WriteStatusJson(new
                {
                    status = "completed",
                    success = false,
                    target = target.ToString(),
                    errors = new[] { new { message = $"Switch to '{target}' threw: {ex.Message}" } }
                });
            }
            finally
            {
                lock (s_Lock) { s_Switching = false; }
            }
        }

        /// <summary>
        /// On load, settle a status file left at "switching" by the domain reload a successful switch
        /// causes: if the active target now matches the requested one, the switch completed; otherwise it
        /// did not take effect.
        /// </summary>
        static void RecoverInterruptedOperation()
        {
            try
            {
                if (!File.Exists(StatusFile))
                    return;

                var doc = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(StatusFile));
                if ((string)doc["status"] != "switching")
                    return;

                var toTarget = (string)doc["toTarget"];
                var active = EditorUserBuildSettings.activeBuildTarget.ToString();

                if (string.Equals(active, toTarget, StringComparison.Ordinal))
                    WriteStatusJson(new { status = "completed", success = true, activeBuildTarget = active });
                else
                    WriteStatusJson(new
                    {
                        status = "completed",
                        success = false,
                        target = toTarget,
                        errors = new[] { new { message = $"Switch did not take effect; active build target is '{active}'." } }
                    });
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"{CommandNames.BuildTargetSwitch} status recovery failed: {ex.Message}");
            }
        }

        // ---- Helpers ---------------------------------------------------------------------------

        static bool TryParseTarget(string name, out BuildTarget target)
        {
            try
            {
                target = (BuildTarget)Enum.Parse(typeof(BuildTarget), name.Trim(), ignoreCase: true);
                return Enum.IsDefined(typeof(BuildTarget), target);
            }
            catch
            {
                target = default;
                return false;
            }
        }

        static T RunOnMain<T>(Func<T> fn, TimeSpan timeout)
        {
            var dispatcher = PipelineServerStartup.Server?.Dispatcher;
            if (dispatcher != null && dispatcher.IsInitialized && !dispatcher.IsMainThread())
                return dispatcher.Invoke(fn, PipelineTimeout.StopBefore(timeout));
            return fn();
        }

        static void WriteStatusJson(object status)
        {
            try
            {
                File.WriteAllText(StatusFile, JsonConvert.SerializeObject(status));
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[SwitchBuildTarget] Failed to write status file: {ex.Message}");
            }
        }
    }
}
