using System;
using UnityEditor;
using UnityEngine;
using Unity.Pipeline.Models;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Security;
using Unity.Pipeline.Threading;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif
using UnityEditor.Toolbars;
#if !UNITY_6000_3_OR_NEWER
using System.Reflection;
using UnityEngine.UIElements;
#endif

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// Automatically starts Pipeline HTTP server when Unity Editor loads.
    /// Handles startup, domain reload persistence, and cleanup.
    ///
    /// Static owner of the live editor server: a static owner survives domain reloads cleanly
    /// (re-created by [InitializeOnLoad]), whereas a ScriptableObject's lifetime does not track the
    /// server across editor events. <see cref="EditorPipelineConfig"/> holds the optional authored
    /// settings (UserSettings/, never an asset), read here at start.
    /// </summary>
    [InitializeOnLoad]
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class PipelineServerStartup
    {
        /// <summary>
        /// Places Window > Pipeline at the end of the tools group (General 3000 ... XR 3024). Staying
        /// within 10 of XR keeps it out of a section of its own. A submenu takes its lowest child's
        /// priority, so every Pipeline item must stay at or above this.
        /// </summary>
        internal const int MenuPriority = 3030;

        /// <summary>Priority of the test-only Window > Pipeline > Tests items, separated from the server items.</summary>
        internal const int TestsMenuPriority = MenuPriority + 100;

        private static EditorPipelineServer m_Server;

        /// <summary>
        /// The Pipeline protocol transport beside the HTTP server, over the same executor and token
        /// (null when stopped).
        /// </summary>
        private static PipelineProtocolTransport s_ProtocolTransport;

        /// <summary>
        /// SessionState: the port the live server last auto-assigned, which the next start tries first
        /// so a script reload doesn't move it.
        /// </summary>
        private const string LastAutoAssignedPortKey = "Unity.Pipeline.LastAutoAssignedPort";

        /// <summary>SessionState: the <see cref="CodeLoadCount"/> of the last script load.</summary>
        private const string CodeLoadCountKey = "Unity.Pipeline.CodeLoadCount";

        /// <summary>
        /// How many times scripts have loaded in this Editor session: 1 for the first load, plus
        /// one per script reload since; resets when the Editor restarts. Written once per script
        /// load on the main thread, so it is safe to read from any thread.
        /// </summary>
        public static int CodeLoadCount { get; private set; }

        /// <summary>
        /// The live editor pipeline server instance (null when stopped). Exposed so the test guard
        /// can disable its watchdog for a test run and the EditorPipelineConfig inspector can read
        /// live status.
        /// </summary>
        public static EditorPipelineServer Server => m_Server;

        /// <summary>Whether the live server writes each command to the command log.</summary>
        internal static bool LogsCommands => m_Server?.EditorExecutor.LogCommands == true;

        static PipelineServerStartup()
        {
            CodeLoadCount = SessionState.GetInt(CodeLoadCountKey, 0) + 1;
            SessionState.SetInt(CodeLoadCountKey, CodeLoadCount);

            // Seed the compile service's define snapshot while we're guaranteed on the main
            // thread — a background compile fired before any main-thread parse would otherwise
            // run with an empty define set (wrong #if branches). Before the worker-process
            // early-out: costs one editor API call and holds everywhere.
            Compilation.RoslynCompilationService.SnapshotProjectDefines();

            // Don't start server in AssetImportWorker processes
            if (!EditorProcessInfo.IsMainProcess())
                return;
#if !UNITY_6000_3_OR_NEWER
            if (!Application.isBatchMode)
                EditorApplication.update += AttachToolbarToggle;
#endif
            // Setup command discovery using TypeCache for fast Editor performance
            CommandRegistry.SetDiscovery(new TypeCacheCommandDiscovery());

            // isPlayingOrWillChangePlaymode keeps a reload mid-entry from restoring; on a fresh load this
            // also recovers a value left on by an Editor that crashed mid-Play.
            ReconcileRunInBackgroundOnLoad(EditorApplication.isPlayingOrWillChangePlaymode);

            var cfg = EditorPipelineConfig.Load();
            bool autoStart;
            try
            {
                autoStart = cfg?.AutoStart ?? EditorPipelineConfig.DefaultAutoStart;
            }
            finally
            {
                if (cfg != null)
                    UnityEngine.Object.DestroyImmediate(cfg);
            }

            // Start the pipeline server (respecting the authored autoStart if settings exist)
            if (autoStart)
                StartServer();

            // Handle domain reloads and editor shutdown
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.quitting += OnEditorQuitting;
            EditorApplication.wantsToQuit += OnEditorWantsToQuit;

            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            AssemblyReloadEvents.afterAssemblyReload += OnAfterAssemblyReload;
        }

        /// <summary>Start the server if it isn't already running.</summary>
        public static void EnsureServerStarted()
        {
            StartServer();
        }

        /// <summary>
        /// Force a clean restart of the editor pipeline server. Unlike EnsureServerStarted, this
        /// works even when the current server's listener has died but still reports IsRunning
        /// (e.g. after a test disrupted it). Used by tests to revive the live server they disrupted.
        /// </summary>
        public static void RestartServer()
        {
            StopServer();
            StartServer();
        }

        private static bool IsServerRunning => m_Server != null && m_Server.IsRunning;

        [MenuItem("Window/Pipeline/Start Server", priority = MenuPriority)]
        private static void MenuStartServer()
        {
            StartServer();
            if (!IsServerRunning)
                PipelineLog.Warning("Pipeline Server failed to start");
        }

        [MenuItem("Window/Pipeline/Start Server", true, MenuPriority)]
        private static bool MenuStartServerValidate() => !IsServerRunning;

        [MenuItem("Window/Pipeline/Stop Server", priority = MenuPriority + 1)]
        private static void MenuStopServer()
        {
            StopServer();
        }

        [MenuItem("Window/Pipeline/Stop Server", true, MenuPriority + 1)]
        private static bool MenuStopServerValidate() => IsServerRunning;

        private static string ToolbarTooltip => IsServerRunning
            ? $"Pipeline Server running on port {m_Server.Port}. Click to stop it."
            : "Pipeline Server stopped. Click to start it.";

        private static Texture2D ToolbarIcon(bool running) =>
            (Texture2D)EditorGUIUtility.IconContent(running ? "sv_icon_dot3_pix16_gizmo" : "sv_icon_dot6_pix16_gizmo").image;

        private static void ToggleServer(bool on)
        {
            if (on)
                MenuStartServer();
            else
                MenuStopServer();
        }

#if UNITY_6000_3_OR_NEWER
        /// <summary>Main toolbar id of the server toggle, as users find it in the toolbar's element picker.</summary>
        internal const string ToolbarTogglePath = "Pipeline/Server";

        /// <summary>
        /// Main toolbar toggle mirroring Start Server / Stop Server: on while the server runs. Rebuilt by
        /// <see cref="RefreshToolbarToggle"/> whenever the server starts or stops, from any entry point.
        /// </summary>
        [MainToolbarElement(ToolbarTogglePath, defaultDockPosition = MainToolbarDockPosition.Right)]
        private static MainToolbarElement CreateToolbarToggle()
        {
            var running = IsServerRunning;
            return new MainToolbarToggle(new MainToolbarContent("Pipeline Server", ToolbarIcon(running), ToolbarTooltip),
                running, ToggleServer);
        }
#else
        private static EditorToolbarToggle s_ToolbarToggle;

        // Earlier Editors expose toolbar controls, but have no public main toolbar registration API.
        private static void AttachToolbarToggle()
        {
            var toolbarType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.Toolbar");
            var rootField = toolbarType?.GetField("m_Root", BindingFlags.Instance | BindingFlags.NonPublic);
            if (rootField == null)
            {
                EditorApplication.update -= AttachToolbarToggle;
                return;
            }

            foreach (var toolbar in Resources.FindObjectsOfTypeAll(toolbarType))
            {
                var root = rootField.GetValue(toolbar) as VisualElement;
                var zone = root?.Q("ToolbarZoneRightAlign");
                if (zone?.panel == null)
                    continue;

                EditorApplication.update -= AttachToolbarToggle;
                if (s_ToolbarToggle?.panel != null)
                    return;

                var toggle = new EditorToolbarToggle("Pipeline Server", ToolbarIcon(true), ToolbarIcon(false))
                {
                    name = "PipelineServerToggle",
                    style =
                    {
                        alignSelf = Align.Center, flexDirection = FlexDirection.RowReverse, flexShrink = 0,
                        height = 20, paddingRight = 5, marginLeft = 4, marginRight = 4,
                        borderTopLeftRadius = 3, borderTopRightRadius = 3,
                        borderBottomLeftRadius = 3, borderBottomRightRadius = 3
                    }
                };
                toggle.RegisterValueChangedCallback(evt => ToggleServer(evt.newValue));
                toggle.RegisterCallback<DetachFromPanelEvent>(_ => EditorApplication.update += AttachToolbarToggle);
                s_ToolbarToggle = toggle;
                // The zone lays out right-to-left. Keep the flexible scene controls to our left.
                var history = zone.Q("History");
                zone.Insert(history?.parent == zone ? zone.IndexOf(history) + 1 : zone.childCount, toggle);
                UpdateToolbarToggle();
                return;
            }
        }

        private static void UpdateToolbarToggle()
        {
            if (s_ToolbarToggle == null)
                return;
            var running = IsServerRunning;
            s_ToolbarToggle.SetValueWithoutNotify(running);
            s_ToolbarToggle.tooltip = ToolbarTooltip;
            s_ToolbarToggle.style.backgroundColor = running
                ? (Color)new Color32(70, 96, 124, 255) : StyleKeyword.Null;
            s_ToolbarToggle.style.color = running ? Color.white : StyleKeyword.Null;
        }
#endif

        /// <summary>
        /// Rebuild the main toolbar toggle after the server's state changed. Deferred, so a stop during
        /// a domain reload or editor quit never touches the toolbar UI; the toggle is rebuilt anyway
        /// when the reload's static constructor restarts the server.
        /// </summary>
        private static void RefreshToolbarToggle()
        {
#if UNITY_6000_3_OR_NEWER
            EditorApplication.delayCall += () => MainToolbar.Refresh(ToolbarTogglePath);
#else
            EditorApplication.delayCall += UpdateToolbarToggle;
#endif
        }

        [MenuItem("Window/Pipeline/Editor Settings...", priority = MenuPriority + 20)]
        private static void MenuOpenEditorSettings()
        {
            SettingsService.OpenProjectSettings(EditorPipelineSettingsProvider.SettingsPath);
        }

        [MenuItem("Window/Pipeline/Runtime Settings...", priority = MenuPriority + 21)]
        private static void MenuOpenRuntimeSettings()
        {
            SettingsService.OpenProjectSettings(RuntimePipelineSettingsProvider.SettingsPath);
        }


        /// <summary>
        /// HttpEnabled, Port and AutoStart are left out: they apply only at the next start.
        /// </summary>
        internal static void ApplyLiveSettings(EditorPipelineConfig cfg)
        {
            var server = m_Server;
            if (server != null)
            {
                server.WatchdogEnabled = cfg?.WatchdogEnabled ?? EditorPipelineConfig.DefaultWatchdogEnabled;
                server.WatchdogIntervalSeconds = cfg?.WatchdogIntervalSeconds ?? EditorPipelineConfig.DefaultWatchdogIntervalSeconds;
                server.EditorExecutor.LogCommands = cfg?.LogRequestsResponses ?? EditorPipelineConfig.DefaultLogRequestsResponses;
            }
        }

        /// <summary>
        /// Start the Pipeline HTTP server, reading the authored EditorPipelineConfig settings if any
        /// exist (otherwise using defaults).
        /// </summary>
        private static void StartServer()
        {
            if (m_Server != null && m_Server.IsRunning)
                return;

            var cfg = EditorPipelineConfig.Load();
            try
            {
                m_Server = new EditorPipelineServer
                {
                    // Only the settings that cannot change without a restart. Everything that applies
                    // live comes from ApplyLiveSettings below, so the fallbacks for those fields exist
                    // in exactly one place.
                    // A virtual project clone would bind the main Editor's port; it serves only the
                    // Pipeline protocol transport.
                    HttpEnabled = !EditorProcessInfo.IsVirtualProjectClone()
                        && (cfg?.HttpEnabled ?? EditorPipelineConfig.DefaultHttpEnabled),
                    AllowSandboxedBrowserClients = cfg?.AllowBrowserClients ?? EditorPipelineConfig.DefaultAllowBrowserClients,
                    MaxRequestBodyBytes = 32L * 1024 * 1024,
                    PreferredPort = SessionState.GetInt(LastAutoAssignedPortKey, 0)
                };

                // Self-healing watchdog: if the listener dies without a Stop() (an unexpected fault
                // outside a domain reload), the watchdog re-opens it so the dogfood loop doesn't
                // wedge. Must run before Start(), which arms the watchdog.
                ApplyLiveSettings(cfg);

                // Rotate the command log once per Unity session (main thread; SessionState-gated).
                // The append path runs off-thread and can't touch SessionState.
                PipelineTransactionLog.RotateForNewSession();

                m_Server.Start(cfg?.Port ?? EditorPipelineConfig.DefaultPort); // 0 auto-assigns from the 7800-7849 range.
                if (m_Server.PortAutoAssigned)
                    SessionState.SetInt(LastAutoAssignedPortKey, m_Server.Port);
                StartProtocolTransport();
                PipelineLogFile.Write("Pipeline started (HTTP " +
                    (m_Server.HttpEnabled ? "port " + m_Server.Port : "off") + ", protocol transport " +
                    (s_ProtocolTransport != null ? "port " + s_ProtocolTransport.Port : "off") + ")");

                // The domain reload just wiped AutoTickCommand's statics; bring back the user's explicit choice.
                Commands.AutoTickCommand.RestoreFromSession();
            }
            catch (System.Exception ex)
            {
                PipelineLog.Error($"Failed to start Pipeline Server: {ex.Message}");
            }
            finally
            {
                if (cfg != null)
                    UnityEngine.Object.DestroyImmediate(cfg);
            }

            RefreshToolbarToggle();
        }

        /// <summary>
        /// Stop the Pipeline HTTP server.
        /// </summary>
        public static void StopServer()
        {
            StopProtocolTransport();

            if (m_Server != null)
            {
                try
                {
                    m_Server.Stop();
                }
                catch (System.Exception ex)
                {
                    PipelineLog.Warning($"Error stopping Pipeline Server: {ex.Message}");
                }
                finally
                {
                    m_Server = null;
                }

                PipelineLogFile.Write("Pipeline stopped");
            }

            RefreshToolbarToggle();
        }

        /// <summary>
        /// Starts the Pipeline protocol transport on a free loopback port, beside the HTTP server
        /// that just started. A failure leaves the HTTP server running.
        /// </summary>
        private static void StartProtocolTransport()
        {
            // One left from a server this one replaced runs that server's executor.
            StopProtocolTransport();

            try
            {
                var transport = new PipelineProtocolTransport(m_Server.Executor, SecurityTokenManager.GetOrCreateToken);
                transport.Start();
                s_ProtocolTransport = transport;
            }
            catch (System.Exception ex)
            {
                PipelineLog.Warning($"Failed to start the Pipeline protocol transport: {ex.Message}");
            }
        }

        private static void StopProtocolTransport()
        {
            if (s_ProtocolTransport == null)
                return;

            try
            {
                s_ProtocolTransport.Stop();
            }
            catch (System.Exception ex)
            {
                PipelineLog.Warning($"Error stopping the Pipeline protocol transport: {ex.Message}");
            }
            finally
            {
                s_ProtocolTransport = null;
            }
        }

        /// <summary>
        /// Handle play mode state changes.
        /// </summary>
        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                // Play mode entry went ahead, so the check for a refused entry has nothing left to do. Left
                // pending, it can run while Play mode exits and restore a value Unity then loses.
                EditorApplication.delayCall -= EndClientPlaySessionIfPlayModeRefused;
                ReconcileRunInBackground(playing: true);
            }
            else if (state == PlayModeStateChange.EnteredPlayMode)
                ApplyClientRunInBackgroundOnPlayEntry();
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                EndClientPlaySession();
                RestoreCloneRunInBackground();
                ReconcileRunInBackground(playing: false);
            }

            // Server continues running through play mode changes
            // Status endpoint will reflect current play mode via EditorApplication.isPlaying

            // RuntimePipelineDriver.Awake() switches CommandRegistry to reflection-based discovery
            // on every Play Mode entry (a Player has no TypeCache). With Fast Enter Play Mode
            // (domain reload disabled), nothing else runs this static constructor to switch it back
            // on the way out — pre-FEPM, re-entering Edit mode via a domain reload did this for
            // free. Restore TypeCache discovery explicitly here instead of relying on that reload.
            if (state == PlayModeStateChange.EnteredEditMode)
                CommandRegistry.SetDiscovery(new TypeCacheCommandDiscovery());

            // Dynamic command registrations (CommandRegistry.RegisterCommand) are static state with
            // domain-reload lifetime, and a script registering from Awake/OnEnable re-registers on
            // every Play Mode entry. With domain reload disabled nothing resets the registry between
            // sessions, so the second entry would throw "already registered dynamically" and a
            // surviving entry would hold a delegate bound to the previous session's destroyed
            // object. Bracket the session here to clear what it registered; registrations made in
            // Edit Mode are kept, since nothing re-runs to restore them.
            if (state == PlayModeStateChange.ExitingEditMode)
                CommandRegistry.PlayModeSessionStarted();
            else if (state == PlayModeStateChange.EnteredEditMode)
                CommandRegistry.PlayModeSessionEnded();
        }

        /// <summary>SessionState flag: a build or a save put the project's Run In Background value back
        /// and the override has not been re-applied yet (see <see cref="RestoreProjectRunInBackground"/>).</summary>
        internal const string RunInBackgroundTemporarilyRestoredKey = "Unity.Pipeline.RunInBackground.TemporarilyRestored";

        /// <summary>SessionState flag: Run In Background is forced on until the client's Play session ends.</summary>
        internal const string ClientPlaySessionRunInBackgroundKey = "Unity.Pipeline.RunInBackground.ClientPlaySession";

        internal static bool IsClientPlaySessionRunInBackground => SessionState.GetBool(ClientPlaySessionRunInBackgroundKey, false);

        /// <summary>SessionState flag: <c>editor.playmode start_scenario</c> started a client Play session
        /// and its scenario is still launching players, so this Editor isn't in Play mode yet. A domain
        /// reload in that window must keep the session; the scenario watcher clears this flag once Play
        /// mode is on its way or the scenario stops.</summary>
        internal const string ScenarioLaunchPendingKey = "Unity.Pipeline.RunInBackground.ScenarioLaunchPending";

        internal static bool IsScenarioLaunchPending => SessionState.GetBool(ScenarioLaunchPendingKey, false);

        /// <summary>
        /// The reconcile run on every Editor load and domain reload. Outside Play mode, and with no
        /// scenario still launching, a client's Play session flag is stale (the session ended without
        /// the exit event reaching us, e.g. the Editor crashed): drop it before reconciling. While a
        /// scenario launches, treat the session as playing so the reload doesn't restore the project's
        /// value just before the scenario enters Play mode.
        /// </summary>
        internal static void ReconcileRunInBackgroundOnLoad(bool playingOrWillChange)
        {
            var playing = playingOrWillChange || (IsScenarioLaunchPending && IsClientPlaySessionRunInBackground);
            if (!playing)
                EndClientPlaySession();
            ReconcileRunInBackground(playing);
        }

        /// <summary>
        /// Force Run In Background on for the Play session a client is about to start, so the player
        /// loop keeps running while the Editor is unfocused: Unity pauses the player of an unfocused
        /// Editor whose Run In Background is off, and nothing else restarts it. Uses the same recorded
        /// override as <c>editor.playmode set_run_in_background</c>, so the project's value comes back
        /// when Play mode ends and never reaches a build or <c>ProjectSettings.asset</c>.
        /// Call on the main thread before entering Play mode.
        /// </summary>
        /// <returns>Whether this turned Run In Background on; false when it was already on.</returns>
        internal static bool BeginClientPlaySessionRunInBackground()
        {
            SetClientRunInBackgroundRequested(true);
            if (Application.runInBackground)
                return false;

            SessionState.SetBool(ClientPlaySessionRunInBackgroundKey, true);
            ReconcileRunInBackground(playing: true);
            return Application.runInBackground;
        }

        /// <summary>
        /// Undo <see cref="BeginClientPlaySessionRunInBackground"/> when Unity refused to enter Play
        /// mode, so no exit event will. Does nothing once Play mode is on its way.
        /// </summary>
        internal static void EndClientPlaySessionIfPlayModeRefused()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !IsClientRunInBackgroundRequested)
                return;

            var heldOverride = IsClientPlaySessionRunInBackground;
            EndClientPlaySession();
            if (heldOverride)
                ReconcileRunInBackground(playing: false);
        }

        /// <summary>SessionState flag: while set, <see cref="ClientSessionMarkerPath"/> exists so Multiplayer
        /// Play Mode clones apply Run In Background too.</summary>
        internal const string ClientRunInBackgroundRequestedKey = "Unity.Pipeline.RunInBackground.ClientRequested";

        internal static bool IsClientRunInBackgroundRequested => SessionState.GetBool(ClientRunInBackgroundRequestedKey, false);

        /// <summary>SessionState int in a clone: its own Run In Background value before it applied the main
        /// Editor's client session, put back when the clone returns to Edit mode. -1 when unset.</summary>
        internal const string CloneOriginalRunInBackgroundKey = "Unity.Pipeline.RunInBackground.CloneOriginal";

        internal const string ClientSessionMarkerFileName = "client-run-in-background";

        /// <summary>Whether this Editor is a Multiplayer Play Mode clone. A probe so tests can play one.</summary>
        internal static Func<bool> s_IsVirtualProjectCloneProbe = EditorProcessInfo.IsVirtualProjectClone;

        /// <summary>
        /// The main project's marker for a client Play session that asked for Run In Background. Clones
        /// share the main project's settings root (<see cref="EditorPipelineConfig.GetSettingsProjectRoot"/>),
        /// so the main Editor and every clone resolve the same file.
        /// </summary>
        internal static string ClientSessionMarkerPath
        {
            get
            {
                var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
                var settingsRoot = EditorPipelineConfig.GetSettingsProjectRoot(projectRoot, s_IsVirtualProjectCloneProbe());
                return System.IO.Path.Combine(settingsRoot, "Library", "Pipeline", ClientSessionMarkerFileName);
            }
        }

        static void SetClientRunInBackgroundRequested(bool requested)
        {
            if (requested)
                SessionState.SetBool(ClientRunInBackgroundRequestedKey, true);
            else
                SessionState.EraseBool(ClientRunInBackgroundRequestedKey);

            // Only the main Editor owns the marker; a clone ending its own session must not end the main's.
            if (s_IsVirtualProjectCloneProbe())
                return;

            try
            {
                var path = ClientSessionMarkerPath;
                if (requested)
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                    System.IO.File.WriteAllText(path, string.Empty);
                }
                else if (System.IO.File.Exists(path))
                {
                    System.IO.File.Delete(path);
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                PipelineLog.Warning($"could not update {ClientSessionMarkerFileName} for Multiplayer Play Mode clones: {e.Message}");
            }
        }

        /// <summary>
        /// End a client's Play session: drop its flags and the clones' marker. Doesn't touch Run In
        /// Background itself; the callers reconcile when they need to.
        /// </summary>
        internal static void EndClientPlaySession()
        {
            SessionState.EraseBool(ClientPlaySessionRunInBackgroundKey);
            SessionState.EraseBool(ScenarioLaunchPendingKey);
            SetClientRunInBackgroundRequested(false);
        }

        /// <summary>
        /// On Play mode entry, re-apply Run In Background through its setter. Unity pauses the player when
        /// the Editor loses focus, and only the setter un-pauses it, and only when the value changes: an
        /// Editor that enters Play mode without ever having focus (a clone) stays paused even with the
        /// value already on. Applies in the main Editor for its own client session, and in a clone when
        /// the main Editor's marker says a client asked for it; a clone remembers its own value first.
        /// </summary>
        internal static void ApplyClientRunInBackgroundOnPlayEntry()
        {
            if (s_IsVirtualProjectCloneProbe())
            {
                if (!System.IO.File.Exists(ClientSessionMarkerPath))
                    return;
                if (SessionState.GetInt(CloneOriginalRunInBackgroundKey, -1) < 0)
                    SessionState.SetInt(CloneOriginalRunInBackgroundKey, Application.runInBackground ? 1 : 0);
            }
            else if (!IsClientRunInBackgroundRequested || !Application.runInBackground)
            {
                return;
            }

            Application.runInBackground = false;
            Application.runInBackground = true;
        }

        /// <summary>
        /// In a clone, put back the value <see cref="ApplyClientRunInBackgroundOnPlayEntry"/> replaced.
        /// The clone's change was in memory only: Multiplayer Play Mode blocks saves in a clone.
        /// </summary>
        internal static void RestoreCloneRunInBackground()
        {
            var original = SessionState.GetInt(CloneOriginalRunInBackgroundKey, -1);
            if (original < 0)
                return;

            SessionState.EraseInt(CloneOriginalRunInBackgroundKey);
            Application.runInBackground = original == 1;
        }

        /// <summary>
        /// Restores the project's own value without ending the override, flagged so the next reconcile
        /// re-applies it. Returns whether it restored; if the user turned it off, the override ends instead.
        /// </summary>
        internal static bool RestoreProjectRunInBackground()
        {
            // A clone reads the main Editor's override record but doesn't own it (see ReconcileRunInBackground).
            if (s_IsVirtualProjectCloneProbe())
                return false;

            // Already restored by an earlier build or save, with the override still to re-apply.
            if (SessionState.GetBool(RunInBackgroundTemporarilyRestoredKey, false))
                return false;

            var cfg = EditorPipelineConfig.Load();
            if (cfg == null)
                return false;

            try
            {
                if (!cfg.RunInBackgroundOverridden)
                    return false;

                if (!Application.runInBackground)
                {
                    // The override keeps the live value true, so false means the user changed it.
                    AdoptUserRunInBackground(cfg);
                    cfg.Save();
                    return false;
                }

                Application.runInBackground = cfg.RunInBackgroundOriginal;
                SessionState.SetBool(RunInBackgroundTemporarilyRestoredKey, true);
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cfg);
            }
        }

        /// <summary>
        /// Saves only when the override record changed, so it never authors a settings file from nothing.
        /// On load this also recovers from an Editor that crashed mid-Play.
        /// </summary>
        internal static void ReconcileRunInBackground(bool playing)
        {
            var cfg = EditorPipelineConfig.Load() ?? ScriptableObject.CreateInstance<EditorPipelineConfig>();
            try
            {
                if (ReconcileRunInBackground(cfg, playing, out _))
                    cfg.Save();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cfg);
            }
        }

        /// <summary>
        /// Same reconciliation as <see cref="ReconcileRunInBackground(bool)"/>, applied in place to
        /// an already-loaded <paramref name="cfg"/> instance rather than one this method loads and
        /// owns. Used by the settings page (which must keep reconciling against its OWN cached
        /// instance, never a second independently-loaded one, to avoid racing its own
        /// out-of-band-write detection) and by <c>editor.playmode set_run_in_background</c> (which has its own
        /// record field to persist regardless of whether the override state itself changed, so it
        /// saves unconditionally rather than relying on this method's return value).
        ///
        /// Mutates <paramref name="cfg"/> and <see cref="Application.runInBackground"/> in memory
        /// only — never writes to disk; the caller owns persistence.
        /// </summary>
        /// <returns>
        /// Whether the override record (<see cref="EditorPipelineConfig.RunInBackgroundOverridden"/> /
        /// <see cref="EditorPipelineConfig.RunInBackgroundOriginal"/>) changed, i.e. whether the
        /// caller has something worth saving.
        /// </returns>
        internal static bool ReconcileRunInBackground(EditorPipelineConfig cfg, bool playing, out string status)
        {
            // A Multiplayer Play Mode clone uses the main project's settings file, so the override record
            // in it is the main Editor's. The clone's own value differs from it, and reconciling here would
            // read that as the user's change and end the main Editor's override.
            if (s_IsVirtualProjectCloneProbe())
            {
                status = $"Run In Background is {(Application.runInBackground ? "on" : "off")} in this Multiplayer Play Mode clone; the main Editor owns the override";
                return false;
            }

            // While our override is active the live value is always true, so a live false is a change
            // made underneath us. Two causes: a build or a save put the project's value back (the
            // session flag says so; a build may also never get its post-process if it failed or was
            // cancelled), or the user turned it off themselves, in which case the user wins and
            // nothing is re-applied in this pass. The flag is SessionState, so it dies with the
            // Editor: after a restart a leftover false is indistinguishable from the user's choice and
            // is treated as theirs. Quitting puts the project's value back, so an override never
            // outlives its Editor session unless the project's own value is already on.
            bool temporarilyRestored = SessionState.GetBool(RunInBackgroundTemporarilyRestoredKey, false);
            if (temporarilyRestored)
                SessionState.SetBool(RunInBackgroundTemporarilyRestoredKey, false);

            if (cfg.RunInBackgroundOverridden && !Application.runInBackground)
            {
                if (!temporarilyRestored)
                {
                    AdoptUserRunInBackground(cfg);
                    status = "Run In Background is off: it was turned off while the override was active, " +
                        "so that value wins and the override has ended. Run editor.playmode set_run_in_background " +
                        "again to override it.";
                    return true;
                }

                // A build's or a save's doing, not the user's: re-apply, then reconcile as usual.
                Application.runInBackground = true;
            }

            bool desired = cfg.RunInBackgroundCommandOverride ||
                (playing && (cfg.RunInBackgroundInPlayMode || IsClientPlaySessionRunInBackground));
            bool changed = false;

            if (desired && !cfg.RunInBackgroundOverridden)
            {
                cfg.SetRunInBackgroundOverrideRecord(overridden: true, original: Application.runInBackground);
                Application.runInBackground = true;
                changed = true;
            }
            else if (!desired && cfg.RunInBackgroundOverridden)
            {
                Application.runInBackground = cfg.RunInBackgroundOriginal;
                cfg.SetRunInBackgroundOverrideRecord(overridden: false, original: cfg.RunInBackgroundOriginal);
                changed = true;
            }

            status = DescribeRunInBackground(cfg, playing);
            return changed;
        }

        /// <summary>
        /// The user changed Run In Background themselves while the override was active (the live
        /// value is false, which the override never leaves it at): their value becomes the new
        /// original, and both the override and the command override end. Mutates <paramref name="cfg"/>
        /// only; the caller saves.
        /// </summary>
        internal static void AdoptUserRunInBackground(EditorPipelineConfig cfg)
        {
            cfg.SetRunInBackgroundOverrideRecord(overridden: false, original: Application.runInBackground);
            cfg.SetRunInBackgroundCommandOverride(false);
            EndClientPlaySession();
        }

        /// <summary>
        /// Human-readable summary of the current Run In Background state, for
        /// <c>editor.playmode set_run_in_background</c>'s result string.
        /// </summary>
        private static string DescribeRunInBackground(EditorPipelineConfig cfg, bool playing)
        {
            string state = Application.runInBackground ? "on" : "off";

            if (!cfg.RunInBackgroundOverridden)
                return $"Run In Background is {state} (the project's own value; nothing is overriding it)";

            string original = cfg.RunInBackgroundOriginal ? "on" : "off";
            if (!cfg.RunInBackgroundCommandOverride && cfg.RunInBackgroundInPlayMode && playing)
            {
                return $"Run In Background is {state} (overriding the project's value, {original} — " +
                    "the \"Ensure editor runs in background in PlayMode\" setting is still forcing it " +
                    "while in Play mode; builds use the project's value)";
            }

            return $"Run In Background is {state} (overriding the project's value, {original}; " +
                "builds use the project's value)";
        }

        /// <summary>
        /// Handle Editor shutdown.
        /// </summary>
        private static void OnEditorQuitting()
        {
            StopServer(); // Stop() shuts down the server's own dispatcher.

            // Unity saves Player Settings on quit; make it write the project's own value.
            RestoreProjectRunInBackground();
        }

        private static bool OnEditorWantsToQuit()
        {
            // WARNING: we need to fire SessionStop in WantsToQuit. Firing in Quits won't actually send the event.
            PipelineAnalytics.SendSessionStoppedIfStarted();
            return true;
        }

        /// <summary>
        /// Handle before assembly reload (domain reload).
        /// </summary>
        private static void OnBeforeAssemblyReload()
        {
            // Must stop before the new code loads: [InitializeOnLoad] starts the next server then.
            // CoreCLR, unlike a Mono domain unload, closes nothing of the old code, and its listener
            // would keep the port and accept requests no main-thread pump will ever serve.
            // Keep the descriptor first: stopping withdraws the endpoints, which deletes it, and clients
            // would report no Editor until the next domain republishes it.
            PipelineDescriptorPublisher.Release();
            StopServer();
        }

        /// <summary>
        /// Handle after assembly reload (domain reload).
        /// </summary>
        private static void OnAfterAssemblyReload()
        {
            // Server should already be restarted via [InitializeOnLoad]
            // This is mainly for logging/verification
        }
    }
}
