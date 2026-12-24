using System;
using System.Collections.Generic;
using Unity.Pipeline.Commands;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM && PIPELINE_HAS_INPUT_SYSTEM_PACKAGE
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
#endif

namespace Unity.Pipeline.Runtime.Commands
{
    // TODO: route input commands through a safety policy once one exists.
    static class RuntimeInputCommand
    {
        const string Group = "runtime";

        [CliGroupCommand(Group, "Simulate a keyboard key event (Input System). Drives the running app.",
            MainThreadRequired = true,
            Tags = new[] { "runtime/input" },
            Effect = CommandEffect.Additive)]
        internal static ExitCode SimulateKey(CommandContext cmd,
            [CliArg("key", "Input System Key name, e.g. Space, W, Enter, LeftArrow", Required = true)] string key,
            [CliArg("action", "down | up | press (down+up). Default: press")] string action = "press")
        {
#if ENABLE_INPUT_SYSTEM && PIPELINE_HAS_INPUT_SYSTEM_PACKAGE
            if (!Enum.TryParse<Key>(key, ignoreCase: true, out var parsedKey) || parsedKey == Key.None)
            {
                cmd.Log.Error($"Unknown key '{key}'. Use an Input System Key name (e.g. Space, W, Enter).");
                return ExitCode.InvalidUsage;
            }

            var act = Normalize(action);
            if (act != "down" && act != "up" && act != "press")
            {
                cmd.Log.Error($"Unknown action '{action}'. Use down | up | press.");
                return ExitCode.InvalidUsage;
            }

            var keyboard = PrepareDevice(Keyboard.current);
            if (keyboard == null)
            {
                cmd.Log.Error("No keyboard device is present.");
                return ExitCode.Failed;
            }

            var control = keyboard[parsedKey];
            QueueButton(control, act != "up");
            if (act == "press")
                ReleaseOnceSeen(control);
            else
                CancelPendingRelease(control);

            WarnIfPaused(cmd);
            WarnIfUiToolkitFocused(cmd);
            cmd.Result.Write(new InputSimulationResponse { Command = CommandNames.RuntimeSimulateKey, Detail = $"key={parsedKey} action={act}" });
            return ExitCode.Success;
#else
            return Unavailable(cmd);
#endif
        }

        [CliGroupCommand(Group, "Simulate a mouse/pointer event at screen coordinates (Input System).",
            MainThreadRequired = true,
            Tags = new[] { "runtime/input" },
            Effect = CommandEffect.Additive)]
        internal static ExitCode SimulatePointer(CommandContext cmd,
            [CliArg("x", "Screen X in pixels (origin bottom-left)", Required = true)] float x,
            [CliArg("y", "Screen Y in pixels (origin bottom-left)", Required = true)] float y,
            [CliArg("action", "move | down | up | click (down+up). Default: click")] string action = "click",
            [CliArg("button", "left | right | middle. Default: left")] string button = "left")
        {
#if ENABLE_INPUT_SYSTEM && PIPELINE_HAS_INPUT_SYSTEM_PACKAGE
            var position = new Vector2(x, y);
            var act = Normalize(action);
            if (act != "move" && act != "down" && act != "up" && act != "click")
            {
                cmd.Log.Error($"Unknown action '{action}'. Use move | down | up | click.");
                return ExitCode.InvalidUsage;
            }

            var buttonName = Normalize(button);
            if (buttonName != "left" && buttonName != "right" && buttonName != "middle")
            {
                cmd.Log.Error($"Unknown button '{button}'. Use left | right | middle.");
                return ExitCode.InvalidUsage;
            }

            var mouse = PrepareDevice(Mouse.current);
            if (mouse == null)
            {
                cmd.Log.Error("No mouse/pointer device is present.");
                return ExitCode.Failed;
            }
            LiftUiToolkitFocusGate();

            var btn = buttonName == "right" ? mouse.rightButton
                : buttonName == "middle" ? mouse.middleButton
                : mouse.leftButton;

            if (act == "move")
                QueuePointer(mouse, position, null, false);
            else
                QueuePointer(mouse, position, btn, act != "up");
            if (act == "click")
                ReleaseOnceSeen(btn);
            else if (act != "move")
                CancelPendingRelease(btn);

            WarnIfPaused(cmd);
            var unreachable = new List<PointerHit>();
            var hits = RuntimeHitTest.Pick(position, unreachable);
            if (hits.Count == 0 && (act == "click" || act == "down"))
                WarnNothingReached(cmd, x, y, act, unreachable);
            cmd.Result.Write(new InputSimulationResponse { Command = CommandNames.RuntimeSimulatePointer, Detail = $"pos=({x},{y}) action={act} button={buttonName}", Hits = hits });
            return ExitCode.Success;
#else
            return Unavailable(cmd);
#endif
        }

