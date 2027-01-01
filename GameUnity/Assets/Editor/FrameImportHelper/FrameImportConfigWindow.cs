using System.Collections.Generic;
using GameLogic;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    public class FrameImportConfigWindow : EditorWindow
    {
        [MenuItem("DGame Tools/GenerateTools/序列帧资源导入配置窗口")]
        public static void ShowWindow()
        {
            var window = GetWindow<FrameImportConfigWindow>();
            window.titleContent = new GUIContent(" 序列帧资源导入配置窗口", EditorGUIUtility.IconContent("Settings").image);
            window.minSize = new Vector2(450, 400);
        }

        private Vector2 m_scrollPos = Vector2.zero;
        private SerializedObject m_serializedObject;
        private readonly HashSet<FrameAnimName> m_seen = new HashSet<FrameAnimName>();

        private void OnDisable()
        {
            m_serializedObject?.Dispose();
            m_serializedObject = null;
        }

        private void OnGUI()
        {
            var config = FrameImportConfig.Instance;
            if (m_serializedObject == null || m_serializedObject.targetObject != config)
            {
                m_serializedObject?.Dispose();
                m_serializedObject = new SerializedObject(config);
            }

            using var page = DGameEditorGUI.Page();
            DGameEditorGUI.Header("序列帧导入", FrameImportConfig.GetFrameSpriteExtensionName());
            using var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPos);
            m_scrollPos = scroll.scrollPosition;
            DGameEditorGUI.Metrics(("动作", config.FrameAnimNames.Count.ToString()),
                ("锚点优先级", config.RestPivotOrders.Count.ToString()), ("单动作容量", config.spriteMaxCapacity.ToString()));

            EditorGUI.BeginChangeCheck();
            using (DGameEditorGUI.Panel("目录"))
            {
                config.usePathObjectPicker = EditorGUILayout.Toggle(
                    new GUIContent("拖放选择路径", "勾选后可直接拖入项目内的目录"), config.usePathObjectPicker);
                config.ImportFrameRootDir = DrawFolderField("序列帧根目录", "FolderOpened Icon", config.ImportFrameRootDir);
                config.frameConfigGenerateDir = DrawFolderField("配置输出目录", "FolderOpened Icon", config.frameConfigGenerateDir);
                if (!AssetDatabase.IsValidFolder(config.ImportFrameRootDir))
                {
                    DGameEditorGUI.Note("序列帧根目录无效，请选择项目内现有目录。", MessageType.Warning);
                }
            }

            using (DGameEditorGUI.Panel("导入限制"))
            {
                config.frameSpriteExtensionName = (FrameSpriteExtensionName)EditorGUILayout.EnumPopup(
                    "图片格式", config.frameSpriteExtensionName);
                config.spriteMaxSize = EditorGUILayout.IntField("最大边长（px）", config.spriteMaxSize);
                config.spriteMaxCapacity = EditorGUILayout.IntField("单动作最大帧数", config.spriteMaxCapacity);
                if (config.spriteMaxSize < 1 || config.spriteMaxCapacity < 1)
                {
                    DGameEditorGUI.Note("当前限制会让非空序列帧触发导入警告。", MessageType.Warning);
                }
            }
            bool changed = EditorGUI.EndChangeCheck();
            using (DGameEditorGUI.Panel("动作与锚点"))
            {
                m_serializedObject.Update();
                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(m_serializedObject.FindProperty("frameAnimNames"), new GUIContent("动作名称"), true);
                    EditorGUILayout.PropertyField(m_serializedObject.FindProperty("restPivotOrders"), new GUIContent("重置锚点查找顺序"), true);
                }
                changed |= m_serializedObject.ApplyModifiedProperties();
                CheckDuplicates(config.FrameAnimNames, "动作名称");
                CheckDuplicates(config.RestPivotOrders, "锚点顺序");
            }
            if (changed)
            {
                FrameImportConfig.Save();
                AssetDatabase.Refresh();
            }
        }

        private void CheckDuplicates(List<FrameAnimName> names, string title)
        {
            m_seen.Clear();
            foreach (var name in names)
            {
                if (!m_seen.Add(name))
                {
                    DGameEditorGUI.Note($"{title}包含重复项  {name}", MessageType.Warning);
                    break;
                }
            }
        }

        private string DrawFolderField(string label, string labelIcon, string path)
        {
            using var horizontalScope = new EditorGUILayout.HorizontalScope();
            var labelGUIContent = new GUIContent(" " + label, EditorGUIUtility.IconContent(labelIcon).image);

            if (FrameImportConfig.Instance.usePathObjectPicker)
            {
                var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
                var picked = (DefaultAsset)EditorGUILayout.ObjectField(
                    labelGUIContent, current, typeof(DefaultAsset), false);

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
                return path;
            }

            var buttonGUIContent = new GUIContent("选择", EditorGUIUtility.IconContent("Folder Icon").image);
            path = EditorGUILayout.TextField(labelGUIContent, path);

            if (GUILayout.Button(buttonGUIContent, DGameEditorGUI.CompactButton, GUILayout.Width(62)))
            {
                var newPath = EditorUtility.OpenFolderPanel(label, Application.dataPath, string.Empty);

                if (string.IsNullOrEmpty(newPath))
                {
                    return path;
                }

                if (newPath.StartsWith(Application.dataPath))
                {
                    path = "Assets" + newPath.Substring(Application.dataPath.Length);
                }
                else
                {
                    Debug.LogError("路径不在Unity项目内: " + newPath);
                }
            }
            return path;
        }
    }
}
