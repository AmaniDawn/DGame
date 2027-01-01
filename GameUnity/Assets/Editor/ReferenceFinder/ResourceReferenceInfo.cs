using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

#if UNITY_6000_2_OR_NEWER
using TreeViewState = UnityEditor.IMGUI.Controls.TreeViewState<int>;
#endif

#pragma warning disable UAC1001

namespace DGame
{
    internal sealed class ResourceReferenceInfo : EditorWindow
    {
        private const string IS_DEPEND_PREF_KEY = "ReferenceFinderData_IsDepend";
        public static readonly ReferenceFinderData Data = new ReferenceFinderData();
        private static bool _initializedData;

        [SerializeField]
        private TreeViewState _treeViewState;

        public bool needUpdateAssetTree;
        public bool needUpdateState = true;
        public List<string> selectedAssetGuid = new List<string>();
        private readonly HashSet<string> _brotherAssetIsAdd = new HashSet<string>();
        private readonly HashSet<string> _parentAssetIsAdd = new HashSet<string>();
        private readonly HashSet<string> _updatedAssetSet = new HashSet<string>();
        private readonly Dictionary<string, ListInfo> _artInfo = new Dictionary<string, ListInfo>();
        private bool _isDepend;
        private string m_searchText = string.Empty;
        private int m_assetCount;
        private int m_issueCount;
        public AssetTreeView mAssetTreeView;

        private void OnEnable()
        {
            _isDepend = PlayerPrefs.GetInt(IS_DEPEND_PREF_KEY, 0) == 1;
            minSize = new Vector2(420f, 300f);
        }

        private void OnGUI()
        {
            using (DGameEditorGUI.Page())
            {
                UpdateDragAssets();
                UpdateAssetTree();
                bool hasIssues = mAssetTreeView != null && needUpdateState && m_issueCount > 0;
                var status = mAssetTreeView == null ? "等待选择" : hasIssues ? $"{m_issueCount} 项缓存异常" : $"{selectedAssetGuid.Count} 个起点";
                DGameEditorGUI.Header("查找资产引用", status, hasIssues ? MessageType.Warning : MessageType.None, "Search Icon");
                DrawOptionBar();
                if (mAssetTreeView == null)
                {
                    DGameEditorGUI.Note("拖入资源或文件夹，或在 Project 中选中后按 F10。");
                    return;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    m_searchText = DGameEditorGUI.Search(m_searchText, "按资源名称或路径搜索");
                    if (mAssetTreeView.searchString != m_searchText)
                        mAssetTreeView.searchString = m_searchText;

                    using (new EditorGUI.DisabledScope(!string.IsNullOrEmpty(m_searchText)))
                    {
                        if (GUILayout.Button("展开", DGameEditorGUI.Button, GUILayout.Width(54f)))
                            mAssetTreeView.ExpandAll();
                        if (GUILayout.Button("折叠", DGameEditorGUI.Button, GUILayout.Width(54f)))
                            mAssetTreeView.CollapseAll();
                    }
                }

                int rows = mAssetTreeView.GetRows().Count;
                using (new EditorGUILayout.HorizontalScope())
                {
                    var scope = string.IsNullOrEmpty(m_searchText) ? "可见" : "匹配";
                    var summary = $"{scope} {rows} 行";
                    if (needUpdateState)
                        summary += $"    全树去重 {m_assetCount} 项";
                    if (hasIssues)
                        summary += $"    {selectedAssetGuid.Count} 个起点";
                    GUILayout.Label(summary, DGameEditorGUI.MutedLabel, GUILayout.ExpandWidth(false));
                    if (position.width >= 550f)
                    {
                        GUILayout.FlexibleSpace();
                        GUILayout.Label("双击定位 · 右键复制路径或 GUID", DGameEditorGUI.MutedLabel, GUILayout.ExpandWidth(false));
                    }
                }

                var rect = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                mAssetTreeView.OnGUI(rect);
                if (rows == 0 && !string.IsNullOrEmpty(m_searchText))
                {
                    rect.yMin += mAssetTreeView.multiColumnHeader.height + 12f;
                    GUI.Label(rect, "没有匹配的资源。", EditorStyles.centeredGreyMiniLabel);
                }
            }
        }

        [MenuItem("DGame Tools/性能分析工具/查找资产引用 _F10", false, 100)]
        public static void FindRef()
        {
            InitDataIfNeeded();
            OpenWindow();
            ResourceReferenceInfo window = GetWindow<ResourceReferenceInfo>();
            window.UpdateSelectedAssets(Selection.objects);
        }