        /// <summary>Fails a simulation the Input System can't take, saying how to enable it.</summary>
        internal static ExitCode Unavailable(CommandContext cmd)
        {
            cmd.Log.Error(InputSimulationResponse.UnavailableReason);
            return ExitCode.Failed;
        }

#if ENABLE_INPUT_SYSTEM && PIPELINE_HAS_INPUT_SYSTEM_PACKAGE
        // An agent drives an unfocused or batch-mode app, so in Play Mode input must bypass focus gating.
        // Not in Edit Mode: there the swapped settings hold back every editor-update event.
        private static T PrepareDevice<T>(T current) where T : InputDevice
        {
            var settings = InputSystem.settings;
            if (Application.isPlaying
                && (settings.editorInputBehaviorInPlayMode != InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView
                    || settings.backgroundBehavior != InputSettings.BackgroundBehavior.IgnoreFocus))
            {
#if UNITY_EDITOR
                // A copy, so the project's settings asset is never written.
                if (UnityEditor.EditorUtility.IsPersistent(settings))
                {
                    var copy = UnityEngine.Object.Instantiate(settings);
                    copy.name = PlayModeCopyName;
                    copy.hideFlags = HideFlags.HideAndDontSave;
                    RestoreWhenPlayModeEnds(settings, copy);
                    settings = copy;
                }
#endif
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings = settings;
            }

            var device = current;
#if UNITY_EDITOR
            // A batch-mode editor has no keyboard or mouse.
            if (device == null)
                device = InputSystem.AddDevice<T>();
#endif
            if (device != null)
                InputSystem.EnableDevice(device);
            return device;
        }

#if UNITY_EDITOR
        private const string PlayModeCopyName = "Pipeline Play Mode Input Settings";
        private const string InputSettingsConfigKey = "com.unity.input.settings";

        private static void RestoreWhenPlayModeEnds(InputSettings asset, InputSettings copy)
        {
            void Restore(UnityEditor.PlayModeStateChange change)
            {
                if (change != UnityEditor.PlayModeStateChange.EnteredEditMode)
                    return;
                UnityEditor.EditorApplication.playModeStateChanged -= Restore;
                if (InputSystem.settings == copy)
                    InputSystem.settings = asset;
                UnityEngine.Object.DestroyImmediate(copy);
            }
            UnityEditor.EditorApplication.playModeStateChanged += Restore;
        }

        // A domain reload during Play Mode (a script recompile) drops the restore hook but keeps the copy live.
        [UnityEditor.InitializeOnLoadMethod]
        private static void RestoreAfterReload()
        {
            var live = InputSystem.settings;
            if (UnityEditor.EditorApplication.isPlaying && live != null && live.name == PlayModeCopyName
                && UnityEditor.EditorBuildSettings.TryGetConfigObject(InputSettingsConfigKey, out InputSettings asset))
                RestoreWhenPlayModeEnds(asset, live);
        }
#endif

        // Before 7.0, UI Toolkit drops pointer events in an unfocused app unless Unity Remote is connected.
        // An agent drives an unfocused Editor, so in Play Mode we claim it is; 7.0 no longer reads the field.
#if UNITY_EDITOR
        private static bool s_UiToolkitFocusGateLifted;
#endif

