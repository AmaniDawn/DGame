using UnityEditor;
using UnityEngine;

namespace DGame
{
    [CustomEditor(typeof(AudioSetting)), CanEditMultipleObjects]
    internal sealed class AudioSettingInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var groups = serializedObject.FindProperty(nameof(AudioSetting.audioGroupConfigs));
            bool multi = serializedObject.isEditingMultipleObjects;
            using var page = DGameEditorGUI.Page(true);
            DGameEditorGUI.Header("音频分组", multi ? $"已选 {targets.Length} 项" : $"{groups.arraySize} 条轨道");
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"), new GUIContent("脚本"));
            }

            if (!multi)
            {
                DrawDiagnostics((AudioSetting)target);
            }

            using (DGameEditorGUI.Panel())
            {
                // 使用原生数组保留长度、拖放排序、多选编辑和上下文菜单。
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(groups, new GUIContent("轨道配置", groups.tooltip), true);
                EditorGUI.indentLevel--;
            }
            serializedObject.ApplyModifiedProperties();
        }

        private static void DrawDiagnostics(AudioSetting settings)
        {
            var configs = settings.audioGroupConfigs;
            int count = configs?.Length ?? 0;
            int muted = 0;
            int agents = 0;
            int mismatch = -1;
            int invalidDistance = -1;
            for (int i = 0; i < count; i++)
            {
                AudioGroupConfig group = configs[i];
                if (mismatch == -1 && (group == null || (int)group.audioType != i))
                {
                    mismatch = i;
                }
                if (group == null)
                {
                    continue;
                }
                if (group.Mute)
                {
                    muted++;
                }
                agents += group.AgentHelperCount;
                if (invalidDistance == -1 && group.minDistance > group.maxDistance)
                {
                    invalidDistance = i;
                }
            }
            DGameEditorGUI.Metrics(("非静音", (count - muted).ToString()), ("静音", muted.ToString()), ("代理总数", agents.ToString()));
            if (count != (int)AudioType.Max)
            {
                DGameEditorGUI.Note($"AudioType 定义了 {(int)AudioType.Max} 条轨道，当前配置了 {count} 条。", MessageType.Warning);
            }
            if (mismatch >= 0 && mismatch < (int)AudioType.Max)
            {
                DGameEditorGUI.Note($"第 {mismatch + 1} 条应为 {(AudioType)mismatch}，运行时按数组顺序读取。", MessageType.Warning);
            }
            if (invalidDistance >= 0)
            {
                DGameEditorGUI.Note($"第 {invalidDistance + 1} 条的最小距离超过了最大距离。", MessageType.Warning);
            }
        }
    }

    [CustomPropertyDrawer(typeof(AudioGroupConfig))]
    internal sealed class AudioGroupConfigDrawer : PropertyDrawer
    {
        private static readonly (string key, string title)[] Fields =
        {
            ("audioType", "音频类型"), ("mute", "静音"), ("volume", "音量"), ("agentHelperCount", "代理数量"),
            ("audioRolloffMode", "距离衰减"), ("minDistance", "最小距离"), ("maxDistance", "最大距离")
        };

        private const float HeaderHeight = 25f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float step = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            return property.isExpanded ? HeaderHeight + step * Fields.Length + 4f : HeaderHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            using var scope = new EditorGUI.PropertyScope(position, label, property);
            Rect row = EditorGUI.IndentedRect(position);
            using var indent = new EditorGUI.IndentLevelScope(-EditorGUI.indentLevel);
            row.height = HeaderHeight;
            var type = property.FindPropertyRelative("audioType");
            string name = type.hasMultipleDifferentValues ? "混合类型" : ((AudioType)type.intValue).ToString();
            property.isExpanded = EditorGUI.Foldout(row, property.isExpanded, name, true);

            var volume = property.FindPropertyRelative("volume");
            var mute = property.FindPropertyRelative("mute");
            if (row.width > 172f && !volume.hasMultipleDifferentValues && !mute.hasMultipleDifferentValues)
            {
                float width = Mathf.Min(row.width - 158f, 106f);
                Rect track = new Rect(row.xMax - width - 53, row.center.y - 2, width, 4);
                EditorGUI.DrawRect(track, DGameEditorGUI.Line);
                track.width *= Mathf.Clamp01(volume.floatValue);
                EditorGUI.DrawRect(track, mute.boolValue ? DGameEditorGUI.Muted : DGameEditorGUI.Accent);
                GUI.Label(new Rect(row.xMax - 44, row.y, 44, row.height),
                    mute.boolValue ? "静音" : $"{Mathf.RoundToInt(volume.floatValue * 100)}%", DGameEditorGUI.MutedLabel);
            }
            if (!property.isExpanded)
            {
                return;
            }

            row.y += HeaderHeight;
            row.height = EditorGUIUtility.singleLineHeight;
            foreach (var field in Fields)
            {
                SerializedProperty child = property.FindPropertyRelative(field.key);
                EditorGUI.PropertyField(row, child, new GUIContent(field.title, child.tooltip));
                row.y += row.height + EditorGUIUtility.standardVerticalSpacing;
            }
        }
    }
}
