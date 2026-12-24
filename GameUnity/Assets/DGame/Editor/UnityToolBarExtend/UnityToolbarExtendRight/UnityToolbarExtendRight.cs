#if !UNITY_6000_3_OR_NEWER

using UnityEditor;
using UnityEngine;

namespace DGame
{
    [InitializeOnLoad]
    public partial class UnityToolbarExtendRight
    {
        private static readonly GUIContent s_scene = new GUIContent { tooltip = "选择场景" };
        private static readonly GUIContent s_mode = new GUIContent();
        private static readonly GUILayoutOption[] s_dropdownOptions = { GUILayout.ExpandWidth(false), GUILayout.Height(20) };
        public static int ResourcesModeIndex => EditorPlayMode.ResourceModeIndex;

        static UnityToolbarExtendRight()
        {
            UnityToolbarExtend.RIGHT_TOOLBAR_GUI.Add(OnToolbarGUI_SceneSwitcher);
            UnityToolbarExtend.RIGHT_TOOLBAR_GUI.Add(OnToolbarGUI_EditorPlayMode);
        }

        private static void OnToolbarGUI_SceneSwitcher()
        {
            using var iconSize = new EditorGUIUtility.IconSizeScope(new Vector2(16, 16));
            s_scene.text = SceneSwitcher.ActiveSceneName;
            s_scene.image = EditorGUIUtility.IconContent("UnityLogo").image;
            if (DrawDropdown(s_scene, out var rect))
            {
                SceneSwitcher.ShowMenu(rect);
            }
        }

        private static void OnToolbarGUI_EditorPlayMode()
        {
            s_mode.text = EditorPlayMode.Label;
            if (DrawDropdown(s_mode, out var rect))
            {
                EditorPlayMode.ShowMenu(rect);
            }
        }

        private static bool DrawDropdown(GUIContent content, out Rect rect)
        {
            GUILayout.Space(5);
            rect = GUILayoutUtility.GetRect(content, EditorStyles.popup, s_dropdownOptions);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                return EditorGUI.DropdownButton(rect, content, FocusType.Passive, EditorStyles.popup);
            }
        }
    }
}

#endif
