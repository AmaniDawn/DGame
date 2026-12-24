using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Console;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Forces a script recompile that works even when the editor is unfocused or minimized.
    ///
    /// Why this is non-trivial:
    ///  - Unity only runs script compilation while the editor is the active OS application. Pass
    ///    focus=true to bring it to the foreground (editor_focus) before AssetDatabase.Refresh();
    ///    it is off by default because the server keeps the editor ticking while unfocused, so
    ///    compilation still proceeds without stealing the user's foreground window.
    ///  - A successful compile triggers a domain reload, which destroys the managed AppDomain
    ///    (HTTP server, in-flight requests, statics). The triggering request therefore cannot stay
    ///    open and return when done.
    ///
    /// Pattern (mirrors the test runner): completion is reported via a status file that survives the
    /// domain reload. Call "recompile" to trigger, then poll "recompile_status" until status is
    /// "completed" or "up_to_date". The client must tolerate connection errors during the reload.
    ///
    /// The status file is not sufficient on its own: a failed editor compile suppresses the domain
    /// reload entirely, and the file lives under Temp/, which Unity deletes at every editor launch.
    /// Both commands therefore also consult the compile-failure flag Unity keeps natively.
    ///
    /// AssetDatabase.Refresh() does not register a package folder newly copied into Packages/; only
    /// a Package Manager resolve does, focused or not. Recompile therefore resolves first when it
    /// finds such a folder, and refreshes once the Package Manager reports the registration.
    /// </summary>
    [InitializeOnLoad]
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class RecompileCommand
    {
        const string Group = "script";
        const string StatusFile = "Temp/pipeline_recompile_status.json";

        // How stale a ground-truth sample may be and still describe the present. Sampling runs on
        // the main thread, so it stops while the Editor is blocked and across a domain reload.
        const double MaxGroundTruthAgeSeconds = 2.0;

        static readonly List<string> s_Errors = new List<string>();

        // Focus action, indirected so tests can observe whether focus was performed without
        // actually stealing the OS foreground window.
        internal static Action s_FocusAction = () => FocusEditorCommand.TryFocus(out _, out _);

        // Indirected for the same reason: a test cannot make Unity's native compile-failure flag
        // true, but it can point this at a stub.
        internal static Func<bool> s_CompilationFailedProbe = () => EditorUtility.scriptCompilationFailed;

        // Indirected so tests can stage a new package folder and observe the resolve without
        // running one.
        internal static Func<IReadOnlyList<string>> s_UnregisteredPackagesProbe = () =>
        {
            var registered = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
            var paths = new List<string>(registered.Length);
            var embeddedNames = new List<string>();
            foreach (var p in registered)
            {
                paths.Add(p.resolvedPath);
                if (p.source == UnityEditor.PackageManager.PackageSource.Embedded)
                    embeddedNames.Add(p.name);
            }
            return FindUnregisteredPackageFolders("Packages", paths, embeddedNames);
        };
        internal static Action s_ResolveAction = UnityEditor.PackageManager.Client.Resolve;

        // Whether Unity holds script compilation until play mode exits: play mode is on and the
        // "Script Changes While Playing" preference is "Recompile After Finished Playing".
        internal static Func<bool> s_CompileHeldUntilPlayModeExitsProbe = () =>
            EditorApplication.isPlaying
            && EditorPrefs.GetInt(ScriptChangesWhilePlayingPref, 0) == RecompileAfterFinishedPlaying;

        // Unity's internal ScriptChangesDuringPlayOptions preference and its "Recompile After
        // Finished Playing" value.
        const string ScriptChangesWhilePlayingPref = "ScriptCompilationDuringPlay";
        const int RecompileAfterFinishedPlaying = 1;

        internal static Func<int> s_CodeLoadCountProbe = () => PipelineServerStartup.CodeLoadCount;
        internal static Func<DateTime> s_UtcNow = () => DateTime.UtcNow;

        // Whether assembly reloads were locked (EditorApplication.LockReloadAssemblies) at the last
        // main-thread update. recompile_status runs off the main thread, and the native check only
        // answers on it, so the status reads this sample instead.
        internal static Func<bool> s_ReloadLockedProbe = () => s_ReloadLocked;

        static volatile bool s_ReloadLocked;

        // The main-thread read of the reload lock. Indirected so tests can stand in for the lock,
        // which the test runner itself holds for the whole run.
        internal static Func<bool> s_ReadReloadLocked = CreateReloadLockedReader();

        // Internal in Unity, so read through reflection; an Editor without it counts as unlocked.
        static Func<bool> CreateReloadLockedReader()
        {
            var canReload = typeof(EditorApplication).GetMethod("CanReloadAssemblies",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                null, Type.EmptyTypes, null);
            if (canReload == null || canReload.ReturnType != typeof(bool))
                return () => false;
            var call = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), canReload);
            return () => !call();
        }

        internal static void SampleReloadLock() => s_ReloadLocked = s_ReadReloadLocked();

        /// <summary>
        /// How long after a clean compile <c>recompile_status</c> keeps reporting <c>reloading</c>
        /// when no domain reload follows, as happens when the compile changed no assembly. While
        /// assembly reloads are locked it keeps reporting <c>reloading</c>, since unlocking runs the reload.
        /// </summary>
        internal const double ReloadGraceSeconds = 30;

        // SessionState, so the compile hooks still stamp the id after a package registration reload.
        internal const string CurrentIdKey = "Unity.Pipeline.Recompile.Id";

        static string CurrentId => SessionState.GetString(CurrentIdKey, null);

        // Set while a recompile waits for the compile it asked for, so that compile keeps the
        // recompile's id. Any other compile, such as an automatic one, gets an id of its own.
        internal const string AwaitingCompileKey = "Unity.Pipeline.Recompile.AwaitingCompile";

        static object Operation(string id) =>
            OperationHandle.Create(CommandNames.ScriptRecompileStatus, id, s_CodeLoadCountProbe());

        // A resolve this command started and is waiting on: the folders it should register, and the
        // status found before it, so the refresh after registration can keep a standing failure.
        // A domain reload clears both, but the compile behind that reload writes its own status.
        static string[] s_ResolvingPackages;
        static string s_ResolvingAttempt;
        static RecompileStatusPayload s_StatusBeforeResolve;
        static double s_ResolveDeadline;

        // Client.Resolve() returns nothing and no event reports a failed resolve; the Package
        // Manager only logs this error. The deadline covers a failure whose text differs.
        const string ResolveErrorPrefix = "An error occurred while resolving packages";
        const double ResolveTimeoutSeconds = 60;

        // The last failed attempt: every new folder it tried to register, as "name@package.json
        // write time". A later recompile with the same folders compiles instead of resolving the
        // same broken package again. One resolve covers the whole project, so a good folder fails
        // alongside a broken one; removing or fixing the broken one changes the key and retries
        // them all.
        internal const string FailedResolvesKey = "Unity.Pipeline.Recompile.FailedPackageResolves";

        /// <summary>
        /// The status file's contents, and the result <c>recompile_status</c> returns. Shared by the
        /// writer and both readers; the [JsonProperty] names are the wire field names.
        /// </summary>
        [Serializable]
        internal class RecompileStatusPayload
        {
            [JsonProperty("status")] public string Status;

            /// <summary>The id of the recompile this status belongs to; null before the first one.</summary>
            [JsonProperty("id")] public string Id;

            [JsonProperty("failed")] public bool Failed;
            [JsonProperty("errors")] public string[] Errors;

            /// <summary>
            /// Whether the project currently has editor compile errors, as Unity reports it
            /// natively. Filled when the status is read rather than written: it outlives both the
            /// status file and any domain reload, so it is the authority when the two disagree.
            /// </summary>
            [JsonProperty("compilationFailed")] public bool CompilationFailed;

            /// <summary>The Editor's code load count when the status was written.</summary>
            [JsonProperty("generation")] public int Generation;

            /// <summary>When the status was written, as an ISO 8601 UTC time.</summary>
            [JsonProperty("updatedUtc")] public string UpdatedUtc;
        }

        static RecompileCommand()
        {
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompilationFinished;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            UnityEditor.PackageManager.Events.registeredPackages += OnRegisteredPackages;
            Application.logMessageReceived += OnLogMessage;
            EditorApplication.update += () =>
            {
                CheckResolveDeadline(EditorApplication.timeSinceStartup);
                SampleReloadLock();
            };
        }

        [CliGroupCommand(Group, "Force a script recompile (works while unfocused/minimized). Poll " + CommandNames.ScriptRecompileStatus + " for completion.", MainThreadRequired = true, Tags = new[] { "scripts/compile" }, Effect = CommandEffect.Additive, MayReloadDomain = true)]
        internal static ExitCode Recompile(CommandContext cmd,
            [CliArg("focus", "If true, bring the Editor to the foreground before compiling. Off by default.")] bool focus = false)
        {
            if (s_CompileHeldUntilPlayModeExitsProbe())
            {
                cmd.Log.Error("Unity compiles scripts only after play mode exits, because Preferences > General > Script Changes While Playing is \"Recompile After Finished Playing\". "
                    + $"Exit play mode first ({CommandNames.EditorPlaymodeStop}), then run {CommandNames.ScriptRecompile}.");
                return ExitCode.Failed;
            }

            // Unity compiles only while it is the active application. Optionally bring it to the
            // foreground first; off by default (the server keeps the editor ticking while unfocused,
            // so compilation still proceeds).
            if (focus)
                s_FocusAction();

            // A resolve is already pending: leave it, its deadline and the status found before it
            // alone. Reading the status now would only find the "triggered" that resolve wrote,
            // and dropping the earlier one would lose a standing compile failure.
            if (s_ResolvingPackages != null)
            {
                cmd.Result.Write(new { status = "resolving", operation = Operation(CurrentId) });
                cmd.Log.Info($"Still registering new packages in Packages/ ({string.Join(", ", s_ResolvingPackages)}). Poll {CommandNames.ScriptRecompileStatus} until completed or up_to_date.");
                return ExitCode.Success;
            }

            var previous = ReadStatusOrIdle();
            var id = Guid.NewGuid().ToString("N");
            SessionState.SetString(CurrentIdKey, id);
            SessionState.SetBool(AwaitingCompileKey, true);
            WriteStatus("triggered", false, null);

            var newPackages = s_UnregisteredPackagesProbe();
            var attempt = ResolveAttemptKey(newPackages);
            if (newPackages.Count > 0 && attempt != SessionState.GetString(FailedResolvesKey, string.Empty))
            {
                // Client.Resolve() returns at once. OnRegisteredPackages refreshes when it is done,
                // and the compile hooks take the status from there; OnLogMessage and the deadline
                // report a resolve that fails.
                s_ResolvingPackages = new string[newPackages.Count];
                for (var i = 0; i < newPackages.Count; i++)
                    s_ResolvingPackages[i] = newPackages[i];
                s_ResolvingAttempt = attempt;
                s_StatusBeforeResolve = previous;
                s_ResolveDeadline = EditorApplication.timeSinceStartup + ResolveTimeoutSeconds;
                try
                {
                    s_ResolveAction();
                }
                catch (Exception ex)
                {
                    // Nothing is pending after all: put back the status found before, so a later
                    // recompile is not told to wait on a resolve that never started.
                    ResetPendingResolve();
                    SessionState.EraseBool(AwaitingCompileKey);
                    WriteStatus(previous.Status, previous.Failed, previous.Errors);
                    cmd.Result.Write(new { status = "failed" });
                    cmd.Log.Error($"Could not start a package resolve for {PackageFolders(newPackages)}: {ex.Message}");
                    return ExitCode.Failed;
                }

                cmd.Result.Write(new { status = "resolving", operation = Operation(id) });
                cmd.Log.Info($"Registering new packages in Packages/ ({string.Join(", ", newPackages)}), then compiling. Poll {CommandNames.ScriptRecompileStatus} until completed or up_to_date.");
                return ExitCode.Success;
            }

            var (status, message) = RefreshAndReport(previous);
            if (status == "compiling")
                cmd.Result.Write(new { status, operation = Operation(id) });
            else
                cmd.Result.Write(new { status });
            if (newPackages.Count > 0)
                cmd.Log.Warning($"Not registering {PackageFolders(newPackages)}: the last attempt failed and none of these folders has changed since. Fix or remove the broken one, then run {CommandNames.ScriptRecompile} again.");
            if (status == "failed")
            {
                cmd.Log.Error(message);
                return ExitCode.Failed;
            }

            cmd.Log.Info(message);
            return ExitCode.Success;
        }

        /// <summary>
        /// Package folders directly under <paramref name="packagesDir"/> that hold a package.json
        /// but are not registered: neither among <paramref name="registeredPaths"/> nor named, in
        /// their package.json, like one of the <paramref name="embeddedNames"/>. Hidden folders and
        /// those ending in '~' are skipped, as the Package Manager skips them.
        /// </summary>
        /// <remarks>
        /// The name is the fallback for a registered folder whose path the Package Manager reports
        /// in another form, such as through a symbolic link: taking it for a new folder would make
        /// every recompile wait on a resolve that registers nothing. Only embedded names count, so
        /// a registry package copied into Packages/ to embed it is still resolved.
        /// </remarks>
        internal static IReadOnlyList<string> FindUnregisteredPackageFolders(string packagesDir,
            IEnumerable<string> registeredPaths, IEnumerable<string> embeddedNames = null)
        {
            var found = new List<string>();
            if (!Directory.Exists(packagesDir))
                return found;

            var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in registeredPaths)
            {
                if (!string.IsNullOrEmpty(p))
                    registered.Add(NormalizePath(p));
            }
            var embedded = new HashSet<string>(embeddedNames ?? Array.Empty<string>(), StringComparer.Ordinal);

            foreach (var dir in Directory.GetDirectories(packagesDir))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith(".") || name.EndsWith("~"))
                    continue;
                var manifest = Path.Combine(dir, "package.json");
                if (File.Exists(manifest) && !registered.Contains(NormalizePath(dir)) && !embedded.Contains(ReadPackageName(manifest)))
                    found.Add(name);
            }

            return found;
        }

        static string PackageFolders(IEnumerable<string> names)
        {
            var folders = new List<string>();
            foreach (var name in names)
                folders.Add("Packages/" + name);
            return string.Join(", ", folders);
        }

        static string NormalizePath(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // A malformed package.json has no name, so it stays unregistered and the resolve reports it.
        static string ReadPackageName(string manifestPath)
        {
            try
            {
                return JObject.Parse(File.ReadAllText(manifestPath))["name"]?.ToString() ?? string.Empty;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        static void OnRegisteredPackages(UnityEditor.PackageManager.PackageRegistrationEventArgs _) => OnPackagesRegistered();

        internal static void OnPackagesRegistered()
        {
            // Any registration raises this, not only the resolve this command asked for, such as
            // one the Editor runs when it regains focus. Keep waiting while a pending folder is
            // still unregistered; the deadline and the error log still end the wait.
            if (s_ResolvingPackages != null)
            {
                var stillNew = s_UnregisteredPackagesProbe();
                foreach (var p in s_ResolvingPackages)
                {
                    foreach (var n in stillNew)
                    {
                        if (n == p)
                            return;
                    }
                }
            }

            // Only a recompile that is waiting on a resolve leaves "triggered" behind. Refreshing
            // now imports the new package's scripts; if it holds none, this reports up_to_date
            // instead of leaving pollers on "triggered".
            var status = ReadStatusOrIdle();
            var before = s_StatusBeforeResolve;
            ResetPendingResolve();
            if (status.Status == "triggered")
                RefreshAndReport(before ?? status);
        }

        internal static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error || condition == null)
                return;
            if (s_ResolvingPackages != null && condition.StartsWith(ResolveErrorPrefix, StringComparison.Ordinal))
                FailResolve(condition);
            else if (IsAssemblyDefinitionError(condition))
                FailOnAssemblyDefinitionError(condition);
        }

        const string CyclicAssembliesPrefix = "One or more cyclic dependencies detected between assemblies:";

        // Unity logs these instead of reporting them as compiler messages, and logs them with no
        // compile started or after one that reported no errors, so no compile hook sees them.
        static bool IsAssemblyDefinitionError(string message)
        {
            var trimmed = message.TrimEnd();
            return trimmed.EndsWith(".asmdef)", StringComparison.OrdinalIgnoreCase)
                || trimmed.EndsWith(".asmref)", StringComparison.OrdinalIgnoreCase)
                || message.StartsWith(CyclicAssembliesPrefix, StringComparison.Ordinal);
        }

        static void FailOnAssemblyDefinitionError(string error)
        {
            SessionState.EraseBool(AwaitingCompileKey);
            var status = ReadStatusOrIdle();

            // After the recompile ended, the error comes from a later import, which gets an id of
            // its own as an automatic compile does.
            var inFlight = status.Status == "triggered" || status.Status == "compiling"
                || (status.Status == "reloading" && !ReloadHasEnded(status));
            if (!inFlight && !status.Failed)
                SessionState.SetString(CurrentIdKey, Guid.NewGuid().ToString("N"));

            var errors = status.Failed ? status.Errors : Array.Empty<string>();
            if (Array.IndexOf(errors, error) < 0)
            {
                var appended = new string[errors.Length + 1];
                errors.CopyTo(appended, 0);
                appended[errors.Length] = error;
                errors = appended;
            }
            WriteStatus("completed", true, errors);
        }

        internal static void CheckResolveDeadline(double now)
        {
            if (s_ResolvingPackages != null && now > s_ResolveDeadline && !EditorApplication.isCompiling)
                FailResolve($"The Package Manager did not register them within {ResolveTimeoutSeconds} seconds; read the {CommandNames.ConsoleGet} command's errors.");
        }

        static void FailResolve(string detail)
        {
            var packages = s_ResolvingPackages;
            var before = s_StatusBeforeResolve;
            SessionState.SetString(FailedResolvesKey, s_ResolvingAttempt);
            ResetPendingResolve();
            SessionState.EraseBool(AwaitingCompileKey);

            // Nothing compiled, so compile errors that stood before the resolve still stand.
            var error = $"Could not register {PackageFolders(packages)}. {detail}";
            string[] errors;
            if (before != null && before.Failed)
            {
                errors = new string[before.Errors.Length + 1];
                Array.Copy(before.Errors, errors, before.Errors.Length);
                errors[before.Errors.Length] = error;
            }
            else
            {
                errors = new[] { error };
            }
            WriteStatus("completed", true, errors);
        }

        // Forget a pending resolve once it has ended. Tests call it too, so a stubbed resolve's
        // deadline cannot fire after the test.
        internal static void ResetPendingResolve()
        {
            s_ResolvingPackages = null;
            s_ResolvingAttempt = null;
            s_StatusBeforeResolve = null;
        }

        static string ResolveAttemptKey(IEnumerable<string> folders)
        {
            var sorted = new List<string>(folders);
            sorted.Sort(StringComparer.Ordinal);
            return string.Join("\n", sorted.ConvertAll(f =>
                f + "@" + File.GetLastWriteTimeUtc(Path.Combine("Packages", f, "package.json")).Ticks));
        }

        static (string status, string message) RefreshAndReport(RecompileStatusPayload previous)
        {
            // Trigger asset import + compilation.
            AssetDatabase.Refresh();

            if (EditorApplication.isCompiling)
            {
                // compilationStarted has written "compiling"; a domain reload will follow on success.
                return ("compiling", "Recompilation started. Poll " + CommandNames.ScriptRecompileStatus + " until completed.");
            }

            SessionState.EraseBool(AwaitingCompileKey);

            // Nothing was imported and nothing compiled. That is only "up to date" if the code
            // actually builds: a failed editor compile leaves the errors standing and suppresses the
            // domain reload, so a repeat call with nothing changed lands here with the failure still
            // true. Reporting "up_to_date" would erase it.
            if (s_CompilationFailedProbe())
            {
                if (previous.Failed)
                    WriteStatus(previous.Status, true, previous.Errors);
                else
                    WriteStatus("completed", true, Array.Empty<string>());

                return ("failed", "Scripts still have compile errors; nothing was recompiled. Read them with the " + CommandNames.ConsoleGet + " command.");
            }

            WriteStatus("up_to_date", false, null);
            return ("up_to_date", "No scripts needed recompilation.");
        }

        [CliGroupCommand(Group, "Get the status of the last recompile: idle | triggered | compiling | reloading | completed | up_to_date, or superseded for an id a later compile replaced.", MainThreadRequired = false, Tags = new[] { "scripts/compile" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode RecompileStatus(CommandContext cmd,
            [CliArg("id", "The id a recompile returned. Reports that recompile, or superseded when a later one replaced it.")] string id = null)
        {
            var status = ReadStatusOrIdle();
            if (id != null && status.Id != id)
            {
                cmd.Result.Write(new RecompileStatusPayload { Status = "superseded", Id = id, Errors = Array.Empty<string>() });
                return ExitCode.Success;
            }

            if (status.Status == "reloading" && ReloadHasEnded(status))
                status.Status = "completed";

            var truth = ConsoleLogCapture.GroundTruth;
            var fresh = truth != null
                && (DateTime.UtcNow - truth.SampledUtc).TotalSeconds <= MaxGroundTruthAgeSeconds;

            status.CompilationFailed = fresh && truth.CompilationFailed;

            // Only a status that carries no evidence of its own defers to the native flag. "idle" is
            // what the file reads after an editor launch, since Temp/ is deleted then, and
            // "up_to_date" means nothing compiled — in both cases errors can be standing with
            // nothing in the file to say so.
            //
            // A "completed" status is not overridden: it was written by the compile that just ran and
            // lists exactly what that compile produced. The native flag still reads true for a moment
            // after a fixing compile finishes — it clears with the domain reload that follows — so
            // trusting it there would report a build that has just been fixed as broken.
            var carriesNoEvidence = status.Status == "idle" || status.Status == "up_to_date";
            if (status.CompilationFailed && carriesNoEvidence && !status.Failed)
            {
                status.Status = "completed";
                status.Failed = true;
            }

            cmd.Result.Write(status);
            return ExitCode.Success;
        }

        static void OnCompilationStarted(object _) => StartCompilation();

        internal static void StartCompilation()
        {
            if (SessionState.GetBool(AwaitingCompileKey, false))
                SessionState.EraseBool(AwaitingCompileKey);
            else
                SessionState.SetString(CurrentIdKey, Guid.NewGuid().ToString("N"));
            s_Errors.Clear();
            WriteStatus("compiling", false, null);
        }

        static void OnAssemblyCompilationFinished(string assembly, CompilerMessage[] messages)
        {
            if (messages == null) return;
            foreach (var m in messages)
                if (m.type == CompilerMessageType.Error)
                    s_Errors.Add(m.message);
        }

        static void OnCompilationFinished(object _) => FinishCompilation(s_Errors.ToArray());

        internal static void FinishCompilation(string[] errors)
        {
            // Written before the domain reload, so it persists for pollers after the reload. A clean
            // compile is followed by that reload, so it is "reloading" until a later code load reads
            // the file; a failed compile suppresses the reload and is complete now.
            WriteStatus(errors.Length > 0 ? "completed" : "reloading", errors.Length > 0, errors);
        }

        // "reloading" ends once scripts have loaded again since it was written, or once the grace
        // period passes with no reload and none held back by a reload lock.
        static bool ReloadHasEnded(RecompileStatusPayload status)
        {
            if (s_CodeLoadCountProbe() > status.Generation)
                return true;
            if (s_ReloadLockedProbe())
                return false;
            return !DateTime.TryParse(status.UpdatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var written)
                || (s_UtcNow() - written).TotalSeconds > ReloadGraceSeconds;
        }

        static RecompileStatusPayload ReadStatusOrIdle()
        {
            try
            {
                if (File.Exists(StatusFile))
                {
                    var payload = JsonConvert.DeserializeObject<RecompileStatusPayload>(File.ReadAllText(StatusFile));
                    if (payload != null)
                    {
                        payload.Errors = payload.Errors ?? Array.Empty<string>();
                        return payload;
                    }
                }
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[Recompile] Failed to read status file: {ex.Message}");
            }

            return new RecompileStatusPayload { Status = "idle", Errors = Array.Empty<string>() };
        }

        static void WriteStatus(string status, bool failed, string[] errors)
        {
            try
            {
                var payload = new RecompileStatusPayload
                {
                    Status = status,
                    Id = CurrentId,
                    Failed = failed,
                    Errors = errors ?? Array.Empty<string>(),
                    Generation = s_CodeLoadCountProbe(),
                    UpdatedUtc = s_UtcNow().ToString("o")
                };
                File.WriteAllText(StatusFile, JsonConvert.SerializeObject(payload));
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"[Recompile] Failed to write status file: {ex.Message}");
            }
        }
    }
}
