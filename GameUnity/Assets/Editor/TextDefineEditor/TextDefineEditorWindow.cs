using System;
using System.Collections.Generic;
using System.IO;
using GameLogic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// 文本配置编辑器窗口 - 提供文本提取、生成、绑定等功能
    /// </summary>
    public class TextDefineEditorWindow : EditorWindow
    {
        // 视图状态
        private enum ToolTab
        {
            CodeExtract,    // 代码文本提取
            PrefabExtract,  // 预制体提取
        }

        private const string m_title = "文本处理工具";
        private const string m_menuPath = "DGame Tools/文本处理工具";

        private string m_filter = string.Empty;

        // 路径配置
        private const string m_defaultScriptPath = "Assets/Scripts/HotFix/GameLogic";
        private const string m_defaultPrefabPath = "Assets/BundleAssets/UI";
        private const string m_textDefinePath = "Assets/Scripts/HotFix/GameLogic/Module/TextModule/TextDefine.cs";
        private const string m_outputPath = "Assets/Editor/TextDefineEditor/Output/";
        private ToolTab m_currentTab = ToolTab.CodeExtract;

        // 代码提取选项
        private string m_scriptFolderPath = m_defaultScriptPath;
        private int m_startTextDefineId;
        private string m_tagPrefix = string.Empty;
        private bool m_useExistingText;
        private static int m_maxExistingId = 20000000;

        // 预制体提取选项
        private string m_prefabFolderPath = m_defaultPrefabPath;
        private int m_prefabStartId;
        private bool m_includeTextMeshPro = true;
        private bool m_useExistingBinders = false;
        private bool m_Include_m_Prefix_Node = false;
        private static int m_maxPrefabExistingId = 30000000;

        // 结果显示
        private Vector2 m_scrollPosition;
        private Vector2 m_prefabResultScrollPosition;

        [MenuItem(m_menuPath)]
        public static void ShowWindow()
        {
            var window = GetWindow<TextDefineEditorWindow>(m_title);
            window.minSize = new Vector2(600, 600);
            window.RefreshExistingData();
        }

        private void RefreshExistingData()
        {
            // m_existingTextConfigs = TextProcessorTool.LoadExistingTextConfigs();
            // m_maxExistingId = m_existingTextConfigs.Count > 0 ? m_existingTextConfigs.Keys.Max() : 0;
            var tempID = TextProcessorTool.GetLastTextDefineID(m_textDefinePath);
            m_maxExistingId = tempID > 0 ? tempID : m_maxExistingId;
            m_startTextDefineId = m_maxExistingId + 1;
            var tempPrefabID = TextProcessorTool.GetLastPrefabTextDefineID(m_textDefinePath);
            m_maxPrefabExistingId = tempPrefabID > 0 ? tempPrefabID : m_maxPrefabExistingId;
            m_prefabStartId = m_maxPrefabExistingId + 1;
        }

        private void OnGUI()
        {
            using var page = DGameEditorGUI.Page();
            DGameEditorGUI.Header(m_title, m_currentTab == ToolTab.CodeExtract ? "TextDefine" : "UITextIDBinder");
            using (new EditorGUILayout.HorizontalScope())
            {
                m_currentTab = (ToolTab)DGameEditorGUI.Tabs((int)m_currentTab, "代码提取", "预制体绑定");
                if (GUILayout.Button("打开输出目录", DGameEditorGUI.Button, GUILayout.Width(104)))
                {
                    if (Directory.Exists(m_outputPath))
                    {
                        EditorUtility.RevealInFinder(Path.GetFullPath(m_outputPath));
                    }
                    else
                    {
                        Debug.LogWarning($"文本生成路径不存在: {m_outputPath}");
                    }
                }
                if (GUILayout.Button("刷新数据", DGameEditorGUI.Button, GUILayout.Width(78)))
                {
                    RefreshExistingData();
                }
            }

            using (var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPosition))
            {
                m_scrollPosition = scroll.scrollPosition;
                if (m_currentTab == ToolTab.CodeExtract)
                {
                    DrawCodeExtractTab();
                }
                else
                {
                    DrawPrefabExtractTab();
                }
            }
            if (m_currentTab == ToolTab.PrefabExtract && TextProcessorTool.PrefabTextEntries.Count > 0)
            {
                DrawPrefabScanResults();
            }
        }

        private void DrawCodeExtractTab()
        {
            DrawFolderSelector(ref m_scriptFolderPath, "代码目录", m_defaultScriptPath);
            using (DGameEditorGUI.Panel("文本编号", $"当前最大 ID   {m_maxExistingId}"))
            {
                m_startTextDefineId = EditorGUILayout.IntField("起始 ID", m_startTextDefineId);
                m_tagPrefix = EditorGUILayout.TextField("标签前缀", m_tagPrefix);
                m_useExistingText = EditorGUILayout.Toggle("复用已有文本", m_useExistingText);
                DrawIdDiagnostic(m_startTextDefineId, m_maxExistingId);
            }

            DGameEditorGUI.Note("提取 G.R(\"文本\") 并改写为 TextDefine 引用，同步更新枚举与文本输出。");
            if (GUILayout.Button("开始提取并生成", DGameEditorGUI.PrimaryButton, GUILayout.Height(32)) && m_startTextDefineId != 0)
            {
                if (!Directory.Exists(m_outputPath))
                {
                    Directory.CreateDirectory(m_outputPath);
                }
                var outPath = Path.Combine(m_outputPath, $"CodeText_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                var options = new GRCodeExtractOptions
                {
                    ScriptFolderPath = m_scriptFolderPath,
                    StartId = m_startTextDefineId,
                    Tag = m_tagPrefix,
                    UseExistingText = m_useExistingText,
                    TextDefinePath = m_textDefinePath,
                    OutputPath = outPath
                };
                TextProcessorTool.ExtractGRFromCode(options);
            }
        }

        private void DrawPrefabExtractTab()
        {
            DrawFolderSelector(ref m_prefabFolderPath, "预制体目录", m_defaultPrefabPath);
            using (DGameEditorGUI.Panel("扫描范围", $"当前最大 ID   {m_maxPrefabExistingId}"))
            {
                m_prefabStartId = EditorGUILayout.IntField("起始 ID", m_prefabStartId);
                m_includeTextMeshPro = EditorGUILayout.Toggle("包含 TextMeshPro", m_includeTextMeshPro);
                m_Include_m_Prefix_Node = EditorGUILayout.Toggle("包含 m_ 或 _ 开头的节点", m_Include_m_Prefix_Node);
                DrawIdDiagnostic(m_prefabStartId, m_maxPrefabExistingId);
            }

            bool scanned = TextProcessorTool.PrefabTextEntries.Count > 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("扫描预制体文本", scanned ? DGameEditorGUI.Button : DGameEditorGUI.PrimaryButton))
                {
                    StartScanPrefabs();
                }
                if (scanned && GUILayout.Button("为全部未跳过项生成绑定", DGameEditorGUI.PrimaryButton))
                {
                    GeneratePrefabTextBinders();
                }
            }
        }

        private static void DrawIdDiagnostic(int start, int last)
        {
            if (start == 0)
            {
                DGameEditorGUI.Note("起始 ID 为 0 时不会开始提取。", MessageType.Warning);
            }
            else if (start <= last)
            {
                DGameEditorGUI.Note("起始 ID 落在已有编号范围内，请检查是否冲突。", MessageType.Warning);
            }
        }

        private static void DrawFolderSelector(ref string path, string label, string defaultPath)
        {
            using var panel = DGameEditorGUI.Panel(label);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(path, EditorStyles.textField, GUILayout.Height(22));
                if (GUILayout.Button("选择目录", DGameEditorGUI.CompactButton, GUILayout.Width(72)))
                {
                    string selected = EditorUtility.OpenFolderPanel(label, path, string.Empty);
                    if (!string.IsNullOrEmpty(selected))
                    {
                        path = PathHelper.MakeRelativePath(selected);
                    }
                }
                if (GUILayout.Button(new GUIContent("默认", defaultPath), DGameEditorGUI.CompactButton, GUILayout.Width(48)))
                {
                    path = defaultPath;
                }
            }
            if (!Directory.Exists(path))
            {
                DGameEditorGUI.Note("目录不存在，请重新选择。", MessageType.Warning);
            }
        }

        #region 预制体提取

        public static void StartScanPrefabs()
        {
            TextProcessorTool.SkippedTextObjects.Clear();
            var window = GetWindow<TextDefineEditorWindow>(m_title);
            window.ScanPrefabs();
        }

        private void ScanPrefabs()
        {
            if (m_prefabStartId != 0)
            {
                if (!Directory.Exists(m_outputPath))
                {
                    Directory.CreateDirectory(m_outputPath);
                }
                var outPath = Path.Combine(m_outputPath, $"PrefabText_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                var options = new PrefabExtractOptions()
                {
                    ScriptFolderPath = m_prefabFolderPath,
                    StartId = m_prefabStartId,
                    Tag = m_tagPrefix,
                    UseExistingText = m_useExistingBinders,
                    TextDefinePath = m_textDefinePath,
                    Include_m_Prefix_Node = m_Include_m_Prefix_Node,
                    IncludeTextMeshPro = m_includeTextMeshPro,
                    OutputPath = outPath
                };
                TextProcessorTool.ExtractFromPrefabs(options);
            }
        }

        #endregion

        #region 预制体扫描结果

        private void DrawPrefabScanResults()
        {
            using var panel = DGameEditorGUI.Panel("扫描结果",
                $"{TextProcessorTool.PrefabTextEntries.Count} 个预制体    已跳过 {TextProcessorTool.SkippedTextObjects.Count} 项");
            m_filter = DGameEditorGUI.Search(m_filter, "筛选预制体、节点、文本或 ID");
            if (m_filter.Length > 0)
            {
                DGameEditorGUI.Note("筛选只影响此列表，生成仍覆盖全部未跳过的项。", MessageType.None);
            }
            using var scroll = new EditorGUILayout.ScrollViewScope(m_prefabResultScrollPosition,
                GUILayout.Height(Mathf.Clamp(position.height * 0.32f, 144f, 420f)));
            m_prefabResultScrollPosition = scroll.scrollPosition;
            bool any = false;
            for (int i = 0; i < TextProcessorTool.PrefabTextEntries.Count; i++)
            {
                var entry = TextProcessorTool.PrefabTextEntries[i];
                if (entry?.NoBinderTextObjects == null)
                {
                    continue;
                }
                for (int j = 0; j < entry.NoBinderTextObjects.Count; j++)
                {
                    var item = entry.NoBinderTextObjects[j];
                    if (item == null || TextProcessorTool.SkippedTextObjects.Contains(item))
                    {
                        continue;
                    }
                    string text = entry.NoBinderTextContents[j];
                    string id = entry.BinderTextIDs[j].ToString();
                    if (m_filter.Length != 0 && !Matches(entry.PrefabName) && !Matches(item.name) && !Matches(text) && !Matches(id))
                    {
                        continue;
                    }
                    any = true;
                    using var row = new EditorGUILayout.HorizontalScope();
                    using (new EditorGUILayout.VerticalScope())
                    {
                        GUILayout.Label(new GUIContent($"{entry.PrefabName}  /  {item.name}    ·    {id}", entry.PrefabPath),
                            DGameEditorGUI.MutedLabel, GUILayout.MinWidth(80));
                        GUILayout.Label(text, EditorStyles.wordWrappedLabel, GUILayout.MinWidth(80));
                    }
                    if (GUILayout.Button("定位", DGameEditorGUI.Button, GUILayout.Width(54)))
                    {
                        LocateTextObject(entry, item);
                    }
                    if (GUILayout.Button("跳过", DGameEditorGUI.Button, GUILayout.Width(54)))
                    {
                        TextProcessorTool.SkippedTextObjects.Add(item);
                        ScanPrefabs();
                        return;
                    }
                }
            }
            if (!any)
            {
                DGameEditorGUI.Note("没有匹配的文本。", MessageType.None);
            }
        }

        private bool Matches(string value) => value?.IndexOf(m_filter, StringComparison.OrdinalIgnoreCase) >= 0;

        private void LocateTextObject(PrefabTextEntry entry, GameObject item)
        {
            if (!PrefabUtility.IsPartOfPrefabAsset(entry.prefab))
            {
                Debug.LogWarning("The selected object is not part of a prefab.");
                return;
            }

            PrefabStage stage = PrefabStageUtility.OpenPrefab(entry.PrefabPath);
            if (stage != null)
            {
                var child = FindChild(stage.prefabContentsRoot.transform, entry.prefab.transform, item.transform);
                EditorGUIUtility.PingObject(child.gameObject);
                Selection.activeGameObject = child.gameObject;
            }
        }

        /// <summary>
        /// 保存预制体并添加Binder
        /// </summary>
        private void SavePrefabWithBinder(PrefabTextEntry prefabEntry, GameObject textObj, int index)
        {
            if (prefabEntry.prefab == null || textObj == null)
            {
                Debug.LogWarning("预制体或文本对象无效");
                return;
            }

            // 添加UITextIDBinder组件
            var binder = textObj.GetComponent<UITextIDBinder>();
            if (binder == null)
            {
                binder = textObj.AddComponent<UITextIDBinder>();
            }

            binder.TextID = prefabEntry.BinderTextIDs[index];
            binder.UpdateTextContent();

            // 标记对象为脏
            EditorUtility.SetDirty(textObj);

            // 标记预制体为脏，保存更改
            EditorUtility.SetDirty(prefabEntry.prefab);
            AssetDatabase.SaveAssets();

            // 刷新当前打开的预制体阶段
            var currentStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (currentStage != null)
            {
                EditorUtility.SetDirty(currentStage.prefabContentsRoot);
                currentStage.ClearDirtiness();
            }

            Debug.Log($"已保存预制体 {prefabEntry.PrefabName}，为 {textObj.name} 添加了 UITextIDBinder");
        }

        /// <summary>
        /// 批量生成预制体TextBinder
        /// </summary>
        private void GeneratePrefabTextBinders()
        {
            int successCount = 0;
            int skipCount = 0;

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < TextProcessorTool.PrefabTextEntries.Count; i++)
                {
                    var prefabEntry = TextProcessorTool.PrefabTextEntries[i];
                    if (prefabEntry?.prefab == null || prefabEntry.NoBinderTextObjects == null)
                        continue;

                    for (int j = 0; j < prefabEntry.NoBinderTextObjects.Count; j++)
                    {
                        var textObj = prefabEntry.NoBinderTextObjects[j];

                        // 跳过已标记跳过的对象
                        if (textObj == null || TextProcessorTool.SkippedTextObjects.Contains(textObj))
                        {
                            skipCount++;
                            continue;
                        }

                        // 添加UITextIDBinder组件
                        var binder = textObj.GetComponent<UITextIDBinder>();
                        if (binder == null)
                        {
                            binder = textObj.AddComponent<UITextIDBinder>();
                        }
                        binder.TextID = prefabEntry.BinderTextIDs[j];
                        binder.UpdateTextContent();

                        EditorUtility.SetDirty(prefabEntry.prefab);
                        successCount++;
                    }
                }

                TextProcessorTool.ConfirmExtractFromPrefabs();
                AssetDatabase.SaveAssets();
                Debug.Log($"批量生成完成：成功添加 {successCount} 个Binder，跳过 {skipCount} 个");
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            // 清空数据
            TextProcessorTool.PrefabTextEntries.Clear();
            TextProcessorTool.SkippedTextObjects.Clear();
        }

        private Transform FindChild(Transform lhs, Transform rhs, Transform rhsChild)
        {
            List<Transform> list = new List<Transform>();
            List<int> indexList = new List<int>();
            var trans = rhsChild;
            while (trans != null && trans != rhs)
            {
                list.Add(trans);
                indexList.Add(trans.GetSiblingIndex());

                trans = trans.parent;
            }

            var curTrans = lhs.transform;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                curTrans = curTrans.GetChild(indexList[i]);
            }
            return curTrans;
        }

        #endregion
    }
}
