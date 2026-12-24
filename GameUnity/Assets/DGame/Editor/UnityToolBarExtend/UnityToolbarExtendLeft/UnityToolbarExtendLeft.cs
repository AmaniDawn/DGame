#if !UNITY_6000_3_OR_NEWER

using UnityEditor;
using UnityEngine;

namespace DGame
{
    [InitializeOnLoad]
    public partial class UnityToolbarExtendLeft
    {
        private static readonly GUIContent s_launcher = new GUIContent("Launcher", "从 GameStart 启动或停止播放");

        static UnityToolbarExtendLeft()
        {
            UnityToolbarExtend.LEFT_TOOLBAR_GUI.Add(OnToolbarGUI_ScreenLauncher);
        }

        private static void OnToolbarGUI_ScreenLauncher()
        {
            GUILayout.FlexibleSpace();
            s_launcher.image = SceneLauncher.Icon;
            if (GUILayout.Button(s_launcher, EditorStyles.miniButton, GUILayout.Height(20)))
            {
                SceneLauncher.TogglePlayMode();
            }
            GUILayout.Space(5);
        }
    }
}

#endif
