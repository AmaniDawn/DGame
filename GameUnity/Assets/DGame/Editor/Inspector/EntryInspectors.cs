using UnityEditor;
using UnityEngine;

namespace DGame
{
    [CustomEditor(typeof(global::GameEntry)), CanEditMultipleObjects]
    internal sealed class GameEntryInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            using var page = DGameEditorGUI.Page(true);
            var entry = (global::GameEntry)target;
            var settings = entry.GetComponentInChildren<Settings>(true);
            var resources = entry.GetComponentInChildren<ResourceModuleDriver>(true);
            var debugger = entry.GetComponentInChildren<DebuggerDriver>(true);

            DGameEditorGUI.Header("游戏入口", targets.Length == 1 ? entry.gameObject.name : $"已选 {targets.Length} 项");
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"), new GUIContent("脚本"));
            }
            if (targets.Length != 1)
            {
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                Jump("配置引用", settings);
                Jump("资源模块", resources);
                Jump("调试器", debugger);
            }
            if (settings == null)
            {
                DGameEditorGUI.Note("当前入口下未找到 Settings，请检查场景中的配置引用。", MessageType.Warning);
            }
        }

        private static void Jump(string label, Component component)
        {
            using var disabled = new EditorGUI.DisabledScope(component == null);
            if (GUILayout.Button(label, DGameEditorGUI.Button))
            {
                Selection.activeGameObject = component.gameObject;
                EditorGUIUtility.PingObject(component.gameObject);
            }
        }
    }

    [CustomEditor(typeof(Settings)), CanEditMultipleObjects]
    internal sealed class SettingsInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var procedure = serializedObject.FindProperty("m_procedureSettings");
            var audio = serializedObject.FindProperty("m_audioSetting");
            var update = serializedObject.FindProperty("m_updateSettings");
            int bound = (procedure.objectReferenceValue ? 1 : 0) + (audio.objectReferenceValue ? 1 : 0)
                        + (update.objectReferenceValue ? 1 : 0);
            bool multi = serializedObject.isEditingMultipleObjects;
            using var page = DGameEditorGUI.Page(true);
            DGameEditorGUI.Header("配置引用", multi ? $"已选 {targets.Length} 项" : $"已绑定 {bound} / 3",
                multi || bound == 3 ? MessageType.None : MessageType.Warning);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"), new GUIContent("脚本"));
            }
            using (DGameEditorGUI.Panel())
            {
                using var labels = new DGameEditorGUI.LabelWidthScope(68f);
                DrawReference(procedure, "启动流程");
                DrawReference(audio, "音频分组");
                DrawReference(update, "热更新");
            }
            serializedObject.ApplyModifiedProperties();
        }

        private static void DrawReference(SerializedProperty property, string title)
        {
            bool missing = property.objectReferenceValue == null;
            bool narrow = EditorGUIUtility.currentViewWidth < 400f;
            string tip = missing || property.hasMultipleDifferentValues
                ? property.displayName : AssetDatabase.GetAssetPath(property.objectReferenceValue);
            var label = new GUIContent(title, tip);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (narrow)
                    GUILayout.Label(label, DGameEditorGUI.MutedLabel, GUILayout.Height(20));
                else
                    EditorGUILayout.PropertyField(property, label);

                using var disabled = new EditorGUI.DisabledScope(missing || property.hasMultipleDifferentValues);
                if (GUILayout.Button(missing && !property.hasMultipleDifferentValues ? "未绑定" : "定位",
                        DGameEditorGUI.CompactButton, GUILayout.Width(52)))
                {
                    EditorGUIUtility.PingObject(property.objectReferenceValue);
                }
            }

            if (narrow)
                EditorGUILayout.PropertyField(property, GUIContent.none);
        }
    }
}
