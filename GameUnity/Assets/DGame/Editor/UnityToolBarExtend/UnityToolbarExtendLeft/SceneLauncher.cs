using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DGame
{
    [InitializeOnLoad]
    internal static class SceneLauncher
    {
        private const string START_SCENE = "Assets/Scenes/GameStart/GameStart.unity";
        private const string PREVIOUS_START_SCENE = "DGame.PreviousPlayModeStartScene";

        static SceneLauncher()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.quitting += RestoreStartScene;
        }

#if UNITY_6000_3_OR_NEWER
        private const string PLAYING_ICON = "StopButton";
#else
        private const string PLAYING_ICON = "PlayButton On";
#endif

        internal static Texture2D Icon =>
            EditorGUIUtility.IconContent(EditorApplication.isPlaying ? PLAYING_ICON : "PlayButton").image as Texture2D;

        internal static void TogglePlayMode()
        {
            if (EditorApplication.isPlaying)
            {
                EditorApplication.ExitPlaymode();
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            var startScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(START_SCENE);
            if (startScene == null)
            {
                Debug.LogWarning($"找不到入口场景：{START_SCENE}");
                return;
            }

            // 仅本次从入口启动，由 Unity 保留编辑中的场景和未保存改动。
            var previous = EditorSceneManager.playModeStartScene;
            SessionState.SetString(PREVIOUS_START_SCENE, previous == null ? string.Empty : AssetDatabase.GetAssetPath(previous));
            EditorSceneManager.playModeStartScene = startScene;
            EditorApplication.EnterPlaymode();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                RestoreStartScene();
            }
        }

        private static void RestoreStartScene()
        {
            var previousPath = SessionState.GetString(PREVIOUS_START_SCENE, "-");
            if (previousPath != "-")
            {
                SessionState.EraseString(PREVIOUS_START_SCENE);
                EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previousPath)
                    ? null
                    : AssetDatabase.LoadAssetAtPath<SceneAsset>(previousPath);
            }
        }
    }
}
