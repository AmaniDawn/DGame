using UnityEditor;
using UnityEngine;

namespace DGame
{
    internal static class EditorPlayMode
    {
        private const string MODE_KEY = "EditorPlayMode";

        private static readonly string[] s_resourcesModeNames =
        {
            "EditorMode (编辑器下的模拟模式)",
            "OfflinePlayMode (单机模式)",
            "HostPlayMode (联机运行模式)",
            "WebPlayMode (WebGL运行模式)"
        };

        internal static int ResourceModeIndex
        {
            get
            {
                int index = EditorPrefs.GetInt(MODE_KEY);
                return index >= 0 && index < s_resourcesModeNames.Length ? index : 1;
            }
        }

        internal static string Label => s_resourcesModeNames[ResourceModeIndex];

        internal static void ShowMenu(Rect dropDownRect)
        {
            var menu = new GenericMenu();
            int selected = ResourceModeIndex;
            for (int index = 0; index < s_resourcesModeNames.Length; index++)
            {
                menu.AddItem(new GUIContent(s_resourcesModeNames[index]), selected == index, OnResourcesModeIndexChanged, index);
            }

            menu.DropDown(dropDownRect);
        }

        private static void OnResourcesModeIndexChanged(object selection)
        {
            int index = (int)selection;
            if (EditorApplication.isPlayingOrWillChangePlaymode || index == EditorPrefs.GetInt(MODE_KEY, -1))
            {
                return;
            }

            EditorPrefs.SetInt(MODE_KEY, index);
#if UNITY_6000_3_OR_NEWER
            MainToolbarExtender.RefreshPlayMode();
#endif

            var driver = Utility.UnityUtil.FindObjectOfType<ResourceModuleDriver>();
            if (driver == null || !driver.gameObject.scene.IsValid())
            {
                return;
            }

            // 与 ResourceModuleDriverInspector 共用序列化编号，只应用运行模式，不保存其他预制体覆盖。
            using var serializedDriver = new SerializedObject(driver);
            var mode = serializedDriver.FindProperty("playMode");
            mode.enumValueIndex = index;
            serializedDriver.ApplyModifiedProperties();
            if (mode.prefabOverride)
            {
                var root = PrefabUtility.GetOutermostPrefabInstanceRoot(driver.gameObject);
                var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
                if (!string.IsNullOrEmpty(path))
                {
                    PrefabUtility.ApplyPropertyOverride(mode, path, InteractionMode.UserAction);
                }
            }

            Selection.activeObject = driver.gameObject;
        }
    }
}
