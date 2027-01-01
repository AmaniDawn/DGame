#if UNITY_EDITOR

using System.Linq;
using DGame;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace GameLogic
{
    [CustomEditor(typeof(UIBindComponent))]
    public class UIComponentInspectorEditor : Editor
    {
        private UIBindComponent m_uiBindComponent;
        private ReorderableList m_reorderableList;

        private SerializedProperty m_componentsProperty;
        private SerializedProperty m_genCodePath;
        private SerializedProperty m_isGenImpClass;
        private SerializedProperty m_impCodePath;
        private SerializedProperty m_className;
        private SerializedProperty m_uiType;
        private SerializedProperty m_dataTypeName;
        private SerializedProperty m_widgetTypeName;

        private string[] m_uiTypeOptions;
        private int m_selectedIndex;
        private bool m_showSettings = true;
        private bool m_showBindings = true;

        private void OnEnable()
        {
            m_uiBindComponent = (UIBindComponent)target;
            m_componentsProperty = serializedObject.FindProperty("m_components");
            m_genCodePath = serializedObject.FindProperty("genCodePath");
            m_isGenImpClass = serializedObject.FindProperty("isGenImpClass");
            m_impCodePath = serializedObject.FindProperty("impCodePath");
            m_className = serializedObject.FindProperty("className");
            m_uiType = serializedObject.FindProperty("uiType");
            m_dataTypeName = serializedObject.FindProperty("dataTypeName");
            m_widgetTypeName = serializedObject.FindProperty("widgetTypeName");

            serializedObject.Update();
            // 仅在首次（为空）时初始化，避免覆盖用户在 UIComponentEditor.cs 中配置的持久化数据
            if (string.IsNullOrEmpty(m_className.stringValue))
            {
                m_className.stringValue = target.name;
            }
            if (string.IsNullOrEmpty(m_genCodePath.stringValue))
            {
                m_genCodePath.stringValue = UIScriptGeneratorSettings.GetGenCodePath();
            }
            if (string.IsNullOrEmpty(m_impCodePath.stringValue))
            {
                m_impCodePath.stringValue = UIScriptGeneratorSettings.GetImpCodePath();
            }
            serializedObject.ApplyModifiedProperties();
            CreateReorderableList();
        }

        private void CreateReorderableList()
        {
            m_reorderableList = new ReorderableList(serializedObject, m_componentsProperty, true, true, true, true);
            m_reorderableList.drawHeaderCallback = rect =>
            {
                // Unity 各版本的手柄和表头内边距不同，按当前列表的实际缩进对齐。
                if (m_reorderableList.draggable)
                {
                    rect.xMin += ReorderableList.Defaults.dragHandleWidth - ReorderableList.Defaults.padding;
                }
                var (number, type, reference) = GetColumns(rect);
                DGameEditorGUI.Caption(number, "索引", DGameEditorGUI.MutedLabel);
                DGameEditorGUI.Caption(type, "组件类型", DGameEditorGUI.MutedLabel);
                DGameEditorGUI.Caption(reference, "对象引用", DGameEditorGUI.MutedLabel);
            };

            m_reorderableList.drawElementCallback = (rect, index, isActive, isFocused) =>
            {
                SerializedProperty element = m_componentsProperty.GetArrayElementAtIndex(index);
                Component component = element.objectReferenceValue as Component;
                rect.y += 2f;
                rect.height = EditorGUIUtility.singleLineHeight;
                var (number, type, reference) = GetColumns(rect);
                DGameEditorGUI.Caption(number, index.ToString(), DGameEditorGUI.MutedLabel);
                DGameEditorGUI.Caption(type, component != null ? component.GetType().Name : "缺少引用",
                    component != null ? EditorStyles.label : DGameEditorGUI.Heading);
                EditorGUI.PropertyField(reference, element, GUIContent.none);
            };

            m_reorderableList.elementHeight = EditorGUIUtility.singleLineHeight + 4f;
            m_reorderableList.onAddCallback = list =>
            {
                m_componentsProperty.arraySize++;
                serializedObject.ApplyModifiedProperties();
            };
            m_reorderableList.onRemoveCallback = list => RemoveComponentAtIndex(list.index);
            m_reorderableList.drawNoneElementCallback = rect =>
                DGameEditorGUI.Caption(rect, "暂无绑定，可重新绑定或点 + 添加。", DGameEditorGUI.MutedLabel);
        }

        private static (Rect number, Rect type, Rect reference) GetColumns(Rect rect)
        {
            const float gap = 3f;
            var number = new Rect(rect.x, rect.y, 24f, rect.height);
            rect.xMin = number.xMax + gap;
            float typeWidth = Mathf.Clamp(Mathf.Round(rect.width - 178f), 54f, 120f);
            var type = new Rect(rect.x, rect.y, typeWidth, rect.height);
            rect.xMin = type.xMax + gap;
            return (number, type, rect);
        }

        private void RemoveComponentAtIndex(int index)
        {
            if (index >= 0 && index < m_componentsProperty.arraySize)
            {
                m_componentsProperty.DeleteArrayElementAtIndex(index);
                serializedObject.ApplyModifiedProperties();

                // 重新选择相邻的元素，避免选择丢失
                if (m_reorderableList.index >= m_componentsProperty.arraySize)
                {
                    m_reorderableList.index = m_componentsProperty.arraySize - 1;
                }
            }
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var types = UIScriptGeneratorSettings.Instance?.UIGenTypes;
            m_uiTypeOptions = types?.Select(t => t.uiTypeName).ToArray() ?? System.Array.Empty<string>();
            if (m_uiTypeOptions.Length > 0)
            {
                // 按名称还原，设置面板折叠时也要跟随规则的增删与排序。
                int index = System.Array.IndexOf(m_uiTypeOptions, m_uiType.stringValue);
                m_selectedIndex = index >= 0 ? index : Mathf.Clamp(m_selectedIndex, 0, m_uiTypeOptions.Length - 1);
            }

            using (DGameEditorGUI.Page(true))
            {
                int count = m_componentsProperty.arraySize;
                var (missing, firstMissing) = GetMissingReferences(count);
                DGameEditorGUI.Header("UI 组件绑定", missing > 0 ? $"缺少 {missing} 项引用" : count == 0 ? "未绑定" : "引用完整",
                    missing > 0 ? MessageType.Warning : MessageType.None);
                DrawActions();
                DGameEditorGUI.Foldout(DrawSettings, "代码生成设置", ref m_showSettings,
                    !m_showSettings && m_uiTypeOptions.Length > 0 ? m_uiTypeOptions[m_selectedIndex] : null);
                DGameEditorGUI.Foldout(m_reorderableList.DoLayoutList, "绑定列表", ref m_showBindings,
                    missing > 0 ? $"{count} 项 · 首个缺失 #{firstMissing}" : $"{count} 项");
            }
            serializedObject.ApplyModifiedProperties();
        }

        private (int missing, int firstMissing) GetMissingReferences(int count)
        {
            if (count == 0) return (0, -1);

            // 只读遍历同一数组，避免为每个引用额外分配一个 SerializedProperty。
            using var element = m_componentsProperty.GetArrayElementAtIndex(0);
            int missing = 0;
            int firstMissing = -1;
            for (int i = 0; i < count; i++)
            {
                if (i > 0) element.Next(false);
                if (element.objectReferenceValue != null) continue;

                if (missing == 0) firstMissing = i;
                missing++;
            }
            return (missing, firstMissing);
        }

        private void DrawActions()
        {
            using var panel = DGameEditorGUI.Panel();
            if (GUILayout.Button(new GUIContent("重新绑定组件", "更新组件引用并将标准代码复制到剪贴板"),
                    DGameEditorGUI.PrimaryButton, GUILayout.Height(26)))
            {
                RebindComponents();
            }

            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(m_uiTypeOptions.Length == 0))
            {
                if (GUILayout.Button("生成标准脚本", DGameEditorGUI.Button, GUILayout.Height(25)))
                {
                    GenerateScript(false);
                }
                if (GUILayout.Button("生成 UniTask 脚本", DGameEditorGUI.Button, GUILayout.Height(25)))
                {
                    GenerateScript(true);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("复制标准代码", DGameEditorGUI.Button, GUILayout.Height(25)))
                {
                    UIScriptGenerator.GenerateCSharpScript(false);
                }
                if (GUILayout.Button("复制 UniTask 代码", DGameEditorGUI.Button, GUILayout.Height(25)))
                {
                    UIScriptGenerator.GenerateCSharpScript(false, true);
                }
            }
        }

        private void GenerateScript(bool isUniTask)
        {
            string typeName = m_uiTypeOptions[m_selectedIndex];
            if (UIScriptGeneratorSettings.GetUIGenType(typeName)?.bothGeneric == true &&
                (string.IsNullOrWhiteSpace(m_widgetTypeName.stringValue) || string.IsNullOrWhiteSpace(m_dataTypeName.stringValue)))
            {
                Debug.LogError($"{target.name} 使用 {typeName} 时，Widget 类型和数据类型均不能为空。", target);
                return;
            }

            UIScriptGenerator.GenerateCSharpScript(true, isUniTask, true, m_genCodePath.stringValue,
                m_className.stringValue, typeName, m_isGenImpClass.boolValue, m_impCodePath.stringValue,
                m_widgetTypeName.stringValue, m_dataTypeName.stringValue);
        }

        private void DrawSettings()
        {
            using var labels = new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f ? 76f : 92f);
            bool bothGeneric = false;
            if (m_uiTypeOptions.Length > 0)
            {
                m_selectedIndex = EditorGUILayout.Popup("UI 类型", m_selectedIndex, m_uiTypeOptions);
                string typeName = m_uiTypeOptions[m_selectedIndex];
                if (m_uiType.stringValue != typeName)
                {
                    m_uiType.stringValue = typeName;
                }
                bothGeneric = UIScriptGeneratorSettings.GetUIGenType(typeName)?.bothGeneric == true;
            }
            else
            {
                DGameEditorGUI.Note("请先在 UI 代码生成器设置中添加 UI 类型。");
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(m_className, new GUIContent("类名"));
                if (GUILayout.Button(new GUIContent("物体名", "使用当前物体的名称"), DGameEditorGUI.CompactButton,
                        GUILayout.Width(48f)))
                {
                    m_className.stringValue = target.name;
                }
            }

            if (bothGeneric)
            {
                EditorGUILayout.PropertyField(m_widgetTypeName, new GUIContent("Widget 类型"));
                EditorGUILayout.PropertyField(m_dataTypeName, new GUIContent("数据类型"));
            }

            DrawFolderField("组件目录", m_genCodePath);
            EditorGUILayout.PropertyField(m_isGenImpClass, new GUIContent("生成实现类", "是否同时生成实现类文件"));
            if (m_isGenImpClass.boolValue)
            {
                DrawFolderField("实现类目录", m_impCodePath);
            }
        }

        private void RebindComponents()
        {
            if (m_uiBindComponent == null) return;
            UIScriptGenerator.GenerateUIComponentScript();
            UIScriptGenerator.GenerateCSharpScript(false);
        }

        private static void DrawFolderField(string label, SerializedProperty pathProperty)
        {
            string path = pathProperty.stringValue;
            bool useObjectPicker = UIScriptGeneratorSettings.Instance?.UsePathObjectPicker == true;
            bool stacked = !useObjectPicker && EditorGUIUtility.currentViewWidth < 400f;
            if (stacked)
            {
                GUILayout.Label(new GUIContent(label, path), DGameEditorGUI.MutedLabel, GUILayout.Height(18));
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (useObjectPicker)
                {
                    var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
                    var picked = (DefaultAsset)EditorGUILayout.ObjectField(
                        new GUIContent(label, string.IsNullOrEmpty(path) ? "从项目窗口拖入文件夹" : path),
                        current, typeof(DefaultAsset), false, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                    if (picked != current)
                    {
                        string pickedPath = picked == null ? string.Empty : AssetDatabase.GetAssetPath(picked);
                        if (picked == null || AssetDatabase.IsValidFolder(pickedPath))
                        {
                            pathProperty.stringValue = pickedPath;
                        }
                        else
                        {
                            Debug.LogWarning($"只能选择项目内的文件夹：{pickedPath}");
                        }
                    }
                }
                else
                {
                    var content = stacked ? GUIContent.none : new GUIContent(label, path);
                    string next = EditorGUILayout.TextField(content, path, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                    if (next != path)
                    {
                        pathProperty.stringValue = next;
                    }
                    if (GUILayout.Button("选择", DGameEditorGUI.CompactButton, GUILayout.Width(48f)))
                    {
                        SelectFolder(label, pathProperty);
                    }
                }

                if (GUILayout.Button("默认", DGameEditorGUI.CompactButton, GUILayout.Width(48f)))
                {
                    string defaultPath = GetDefaultPathByPropertyType(pathProperty);
                    if (!string.IsNullOrEmpty(defaultPath))
                    {
                        pathProperty.stringValue = defaultPath;
                    }
                }
            }

            if (string.IsNullOrEmpty(pathProperty.stringValue))
            {
                DGameEditorGUI.Note($"{label}不能为空。", MessageType.Warning);
            }
        }

        private static void SelectFolder(string label, SerializedProperty pathProperty)
        {
            var serializedObjectRef = pathProperty.serializedObject;
            string propertyPath = pathProperty.propertyPath;
            string currentPath = pathProperty.stringValue;

            EditorApplication.delayCall += () =>
            {
                if (serializedObjectRef == null || serializedObjectRef.targetObject == null) return;
                var property = serializedObjectRef.FindProperty(propertyPath);
                if (property == null) return;

                var newPath = EditorUtility.OpenFolderPanel(label, currentPath, string.Empty);
                if (string.IsNullOrEmpty(newPath)) return;
                if (newPath.StartsWith(Application.dataPath))
                {
                    newPath = newPath.Replace(Application.dataPath, "Assets");
                }
                property.stringValue = newPath;
                property.serializedObject.ApplyModifiedProperties();
            };
        }

        private static string GetDefaultPathByPropertyType(SerializedProperty property)
        {
            // 通过属性名称来判断类型
            switch (property.name)
            {
                case "m_genCodePath":
                case "genCodePath":
                    return UIScriptGeneratorSettings.GetGenCodePath();

                case "m_impCodePath":
                case "impCodePath":
                    return UIScriptGeneratorSettings.GetImpCodePath();

                default:
                    // 如果无法识别属性类型，返回空字符串或当前值
                    Debug.LogWarning($"未知的属性类型: {property.name}，无法获取默认路径");
                    return property.stringValue;
            }
        }
    }
}
#endif