        private static void OpenWindow()
        {
            ResourceReferenceInfo window = GetWindow<ResourceReferenceInfo>();
            window.wantsMouseMove = false;
            window.titleContent = new GUIContent("查找资产引用");
            window.Show();
            window.Focus();
            SortHelper.Init();
        }

        private static void InitDataIfNeeded()
        {
            if (!_initializedData)
            {
                if (!Data.ReadFromCache())
                    Data.CollectDependenciesInfo();
                _initializedData = true;
            }
        }

        private void UpdateSelectedAssets(Object[] objects)
        {
            var selection = new List<string>();
            foreach (Object obj in objects)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (string.IsNullOrEmpty(path))
                    continue;

                if (Directory.Exists(path))
                {
                    string[] folder = { path };
                    string[] guids = AssetDatabase.FindAssets(null, folder);
                    foreach (string guid in guids)
                    {
                        if (!selection.Contains(guid) && !Directory.Exists(AssetDatabase.GUIDToAssetPath(guid)))
                            selection.Add(guid);
                    }
                }
                else
                {
                    string guid = AssetDatabase.AssetPathToGUID(path);
                    if (!string.IsNullOrEmpty(guid))
                        selection.Add(guid);
                }
            }

            if (selection.Count == 0)
            {
                ShowNotification(new GUIContent("请在 Project 中选择资源或文件夹"));
                return;
            }
            selectedAssetGuid = selection;
            m_searchText = string.Empty;
            needUpdateAssetTree = true;
            Repaint();
        }

        private void UpdateDragAssets()
        {
            if (mouseOverWindow != this || Event.current.type is not (EventType.DragUpdated or EventType.DragPerform))
                return;

            var previousColor = GUI.contentColor;
            Object[] objects = DragAreaGetObject.GetObjects();
            GUI.contentColor = previousColor;
            if (objects != null)
            {
                InitDataIfNeeded();
                UpdateSelectedAssets(objects);
            }
        }

        private void UpdateAssetTree()
        {
            if (needUpdateAssetTree && selectedAssetGuid.Count == 0)
            {
                mAssetTreeView = null;
                needUpdateAssetTree = false;
                return;
            }

            if (needUpdateAssetTree)
            {
                AssetViewItem root = SelectedAssetGuidToRootItem(selectedAssetGuid);
                if (mAssetTreeView == null || mAssetTreeView.multiColumnHeader.state.columns.Length != (_isDepend ? 3 : 4))
                {
                    _treeViewState ??= new TreeViewState();
                    var headerState = AssetTreeView.CreateDefaultMultiColumnHeaderState(position.width, _isDepend);
                    mAssetTreeView = new AssetTreeView(_treeViewState, new ClickColumn(headerState));
                }

                mAssetTreeView.assetRoot = root;
                mAssetTreeView.Reload();
                needUpdateAssetTree = false;
                int totalPrefab = 0;
                int totalMat = 0;
                string prefabName = "";
                string matName = "";
                StringBuilder sb = new StringBuilder();
                if (_artInfo.Count > 0)
                {
                    foreach (KeyValuePair<string, ListInfo> kv in _artInfo)
                    {
                        if (kv.Value.Type == "prefab")
                        {
                            totalPrefab += kv.Value.Count;
                            prefabName += kv.Value.Name + "<--->";
                        }

                        if (kv.Value.Type == "mat")
                        {
                            totalMat += kv.Value.Count;
                            matName += kv.Value.Name + "<--->";
                        }

                        string tempInfo = $"name  <color=green>[{kv.Key}]</color>, type: <color=orange>[{kv.Value.Type}]</color>, count: <color=red>[{kv.Value.Count}]</color>";
                        sb.AppendLine(tempInfo);
                    }
                }

                if (totalPrefab > 0)
                    sb.Insert(0, $"预制体总数  <color=red>[{totalPrefab}]</color>  预制体详情  <color=green>[{prefabName}]</color> \r\n");
                if (totalMat > 0)
                    sb.Insert(0, $"材质总数  <color=red>[{totalMat}]</color>  材质详情  <color=green>[{matName}]</color>  \r\n");
                string str = sb.ToString();
                if (!string.IsNullOrEmpty(str))
                    Debug.Log(str);
            }
        }

