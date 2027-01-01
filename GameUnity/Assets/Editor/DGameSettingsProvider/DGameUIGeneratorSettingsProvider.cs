using System.Collections.Generic;
using DGame;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

public static class DGameUIGeneratorSettingsProvider
{
    [MenuItem("DGame Tools/Settings/UI代码生成器设置", priority = 1)]
    public static void OpenUIGeneratorSettings() => SettingsService.OpenProjectSettings(settingsPath);

    private const string settingsPath = "Project/DGame/UI代码生成器设置";

    // UI状态
    private static bool m_showBasicSettings = true;
    private static bool m_showCodeSettings = true;
    private static bool m_showRuleSettings = true;
    private static bool m_showuiGenTypeList = true;
    private static ReorderableList m_reorderableList;
    private static ReorderableList m_uiGenTypeRecoedList;
    private static Vector2 m_scrollPosition;
    private static string s_nodeName = string.Empty;

    private static SerializedProperty m_useBindComponentProperty;
    private static SerializedProperty m_usePathObjectPickerProperty;
    private static SerializedObject m_serializedObject;

    [SettingsProvider]
    public static SettingsProvider CreateUIGeneratorSettingsProvider()
    {
        return new SettingsProvider(settingsPath, SettingsScope.Project)
        {
            label = "[DGame] UI代码生成器",
            activateHandler = (searchContext, rootElement) =>
            {
                var uiScriptGeneratorSettings = UIScriptGeneratorSettings.Instance;
                m_serializedObject = new SerializedObject(uiScriptGeneratorSettings);
                m_useBindComponentProperty = m_serializedObject.FindProperty("useBindComponent");
                m_usePathObjectPickerProperty = m_serializedObject.FindProperty("usePathObjectPicker");
            },
            deactivateHandler = () =>
            {
                // ReorderableList 的回调引用本次激活的 SerializedObject，重开时必须一起换绑。
                m_reorderableList = null;
                m_uiGenTypeRecoedList = null;
                m_serializedObject?.Dispose();
                m_serializedObject = null;
            },
            guiHandler = (searchContext) =>
            {
                using var page = DGameEditorGUI.Page();
                var settings = UIScriptGeneratorSettings.Instance;
                if (settings == null)
                {
                    DGameEditorGUI.Note("未找到 UI 代码生成器设置文件。", MessageType.Error);
                    return;
                }

                m_serializedObject.UpdateIfRequiredOrScript();
                DGameEditorGUI.Header("UI 代码生成器",
                    m_useBindComponentProperty.boolValue ? "组件绑定已启用" : "组件绑定已关闭");
                using var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPosition);
                m_scrollPosition = scroll.scrollPosition;
                DGameEditorGUI.Foldout(DrawBasicSettings, "基础设置", ref m_showBasicSettings);
                DGameEditorGUI.Foldout(DrawCodeSettings, "代码设置", ref m_showCodeSettings, settings.NameSpace);
                if (m_useBindComponentProperty.boolValue)
                {
                    DGameEditorGUI.Foldout(() => DrawUIGenTypesReorderableList(m_serializedObject),
                        "UI 类型", ref m_showuiGenTypeList, $"{settings.UIGenTypes?.Count ?? 0} 项");
                }

                DGameEditorGUI.Foldout(() => DrawRuleSettings(settings.ScriptGenerateRulers),
                    "生成规则", ref m_showRuleSettings, $"{settings.ScriptGenerateRulers?.Count ?? 0} 条");
                m_serializedObject.ApplyModifiedProperties();
                DrawStatistics(settings);
            },
            keywords = new HashSet<string>(new[] {
                "DGame", "Settings", "UI", "Generator", "代码生成",
                "UI生成", "脚本生成", "UI代码", "自动生成"
            })
        };
    }

    private static void DrawBasicSettings()
    {
        var uiRootProperty = m_serializedObject.FindProperty("uiRoot");
        EditorGUILayout.PropertyField(uiRootProperty, new GUIContent("UI 根预制体", "创建 UIRoot 时使用的预制体"));
        if (uiRootProperty.objectReferenceValue == null)
        {
            DGameEditorGUI.Note("创建 UIRoot 前需要指定根预制体。", MessageType.Warning);
        }

        EditorGUILayout.PropertyField(m_useBindComponentProperty,
            new GUIContent("启用组件绑定", "是否自动生成组件绑定代码"));
        if (m_usePathObjectPickerProperty != null)
        {
            using (new EditorGUI.DisabledScope(!m_useBindComponentProperty.boolValue))
            {
                EditorGUILayout.PropertyField(m_usePathObjectPickerProperty,
                    new GUIContent("拖曳选择路径", "勾选后，代码生成路径改为可拖曳的项目内文件夹"));
            }
        }
    }

    private static void DrawCodeSettings()
    {
        if (m_useBindComponentProperty.boolValue)
        {
            bool useObjectPicker = m_usePathObjectPickerProperty != null && m_usePathObjectPickerProperty.boolValue;
            var genCodePathProperty = m_serializedObject.FindProperty("genCodePath");
            genCodePathProperty.stringValue = useObjectPicker
                ? DrawAssetFolderField("组件代码目录", "组件代码将生成到此目录", genCodePathProperty.stringValue)
                : DrawEnhancedFolderField("组件代码目录", "组件代码将生成到此目录", genCodePathProperty.stringValue);

            var impCodePathProperty = m_serializedObject.FindProperty("impCodePath");
            impCodePathProperty.stringValue = useObjectPicker
                ? DrawAssetFolderField("实现类目录", "实现类代码将生成到此目录", impCodePathProperty.stringValue)
                : DrawEnhancedFolderField("实现类目录", "实现类代码将生成到此目录", impCodePathProperty.stringValue);
            EditorGUILayout.Space(4);
        }

        EditorGUILayout.PropertyField(m_serializedObject.FindProperty("nameSpace"),
            new GUIContent("命名空间", "生成代码的命名空间"));
        EditorGUILayout.PropertyField(m_serializedObject.FindProperty("widgetName"),
            new GUIContent("Widget 标记", "与代码风格前缀组合，匹配的节点作为独立 Widget 处理"));
        EditorGUILayout.PropertyField(m_serializedObject.FindProperty("codeStyle"),
            new GUIContent("代码风格", "生成的代码风格模板"));
    }

    private static void DrawRuleSettings(List<UIScriptGenerateRuler> rules)
    {
        bool previousChanged = GUI.changed;
        s_nodeName = DGameEditorGUI.Search(s_nodeName, "输入节点名预览匹配结果，如 m_btnClose");
        GUI.changed = previousChanged;
        if (rules == null || rules.Count == 0)
        {
            DGameEditorGUI.Note("生成规则为空，无法生成 UI 脚本。", MessageType.Warning);
        }
        else
        {
            if (!string.IsNullOrEmpty(s_nodeName))
            {
                int index = rules.FindIndex(rule => s_nodeName.StartsWith(rule.uiElementRegex ?? string.Empty));
                if (index >= 0)
                {
                    var match = rules[index];
                    DGameEditorGUI.KeyValue("首条匹配", $"#{index + 1}  {match.uiElementRegex} → {match.componentName}");
                }
                else
                {
                    DGameEditorGUI.Note("没有匹配的节点前缀。", MessageType.Warning);
                }
            }

            DrawRuleWarning(rules);
        }

        DrawEnhancedReorderableList(m_serializedObject);
    }

    // 与 GenerationRules.TryMatchRule 一样，按列表顺序取首个匹配的前缀。
    private static void DrawRuleWarning(List<UIScriptGenerateRuler> rules)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            string prefix = rules[i].uiElementRegex;
            if (string.IsNullOrEmpty(prefix))
            {
                DGameEditorGUI.Note($"第 {i + 1} 条前缀为空，会匹配所有剩余节点。", MessageType.Warning);
                return;
            }

            for (int j = 0; j < i; j++)
            {
                string earlier = rules[j].uiElementRegex;
                if (prefix.StartsWith(earlier))
                {
                    DGameEditorGUI.Note(prefix == earlier
                        ? $"第 {i + 1} 条与第 {j + 1} 条的前缀「{prefix}」重复。"
                        : $"第 {i + 1} 条「{prefix}」会先匹配第 {j + 1} 条「{earlier}」，请将长前缀移到前面。",
                        MessageType.Warning);
                    return;
                }
            }
        }
    }

    private static void DrawStatistics(UIScriptGeneratorSettings settings)
    {
        using var panel = DGameEditorGUI.Panel("配置概览");
        string root = settings.UIRoot == null ? string.Empty : AssetDatabase.GetAssetPath(settings.UIRoot).Replace('\\', '/');
        string prefix = UIScriptGeneratorSettings.GetPrefixNameByCodeStyle(settings.CodeStyle);
        DGameEditorGUI.Metrics(("组件绑定", settings.UseBindComponent ? "启用" : "禁用"),
            ("生成规则", $"{settings.ScriptGenerateRulers?.Count ?? 0} 条"), ("Widget 前缀", prefix + settings.WidgetName));
        DGameEditorGUI.KeyValue("命名空间", settings.NameSpace);
        DGameEditorGUI.KeyValue("UI 根预制体", root, true);
        DGameEditorGUI.KeyValue("组件代码目录", settings.GenCodePath, true);
        DGameEditorGUI.KeyValue("实现类目录", settings.ImpCodePath, true);
    }

    private static string DrawEnhancedFolderField(string label, string tooltip, string path)
    {
        GUILayout.Label(new GUIContent(label, tooltip), DGameEditorGUI.MutedLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            path = EditorGUILayout.TextField(path, GUILayout.ExpandWidth(true));
            var buttonGUIContent = new GUIContent("选择", EditorGUIUtility.IconContent("Folder Icon").image);
            if (GUILayout.Button(buttonGUIContent, DGameEditorGUI.Button,
                    GUILayout.Width(66f), GUILayout.Height(EditorGUIUtility.singleLineHeight)))
            {
                string newPath = EditorUtility.OpenFolderPanel(label, Application.dataPath, string.Empty);
                if (!string.IsNullOrEmpty(newPath))
                {
                    if (newPath.StartsWith(Application.dataPath))
                    {
                        newPath = newPath.Replace(Application.dataPath, "Assets");
                    }
                    path = newPath;
                }
            }
        }

        if (string.IsNullOrEmpty(path))
        {
            DGameEditorGUI.Note($"{label}为空。", MessageType.Warning);
        }

        return path;
    }

    private static string DrawAssetFolderField(string label, string tooltip, string path)
    {
        EditorGUILayout.BeginHorizontal();
        {
            var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
            var picked = (DefaultAsset)EditorGUILayout.ObjectField(
                new GUIContent(label, tooltip), current, typeof(DefaultAsset), false, GUILayout.ExpandWidth(true));

            if (picked != null)
            {
                var pickedPath = AssetDatabase.GetAssetPath(picked);
                if (AssetDatabase.IsValidFolder(pickedPath))
                {
                    path = pickedPath;
                }
                else
                {
                    Debug.LogWarning($"只能选择项目内的文件夹：{pickedPath}");
                }
            }
            else if (current != null)
            {
                path = string.Empty;
            }
        }
        EditorGUILayout.EndHorizontal();

        if (string.IsNullOrEmpty(path))
        {
            DGameEditorGUI.Note($"{label}为空。", MessageType.Warning);
        }

        return path;
    }

    private static (Rect preview, Rect name, Rect option, Rect flag) GetColumns(Rect rect, bool types, bool header)
    {
        if (header)
        {
            rect.xMin += 14f; // 表头不带拖动手柄
        }
        else
        {
            rect.y += 2f;
            rect.height = EditorGUIUtility.singleLineHeight;
        }

        const float gap = 4f;
        float previewWidth = rect.width < 420f ? 28f : rect.width * (types ? 0.42f : 0.30f);
        var preview = new Rect(rect.x, rect.y, previewWidth, rect.height);
        var flag = new Rect(rect.xMax - 52f, rect.y, 52f, rect.height);
        float remaining = flag.x - preview.xMax - 3 * gap;
        float optionWidth = types ? 42f : remaining * 0.56f;
        var option = new Rect(flag.x - gap - optionWidth, rect.y, optionWidth, rect.height);
        var name = new Rect(preview.xMax + gap, rect.y, remaining - optionWidth, rect.height);
        return (preview, name, option, flag);
    }

    private static void DrawListHeader(Rect rect, bool types)
    {
        var (preview, name, option, flag) = GetColumns(rect, types, true);
        GUI.Label(preview, preview.width < 30f ? "#" : types ? "继承示例" : "规则名称", DGameEditorGUI.MutedLabel);
        GUI.Label(name, types ? "UI 基类名" : "节点前缀", DGameEditorGUI.MutedLabel);
        GUI.Label(option, types ? "泛型" : "组件类型", DGameEditorGUI.MutedLabel);
        GUI.Label(flag, types ? "双泛型" : "Widget", DGameEditorGUI.MutedLabel);
    }

    private static void DrawPreview(Rect rect, int index, string text)
    {
        string label = rect.width < 30f ? $"{index + 1}" : $"{index + 1}  {text}";
        if (rect.width < 30f)
        {
            GUI.Label(rect, new GUIContent(label, text), DGameEditorGUI.MutedLabel);
        }
        else
        {
            DGameEditorGUI.Caption(rect, label, DGameEditorGUI.MutedLabel);
        }
    }

    private static void DrawEnhancedReorderableList(SerializedObject serializedObject)
    {
        SerializedProperty ruleListProperty = serializedObject.FindProperty("scriptGenerateRulers");
        if (ruleListProperty == null) return;

        if (m_reorderableList == null)
        {
            m_reorderableList = new ReorderableList(serializedObject, ruleListProperty, true, true, true, true)
            {
                drawHeaderCallback = rect => DrawListHeader(rect, false),
                drawElementCallback = (Rect rect, int index, bool isActive, bool isFocused) =>
                {
                    EditorGUI.BeginChangeCheck();
                    SerializedProperty element = ruleListProperty.GetArrayElementAtIndex(index);
                    var (preview, name, option, flag) = GetColumns(rect, false, false);
                    SerializedProperty prefix = element.FindPropertyRelative("uiElementRegex");
                    DrawPreview(preview, index, GetRuleDisplayName(prefix.stringValue));
                    EditorGUI.PropertyField(name, prefix, GUIContent.none);
                    EditorGUI.PropertyField(option, element.FindPropertyRelative("componentName"), GUIContent.none);
                    EditorGUI.PropertyField(flag, element.FindPropertyRelative("isUIWidget"), GUIContent.none);

                    if (EditorGUI.EndChangeCheck())
                    {
                        serializedObject.ApplyModifiedProperties();
                        EditorUtility.SetDirty(serializedObject.targetObject);
                        AssetDatabase.SaveAssets();
                    }
                },

                elementHeight = EditorGUIUtility.singleLineHeight + 6,

                onChangedCallback = (ReorderableList list) =>
                {
                    serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(serializedObject.targetObject);
                },

                onAddCallback = (ReorderableList list) =>
                {
                    int newIndex = list.serializedProperty.arraySize;
                    list.serializedProperty.arraySize++;
                    list.index = newIndex;

                    // 设置默认值
                    SerializedProperty newElement = list.serializedProperty.GetArrayElementAtIndex(newIndex);
                    newElement.FindPropertyRelative("uiElementRegex").stringValue = "m_go";
                    newElement.FindPropertyRelative("componentName").enumValueIndex = 0;
                    newElement.FindPropertyRelative("isUIWidget").boolValue = false;

                    serializedObject.ApplyModifiedProperties();
                },

                onRemoveCallback = (ReorderableList list) =>
                {
                    if (EditorUtility.DisplayDialog("确认删除", "确定要删除这条生成规则吗？", "删除", "取消"))
                    {
                        ReorderableList.defaultBehaviours.DoRemoveButton(list);
                        serializedObject.ApplyModifiedProperties();
                    }
                }
            };
        }

        m_reorderableList.DoLayoutList();

        if (serializedObject.ApplyModifiedProperties())
        {
            EditorUtility.SetDirty(serializedObject.targetObject);
        }
    }

    private static void DrawUIGenTypesReorderableList(SerializedObject serializedObject)
    {
        SerializedProperty ruleListProperty = serializedObject.FindProperty("uiGenTypes");
        if (ruleListProperty == null) return;

        if (m_uiGenTypeRecoedList == null)
        {
            m_uiGenTypeRecoedList = new ReorderableList(serializedObject, ruleListProperty, true, true, true, true)
            {
                drawHeaderCallback = rect => DrawListHeader(rect, true),
                drawElementCallback = (Rect rect, int index, bool isActive, bool isFocused) =>
                {
                    EditorGUI.BeginChangeCheck();
                    SerializedProperty element = ruleListProperty.GetArrayElementAtIndex(index);
                    var (preview, name, option, flag) = GetColumns(rect, true, false);
                    SerializedProperty typeName = element.FindPropertyRelative("uiTypeName");
                    SerializedProperty generic = element.FindPropertyRelative("isGeneric");
                    SerializedProperty both = element.FindPropertyRelative("bothGeneric");
                    string suffix = both.boolValue ? "<TItem, TData>" : generic.boolValue ? "<TSelf>" : string.Empty;
                    DrawPreview(preview, index, typeName.stringValue + suffix);
                    EditorGUI.PropertyField(name, typeName, GUIContent.none);
                    EditorGUI.PropertyField(option, generic, GUIContent.none);
                    EditorGUI.PropertyField(flag, both, GUIContent.none);

                    if (EditorGUI.EndChangeCheck())
                    {
                        serializedObject.ApplyModifiedProperties();
                        EditorUtility.SetDirty(serializedObject.targetObject);
                        AssetDatabase.SaveAssets();
                    }
                },

                elementHeight = EditorGUIUtility.singleLineHeight + 6,

                onChangedCallback = (ReorderableList list) =>
                {
                    serializedObject.ApplyModifiedProperties();
                    EditorUtility.SetDirty(serializedObject.targetObject);
                },

                onAddCallback = (ReorderableList list) =>
                {
                    int newIndex = list.serializedProperty.arraySize;
                    list.serializedProperty.arraySize++;
                    list.index = newIndex;

                    // 设置默认值
                    SerializedProperty newElement = list.serializedProperty.GetArrayElementAtIndex(newIndex);
                    newElement.FindPropertyRelative("uiTypeName").stringValue = "UIWindow";
                    newElement.FindPropertyRelative("isGeneric").boolValue = false;
                    newElement.FindPropertyRelative("bothGeneric").boolValue = false;

                    serializedObject.ApplyModifiedProperties();
                },

                onRemoveCallback = (ReorderableList list) =>
                {
                    if (EditorUtility.DisplayDialog("确认删除", "确定要删除这条生成规则吗？", "删除", "取消"))
                    {
                        ReorderableList.defaultBehaviours.DoRemoveButton(list);
                        serializedObject.ApplyModifiedProperties();
                    }
                }
            };
        }

        m_uiGenTypeRecoedList.DoLayoutList();

        if (serializedObject.ApplyModifiedProperties())
        {
            EditorUtility.SetDirty(serializedObject.targetObject);
        }
    }

    private static string GetRuleDisplayName(string regex)
    {
        if (string.IsNullOrEmpty(regex)) return "新规则";

        // 显示名称不参与生成器的前缀匹配。
        bool Contains(string part) => regex.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;
        if (Contains("Btn")) return "按钮规则";
        if (Contains("Text") || Contains("Label")) return "文本规则";
        if (Contains("Img") || Contains("Image")) return "图片规则";
        if (Contains("Slider")) return "滑动条规则";
        if (Contains("Toggle")) return "开关规则";
        if (Contains("Input")) return "输入框规则";

        return regex.Length > 10 ? regex.Substring(0, 10) + "..." : regex;
    }
}
