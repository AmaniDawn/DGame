using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands.Build
{
    /// <summary>
    /// BuildPlayer blocks the main thread, so <c>build</c> queues the build and returns; <c>build_status</c>
    /// reads a Temp status file off the main thread so polling keeps working during the build.
    /// </summary>
    [InitializeOnLoad]
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class BuildCommand
    {
        const string Group = "build";
        const string StatusFile = "Temp/pipeline_build_status.json";
        internal const string ReportFile = "Temp/pipeline_build_report.json";

        // Anything outside this set is a validation error, so a typo surfaces.
        static readonly Dictionary<string, BuildOptions> s_SupportedOptions =
            new Dictionary<string, BuildOptions>(StringComparer.OrdinalIgnoreCase)
            {
                ["Development"] = BuildOptions.Development,
                ["AllowDebugging"] = BuildOptions.AllowDebugging,
                ["ConnectWithProfiler"] = BuildOptions.ConnectWithProfiler,
                // Obsolete in Unity 6 but still functional and documented, so only the warning is suppressed.
#pragma warning disable 618
                ["EnableHeadlessMode"] = BuildOptions.EnableHeadlessMode,
#pragma warning restore 618
                ["SymlinkSources"] = BuildOptions.SymlinkSources,
                ["BuildAdditionalStreamedScenes"] = BuildOptions.BuildAdditionalStreamedScenes,
                ["CleanBuildCache"] = BuildOptions.CleanBuildCache,
                ["DetailedBuildReport"] = BuildOptions.DetailedBuildReport,
            };

        static readonly object s_Lock = new object();
        static bool s_Pending;
        static bool s_Building;

        // Queued request, captured under s_Lock by build() and consumed by the update pump.
        static BuildTarget s_PendingTarget;
        static string s_PendingOutput;
        static BuildOptions? s_PendingOptions;

        /// <summary>
        /// BuildOptions of the scripted build currently inside BuildPipeline.BuildPlayer, or null
        /// when no `build` command is running. Build processors read it because a scripted build
        /// with BuildOptions.Development is a development build even when the Build Settings
        /// toggle (EditorUserBuildSettings.development) is off.
        /// </summary>
        internal static BuildOptions? ActiveScriptedBuildOptions { get; private set; }
        static string[] s_PendingScenes;
        static string s_PendingProfile;
        static string s_PendingBuildId;

        // The paths of the open scenes, empty for an untitled one. Indirected so a test can report an
        // untitled scene without opening one in the test runner.
        internal static Func<string[]> s_OpenScenePathsProbe = () =>
        {
            var paths = new string[UnityEngine.SceneManagement.SceneManager.sceneCount];
            for (var i = 0; i < paths.Length; i++)
                paths[i] = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path;
            return paths;
        };

        // Indirected so a test can report a compile in progress or failed without causing one.
        internal static Func<bool> s_IsCompilingProbe = () => EditorApplication.isCompiling;
        internal static Func<bool> s_CompileFailedProbe = () => EditorUtility.scriptCompilationFailed;

        static BuildCommand()
        {
            EditorApplication.update += OnUpdate;
        }

        [CliGroupCommand(Group,
            "Trigger an async Player build and report the full BuildReport. Returns immediately (queued) with an operation " +
            "handle to wait on; poll " + CommandNames.BuildStatus + " until status is 'completed'. Without 'options', it builds with DetailedBuildReport " +
            "plus the Development Build, Script Debugging and Autoconnect Profiler settings of the Build Settings or active Build Profile. " +
            "Use dry-run to validate without building.",
            MainThreadRequired = false,
            Tags = new[] { "build" },
            Effect = CommandEffect.Destructive)]
        internal static ExitCode Run(CommandContext cmd,
            [CliArg("target", "BuildTarget name (e.g. StandaloneWindows64). Defaults to the active target. Must be installed.")] string target = "",
            [CliArg("output-path", "Output path (absolute, or relative to the project root). Defaults to the last/auto path.")] string outputPath = "",
            [CliArg("profile-name", "Build Profile to activate and build with (Unity 6 only). Must be on the active build target; without scenes, its scene list is built.")] string profileName = "",
            [CliArg("options", "BuildOptions names, used as given. Omit to use DetailedBuildReport plus the development settings of the Build Settings or the build's Build Profile.")] string[] options = null,
            [CliArg("scenes", "Scene asset paths to build (e.g. Assets/Scenes/Main.unity). Defaults to the profile's scene list, or EditorBuildSettings.")] string[] scenes = null,
            [CliArg("confirm", "Acknowledge and run the build; without it the call is refused. Use dry-run to validate only.")] bool confirm = false,
            [CliArg("dry-run", "Validate target/output-path/profile-name/scenes without building; reports the target and scenes the build would use.")] bool dryRun = false,
            [CliArg("timeout", "Seconds to wait for the build to be validated and queued (the build itself is polled via " + CommandNames.BuildStatus + ").")] double timeoutInSeconds = 60)
        {
            // Validation + queueing both touch Unity APIs, so run them on the main thread. When invoked
            // off-thread (the normal HTTP path) this marshals through the server dispatcher; in-process
            // (tests, no server) it runs inline. A running build holds the main thread, so the busy
            // check also runs here first, or a second build would wait out the first and then queue.
            if (IsBusy(cmd, dryRun))
                return ExitCode.Failed;
            return RunOnMain(() => ValidateAndQueue(cmd, target, outputPath, profileName, options, scenes, confirm, dryRun), PipelineTimeout.FromSeconds(timeoutInSeconds));
        }

        static bool IsBusy(CommandContext cmd, bool dryRun)
        {
            lock (s_Lock)
            {
                if (dryRun || !(s_Building || s_Pending))
                    return false;
            }
            cmd.Log.Error("A build is already queued or in progress. Poll " + CommandNames.BuildStatus + ".");
            return true;
        }

        static ExitCode ValidateAndQueue(CommandContext cmd, string targetArg, string outputArg, string profileName,
            string[] optionArgs, string[] sceneArgs, bool confirm, bool dryRun)
        {
            if (IsBusy(cmd, dryRun))
                return ExitCode.Failed;

            var errors = new List<string>();

            // The Editor refuses to start a player build in either state and leaves only an empty report.
            if (s_IsCompilingProbe())
                errors.Add($"Scripts are compiling; wait for compilation to finish, then run {CommandNames.BuildRun} again.");
            else if (s_CompileFailedProbe())
                errors.Add($"Scripts have compile errors; fix them, then run {CommandNames.BuildRun} again.");

            // ---- target ----
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (!string.IsNullOrWhiteSpace(targetArg))
            {
                if (!TryParseTarget(targetArg, out target))
                    errors.Add(Invalid("target", $"Unknown BuildTarget '{targetArg}'. Use a name from {CommandNames.BuildTargetList}."));
                else if (!BuildPipeline.IsBuildTargetSupported(BuildPipeline.GetBuildTargetGroup(target), target))
                    errors.Add(Invalid("target", $"Build target '{target}' is not installed (isInstalled=false in {CommandNames.BuildTargetList})."));
            }

            // ---- options ----
            // Null when none were supplied: the defaults are read when the build runs, once its profile is active.
            BuildOptions? options = null;
            if (optionArgs != null && optionArgs.Length > 0)
            {
                options = BuildOptions.None;
                foreach (var name in optionArgs)
                {
                    if (string.IsNullOrWhiteSpace(name))
                        continue;
                    if (s_SupportedOptions.TryGetValue(name.Trim(), out var opt))
                        options |= opt;
                    else
                        errors.Add(Invalid("options", $"Unsupported BuildOptions value '{name}'."));
                }
            }

            // ---- profile ----
            // Resolved here, not when the build runs: the profile decides the scene list and must not switch
            // the target, and a dry run has to report both.
            var explicitScenes = sceneArgs != null && sceneArgs.Length > 0;
            string[] profileScenes = null;
            BuildProfileInfo profileInfo = null;
            if (!string.IsNullOrWhiteSpace(profileName))
                profileScenes = ValidateProfile(profileName.Trim(), targetArg, target, needScenes: !explicitScenes, errors, out profileInfo);

            // ---- scenes ----
            var scenes = explicitScenes
                ? sceneArgs
                : profileScenes ?? EnabledScenePaths(EditorBuildSettings.scenes);

            if (sceneArgs != null)
            {
                foreach (var scene in sceneArgs)
                {
                    if (string.IsNullOrWhiteSpace(scene) || string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(scene)))
                        errors.Add(Invalid("scenes", $"No scene asset at '{scene}'."));
                }
            }

            // With no scene list, Unity builds the open scenes, and it cannot build an untitled one.
            if (scenes.Length == 0 && Array.Exists(s_OpenScenePathsProbe(), string.IsNullOrEmpty))
                errors.Add(Invalid("scenes", "No scene to build: none was passed and the build's scene list is empty, so " +
                                             "Unity would build the open scenes, and one is untitled. Save it to a path first " +
                                             $"({EditorQuit.SaveUntitledHint}), pass scenes, or add scenes to the Build " +
                                             "Settings or the Build Profile."));

            var unsavedError = UnsavedChangesError();
            if (unsavedError != null)
                errors.Add(unsavedError);

            // ---- output path ----
            // Non-mutating writability check: resolve the path and confirm an existing ancestor
            // directory exists (so the build's output folder can be created). BuildPipeline.BuildPlayer
            // creates the leaf directory itself, so we never create anything here — a dry run stays pure.
            string outputPath = null;
            try
            {
                outputPath = ResolveOutput(outputArg, target);
                if (!HasExistingAncestor(outputPath))
                    errors.Add(Invalid("output-path", $"No existing parent directory for '{outputPath}'."));
            }
            catch (Exception ex)
            {
                errors.Add(Invalid("output-path", $"Output path is invalid: {ex.Message}"));
            }

            var buildProfile = string.IsNullOrWhiteSpace(profileName)
                ? BuildProfiles.GetActive()
                : BuildProfiles.Load(profileInfo);
            var adaptivePerformanceError = AdaptivePerformanceDialogError(buildProfile, target);
            if (adaptivePerformanceError != null)
            {
                var onlyTheProfile = profileInfo != null && !AdaptivePerformanceEnabledFor(BuildPipeline.GetBuildTargetGroup(target));
                errors.Add(Invalid(onlyTheProfile ? "profile-name" : "target", adaptivePerformanceError));
            }

            if (errors.Count > 0)
            {
                cmd.Log.Error((dryRun ? "Build configuration is invalid: " : "Build configuration is invalid; nothing was queued: ") +
                              string.Join(" ", errors));
                if (!dryRun)
                    WriteRefusal(errors);
                return ExitCode.InvalidUsage;
            }

            if (dryRun)
            {
                cmd.Log.Info("Build configuration is valid.");
                cmd.Result.Write(new { status = "dry_run", valid = true, target = target.ToString(), scenes });
                return ExitCode.Success;
            }

            if (!confirm)
            {
                cmd.Log.Error("Refused: this triggers a player build. Pass confirm=true to build, or dry-run=true to validate without building.");
                return ExitCode.InvalidUsage;
            }

            var buildId = NewBuildId();

            lock (s_Lock)
            {
                s_PendingTarget = target;
                s_PendingOutput = outputPath;
                s_PendingOptions = options;
                s_PendingScenes = scenes;
                s_PendingProfile = profileName;
                s_PendingBuildId = buildId;
                s_Pending = true;
            }

            // The previous build's report must not be taken for this one's.
            DeleteReport();
            WriteStatusJson(new { status = "queued", buildId, message = "Build queued. Poll " + CommandNames.BuildStatus + " until status is 'completed'." });

            cmd.Log.Info("Build queued. Poll " + CommandNames.BuildStatus + " until status is 'completed'.");
            cmd.Result.Write(QueuedResult(buildId));
            return ExitCode.Success;
        }

        /// <summary>The reply to a queued build: its id, and the operation handle that waits for it.</summary>
        internal static object QueuedResult(string buildId) => new
        {
            status = "queued",
            buildId,
            operation = OperationHandle.Create(CommandNames.BuildStatus, buildId, PipelineServerStartup.CodeLoadCount)
        };

        [CliGroupCommand(Group,
            "Status of the current/most recent build: idle | queued | building | completed | refused, or superseded for an id a " +
            "later build replaced. refused carries the errors and the previous build as lastBuild. Once completed: result, " +
            "failed, sizes, times, errors and warnings, plus reportPath, the JSON file holding the full BuildReport (files, packedAssets, buildSteps); " + CommandNames.BuildExportStatus +
            " copies it elsewhere. Retained until the next build.",
            MainThreadRequired = false,
            Tags = new[] { "build" },
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Status(CommandContext cmd,
            [CliArg("id", "The buildId a build run returned. Reports that build, also after a refused build run, or superseded when a later build replaced it.")] string id = null)
        {
            var status = ReadStatus();
            if (!string.IsNullOrEmpty(id) && (string)(status as JObject)?["lastBuild"]?["buildId"] == id)
                status = status["lastBuild"];
            else if (!string.IsNullOrEmpty(id) && IsSuperseded(status, id))
                status = new JObject { ["status"] = "superseded", ["buildId"] = id };
            cmd.Result.Write(status);
            return ExitCode.Success;
        }

        // A status that names a build (idle names none) and names another one. A malformed or unreadable
        // file says nothing about which build it holds, so it passes through for the caller to retry.
        static bool IsSuperseded(JToken status, string id)
        {
            var state = (string)(status as JObject)?["status"];
            if (state != "idle" && state != "queued" && state != "building" && state != "completed" && state != "refused")
                return false;
            return (string)status["buildId"] != id;
        }

        [CliGroupCommand(Group,
            "Write the completed build's full report (JSON: the " + CommandNames.BuildStatus + " summary plus files, packedAssets " +
            "and buildSteps) to output-path, overwriting an existing file. Fails until the build is 'completed'. " +
            "Destructive: requires confirm=true (use dry-run to preview).",
            MainThreadRequired = false,
            Tags = new[] { "build" },
            Effect = CommandEffect.Destructive)]
        internal static ExitCode ExportStatus(CommandContext cmd,
            [CliArg("output-path", "Path to write the report to: absolute, or relative to the project root.", Required = true)] string outputPath,
            [CliArg("confirm", "Write the report, overwriting any file at output-path. Without it the call is refused.")] bool confirm = false,
            [CliArg("dry-run", "Report what would be written and whether it overwrites a file, without writing.")] bool dryRun = false)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                cmd.Log.Error("output-path: required.");
                return ExitCode.InvalidUsage;
            }

            var status = ReadStatus() as JObject;
            if ((string)status?["status"] == "refused" && status["lastBuild"] is JObject lastBuild)
                status = lastBuild;
            var state = (string)status?["status"];
            if (state != "completed")
            {
                cmd.Log.Error($"No build report to write: status is '{state}'. Poll {CommandNames.BuildStatus} until it is 'completed'.");
                return ExitCode.Failed;
            }
            // The status names its report only when this build wrote one; a file without that may be a
            // previous build's report that could not be deleted.
            if (string.IsNullOrEmpty((string)status["reportPath"]) || !File.Exists(ReportFile))
            {
                cmd.Log.Error("This build left no full report: it failed to start, the report could not be written, or it was deleted.");
                return ExitCode.Failed;
            }

            // Off the main thread, so the project root is the editor's working directory, not
            // Application.dataPath (main thread only). The status and report paths rely on it too.
            var path = ProjectPaths.ResolveFile(outputPath, Directory.GetCurrentDirectory());
            if (dryRun)
            {
                cmd.Result.Write(new { status = "dry_run", buildId = (string)status["buildId"], outputPath = path, overwrites = File.Exists(path) });
                return ExitCode.Success;
            }
            if (!confirm)
            {
                cmd.Log.Error("Refused: this writes the report to output-path, overwriting any file there. Pass confirm=true to write, or dry-run=true to preview.");
                return ExitCode.InvalidUsage;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(ReportFile, path, overwrite: true);
            }
            catch (Exception ex)
            {
                cmd.Log.Error($"output-path: could not write the build report to '{path}': {ex.Message}");
                return ExitCode.Failed;
            }

            status["reportPath"] = path;
            cmd.Result.Write(status);
            return ExitCode.Success;
        }

        /// <summary>The status <see cref="Status"/> writes: the status file, with a live elapsedMs while building.</summary>
        internal static JToken ReadStatus()
        {
            var status = StatusFileReader.ReadOrIdle(StatusFile);

            // While building, recompute elapsedMs at read time so polling shows live progress. A file
            // that is not a JSON object cannot carry a status, so it passes through untouched.
            var doc = status as JObject;
            if (doc != null && (string)doc["status"] == "building")
            {
                long elapsed = 0;
                var startedStr = (string)doc["buildStartedAt"];
                if (!string.IsNullOrEmpty(startedStr) &&
                    DateTime.TryParse(startedStr, null, System.Globalization.DateTimeStyles.RoundtripKind, out var started))
                {
                    elapsed = (long)Math.Max(0, (DateTime.UtcNow - started.ToUniversalTime()).TotalMilliseconds);
                }

                return new JObject
                {
                    ["status"] = "building",
                    ["buildId"] = (string)doc["buildId"],
                    ["elapsedMs"] = elapsed
                };
            }

            return status;
        }

        /// <summary>
        /// Main-thread pump: picks up a queued request and runs the (blocking) build. Guarded so a build
        /// runs at most once at a time.
        /// </summary>
        static void OnUpdate()
        {
            BuildTarget target;
            string output;
            BuildOptions? options;
            string[] scenes;
            string profile;
            string buildId;

            lock (s_Lock)
            {
                if (!s_Pending || s_Building)
                    return;
                s_Pending = false;
                s_Building = true;
                target = s_PendingTarget;
                output = s_PendingOutput;
                options = s_PendingOptions;
                scenes = s_PendingScenes;
                profile = s_PendingProfile;
                buildId = s_PendingBuildId;
            }

            try
            {
                RunBuild(buildId, target, output, options, scenes, profile);
            }
            catch (Exception ex)
            {
                WriteStartFailure(buildId, ex.Message);
            }
            finally
            {
                lock (s_Lock) { s_Building = false; }
            }
        }

        static void RunBuild(string buildId, BuildTarget target, string outputPath, BuildOptions? requestedOptions,
            string[] scenes, string profileName)
        {
            var startedAt = DateTime.UtcNow;
            WriteStatusJson(new
            {
                status = "building",
                buildId,
                buildStartedAt = startedAt.ToString("o"),
                platform = target.ToString(),
                outputPath
            });

            // Validated when queued; a profile that cannot be activated now fails the build rather than
            // building with whatever configuration happens to be active.
            if (!string.IsNullOrWhiteSpace(profileName))
                ActivateBuildProfile(profileName.Trim());

            // Checked again now that the profile is active, since its settings may have changed since queueing.
            var adaptivePerformanceError = AdaptivePerformanceDialogError(BuildProfiles.GetActive(), target);
            if (adaptivePerformanceError != null)
                throw new InvalidOperationException(adaptivePerformanceError);

            var options = requestedOptions ?? DefaultOptions();
            var buildOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                options = options
            };

            var loggedErrors = new List<string>();
            void Collect(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception)
                    lock (loggedErrors) loggedErrors.Add(message);
            }

            ActiveScriptedBuildOptions = options;
            Application.logMessageReceivedThreaded += Collect;
            BuildReport report;
            try { report = BuildPipeline.BuildPlayer(buildOptions); }
            finally
            {
                Application.logMessageReceivedThreaded -= Collect;
                ActiveScriptedBuildOptions = null;
            }

            var result = Project(buildId, report);
            lock (loggedErrors) ExplainFailure(result, new List<string>(loggedErrors));
            WriteResult(result);
        }

        /// <summary>
        /// Write a finished build: the full report to <see cref="ReportFile"/>, then the summary (no files,
        /// packedAssets or buildSteps, pointing at the report) as the status. The report goes first so a
        /// poll that reads 'completed' always finds it.
        /// </summary>
        internal static void WriteResult(BuildReportResult result)
        {
            var reportWritten = WriteJson(ReportFile, result);

            result.Files = null;
            result.PackedAssets = null;
            result.BuildSteps = null;
            result.ReportPath = reportWritten ? Path.GetFullPath(ReportFile) : null;
            WriteStatusJson(result);
        }

        /// <summary>Write the status of a build that threw before it produced a report.</summary>
        internal static void WriteStartFailure(string buildId, string message)
        {
            WriteStatusJson(new
            {
                status = "completed",
                buildId,
                result = "Failed",
                failed = true,
                totalSizeBytes = 0,
                errors = new[] { new { message = $"Build failed to start: {message}" } },
                warnings = Array.Empty<object>()
            });
        }

        /// <summary>
        /// Write the status of a <c>build run</c> refused before queueing. The previous build, if any, is kept
        /// as lastBuild so <see cref="Status"/> with its id and <see cref="ExportStatus"/> still reach it.
        /// </summary>
        internal static void WriteRefusal(IEnumerable<string> errors)
        {
            var previous = StatusFileReader.ReadOrIdle(StatusFile) as JObject;
            var lastBuild = (string)previous?["status"] == "refused"
                ? previous["lastBuild"]
                : string.IsNullOrEmpty((string)previous?["buildId"]) ? null : previous;

            var errorArray = new JArray();
            foreach (var e in errors)
                errorArray.Add(new JObject { ["message"] = e });
            var status = new JObject
            {
                ["status"] = "refused",
                ["refusedAt"] = DateTime.UtcNow.ToString("o"),
                ["errors"] = errorArray
            };
            if (lastBuild != null)
                status["lastBuild"] = lastBuild;
            WriteJson(StatusFile, status);
        }

        /// <summary>
        /// Give a build that did not succeed a result and errors when its report has neither: a build the
        /// Editor refused to start reports Unknown with no steps and gives its reason only in the log.
        /// </summary>
        internal static void ExplainFailure(BuildReportResult result, IReadOnlyList<string> loggedErrors)
        {
            if (result.Result == "Succeeded")
                return;
            if (result.Result == "Unknown" && (result.BuildSteps == null || result.BuildSteps.Count == 0))
                result.Result = "Failed";
            if (result.Errors.Count > 0)
                return;
            if (loggedErrors.Count == 0)
            {
                result.Errors = new List<BuildIssue> { new BuildIssue { Message = "The Editor refused to start the build; see Editor.log." } };
                return;
            }
            result.Errors = new List<BuildIssue>(loggedErrors.Count);
            foreach (var error in loggedErrors)
                result.Errors.Add(BuildIssue.From(error));
        }

        // ---- BuildReport projection ------------------------------------------------------------

        static BuildReportResult Project(string buildId, BuildReport report)
        {
            var summary = report.summary;
            var success = summary.result == BuildResult.Succeeded;

            var result = new BuildReportResult
            {
                Status = "completed",
                BuildId = buildId,
                Result = summary.result.ToString(),
                Platform = summary.platform.ToString(),
                OutputPath = summary.outputPath,
                TotalSizeBytes = (long)summary.totalSize,
                BuildTimeMs = (long)summary.totalTime.TotalMilliseconds,
                TotalWarnings = summary.totalWarnings,
                TotalErrors = summary.totalErrors,
                BuildSteps = ProjectSteps(report, out var errors, out var warnings),
                Errors = errors,
                Warnings = warnings
            };
            SetTimes(result, summary);

            // Files / packed assets are only meaningful on success (and packedAssets needs DetailedBuildReport).
            if (success)
            {
                result.Files = ProjectFiles(report);
                result.PackedAssets = ProjectPackedAssets(report);
            }

            return result;
        }

        internal static void SetTimes(BuildReportResult result, BuildSummary summary)
        {
            // The summary holds UTC ticks with Kind Unspecified, which ToUniversalTime() would treat as local.
            var started = DateTime.SpecifyKind(summary.buildStartedAt, DateTimeKind.Utc);
            var ended = started + summary.totalTime;
            result.BuildStartedAt = started.ToString("o");
            result.BuildEndedAt = ended.ToString("o");
        }

        static List<BuildFileEntry> ProjectFiles(BuildReport report)
        {
            var files = new List<BuildFileEntry>();
            try
            {
                foreach (var f in report.GetFiles())
                    files.Add(new BuildFileEntry { Path = f.path, Role = f.role, SizeBytes = (long)f.size });
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"build file projection failed: {ex.Message}");
            }
            return files;
        }

        static List<PackedAssetEntry> ProjectPackedAssets(BuildReport report)
        {
            var packed = new List<PackedAssetEntry>();
            if (report.packedAssets == null)
                return packed;

            foreach (var bundle in report.packedAssets)
            {
                var entry = new PackedAssetEntry
                {
                    BundlePath = bundle.shortPath,
                    OverheadBytes = (long)bundle.overhead,
                    Contents = new List<PackedAssetContent>()
                };

                if (bundle.contents != null)
                {
                    foreach (var c in bundle.contents)
                    {
                        entry.Contents.Add(new PackedAssetContent
                        {
                            AssetPath = c.sourceAssetPath,
                            Type = c.type != null ? c.type.Name : null,
                            Guid = c.sourceAssetGUID.ToString(),
                            SizeBytes = (long)c.packedSize
                        });
                    }
                }

                packed.Add(entry);
            }
            return packed;
        }

        static List<BuildStepEntry> ProjectSteps(BuildReport report,
            out List<BuildIssue> errors, out List<BuildIssue> warnings)
        {
            errors = new List<BuildIssue>();
            warnings = new List<BuildIssue>();

            var steps = new List<BuildStepEntry>();
            if (report.steps == null)
                return steps;

            foreach (var step in report.steps)
            {
                var entry = new BuildStepEntry
                {
                    Name = step.name,
                    DurationMs = (long)step.duration.TotalMilliseconds,
                    Depth = (int)step.depth,
                    Messages = new List<BuildStepMessageEntry>()
                };

                if (step.messages != null)
                {
                    foreach (var m in step.messages)
                    {
                        entry.Messages.Add(new BuildStepMessageEntry { Type = MapLogType(m.type), Content = m.content });

                        if (m.type == LogType.Error || m.type == LogType.Assert || m.type == LogType.Exception)
                            errors.Add(BuildIssue.From(m.content));
                        else if (m.type == LogType.Warning)
                            warnings.Add(BuildIssue.From(m.content));
                    }
                }

                steps.Add(entry);
            }
            return steps;
        }

        static string MapLogType(LogType type)
        {
            switch (type)
            {
                case LogType.Warning: return "Warning";
                case LogType.Error:
                case LogType.Assert:
                case LogType.Exception: return "Error";
                default: return "Log";
            }
        }

        // ---- Helpers ---------------------------------------------------------------------------

        /// <summary>Case-insensitive parse of a <see cref="BuildTarget"/> enum name.</summary>
        static bool TryParseTarget(string name, out BuildTarget target)
        {
            try
            {
                target = (BuildTarget)Enum.Parse(typeof(BuildTarget), name.Trim(), ignoreCase: true);
                return Enum.IsDefined(typeof(BuildTarget), target);
            }
            catch
            {
                target = EditorUserBuildSettings.activeBuildTarget;
                return false;
            }
        }

        static string Invalid(string field, string message) => $"{field}: {message}";

        /// <summary>
        /// Why the build cannot start while open scenes or a prefab stage have unsaved changes, or null
        /// when there are none. A player build asks to save them in a modal prompt that blocks the Editor.
        /// </summary>
        static string UnsavedChangesError()
        {
            var (dirtyScenes, dirtyStage, unsaved) = EditorQuit.CollectUnsaved();
            if (unsaved.Count == 0)
                return null;

            string fix;
            if (dirtyScenes.Exists(s => string.IsNullOrEmpty(s.path)))
                fix = $"Save each untitled scene to a path first ({EditorQuit.SaveUntitledHint})";
            else if (dirtyStage != null)
                fix = "Save the prefab in Prefab Mode in the Editor" +
                      (dirtyScenes.Count > 0 ? $" and run '{CommandNames.EditorSaveAll}' for the scenes" : "");
            else
                fix = $"Run '{CommandNames.EditorSaveAll}' to save them";

            return $"There are unsaved changes in {string.Join(", ", unsaved)}; the build would stop on a save prompt. " +
                   $"{fix}, then run '{CommandNames.BuildRun}' again.";
        }

        /// <summary>
        /// Why Adaptive Performance would stop the build on its Frame Timing Stats dialog, or null when it
        /// would not. Its pre-build hook opens that modal dialog when it is enabled, by the project settings
        /// or by the build's profile, and Frame Timing Stats is off in the profile's own Player Settings,
        /// or in the project's when the profile has none. In batchmode the hook only logs and the build
        /// goes on, so nothing is reported there.
        /// </summary>
        static string AdaptivePerformanceDialogError(UnityEngine.Object profile, BuildTarget target)
        {
            if (Application.isBatchMode || FrameTimingStatsEnabled(profile))
                return null;
            if (!ProfileEnablesAdaptivePerformance(profile) && !AdaptivePerformanceEnabledFor(BuildPipeline.GetBuildTargetGroup(target)))
                return null;
            return "Adaptive Performance is enabled for this target but Frame Timing Stats is off, so the build would stop " +
                   "on an Editor dialog. Enable Frame Timing Stats in Player Settings, or disable Adaptive Performance " +
                   "for this target and its Build Profile.";
        }

        /// <summary>
        /// Whether Frame Timing Stats is on for a build with this profile: the profile's own Player
        /// Settings when it has them, otherwise the project's. Both accessors are internal.
        /// </summary>
        static bool FrameTimingStatsEnabled(UnityEngine.Object profile)
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var profileSettings = profile?.GetType().GetProperty("playerSettings", instance)?.GetValue(profile) as PlayerSettings;
            var get = typeof(PlayerSettings).GetMethod("GetEnableFrameTimingStats_Internal", instance);
            return profileSettings != null && get != null
                ? (bool)get.Invoke(profileSettings, null)
                : PlayerSettings.enableFrameTimingStats;
        }

        /// <summary>
        /// Whether a Build Profile enables Adaptive Performance, read from its serialized platform
        /// settings because the property is internal. False for a null profile, or on an editor whose
        /// profiles have no such setting.
        /// </summary>
        static bool ProfileEnablesAdaptivePerformance(UnityEngine.Object profile)
        {
            if (profile == null)
                return false;
            var flag = new SerializedObject(profile).FindProperty("m_PlatformBuildProfile.m_AdaptivePerformanceEnabled");
            return flag != null && flag.boolValue;
        }

        /// <summary>
        /// Whether the project's Adaptive Performance settings enable it for the group. The settings are
        /// read by their serialized field names because the module's accessors are internal.
        /// </summary>
        static bool AdaptivePerformanceEnabledFor(BuildTargetGroup group)
        {
            if (!EditorBuildSettings.TryGetConfigObject("com.unity.adaptiveperformance.loader_settings", out UnityEngine.Object settings) || settings == null)
                return false;

            var serialized = new SerializedObject(settings);
            var enabled = serialized.FindProperty("m_EnableAdaptivePerformance");
            var keys = serialized.FindProperty("Keys");
            var values = serialized.FindProperty("Values");
            if (enabled == null || !enabled.boolValue || keys == null || values == null)
                return false;

            for (var i = 0; i < keys.arraySize && i < values.arraySize; i++)
            {
                if (keys.GetArrayElementAtIndex(i).intValue == (int)group && values.GetArrayElementAtIndex(i).objectReferenceValue != null)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The options of a build run without any: DetailedBuildReport, plus the Development Build, Script
        /// Debugging and Autoconnect Profiler settings of the Build Settings or the active Build Profile.
        /// </summary>
        /// <returns>The default build options.</returns>
        internal static BuildOptions DefaultOptions()
        {
            // Adds the detailed build steps to the report. Older editors may also leave
            // BuildReport.packedAssets empty without it; 6000.6 fills it either way.
            var options = BuildOptions.DetailedBuildReport;
            if (!EditorUserBuildSettings.development)
                return options;
            options |= BuildOptions.Development;
            if (EditorUserBuildSettings.allowDebugging)
                options |= BuildOptions.AllowDebugging;
            if (EditorUserBuildSettings.connectProfiler)
                options |= BuildOptions.ConnectWithProfiler;
            return options;
        }

        static string NewBuildId() => "build_" + Guid.NewGuid().ToString("N").Substring(0, 12);

        static string ResolveOutput(string output, BuildTarget target)
        {
            var projectRoot = ProjectPaths.ProjectRoot;

            if (!string.IsNullOrWhiteSpace(output))
                return ProjectPaths.ResolveFile(output);

            var product = string.IsNullOrEmpty(PlayerSettings.productName) ? "Player" : PlayerSettings.productName;
            return Path.Combine(projectRoot, "Builds", target.ToString(), product + ExtensionFor(target));
        }

        /// <summary>True if some ancestor directory of <paramref name="path"/> already exists — a cheap,
        /// non-mutating check that the build output folder is creatable.</summary>
        static bool HasExistingAncestor(string path)
        {
            var dir = Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(dir))
                    return true;
                dir = Path.GetDirectoryName(dir);
            }
            return false;
        }

        static string ExtensionFor(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    return ".exe";
                case BuildTarget.StandaloneOSX:
                    return ".app";
                case BuildTarget.Android:
                    return ".apk";
                default:
                    return string.Empty; // Linux standalone, dedicated server, etc.
            }
        }

        /// <summary>
        /// Validate <c>profile-name</c> when the build is queued, adding any problem to <paramref name="errors"/>,
        /// and return the enabled scenes the profile builds (its own list when it overrides the global one).
        /// Refuses a profile that is missing, that disagrees with an explicit <c>target</c>, or whose
        /// activation would switch the build target or subtarget — a reimport and domain reload inside the
        /// build, which Unity disallows in batch mode (the same rule as <c>create_build_profile --activate</c>).
        /// </summary>
        static string[] ValidateProfile(string name, string targetArg, BuildTarget target, bool needScenes, List<string> errors, out BuildProfileInfo info)
        {
            info = null;
            if (!BuildProfiles.IsSupported)
            {
                errors.Add(Invalid("profile-name", "Build Profiles require Unity 6 (6000.0) or later."));
                return null;
            }

            info = BuildProfiles.FindByName(name);
            if (info == null)
            {
                errors.Add(Invalid("profile-name", $"No Build Profile named '{name}'. See {CommandNames.BuildListProfiles}."));
                return null;
            }

            if (!string.IsNullOrWhiteSpace(targetArg) && !string.Equals(info.Platform, target.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                // Omitting target is enough only when the profile's platform is already active; otherwise
                // the next attempt would hit the target-switch refusal below, so name the switch now.
                var profileOnActiveTarget = string.Equals(info.Platform, EditorUserBuildSettings.activeBuildTarget.ToString(), StringComparison.OrdinalIgnoreCase);
                errors.Add(Invalid("profile-name",
                    $"Build Profile '{info.Name}' is for {info.Platform}, but target is {target}. " +
                    (profileOnActiveTarget
                        ? "Omit target to build for the profile's platform."
                        : $"To build for the profile's platform, run {CommandNames.BuildTargetSwitch} with target={info.Platform} and confirm=true, " +
                          $"wait for {CommandNames.BuildTargetSwitchStatus} to report completion, then build without target.")));
            }
            else
            {
                var risk = BuildProfileCommands.ActivationRiskOf(info, out var platform, out var change);
                if (risk == BuildProfileCommands.ActivationRisk.TargetSwitch || risk == BuildProfileCommands.ActivationRisk.SubtargetSwitch)
                    errors.Add(Invalid("profile-name",
                        $"Activating Build Profile '{info.Name}' would switch {change}, a full reimport and domain reload that a build cannot run. " +
                        (risk == BuildProfileCommands.ActivationRisk.TargetSwitch
                            ? $"Run {CommandNames.BuildTargetSwitch} with target={platform.BuildTarget} and confirm=true first, and wait for " +
                              CommandNames.BuildTargetSwitchStatus + " to report completion."
                            : "Switch the subtarget from the Build Profiles window first.")));
                else if (risk == BuildProfileCommands.ActivationRisk.UnknownSubtarget)
                    errors.Add(Invalid("profile-name",
                        $"This editor cannot tell whether Build Profile '{info.Name}' is a Player or a Server profile, so activating it " +
                        "could switch the standalone subtarget inside the build. Activate it from the Build Profiles window first."));
            }

            if (!needScenes)
                return null;

            var scenes = BuildProfiles.GetScenesForBuild(info);
            if (scenes == null)
            {
                errors.Add(Invalid("profile-name", $"This editor cannot read Build Profile '{info.Name}''s scene list. Pass scenes explicitly."));
                return null;
            }
            return EnabledScenePaths(scenes);
        }

        static string[] EnabledScenePaths(EditorBuildSettingsScene[] scenes)
        {
            var paths = new List<string>(scenes.Length);
            foreach (var scene in scenes)
            {
                if (scene.enabled)
                    paths.Add(scene.path);
            }
            return paths.ToArray();
        }

        /// <summary>
        /// Activate the profile validated when the build was queued. Throws if it is gone or cannot be
        /// activated, which fails the build: the caller asked for this profile, not the current settings.
        /// </summary>
        static void ActivateBuildProfile(string profileName)
        {
            var info = BuildProfiles.FindByName(profileName)
                ?? throw new InvalidOperationException($"Build Profile '{profileName}' no longer exists.");
            if (!BuildProfiles.TrySetActive(info))
                throw new InvalidOperationException($"Build Profile '{profileName}' could not be activated.");
        }

        /// <summary>
        /// Run <paramref name="fn"/> on the Unity main thread. Off-thread (the HTTP path) it marshals
        /// through the live server's dispatcher; on the main thread (a direct in-process/test call, or no
        /// server running) it runs inline. Mirrors <see cref="PackageManager.PackageManagerCommand"/>.
        /// </summary>
        static T RunOnMain<T>(Func<T> fn, TimeSpan timeout)
        {
            var dispatcher = PipelineServerStartup.Server?.Dispatcher;
            if (dispatcher != null && dispatcher.IsInitialized && !dispatcher.IsMainThread())
                return dispatcher.Invoke(fn, PipelineTimeout.StopBefore(timeout));
            return fn();
        }

        static void WriteStatusJson(object status) => WriteJson(StatusFile, status);

        static bool WriteJson(string path, object value)
        {
            try
            {
                File.WriteAllText(path, JsonConvert.SerializeObject(value));
                return true;
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[Build] Failed to write {path}: {ex.Message}");
                return false;
            }
        }

        static void DeleteReport()
        {
            try
            {
                File.Delete(ReportFile);
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[Build] Failed to delete {ReportFile}: {ex.Message}");
            }
        }
    }
}