        private static void LiftUiToolkitFocusGate()
        {
#if UNITY_EDITOR
            if (s_UiToolkitFocusGateLifted || !Application.isPlaying)
                return;
            var field = typeof(UnityEngine.UIElements.VisualElement).Assembly
                .GetType("UnityEngine.UIElements.DefaultEventSystem")
                ?.GetField("IsEditorRemoteConnected", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (!(field?.GetValue(null) is Func<bool> original))
                return;
            field.SetValue(null, (Func<bool>)(() => true));
            s_UiToolkitFocusGateLifted = true;
            void Restore(UnityEditor.PlayModeStateChange change)
            {
                if (change != UnityEditor.PlayModeStateChange.EnteredEditMode)
                    return;
                UnityEditor.EditorApplication.playModeStateChanged -= Restore;
                field.SetValue(null, original);
                s_UiToolkitFocusGateLifted = false;
            }
            UnityEditor.EditorApplication.playModeStateChanged += Restore;
#endif
        }

        private static void WarnIfPaused(CommandContext cmd)
        {
#if UNITY_EDITOR
            if (UnityEditor.EditorApplication.isPaused)
                cmd.Log.Warning("Play Mode is paused: the input is applied when play resumes or steps a frame.");
#endif
        }

        private static void WarnNothingReached(CommandContext cmd, float x, float y, string act, List<PointerHit> unreachable)
        {
            if (unreachable.Count > 0)
            {
                var hit = unreachable[0];
                cmd.Log.Warning($"{hit.Kind} object '{hit.Name}' is at ({x},{y}) but gets no pointer events: no EventSystem in the scene has an enabled input module that reads the Input System. Add an InputSystemUIInputModule to an EventSystem, or enable it.");
                return;
            }
            var size = ScreenSpace.Size;
            cmd.Log.Warning($"Nothing at ({x},{y}) receives the {act}; only the Input System's mouse got it. Positions are screen pixels from the bottom-left of a {size.x}x{size.y} screen.");
        }

        // UI Toolkit builds its key events from the IMGUI event queue, which an Input System event never enters.
        private static void WarnIfUiToolkitFocused(CommandContext cmd)
        {
            var host = RuntimePanels.FindFocused();
            if (host != null)
                cmd.Log.Warning($"UI Toolkit panel '{host.DisplayName}' has a focused element, but simulated keys reach the Input System only, not UI Toolkit: the panel gets no KeyDownEvent, KeyUpEvent or text from them.");
        }

        // Released in the gameplay update after one that applied the press, so wasPressedThisFrame and
        // isPressed both see it; queued at the start of an update, since events queued after one can be dropped.
        private const int MaxUpdatesBeforeRelease = 30;

        // A later action on the button cancels its pending release, so `press` then `down` stays down.
        private static readonly Dictionary<InputControl, int> s_PendingRelease = new Dictionary<InputControl, int>();
        private static int s_ReleaseCount;

        private static void CancelPendingRelease(InputControl control) => s_PendingRelease.Remove(control);

        /// <summary>How many pending releases, queued writes and deferred writes are recorded, for tests.</summary>
        internal static int RecordCount => s_PendingRelease.Count + s_QueuedWrites.Count + s_DeferredWrites.Count;

        private static void ReleaseOnceSeen(ButtonControl button)
        {
            ForgetRemovedDevices(s_PendingRelease);
            var release = ++s_ReleaseCount;
            s_PendingRelease[button] = release;
            var updates = 0;
            Action onAfter = null;
            Action onBefore = null;
            onAfter = () =>
            {
                if (!button.device.added)
                {
                    InputSystem.onAfterUpdate -= onAfter;
                    s_PendingRelease.Remove(button);
                    return;
                }
                if (!IsGameplayUpdate() || (!button.isPressed && ++updates < MaxUpdatesBeforeRelease))
                    return;
                InputSystem.onAfterUpdate -= onAfter;
                InputSystem.onBeforeUpdate += onBefore;
            };
            onBefore = () =>
            {
                if (!IsGameplayUpdate())
                    return;
                InputSystem.onBeforeUpdate -= onBefore;
                if (!button.device.added || !s_PendingRelease.TryGetValue(button, out var pending) || pending != release)
                    return;
                s_PendingRelease.Remove(button);
                QueueButton(button, false);
            };
            InputSystem.onAfterUpdate += onAfter;
        }

        // Records whose hooks never ran (the Input System was recreated) would keep removed devices alive.
        private static void ForgetRemovedDevices<TKey, TValue>(Dictionary<TKey, TValue> records) where TKey : InputControl
        {
            List<TKey> removed = null;
            foreach (var control in records.Keys)
                if (!control.device.added)
                    (removed ??= new List<TKey>()).Add(control);
            if (removed != null)
                foreach (var control in removed)
                    records.Remove(control);
        }

        private static bool IsGameplayUpdate() =>
            !Application.isPlaying
            || (InputState.currentUpdateType & (InputUpdateType.Dynamic | InputUpdateType.Fixed | InputUpdateType.Manual)) != 0;

        private static void QueueButton(InputControl<float> control, bool pressed)
        {
            QueueState(control.device, eventPtr => control.WriteValueIntoEvent(pressed ? 1f : 0f, eventPtr));
        }

        private static void QueuePointer(Mouse mouse, Vector2 position, ButtonControl button, bool pressed)
        {
            QueueState(mouse, eventPtr =>
            {
                mouse.position.WriteValueIntoEvent(position, eventPtr);
                if (button != null)
                    button.WriteValueIntoEvent(pressed ? 1f : 0f, eventPtr);
            });
        }

        // An event carries the device's whole state, taken from the applied state. Writes still queued
        // are replayed into it, so `A down` then `B down` before an update keeps A down. They are dropped
        // after the next gameplay update, which in Fixed update mode may not yet have applied them.
        private static readonly Dictionary<InputDevice, List<Action<InputEventPtr>>> s_QueuedWrites =
            new Dictionary<InputDevice, List<Action<InputEventPtr>>>();

        // In Play Mode a command runs in the Editor loop, whose copy of the device state never sees
        // simulated input, so the event is built at the start of the next gameplay update instead.
        private static readonly List<(InputDevice Device, Action<InputEventPtr> Write)> s_DeferredWrites =
            new List<(InputDevice, Action<InputEventPtr>)>();

        private static void QueueState(InputDevice device, Action<InputEventPtr> write)
        {
            if (Application.isPlaying && InputState.currentUpdateType == InputUpdateType.Editor)
            {
                s_DeferredWrites.RemoveAll(deferred => !deferred.Device.added);
                s_DeferredWrites.Add((device, write));
                InputSystem.onBeforeUpdate -= QueueDeferredWrites;
                InputSystem.onBeforeUpdate += QueueDeferredWrites;
                return;
            }

            ForgetRemovedDevices(s_QueuedWrites);
            if (!s_QueuedWrites.TryGetValue(device, out var writes))
            {
                s_QueuedWrites[device] = writes = new List<Action<InputEventPtr>>();
                Action forget = null;
                forget = () =>
                {
                    if (!IsGameplayUpdate())
                        return;
                    InputSystem.onAfterUpdate -= forget;
                    if (s_QueuedWrites.TryGetValue(device, out var latest) && latest == writes)
                        s_QueuedWrites.Remove(device);
                };
                InputSystem.onAfterUpdate += forget;
            }
            writes.Add(write);

            using (StateEvent.From(device, out var eventPtr))
            {
                foreach (var queued in writes)
                    queued(eventPtr);
                InputSystem.QueueEvent(eventPtr);
            }
        }

        private static void QueueDeferredWrites()
        {
            if (!IsGameplayUpdate())
                return;
            InputSystem.onBeforeUpdate -= QueueDeferredWrites;
            var writes = s_DeferredWrites.ToArray();
            s_DeferredWrites.Clear();
            // Play Mode ended before a gameplay update: replaying in Edit Mode would leave keys held there.
            if (!Application.isPlaying)
                return;
            foreach (var (device, write) in writes)
                if (device.added)
                    QueueState(device, write);
        }
#endif

        private static string Normalize(string s) => (s ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// What an input-simulation command writes once it injected the event: the command, a short detail of
    /// what it injected and, for a pointer, what the event reaches. A command that couldn't inject it fails instead.
    /// </summary>
    [Serializable]
    class InputSimulationResponse
    {
        public string Command { get; set; }
        public string Detail { get; set; }
        /// <summary>For a pointer, what the event reaches, front-most first; empty when nothing is there.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public List<PointerHit> Hits { get; set; }

        // Two causes, two different remedies, so they get two different messages.
        // PIPELINE_HAS_INPUT_SYSTEM_PACKAGE comes from the versionDefines entry on
        // Unity.Pipeline.asmdef and means com.unity.inputsystem is installed. ENABLE_INPUT_SYSTEM is
        // Unity's own define, set only when Active Input Handling actually includes the new system.
        // The package installed but excluded by the handler is a settings fix, not an install.
        internal static readonly string UnavailableReason =
#if PIPELINE_HAS_INPUT_SYSTEM_PACKAGE
            "Input simulation requires Active Input Handling to include the Input System. The " +
            "com.unity.inputsystem package is installed but inactive: set Project Settings > Player > " +
            "Active Input Handling to 'Input System Package' or 'Both'. Legacy input injection is " +
            "not supported.";
#else
            "Input simulation requires the com.unity.inputsystem package, which is not installed in " +
            "this project. Install it, then set Project Settings > Player > Active Input Handling to " +
            "'Input System Package' or 'Both'. Legacy input injection is not supported.";
#endif
    }
}
