using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Compilation;
using Unity.Pipeline.MethodReload;
using UnityEditor;
using UnityEditor.Networking.PlayerConnection;
using UnityEngine;
using UnityEngine.Networking.PlayerConnection;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Compile a source file's [MethodReload] override(s) in the editor and push the IL to a connected
    /// player over PlayerConnection — the Profiler/Console channel (tunnels over USB, no open port or
    /// token). The player applies it through the IlInterpreter interpreter (IL2CPP-safe: no Assembly.Load,
    /// no Roslyn on device).
    ///
    /// <c>filename</c> may be a single .cs file or a folder: a folder is walked recursively and every
    /// .cs that opts into method reload is compiled and pushed once. For a continuous watch, use the Hot
    /// Reload Interpreter Watch section of the Pipeline settings page, Project Settings > Pipeline > Editor (<see cref="EditorMethodReloadWatcher"/>).
    ///
    /// Requires a Development Build connected to the editor (Build Settings → Autoconnect Profiler,
    /// or attach via the Profiler/Console) with the runtime Pipeline enabled. The command waits for
    /// each target player's ack and fails when a player rejects the push or does not answer.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class PushReloadCommand
    {
        const string Group = "script.methodreload";

        private static bool s_Registered;

        // Pending-ack watchdog. A push that reaches no receiver (e.g. the runtime Pipeline isn't
        // enabled in the player) would otherwise never complete. One entry per expected ack; an ack
        // completes the oldest entry for its player (acks carry no correlation id). A timed-out entry
        // stays queued until its late ack or the player's disconnect, so that ack cannot complete a
        // later push. Editor-session static: a domain reload fails pending entries and drops the ack
        // handler itself.
        private const double AckTimeoutSeconds = 5.0;
        private static readonly List<PendingAck> s_PendingAcks = new List<PendingAck>();
        private static bool s_AckPumpHooked;

        private sealed class PendingAck
        {
            public double Deadline;
            public int PlayerId;
            public string Desc;
            public bool TimedOut;
            public readonly TaskCompletionSource<PushAck> Completion =
                new TaskCompletionSource<PushAck>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        static PushReloadCommand()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Unregister;
        }

        [CliGroupCommand(Group,
            "Compile a file's (or folder's) [MethodReload] method(s) and push the IL to a connected player (IL2CPP-safe) over PlayerConnection, then wait for the player to apply it. Folders are walked recursively and pushed once.",
            MainThreadRequired = true,
            Tags = new[] { "scripts/methodreload" },
            Effect = CommandEffect.Destructive)]
        internal static async Task<ExitCode> ReloadPlayer(CommandContext cmd,
            [CliArg("filename", "Source .cs file or a folder containing [MethodReload] methods (e.g. Assets/pong.cs or Assets/Scripts). A relative path is tried as a folder against the project root, then under Assets/; otherwise as a file under Assets/, then Assets/Scripts/, then against the project root.", Required = true)] string filename,
            [CliArg("player", "Target connected player id; -1 = broadcast to all connected players")] int player = -1)
        {
            if (string.IsNullOrWhiteSpace(filename))
            {
                cmd.Log.Error("filename is required.");
                return ExitCode.InvalidUsage;
            }

            if (!TryResolvePath(filename, out var fullPath, out var isFolder))
            {
                cmd.Log.Error($"Could not locate source file or folder: {filename}");
                return ExitCode.NotFound;
            }

            if (isFolder)
                return await PushFolderOnce(cmd, fullPath, player);

            var (result, summary) = await PushAndWaitAsync(fullPath, player, cmd.CancellationToken);
            if (!result.Pushed)
            {
                cmd.Log.Error(WithDiagnostics(summary, result.Diagnostics));
                return ExitCode.Failed;
            }

            cmd.Log.Info(summary);
            cmd.Result.Write(result);
            return ExitCode.Success;
        }

        /// <summary>Compile and push every reloadable .cs under a folder once, writing one record per
        /// file. Files that don't opt into method reload are skipped (not errors).</summary>
        private static async Task<ExitCode> PushFolderOnce(CommandContext cmd, string folder, int player)
        {
            List<string> files;
            try
            {
                files = ReloadableFilesUnder(folder);
            }
            catch (Exception ex)
            {
                cmd.Log.Error($"Could not enumerate {folder}: {ex.Message}");
                return ExitCode.Failed;
            }

            if (files.Count == 0)
            {
                cmd.Log.Error($"No .cs files mentioning [MethodReload] found under {folder}");
                return ExitCode.NotFound;
            }

            var pushed = new List<string>();
            var failed = 0;
            foreach (var f in files)
            {
                cmd.CancellationToken.ThrowIfCancellationRequested();
                var (result, _) = await PushAndWaitAsync(f, player, cmd.CancellationToken);
                if (result.Pushed)
                    pushed.Add(result.File);
                else
                    failed++;
                cmd.Result.WriteRecord(result);
            }

            cmd.Log.Info($"Pushed {pushed.Count}/{files.Count} file(s) from {DisplayName(folder)}" +
                (pushed.Count > 0 ? $": {string.Join(", ", pushed)}" : ""));
            if (failed == 0)
                return ExitCode.Success;

            cmd.Log.Error($"{failed} of {files.Count} file(s) from {DisplayName(folder)} failed to push; see each record's error.");
            return ExitCode.Failed;
        }

        /// <summary>Compile and push one file, then wait for every target player's ack; the record
        /// <c>reload_player</c> reports for it.</summary>
        private static async Task<(PushReloadFileResult result, string summary)> PushAndWaitAsync(
            string fullPath, int player, CancellationToken cancellationToken)
        {
            var acks = new List<Task<PushAck>>();
            var ok = DoCompileAndSend(fullPath, player, out var summary, out var diagnostics, acks: acks);
            if (ok && acks.Count > 0)
            {
                await Task.WhenAny(Task.WhenAll(acks), Task.Delay(Timeout.Infinite, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                var messages = new List<string>(acks.Count);
                var notApplied = new List<string>();
                foreach (var a in acks)
                {
                    messages.Add(a.Result.Message);
                    if (!a.Result.Applied)
                        notApplied.Add(a.Result.Message);
                }
                ok = notApplied.Count == 0;
                summary += ok
                    ? "; " + string.Join("; ", messages)
                    : "; not applied: " + string.Join("; ", notApplied);
            }
            var result = new PushReloadFileResult
            {
                File = Path.GetFileName(fullPath),
                Pushed = ok,
                Error = ok ? null : summary,
                Diagnostics = diagnostics
            };
            return (result, summary);
        }

        private static string WithDiagnostics(string message, List<string> diagnostics) =>
            diagnostics != null && diagnostics.Count > 0 ? message + ":\n- " + string.Join("\n- ", diagnostics) : message;

        /// <summary>Watcher-save push: like <see cref="ReloadPlayer"/> for a single file, but diffed
        /// against the watch-start <see cref="MethodReloadBaseline"/> — methods still matching it are
        /// left running compiled on the device, and a fully up-to-date file skips the compile and
        /// send entirely. The explicit CLI command stays unfiltered as the escape hatch when the
        /// connected player was NOT built from the watched sources (the baseline can't see a
        /// device's build state).</summary>
        internal static void PushChanged(string fullPath, int player)
        {
            DoCompileAndSend(fullPath, player, out _, out _, useBaseline: true, logToConsole: true);
        }

        /// <summary>Re-push the watched file's/folder's method-reload overrides to one player, compiled
        /// from current source. Called by <see cref="EditorMethodReloadWatcher"/> when a player
        /// (re)connects while a Player-target watch is active: a restarted player boots the original
        /// AOT code, so everything pushed during its previous run is gone until re-pushed.</summary>
        internal static void RepushAll(string fullPath, bool isFolder, int player)
        {
            if (!isFolder)
            {
                DoCompileAndSend(fullPath, player, out _, out _, useBaseline: true, logToConsole: true); // logs success and failure itself
                return;
            }

            List<string> files;
            try
            {
                files = ReloadableFilesUnder(fullPath);
            }
            catch (Exception ex)
            {
                PipelineLog.Error($"[PushReload] Re-push to player {player} failed — could not enumerate {fullPath}: {ex.Message}");
                return;
            }

            int pushed = 0;
            foreach (var f in files)
                if (DoCompileAndSend(f, player, out _, out _, useBaseline: true, logToConsole: true))
                    pushed++;
            PipelineLog.Info($"[PushReload] Re-pushed {pushed}/{files.Count} reloadable file(s) to player {player}.");
        }

        /// <summary>Preprocessor symbols the target player's copy of this file was compiled with:
        /// the defines of the player-variant assembly that owns the file, falling back to any
        /// player assembly's defines, then null (= editor defines downstream) if the compilation
        /// pipeline can't answer. Cheap relative to the compile that follows.</summary>
        internal static string[] PlayerDefinesFor(string fullPath)
        {
            try
            {
                var assemblies = new List<(string[] sources, string[] defines)>();
#if PIPELINE_HAS_GET_PROJECTS
                foreach (var p in UnityEditor.Compilation.CompilationPipeline
                    .GetProjects(UnityEditor.Compilation.ProjectTarget.PlayerWithTestAssemblies))
                    assemblies.Add((p.sourceFileRelativePaths, p.defines));
#else
                foreach (var p in UnityEditor.Compilation.CompilationPipeline
                    .GetAssemblies(UnityEditor.Compilation.AssembliesType.Player))
                    assemblies.Add((p.sourceFiles, p.defines));
#endif
                var norm = Path.GetFullPath(fullPath).Replace('\\', '/');
                foreach (var a in assemblies)
                    foreach (var f in a.sources)
                        if (Path.GetFullPath(f).Replace('\\', '/')
                            .Equals(norm, StringComparison.OrdinalIgnoreCase))
                            return a.defines;
                return assemblies.Count > 0 ? assemblies[0].defines : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Compile the file's overrides and send them to the target player(s). Never throws.</summary>
        /// <param name="logToConsole">Whether to also report the outcome in the Console: true for the
        /// method-reload watcher, which discards the return value, so the Console is its only feedback;
        /// false for a command, whose reply carries it.</param>
        /// <param name="acks">Receives one ack per player the file was sent or deferred to.</param>
        private static bool DoCompileAndSend(string fullPath, int player, out string summary, out List<string> diagnostics,
            bool useBaseline = false, bool logToConsole = false, List<Task<PushAck>> acks = null)
        {
            diagnostics = null;
            try
            {
                EnsureRegistered();

                // Compile with the PLAYER's preprocessor symbols, not the editor's: the pushed body
                // must resolve #if UNITY_EDITOR / platform regions the way the player's own
                // assemblies did, or the override diverges from the code it replaces.
                var playerDefines = PlayerDefinesFor(fullPath);
                // Methods already overridden on a device must reload even when they match the
                // baseline again: there is no remote unregister, so the only way to clear a stale
                // override is to replace it with one compiled from the (reverted) source.
                var mustReload = useBaseline ? GetPushedMethods(fullPath) : null;

                // Up-to-date pre-check BEFORE the pending notice: announcing a compile and then
                // sending nothing would leave the device overlay stuck on "compiling…".
                if (useBaseline && FileIsUpToDate(fullPath, playerDefines, mustReload))
                {
                    summary = "up to date — every [MethodReload] method matches the watch-start baseline; nothing pushed";
                    if (logToConsole)
                        PipelineLog.Info($"[PushReload] {Path.GetFileName(fullPath)}: {summary}");
                    return true;
                }

                // Compilation happens here in the editor — announce it so the player's status overlay
                // can show "compiling…" during the gap before the payload (or failure notice) arrives.
                TrySendNotice(PipelineMethodReloadConnect.ReloadPendingMsg, Path.GetFileName(fullPath), player);

                var compiled = InPlaceReloadProcessor.CompileOverrideForPush(fullPath, playerDefines,
                    useBaseline ? mustReload : null, useBaseline);
                diagnostics = compiled.Diagnostics;

                // The pre-check should have caught this; a save landing between the two reads can
                // still get here. Nothing to push either way.
                if (compiled.AllUpToDate)
                {
                    summary = "up to date — every [MethodReload] method matches the watch-start baseline; nothing pushed";
                    if (logToConsole)
                        PipelineLog.Info($"[PushReload] {Path.GetFileName(fullPath)}: {summary}");
                    return true;
                }
                if (!compiled.Success)
                {
                    summary = "compile failed: " + (compiled.Error ?? "unknown");
                    var details = diagnostics != null && diagnostics.Count > 0
                        ? ":\n- " + string.Join("\n- ", diagnostics)
                        : "";
                    if (logToConsole)
                        PipelineLog.Error($"[PushReload] {Path.GetFileName(fullPath)}: {summary}{details}");
                    TrySendNotice(PipelineMethodReloadConnect.ReloadFailedMsg,
                        $"{Path.GetFileName(fullPath)}: {summary}{(logToConsole ? " (details in the editor console)" : "")}", player);
                    return false;
                }

                // Run the same interpreter load pass the player runs on receipt, so binding gaps come
                // back in THIS response — the player's async ack carries only a warning count (the
                // member list goes to the device log). Never blocks the push: an unbound member is a
                // stub that throws only if executed.
                var unbound = InterpreterMethodReloadExecutor.ValidateBindingSurface(
                    compiled.IlBytes, compiled.TypeName, compiled.MethodNames, out var validationNote);
                if (unbound.Count > 0)
                {
                    diagnostics ??= new List<string>();
                    foreach (var member in unbound)
                        diagnostics.Add($"binding: host member '{member}' is not registered and will " +
                            "throw if the reloaded code reaches it");
                    if (logToConsole)
                        PipelineLog.Warning($"[PushReload] {Path.GetFileName(fullPath)}: {unbound.Count} host " +
                            $"member(s) referenced by the override are not in the interpreter binding and will " +
                            $"throw if reached: {string.Join(", ", unbound)}. Types outside the standard " +
                            "surface and demand-time auto-bind are not callable from pushed overrides; BCL " +
                            "members outside the standard surface need an explicit AllowBcl shim.");
                }
                if (validationNote != null)
                    if (logToConsole)
                        PipelineLog.Warning($"[PushReload] {Path.GetFileName(fullPath)}: binding validation note: {validationNote}");

                var players = EditorConnection.instance.ConnectedPlayers;
                if (players == null || players.Count == 0)
                {
                    summary = "no player connected (run a Development Build with Autoconnect Profiler)";
                    if (logToConsole)
                        PipelineLog.Warning($"[PushReload] {Path.GetFileName(fullPath)}: {summary}");
                    return false;
                }

                var payload = PipelineMethodReloadConnect.Encode(compiled.TypeName, compiled.MethodNames, compiled.IlBytes);
                var desc = $"{compiled.TypeName} ({Path.GetFileName(fullPath)})";

                // Every player gets its own signed envelope (session nonces differ), so "broadcast"
                // is a per-player loop rather than one connection-wide Send. PushSigner tracks the
                // expected ack per actual send, so no TrackExpectedAcks call here.
                int sent = 0, deferred = 0, failedSends = 0, matched = 0;
                foreach (var target in players)
                {
                    if (player >= 0 && target.playerId != player) continue;
                    matched++;
                    var status = PushSigner.PushOrDefer(target.playerId, payload, desc, out var ack);
                    acks?.Add(ack);
                    switch (status)
                    {
                        case PushSendStatus.Sent: sent++; break;
                        case PushSendStatus.Deferred: deferred++; break;
                        default: failedSends++; break;
                    }
                }

                if (matched == 0)
                {
                    summary = $"player {player} is not connected";
                    if (logToConsole)
                        PipelineLog.Warning($"[PushReload] {Path.GetFileName(fullPath)}: {summary}");
                    return false;
                }

                // A device can't unregister an override, so record every method sent or deferred — a
                // later baseline-filtered push must re-include it or a reverted edit would strand the
                // device on the stale override.
                RecordPushedMethods(fullPath, compiled.MethodNames);

                summary = $"pushed {compiled.TypeName} ({compiled.MethodNames.Count} method(s), {compiled.IlBytes.Length} B) " +
                          $"signed to {sent} player(s)" +
                          (deferred > 0 ? $"; {deferred} deferred awaiting player handshake" : "") +
                          (failedSends > 0 ? $"; {failedSends} failed (see console)" : "") +
                          (compiled.UpToDateMethods.Count > 0 ? $"; {compiled.UpToDateMethods.Count} method(s) up to date, left compiled" : "") +
                          (unbound.Count > 0 ? $"; {unbound.Count} binding warning(s) — see diagnostics" : "") +
                          (logToConsole ? " (ack async)" : "");
                if (logToConsole)
                    PipelineLog.Info($"[PushReload] {summary}");
                return failedSends == 0;
            }
            catch (Exception ex)
            {
                summary = $"push error: {ex.Message}";
                if (logToConsole)
                    PipelineLog.Error($"[PushReload] {Path.GetFileName(fullPath)}: {summary}");
                TrySendNotice(PipelineMethodReloadConnect.ReloadFailedMsg,
                    $"{Path.GetFileName(fullPath)}: {summary}", player);
                return false;
            }
        }

        /// <summary>Best-effort overlay notice to the target player(s); a notice failing must never
        /// fail the push itself.</summary>
        private static void TrySendNotice(Guid msg, string text, int player)
        {
            try
            {
                var payload = PipelineMethodReloadConnect.EncodeText(text);
                if (player >= 0)
                    EditorConnection.instance.Send(msg, payload, player);
                else
                    EditorConnection.instance.Send(msg, payload);
            }
            catch { /* overlay notices are cosmetic */ }
        }

        private static void EnsureRegistered()
        {
            EditorConnection.instance.Initialize();
            if (s_Registered) return;
            EditorConnection.instance.Register(PipelineMethodReloadConnect.ResultMsg, OnResult);
            EditorConnection.instance.RegisterDisconnection(OnPlayerDisconnected);
            s_Registered = true;
        }

        internal static void Unregister()
        {
            foreach (var pending in s_PendingAcks)
                pending.Completion.TrySetResult(new PushAck(false,
                    $"{pending.Desc}: the Editor reloaded its domain before the player's ack arrived"));
            s_PendingAcks.Clear();
            if (s_AckPumpHooked)
            {
                EditorApplication.update -= PumpPendingAcks;
                s_AckPumpHooked = false;
            }
            if (!s_Registered) return;
            try
            {
                EditorConnection.instance.Unregister(PipelineMethodReloadConnect.ResultMsg, OnResult);
                EditorConnection.instance.UnregisterDisconnection(OnPlayerDisconnected);
            }
            catch { /* connection may already be gone during teardown */ }
            s_Registered = false;
        }

        // EditorConnection callbacks are dispatched on the main thread, same as the update pump —
        // no locking needed around s_PendingAcks.
        internal static void OnResult(MessageEventArgs args)
        {
            var index = s_PendingAcks.FindIndex(p => p.PlayerId == args.playerId);
            var pending = index >= 0 ? s_PendingAcks[index] : null;
            if (pending != null)
                s_PendingAcks.RemoveAt(index);
            if (PipelineMethodReloadConnect.TryDecodeResult(args.data, out var ok, out var message))
            {
                pending?.Completion.TrySetResult(new PushAck(ok, $"player {args.playerId}: {message}"));
                // A pre-signing player build cannot parse a signed envelope and acks it as malformed
                // — name the actual fix instead of leaving a mystery.
                var hint = !ok && message != null && message.Contains("malformed method-reload push")
                    ? " (if this player build predates push signing, rebuild it with the current com.unity.pipeline package)"
                    : "";
                var ack = $"[PushReload] Player ack: {(ok ? "OK" : "FAILED")} — {message}{hint}";
                if (ok)
                    PipelineLog.Info(ack);
                else
                    PipelineLog.Warning(ack);
            }
            else
            {
                PipelineLog.Warning("[PushReload] Received a player ack that could not be decoded.");
                pending?.Completion.TrySetResult(new PushAck(false, $"player {args.playerId}: undecodable ack"));
            }
        }

        internal static void OnPlayerDisconnected(int playerId)
        {
            s_PendingAcks.RemoveAll(p => p.TimedOut && p.PlayerId == playerId);
        }

        /// <summary>Expects the ack for a push <see cref="PushSigner"/> just sent to one player; the task
        /// completes with that ack, or fails when none arrives in time.</summary>
        internal static Task<PushAck> TrackAck(int playerId, string desc)
        {
            EnsureRegistered();
            var pending = new PendingAck
            {
                Deadline = EditorApplication.timeSinceStartup + AckTimeoutSeconds,
                PlayerId = playerId,
                Desc = desc,
            };
            s_PendingAcks.Add(pending);
            if (!s_AckPumpHooked)
            {
                EditorApplication.update += PumpPendingAcks;
                s_AckPumpHooked = true;
            }
            return pending.Completion.Task;
        }

        private static void PumpPendingAcks() => ExpirePendingAcks(EditorApplication.timeSinceStartup);

        internal static void ExpirePendingAcks(double now)
        {
            for (int i = s_PendingAcks.Count - 1; i >= 0; i--)
            {
                var pending = s_PendingAcks[i];
                if (pending.TimedOut || now < pending.Deadline) continue;
                var message = $"No player ack for {pending.Desc} within {AckTimeoutSeconds:0}s — " +
                    "is the player still connected, and does it have the runtime Pipeline enabled?";
                PipelineLog.Warning("[PushReload] " + message);
                pending.Completion.TrySetResult(new PushAck(false, message));
                pending.TimedOut = true;
            }
            if (s_PendingAcks.TrueForAll(p => p.TimedOut))
            {
                EditorApplication.update -= PumpPendingAcks;
                s_AckPumpHooked = false;
            }
        }

        /// <summary>Resolve <paramref name="input"/> to an existing folder or .cs file. Folders are checked
        /// first (so a bare directory name isn't turned into "&lt;dir&gt;.cs"); files get a .cs suffix if missing.</summary>
        private static bool TryResolvePath(string input, out string fullPath, out bool isFolder)
        {
            fullPath = null;
            isFolder = false;

            foreach (var d in new[] { input, Path.Combine("Assets", input) })
            {
                if (Directory.Exists(d))
                {
                    fullPath = Path.GetFullPath(d);
                    isFolder = true;
                    return true;
                }
            }

            var file = input.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? input : input + ".cs";
            fullPath = ResolveSourceFilePath(file);
            return fullPath != null;
        }

        private static string ResolveSourceFilePath(string filename)
        {
            if (Path.IsPathRooted(filename) && File.Exists(filename))
                return filename;
            foreach (var p in new[] { Path.Combine("Assets", filename), Path.Combine("Assets", "Scripts", filename), filename })
                if (File.Exists(p))
                    return Path.GetFullPath(p);
            return null;
        }

        /// <summary>Every [MethodReload] method in the file still matches the watch-start baseline
        /// (player defines) and none of them was ever pushed. Read failure = not up to date.</summary>
        private static bool FileIsUpToDate(string fullPath, string[] playerDefines, HashSet<string> mustReload)
        {
            try
            {
                var source = File.ReadAllText(fullPath);
                return MethodReloadBaseline.IsFileUpToDate(fullPath, source, playerDefines, mustReload);
            }
            catch
            {
                return false;
            }
        }

        // Method names pushed to any player this editor session, per file. A device can't
        // unregister an override, so once a method is pushed, every later baseline-filtered push
        // must include it again — otherwise reverting an edit would strand the device on the stale
        // override while the editor reports "up to date". SessionState-backed so the play-mode
        // domain reload doesn't forget what connected devices still hold.
        private const string SkPushedMethods = "Pipeline.PushReload.PushedMethods";

        private static HashSet<string> GetPushedMethods(string fullPath)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var raw = SessionState.GetString(SkPushedMethods, "");
            if (string.IsNullOrEmpty(raw)) return set;
            var key = Path.GetFullPath(fullPath);
            foreach (var line in raw.Split('\n'))
            {
                int sep = line.IndexOf('\u001f');
                if (sep <= 0 || !string.Equals(line.Substring(0, sep), key, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var m in line.Substring(sep + 1).Split(';'))
                    if (m.Length > 0)
                        set.Add(m);
            }
            return set;
        }

        private static void RecordPushedMethods(string fullPath, List<string> methods)
        {
            if (methods == null || methods.Count == 0) return;
            var set = GetPushedMethods(fullPath);
            int before = set.Count;
            foreach (var m in methods)
                set.Add(m);
            if (set.Count == before) return;

            var key = Path.GetFullPath(fullPath);
            var lines = new List<string>();
            var raw = SessionState.GetString(SkPushedMethods, "");
            if (!string.IsNullOrEmpty(raw))
                foreach (var line in raw.Split('\n'))
                {
                    int sep = line.IndexOf('\u001f');
                    if (sep > 0 && !string.Equals(line.Substring(0, sep), key, StringComparison.OrdinalIgnoreCase))
                        lines.Add(line);
                }
            lines.Add(key + '\u001f' + string.Join(";", set));
            SessionState.SetString(SkPushedMethods, string.Join("\n", lines));
        }

        private static List<string> ReloadableFilesUnder(string folder)
        {
            var files = new List<string>();
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                if (FileMentionsMethodReload(file))
                    files.Add(file);
            }
            return files;
        }

        // Cheap opt-in filter shared with EditorMethodReloadWatcher: a file that never mentions
        // "MethodReload" cannot carry the attribute, so folder scans skip it without compiling.
        internal static bool FileMentionsMethodReload(string path)
        {
            try { return File.ReadAllText(path).Contains("MethodReload"); }
            catch { return false; }
        }

        private static string DisplayName(string path) =>
            string.IsNullOrEmpty(path) ? "?" : Path.GetFileName(path.TrimEnd('/', '\\'));
    }

    /// <summary>A file <c>script.methodreload reload_player</c> compiled and pushed, or failed to.</summary>
    sealed class PushReloadFileResult
    {
        [JsonProperty("file")]
        public string File { get; set; }

        [JsonProperty("pushed")]
        public bool Pushed { get; set; }

        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public string Error { get; set; }

        [JsonProperty("diagnostics", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> Diagnostics { get; set; }
    }
}
