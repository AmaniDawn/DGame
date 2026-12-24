using System.IO;
#if UNITY_6000_0_OR_NEWER
using Unity.Pipeline.Editor.Previews;
using UnityEditor.Build.Profile;
#endif
using UnityEditor;
using UnityEngine;

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// Custom inspector for <see cref="EditorPipelineConfig"/>: shows live server status (accurate
    /// running check + actual port, read from the static owner) and offers Start/Stop/Restart
    /// buttons, alongside the editable configuration. Watchdog edits are pushed to a running server
    /// immediately; port/autoStart apply on the next start.
    ///
    /// Never reached by clicking an asset in the Project window (the config is never a saved asset)
    /// — hosted directly by <see cref="EditorPipelineSettingsProvider"/>'s Project Settings page
    /// instead, via Editor.CreateEditor, which works fine on an in-memory instance. That page owns
    /// persisting the edits; this inspector only pushes them to the live server.
    /// </summary>
    [CustomEditor(typeof(EditorPipelineConfig))]
    class EditorPipelineConfigEditor : UnityEditor.Editor
    {
        // Repaint() from inside OnInspectorGUI re-triggers OnInspectorGUI on the next editor tick, so
        // a running server redrew this IMGUI-heavy inspector every frame (several ms) while merely
        // visible. Repaint from EditorApplication.update at a low rate instead.
        private const double StatusRepaintInterval = 0.25;
        private double m_NextStatusRepaint;

        internal const string HttpEnabledLabel = "Enable";
        internal const string LogCommandsLabel = "Log commands";
        internal const string RunInBackgroundLabel = "Ensure editor runs in background in PlayMode";
        internal const string RepushOnConnectLabel = "Re-push On Connect";
        internal const string PreviewBuildProfileLabel = "Preview Build Profile";

        // EditorGUI's indent per indentLevel, which it doesn't expose.
        private const float IndentPerLevel = 15f;

        private void OnEnable()
        {
            EditorApplication.update += ThrottledStatusRepaint;
        }

        private void OnDisable()
        {
            EditorApplication.update -= ThrottledStatusRepaint;
        }

        private void ThrottledStatusRepaint()
        {
            var config = target as EditorPipelineConfig;
            if (config == null || !(config.IsServerRunning || EditorMethodReloadWatcher.IsWatching))
                return;

            double now = EditorApplication.timeSinceStartup;
            if (now < m_NextStatusRepaint)
                return;
            m_NextStatusRepaint = now + StatusRepaintInterval;
            Repaint();
        }

        /// <summary>Draw the default inspector plus live server status and Start/Stop/Restart controls.</summary>
        public override void OnInspectorGUI()
        {
            var config = (EditorPipelineConfig)target;

            var previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = LabelWidth(serializedObject, EditorStyles.label);

            EditorGUI.BeginChangeCheck();
            DrawConfigFields();
            if (EditorGUI.EndChangeCheck())
            {
                // The watchdog and command logging apply without a
                // restart. One shared helper owns that mapping, so this path and the settings page's
                // external-change reload cannot drift apart.
                PipelineServerStartup.ApplyLiveSettings(config);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.Toggle("Running", config.IsServerRunning);
                EditorGUILayout.IntField("Actual Port", config.ActualPort);
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(config.IsServerRunning))
                {
                    if (GUILayout.Button("Start"))
                        config.StartServer();
                }
                using (new EditorGUI.DisabledScope(!config.IsServerRunning))
                {
                    if (GUILayout.Button("Stop"))
                        config.StopServer();
                }
                if (GUILayout.Button("Restart"))
                    config.RestartServer();
            }

            DrawMethodReloadWatchSection();
#if UNITY_6000_0_OR_NEWER
            DrawScenePreviewSection();
#endif
            // Live status is kept current by ThrottledStatusRepaint — never Repaint() from here.

            EditorGUIUtility.labelWidth = previousLabelWidth;
        }

        /// <summary>
        /// The width of the label column on this page: wide enough for its longest field label.
        /// The Project Settings window's default column is fixed and doesn't grow with the window,
        /// so a longer label would be clipped.
        /// </summary>
        /// <param name="serializedConfig">The config this page draws.</param>
        /// <param name="labelStyle">The style the labels are drawn with. A parameter because
        /// EditorStyles is null outside a GUI pass after a domain reload.</param>
        /// <returns>The label width, in points.</returns>
        internal static float LabelWidth(SerializedObject serializedConfig, GUIStyle labelStyle)
        {
            var widest = 0f;
            void Fit(string label, float indent) =>
                widest = Mathf.Max(widest, indent + labelStyle.CalcSize(new GUIContent(label)).x);

            var property = serializedConfig.GetIterator();
            bool enterChildren = true;
            while (property.NextVisible(enterChildren))
            {
                enterChildren = false;
                Fit(property.displayName,
                    System.Array.IndexOf(HttpServiceFields, property.propertyPath) >= 0 ? IndentPerLevel : 0f);
            }

            Fit(HttpEnabledLabel, IndentPerLevel);
            Fit(LogCommandsLabel, 0f);
            Fit(RunInBackgroundLabel, 0f);
            Fit(RepushOnConnectLabel, 0f);
            Fit(PreviewBuildProfileLabel, 0f);

            // Keeps the field off the last character.
            return widest + 8f;
        }

        /// <summary>
        /// Draw every visible serialized field, the way DrawDefaultInspector would — so a field
        /// added later shows up without touching this method — minus the disabled "Script" row,
        /// which suits an asset inspector but is noise on a Project Settings page.
        /// </summary>
        private void DrawConfigFields()
        {
            serializedObject.Update();

            DrawHttpServiceSection();

            var property = serializedObject.GetIterator();
            bool enterChildren = true;
            while (property.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (property.propertyPath == "m_Script" || property.propertyPath == "m_RunInBackgroundInPlayMode"
                    || property.propertyPath == "m_LogRequestsResponses"
                    || System.Array.IndexOf(HttpServiceFields, property.propertyPath) >= 0)
                    continue;
                EditorGUILayout.PropertyField(property, true);
            }

            var logCommands = serializedObject.FindProperty("m_LogRequestsResponses");
            EditorGUILayout.PropertyField(logCommands, new GUIContent(LogCommandsLabel, logCommands.tooltip));

            // Drawn explicitly, with its own GUIContent, rather than left to the loop above: the
            // field's name would nicify to "Run In Background In Play Mode", but the reviewed
            // setting name is "Ensure editor runs in background in PlayMode" — [InspectorName] only
            // retitles enum values, not fields (same reason m_MethodReloadRepushOnConnect is
            // hidden and drawn with its own GUIContent instead of the generic loop above).
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("m_RunInBackgroundInPlayMode"),
                new GUIContent(RunInBackgroundLabel,
                    "Forces the project's Run In Background Player Setting on while the Editor is " +
                    "in Play mode, and restores it once back in Edit mode. A build always uses the " +
                    "project's own value — this setting never changes what ships."));

            // WithoutUndo on purpose: only the settings page's in-memory instance reaches here, and
            // Unity files an undo record for a non-persistent object under the active scene.
            serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// The "HTTP Service" foldout: whether the HTTP API is served, plus every setting that only
        /// affects it. Fold state is per session, like Unity's own Project Settings foldouts.
        /// </summary>
        private void DrawHttpServiceSection()
        {
            bool expanded = EditorGUILayout.Foldout(SessionState.GetBool(HttpServiceFoldoutKey, true),
                "HTTP Service", toggleOnLabelClick: true);
            SessionState.SetBool(HttpServiceFoldoutKey, expanded);
            if (!expanded)
                return;

            using (new EditorGUI.IndentLevelScope())
            {
                var enabled = serializedObject.FindProperty("m_HttpEnabled");
                EditorGUILayout.PropertyField(enabled, new GUIContent(HttpEnabledLabel, enabled.tooltip));
                using (new EditorGUI.DisabledScope(!enabled.boolValue))
                {
                    // Skip m_HttpEnabled, drawn above with its own label.
                    for (int i = 1; i < HttpServiceFields.Length; i++)
                        EditorGUILayout.PropertyField(serializedObject.FindProperty(HttpServiceFields[i]));
                }
            }
        }

        private const string HttpServiceFoldoutKey = "Unity.Pipeline.EditorSettings.HttpServiceFoldout";

        /// <summary>
        /// The fields drawn in the "HTTP Service" foldout, in display order, and left out of the
        /// generic field loop. m_HttpEnabled must stay first.
        /// </summary>
        internal static readonly string[] HttpServiceFields =
        {
            "m_HttpEnabled",
            "m_Port",
            "m_AllowBrowserClients",
            "m_WatchdogEnabled",
            "m_WatchdogIntervalSeconds",
        };

        /// <summary>
        /// Watch the project's Assets folder and re-apply affected [MethodReload] methods on every save,
        /// driving <see cref="EditorMethodReloadWatcher"/>. Neither scope, target, nor backend is a
        /// choice: the whole Assets tree is watched, each save goes to the connected player(s) if any,
        /// else applies in-editor, and both paths run on the interpreter; a read-only row shows the
        /// current target resolution. Config is locked while a watch is active.
        /// </summary>
        private void DrawMethodReloadWatchSection()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Method Reload Interpreter Watch", EditorStyles.boldLabel);

            bool watching = EditorMethodReloadWatcher.IsWatching;

            serializedObject.Update();

            // Not a picker: each save is pushed to the connected player(s) if any, else applied
            // in-editor — resolved per save, so plugging in a device mid-watch reroutes the next save.
            int connected = EditorMethodReloadWatcher.ConnectedPlayerCount;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.LabelField(
                    new GUIContent("Target", "Resolved automatically at each file change: development player(s) if connected, otherwise the reload applies in this editor process. Both run on the interpreter."),
                    new GUIContent(connected > 0
                        ? $"Player — {connected} connected"
                        : "In Editor — no player connected"));

            // Outside the watching-locked scope: read at each player-connect event, so toggling it
            // takes effect for the next connection even while a watch is active.
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty("m_MethodReloadRepushOnConnect"),
                new GUIContent(RepushOnConnectLabel,
                    "Re-push the watched method-reload state to any player that connects while the watch " +
                    "is active. A restarted player boots the original build without previously pushed " +
                    "overrides; this catches it up immediately instead of waiting for the next save."));

            serializedObject.ApplyModifiedPropertiesWithoutUndo();

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(watching))
                {
                    // The UI always watches the whole Assets tree; StartWatch itself accepts any
                    // file or folder for CLI/API callers.
                    if (GUILayout.Button("Start Watching"))
                        EditorMethodReloadWatcher.StartWatch(Path.GetFullPath(Application.dataPath),
                            isFolder: true);
                }
                using (new EditorGUI.DisabledScope(!watching))
                {
                    if (GUILayout.Button("Stop Watching"))
                        EditorMethodReloadWatcher.StopWatch();
                }
            }

            if (watching)
                EditorGUILayout.HelpBox(
                    "Asset auto-refresh is disabled while watching, so saved scripts method-reload instead of " +
                    "triggering a domain reload. New or changed assets won't import until you refresh manually " +
                    "(Cmd/Ctrl+R); Stop Watching restores your auto-refresh setting.",
                    MessageType.Warning);

            using (new EditorGUI.DisabledScope(true))
            {
                // Read WatchPath once: it goes null the instant the watch stops (domain reload / StopWatch),
                // which can race the `watching` captured at the top of this method — guard against null here.
                var watchPath = EditorMethodReloadWatcher.WatchPath;
                // The live Target row above shows where saves currently go; this line covers what is watched.
                string status = watching && !string.IsNullOrEmpty(watchPath)
                    ? $"{(EditorMethodReloadWatcher.IsFolder ? "folder" : "file")} · {Path.GetFileName(watchPath.TrimEnd('/', '\\'))}"
                    : "idle";
                EditorGUILayout.LabelField("Watching", status);

                if (watching)
                {
                    // Liveness: saves applying while the event count stays flat means the OS file
                    // watcher is dead and the reconcile poll is carrying the watch.
                    EditorGUILayout.LabelField("Watcher Events",
                        $"{EditorMethodReloadWatcher.FsEventCount}{Ago(EditorMethodReloadWatcher.LastFsEventUtc)}");
                    EditorGUILayout.LabelField("Last Apply",
                        EditorMethodReloadWatcher.LastApplyFile is string f
                            ? $"{f}{Ago(EditorMethodReloadWatcher.LastApplyUtc)}"
                            : "none yet");
                }
            }
        }

