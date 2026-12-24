using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Unity.Pipeline.Editor.Authoring
{
    /// <summary>Scene helpers for commands that change a scene.</summary>
    internal static class AuthoringScene
    {
        /// <summary>
        /// Mark <paramref name="scene"/> dirty, except in Play Mode, where changes are never saved
        /// and <see cref="EditorSceneManager.MarkSceneDirty"/> throws after the change is made.
        /// </summary>
        internal static void MarkDirty(Scene scene)
        {
            if (scene.IsValid() && !EditorApplication.isPlaying)
                EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}
