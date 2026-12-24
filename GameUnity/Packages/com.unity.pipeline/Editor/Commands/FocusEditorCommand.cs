using System;
using System.Reflection;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Brings the Unity Editor application to the foreground (and restores it if minimized) by
    /// focusing the main window's HostView, and in Play Mode gives the main play mode view
    /// (Game view or Device Simulator) play mode focus, so simulated input isn't held back.
    ///
    /// ContainerWindow / HostView / GUIView are internal, so this uses reflection. GUIView.Focus()
    /// maps to the native MonoGUIView::Focus, which activates the OS window. Useful for headless
    /// automation: the editor throttles/defers some work (notably script compilation) while
    /// unfocused, so a client can call this to bring it forward first.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    static class FocusEditorCommand
    {
        const string Group = "editor";

        const BindingFlags k_All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        static Type s_ContainerWindowType;
        static Type s_HostViewType;
        static MethodInfo s_IsMainWindow;
        static MethodInfo s_GuiViewFocus;
        static bool s_Resolved;

        [CliGroupCommand(Group, "Bring the Unity Editor window to the foreground and, in Play Mode, give the Game view play mode focus", MainThreadRequired = true, Tags = new[] { "editor" }, Effect = CommandEffect.Idempotent)]
        internal static ExitCode Focus(CommandContext cmd)
        {
            // Read before raising the window: raising it can make a Game view docked there the
            // main view, in place of the Device Simulator the user was playing in.
            var playModeView = EditorApplication.isPlaying ? MainPlayModeView() : null;

            if (!TryFocus(out var focusedView, out var error))
            {
                cmd.Log.Error(error);
                return ExitCode.Failed;
            }

            // Raising the window focuses a DockArea, not the play mode view, and doesn't touch
            // Application.isFocused, which gates input delivery in Play Mode.
            bool? gameViewFocused = null;
            if (EditorApplication.isPlaying)
            {
                if (playModeView != null)
                    playModeView.Focus();
                InternalEditorUtility.OnGameViewFocus(true);
                gameViewFocused = Application.isFocused;
            }

            var foreground = InternalEditorUtility.isApplicationActive;
            cmd.Result.Write(new { foreground, gameViewFocused });

            if (gameViewFocused == false)
            {
                cmd.Log.Error("The Game view didn't get play mode focus: Application.isFocused is still false.");
                return ExitCode.Failed;
            }
            if (!foreground)
                cmd.Log.Warning("The Editor isn't the foreground app: the OS kept another app in front.");
            cmd.Log.Info($"Editor focused via {focusedView}.");
            return ExitCode.Success;
        }

        // The main play mode view is the Game view or the Device Simulator, whichever is in use.
        static EditorWindow MainPlayModeView()
        {
            var playModeViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.PlayModeView");
            if (playModeViewType == null)
                return null;
            var view = playModeViewType.GetMethod("GetMainPlayModeView", k_All, null, Type.EmptyTypes, null)?.Invoke(null, null) as EditorWindow;
            if (view != null)
                return view;
            var views = Resources.FindObjectsOfTypeAll(playModeViewType);
            return views.Length > 0 ? (EditorWindow)views[0] : null;
        }

        /// <summary>
        /// Focuses the main window's HostView; <paramref name="focusedView"/> names the view's type.
        /// Also used by <c>script recompile --focus</c>.
        /// </summary>
        internal static bool TryFocus(out string focusedView, out string error)
        {
            focusedView = null;
            if (!ResolveReflection(out error))
                return false;

            try
            {
                object mainWindow = null;
                foreach (var w in Resources.FindObjectsOfTypeAll(s_ContainerWindowType))
                {
                    if ((bool)s_IsMainWindow.Invoke(w, null)) { mainWindow = w; break; }
                }
                if (mainWindow == null)
                {
                    error = "Main editor window not found.";
                    return false;
                }

                var rootView = GetRootView(mainWindow);
                if (rootView == null)
                {
                    error = "Main editor window has no root view.";
                    return false;
                }

                var host = FindHostView(rootView);
                if (host == null)
                {
                    error = "No HostView found in the main editor window.";
                    return false;
                }

                s_GuiViewFocus.Invoke(host, null);
                focusedView = host.GetType().Name;
                return true;
            }
            catch (Exception ex)
            {
                error = $"Failed to focus the Editor: {ex.Message}";
                return false;
            }
        }

        static bool ResolveReflection(out string error)
        {
            error = null;
            if (s_Resolved) return true;

            var asm = typeof(EditorWindow).Assembly;
            s_ContainerWindowType = asm.GetType("UnityEditor.ContainerWindow");
            s_HostViewType = asm.GetType("UnityEditor.HostView");
            var guiViewType = asm.GetType("UnityEditor.GUIView");

            if (s_ContainerWindowType == null || s_HostViewType == null || guiViewType == null)
            {
                error = "Internal editor window types not found (Unity version mismatch?).";
                return false;
            }

            s_IsMainWindow = s_ContainerWindowType.GetMethod("IsMainWindow", k_All);
            s_GuiViewFocus = guiViewType.GetMethod("Focus", k_All, null, Type.EmptyTypes, null);

            if (s_IsMainWindow == null || s_GuiViewFocus == null)
            {
                error = "ContainerWindow.IsMainWindow or GUIView.Focus not found (internal API changed?).";
                return false;
            }

            s_Resolved = true;
            return true;
        }

        static object GetRootView(object mainWindow)
        {
            var prop = s_ContainerWindowType.GetProperty("rootView", k_All);
            if (prop != null)
                return prop.GetValue(mainWindow);
            return s_ContainerWindowType.GetField("m_RootView", k_All)?.GetValue(mainWindow);
        }

        static object FindHostView(object rootView)
        {
            if (s_HostViewType.IsInstanceOfType(rootView))
                return rootView;

            if (!(rootView.GetType().GetProperty("allChildren", k_All)?.GetValue(rootView) is Array allChildren))
                return null;

            // Prefer a DockArea (an actual docked panel) over the Toolbar, but any HostView works
            // to bring the main window — and thus the application — to the foreground.
            object firstHost = null;
            foreach (var c in allChildren)
            {
                if (c == null || !s_HostViewType.IsInstanceOfType(c)) continue;
                if (firstHost == null) firstHost = c;
                if (c.GetType().Name == "DockArea") return c;
            }
            return firstHost;
        }
    }
}