#if UNITY_6000_0_OR_NEWER
        /// <summary>
        /// The Scene Preview settings asset: the build profile previews are built against and the
        /// assemblies a preview may contain. Imports depend on the asset, so changing it rebuilds previews
        /// already produced.
        /// </summary>
        private void DrawScenePreviewSection()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Scene Preview", EditorStyles.boldLabel);

            var profilePath = ScenePreviewSettings.ConfiguredBuildProfilePath;
            var profile = string.IsNullOrEmpty(profilePath) ? null : AssetDatabase.LoadAssetAtPath<BuildProfile>(profilePath);

            EditorGUI.BeginChangeCheck();
            var picked = (BuildProfile)EditorGUILayout.ObjectField(
                new GUIContent(PreviewBuildProfileLabel,
                    "The build profile the preview player is built from. Previews are built for its platform, and its " +
                    "scenes decide the lighting and fog modes they are stripped for. Empty: the active build profile."),
                profile, typeof(BuildProfile), false);
            if (EditorGUI.EndChangeCheck())
                ScenePreviewSettings.SetBuildProfilePath(picked != null ? AssetDatabase.GetAssetPath(picked) : string.Empty);

            if (profile == null)
                EditorGUILayout.HelpBox("Not set: previews are built against the active build profile.", MessageType.Info);
            else if (!ScenePreviewSettings.HasScriptingDefine(profile))
            {
                EditorGUILayout.HelpBox($"The preview build profile does not define {ScenePreviewSettings.ScriptingDefine}, " +
                    "so its players cannot load previews and its builds fail.", MessageType.Warning);
                if (GUILayout.Button($"Add {ScenePreviewSettings.ScriptingDefine} to the Profile"))
                {
                    ScenePreviewSettings.AddScriptingDefine(profile);
                    AssetDatabase.SaveAssetIfDirty(profile);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Create Preview Build Profile",
                        "Create a build profile for the active platform whose only scene is the open scene.")))
                {
                    var created = PreviewBuildProfileSetup.CreateForActiveScene();
                    if (!string.IsNullOrEmpty(created))
                        ScenePreviewSettings.SetBuildProfilePath(created);
                }

                if (GUILayout.Button(new GUIContent("Generate Preview Assemblies",
                        "List the engine and render pipeline assemblies a preview may contain, so the preview " +
                        "player keeps them and previews never reference a type it stripped.")))
                    PreviewLinkXml.Generate();
            }

            var assemblyCount = ScenePreviewSettings.PreservedAssemblies.Count;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.LabelField("Settings Asset", File.Exists(ScenePreviewSettings.AssetPath)
                    ? $"{ScenePreviewSettings.AssetPath} ({(assemblyCount > 0 ? $"{assemblyCount} preview assemblies" : "no preview assemblies: no filtering")})"
                    : "not created");
        }
#endif

        private static string Ago(System.DateTime? utc)
        {
            if (utc == null) return "";
            var s = (System.DateTime.UtcNow - utc.Value).TotalSeconds;
            return s < 1 ? " · just now"
                : s < 120 ? $" · {s:0}s ago"
                : s < 7200 ? $" · {s / 60:0}m ago"
                : $" · {s / 3600:0}h ago";
        }
    }
}
