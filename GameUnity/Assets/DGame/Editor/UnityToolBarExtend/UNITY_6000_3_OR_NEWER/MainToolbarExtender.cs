#if UNITY_6000_3_OR_NEWER

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_6000_7_OR_NEWER
using UnityEngine.UIElements;
#endif

namespace DGame
{
    [InitializeOnLoad]
    public class MainToolbarExtender
    {
        static MainToolbarExtender()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.activeSceneChangedInEditMode += SceneSwitched;
            SceneManager.activeSceneChanged += SceneSwitched;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                MainToolbar.Refresh(MainToolbarSceneLauncherButton.kElementPath);
                MainToolbar.Refresh(MainToolbarDropdownSceneSelector.kElementPath);
                RefreshPlayMode();
            }
        }

        private static void SceneSwitched(Scene oldScene, Scene newScene)
        {
            MainToolbar.Refresh(MainToolbarDropdownSceneSelector.kElementPath);
        }

        internal static void RefreshPlayMode()
        {
            MainToolbar.Refresh(MainToolbarDropdownPlayMode.kElementPath);
        }

#if UNITY_6000_7_OR_NEWER
        // 6.7 起可用自定义主工具栏元素，沿用播放控件的按钮组样式。
        private const string PLAY_MODE_STYLE = "PlayMode";
        private const float BUTTON_GAP = 5f;

        private static VisualElement CreateButtonStrip(EditorToolbarButton button, bool beforePlayControls = false)
        {
            if (button is EditorToolbarDropdown && button.Q<TextElement>("EditorToolbarButtonText") is { } label)
            {
                label.style.maxWidth = StyleKeyword.None;
                label.style.width = StyleKeyword.Auto;
            }

            var strip = new VisualElement();
            strip.style.marginLeft = beforePlayControls ? 0 : BUTTON_GAP;
            strip.style.marginRight = beforePlayControls ? BUTTON_GAP : 0;
            strip.Add(button);
            EditorToolbarUtility.SetupChildrenAsButtonStrip(strip);
            return strip;
        }
#endif

        public class MainToolbarSceneLauncherButton
        {
            internal const string kElementPath = "DGame/Open Scene Launcher Btn";

#if UNITY_6000_7_OR_NEWER
            [MainToolbarElement(kElementPath, ussName = PLAY_MODE_STYLE, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = -100)]
            private static MainToolbarElement OpenSceneSwitcherButton()
            {
                return new MainToolbarCustomElement(() => CreateButtonStrip(
                    new EditorToolbarButton("Launcher", SceneLauncher.Icon, SceneLauncher.TogglePlayMode), beforePlayControls: true));
            }
#else
            [MainToolbarElement(kElementPath, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = -100)]
            private static MainToolbarElement OpenSceneSwitcherButton()
            {
                var content = new MainToolbarContent("Launcher", SceneLauncher.Icon, "从 GameStart 启动或停止播放");
                return new MainToolbarButton(content, SceneLauncher.TogglePlayMode);
            }
#endif
        }

        public class MainToolbarDropdownSceneSelector
        {
            internal const string kElementPath = "DGame/Open Scene Dropdown Switcher";

#if UNITY_6000_7_OR_NEWER
            [MainToolbarElement(kElementPath, ussName = PLAY_MODE_STYLE, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = 50)]
            public static MainToolbarElement OpenSceneSelectorDropdownButton()
            {
                return new MainToolbarCustomElement(() =>
                {
                    var icon = EditorGUIUtility.IconContent("UnityLogo").image as Texture2D;
                    var dropdown = new EditorToolbarDropdown(SceneSwitcher.ActiveSceneName, icon, null)
                    {
                        tooltip = "选择场景"
                    };
                    dropdown.clicked += () => SceneSwitcher.ShowMenu(dropdown.worldBound);
                    return CreateButtonStrip(dropdown);
                })
                {
                    enabled = !EditorApplication.isPlayingOrWillChangePlaymode
                };
            }
#else
            [MainToolbarElement(kElementPath, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = 50)]
            public static MainToolbarElement OpenSceneSelectorDropdownButton()
            {
                var icon = EditorGUIUtility.IconContent("UnityLogo").image as Texture2D;
                var content = new MainToolbarContent(SceneSwitcher.ActiveSceneName, icon, "选择场景");
                return new MainToolbarDropdown(content, SceneSwitcher.ShowMenu)
                {
                    enabled = !EditorApplication.isPlayingOrWillChangePlaymode
                };
            }
#endif
        }

        public class MainToolbarDropdownPlayMode
        {
            internal const string kElementPath = "DGame/Open Play Mode Button";
            public static int ResourceModeIndex => EditorPlayMode.ResourceModeIndex;

#if UNITY_6000_7_OR_NEWER
            [MainToolbarElement(kElementPath, ussName = PLAY_MODE_STYLE, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = 101)]
            public static MainToolbarElement OpenPlayModeButton()
            {
                return new MainToolbarCustomElement(() =>
                {
                    var dropdown = new EditorToolbarDropdown(EditorPlayMode.Label, null);
                    dropdown.clicked += () => EditorPlayMode.ShowMenu(dropdown.worldBound);
                    return CreateButtonStrip(dropdown);
                })
                {
                    enabled = !EditorApplication.isPlayingOrWillChangePlaymode
                };
            }
#else
            [MainToolbarElement(kElementPath, defaultDockPosition = MainToolbarDockPosition.Middle, defaultDockIndex = 101)]
            public static MainToolbarElement OpenPlayModeButton()
            {
                return new MainToolbarDropdown(new MainToolbarContent(EditorPlayMode.Label), EditorPlayMode.ShowMenu)
                {
                    enabled = !EditorApplication.isPlayingOrWillChangePlaymode
                };
            }
#endif
        }
    }
}

#endif