        public void DrawOptionBar()
        {
            var nextMode = DGameEditorGUI.Tabs(_isDepend ? 1 : 0, "引用来源", "依赖资源") == 1;
            if (nextMode != _isDepend)
            {
                _isDepend = nextMode;
                OnModelSelect();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(Selection.activeObject == null))
                {
                    if (GUILayout.Button("分析当前选择  F10", DGameEditorGUI.PrimaryButton))
                    {
                        FindRef();
                        GUIUtility.ExitGUI();
                    }
                }

                if (GUILayout.Button("更新本地缓存", DGameEditorGUI.Button))
                {
                    Data.CollectDependenciesInfo();
                    needUpdateAssetTree = true;
                    GUIUtility.ExitGUI();
                }
            }
        }

        private void OnModelSelect()
        {
            needUpdateAssetTree = true;
            PlayerPrefs.SetInt(IS_DEPEND_PREF_KEY, _isDepend ? 1 : 0);
            UpdateAssetTree();
        }

        private AssetViewItem SelectedAssetGuidToRootItem(List<string> inputSelectedAssetGuid)
        {
            _updatedAssetSet.Clear();
            _parentAssetIsAdd.Clear();
            _brotherAssetIsAdd.Clear();
            _artInfo.Clear();
            m_issueCount = 0;
            int elementCount = 0;
            AssetViewItem root = new AssetViewItem { id = elementCount, depth = -1, displayName = "Root", data = null };
            const int depth = 0;
            foreach (string childGuid in inputSelectedAssetGuid)
            {
                AssetViewItem rs = CreateTree(childGuid, ref elementCount, depth);
                root.AddChild(rs);
            }

            m_assetCount = _updatedAssetSet.Count;
            _updatedAssetSet.Clear();
            return root;
        }

        private AssetViewItem CreateTree(string guid, ref int elementCount, int depth)
        {
            if (_parentAssetIsAdd.Contains(guid))
                return null;
            if (needUpdateState && !_updatedAssetSet.Contains(guid))
            {
                Data.UpdateAssetState(guid);
                _updatedAssetSet.Add(guid);
                if (Data.assetDict[guid].state != ReferenceFinderData.AssetState.Normal)
                    m_issueCount++;
            }

            ++elementCount;
            ReferenceFinderData.AssetDescription referenceData = Data.assetDict[guid];
            AssetViewItem root = new AssetViewItem { id = elementCount, displayName = referenceData.name, data = referenceData, depth = depth };
            List<string> childGuids = _isDepend ? referenceData.dependencies : referenceData.references;
            _parentAssetIsAdd.Add(guid);
            foreach (string childGuid in childGuids)
            {
                if (_brotherAssetIsAdd.Contains(childGuid)) continue;
                ListInfo listInfo = new ListInfo();
                if (AssetDatabase.GUIDToAssetPath(childGuid).EndsWith(".mat") && depth < 2)
                {
                    listInfo.Type = "mat";
                    listInfo.Count = 1;
                    listInfo.Name = Path.GetFileName(AssetDatabase.GUIDToAssetPath(childGuid));
                    if (!_artInfo.TryAdd(root.displayName, listInfo))
                    {
                        _artInfo[root.displayName].Count += 1;
                        _artInfo[root.displayName].Name += "<<==>>" + listInfo.Name;
                    }
                }

                if (AssetDatabase.GUIDToAssetPath(childGuid).EndsWith(".prefab") && !AssetDatabase.GUIDToAssetPath(childGuid).Contains("_gen_render") && depth < 2)
                {
                    listInfo.Type = "prefab";
                    listInfo.Count = 1;
                    listInfo.Name = Path.GetFileName(AssetDatabase.GUIDToAssetPath(childGuid));
                    if (!_artInfo.TryAdd(root.displayName, listInfo))
                    {
                        _artInfo[root.displayName].Count += 1;
                        _artInfo[root.displayName].Name += "<<==>>" + listInfo.Name;
                    }
                }

                _brotherAssetIsAdd.Add(childGuid);
                AssetViewItem rs = CreateTree(childGuid, ref elementCount, depth + 1);
                if (rs != null)
                    root.AddChild(rs);
            }

            foreach (string childGuid in childGuids)
            {
                if (_brotherAssetIsAdd.Contains(childGuid))
                    _brotherAssetIsAdd.Remove(childGuid);
            }

            _parentAssetIsAdd.Remove(guid);
            return root;
        }
    }
}
