using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DGame
{
    internal static class SceneSwitcher
    {
        private const string AB_SCENE_PATH = "Assets/BundleAssets/Scenes/";
        private static GenericMenu s_sceneMenu;

        static SceneSwitcher()
        {
            EditorApplication.projectChanged += InvalidateMenu;
            EditorBuildSettings.sceneListChanged += InvalidateMenu;
        }

        internal static string ActiveSceneName
        {
            get
            {
                var name = SceneManager.GetActiveScene().name;
                return string.IsNullOrEmpty(name) ? "未保存的场景" : name;
            }
        }

        private static void InvalidateMenu()
        {
            s_sceneMenu = null;
        }

        internal static void ShowMenu(Rect dropDownRect)
        {
            s_sceneMenu ??= CreateSceneMenu();
            s_sceneMenu.DropDown(dropDownRect);
        }

        private static GenericMenu CreateSceneMenu()
        {
            var menu = new GenericMenu();
            var buildPaths = new HashSet<string>();
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (scene.enabled && !string.IsNullOrEmpty(scene.path) && buildPaths.Add(scene.path))
                {
                    AddScene(menu, "UnityScenes", scene.path);
                }
            }

            foreach (var guid in AssetDatabase.FindAssets("t:Scene"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith(AB_SCENE_PATH, System.StringComparison.Ordinal))
                {
                    AddScene(menu, "ABScenes", path);
                }
                else if (!buildPaths.Contains(path))
                {
                    AddScene(menu, "OtherScenes", path);
                }
            }

            return menu;
        }

        private static void AddScene(GenericMenu menu, string category, string path)
        {
            var content = new GUIContent($"{category}/{Path.GetFileNameWithoutExtension(path)}");
            menu.AddItem(content, false, SwitchScene, path);
        }

        private static void SwitchScene(object scenePath)
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene((string)scenePath);
            }
        }
    }
}
