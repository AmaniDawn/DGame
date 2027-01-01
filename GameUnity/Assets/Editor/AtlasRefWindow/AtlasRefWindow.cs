using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.U2D;
using UnityEngine.UI;

namespace DGame
{
    class AtlasRefWindow : EditorWindow
    {
        /// <summary>
        /// UI Prefab 中 Image 组件引用 Sprite 的具体位置
        /// </summary>
        public class SpriteRefInfo
        {
            public GameObject Prefab;
            public Sprite Sprite;
            public SpriteAtlas Atlas;
            public string HierarchyPath;

            public SpriteRefInfo(Sprite sprite, SpriteAtlas atlas, GameObject prefab, string hierarchyPath)
            {
                Sprite = sprite;
                Prefab = prefab;
                Atlas = atlas;
                HierarchyPath = hierarchyPath;
            }
        }

        /// <summary>
        /// 引用了指定 Sprite 的 UI Prefab 数据
        /// </summary>
        public class SpriteRefData
        {
            public Sprite Sprite;
            public SpriteAtlas Atlas;
            public Dictionary<GameObject, SpriteRefPrefabInfo> PrefabInfoList = new Dictionary<GameObject, SpriteRefPrefabInfo>();

            public SpriteRefData(Sprite sprite, SpriteAtlas atlas)
            {
                Sprite = sprite;
                Atlas = atlas;
            }
        }

        /// <summary>
        /// UI Prefab 引用指定 Sprite 的位置集合
        /// </summary>
        public class SpriteRefPrefabInfo
        {
            public Sprite Sprite;
            public GameObject Prefab;
            public List<SpriteRefInfo> RefList = new List<SpriteRefInfo>();

            public SpriteRefPrefabInfo(Sprite sprite, GameObject prefab)
            {
                Sprite = sprite;
                Prefab = prefab;
            }
        }

        /// <summary>
        /// UI Prefab 使用的 SpriteAtlas 数据
        /// </summary>
        public class PrefabRefData
        {
            public GameObject Prefab;
            public Dictionary<string, PrefabRefAtlasInfo> AtlasInfoList = new Dictionary<string, PrefabRefAtlasInfo>();

            public PrefabRefData(GameObject prefab)
            {
                Prefab = prefab;
            }
        }

        /// <summary>
        /// UI Prefab 使用指定 SpriteAtlas 的引用位置集合
        /// </summary>
        public class PrefabRefAtlasInfo
        {
            public GameObject Prefab;
            public SpriteAtlas Atlas;
            public List<SpriteRefInfo> RefList = new List<SpriteRefInfo>();

            public PrefabRefAtlasInfo(GameObject prefab, SpriteAtlas atlas)
            {
                Prefab = prefab;
                Atlas = atlas;
            }
        }

        /// <summary>
        /// Sprite 目录对应的 SpriteAtlas、Sprite 和引用 Prefab 数据
        /// </summary>
        public class AtlasRefData
        {
            public string SpriteFolderPath;
            public SpriteAtlas Atlas;
            public List<SpriteRefData> SpriteList = new List<SpriteRefData>();
            public Dictionary<GameObject, PrefabRefAtlasInfo> PrefabInfoList = new Dictionary<GameObject, PrefabRefAtlasInfo>();

            public AtlasRefData(string spriteFolderPath, SpriteAtlas atlas)
            {
                SpriteFolderPath = spriteFolderPath;
                Atlas = atlas;
            }
        }

        class RefStackData
        {
            public ShowType ShowType;
            public object Data;
            public Vector2 LastScrollPos;
            public string Search = string.Empty;
            public bool UnreferencedOnly;

            public RefStackData(ShowType showType, object data, Vector2 lastScrollPos)
            {
                ShowType = showType;
                Data = data;
                LastScrollPos = lastScrollPos;
            }
        }

        enum ShowType
        {
            Sprite,
            SpritePrefab,
            SpritePrefabReason,

            Prefab,
            PrefabAtlas,
            PrefabAtlasReason,

            Atlas,
            AtlasSprite,
            AtlasPrefab,
            AtlasPrefabReason,

            SceneGameObject,
        }

        private static readonly string[] INSPECT_TOOLBAR_LABELS = { "Sprite", "Prefab", "图集", "场景物体" };
        private static readonly ShowType[] ROOT_TYPES = { ShowType.Sprite, ShowType.Prefab, ShowType.Atlas, ShowType.SceneGameObject };

        private readonly List<RefStackData> m_stackData = new List<RefStackData>();
        private readonly string[] m_tabSearch = new string[INSPECT_TOOLBAR_LABELS.Length];
        private readonly List<(object data, string folder)> m_rows = new List<(object, string)>();
        private int m_activeTab;
        private int m_totalRows;
        private bool m_rowsDirty = true;
        private static bool s_scanIncomplete;
        private object m_lastSelect;
        private Vector2 m_scrollPosition;
        private static string s_scannedPrefabFolder;
        private static string s_scannedAtlasFolder;

        private static readonly List<SpriteRefData> s_spriteRefDataList = new List<SpriteRefData>();
        private static readonly Dictionary<Sprite, SpriteRefData> s_spriteRefDataBySprite = new Dictionary<Sprite, SpriteRefData>();

        private static readonly List<PrefabRefData> s_prefabRefDataList = new List<PrefabRefData>();
        private static readonly Dictionary<GameObject, PrefabRefData> s_prefabRefDataByPrefab = new Dictionary<GameObject, PrefabRefData>();

        private static readonly List<AtlasRefData> s_atlasRefDataList = new List<AtlasRefData>();
        private static readonly Dictionary<string, AtlasRefData> s_atlasRefDataBySpriteFolder = new Dictionary<string, AtlasRefData>();

        private PrefabRefData m_selectedObjectReference;

        private const string DEFAULT_UI_PREFAB_FOLDER_PATH = "Assets/BundleAssets/UI";
        private static string AtlasExtension => AtlasConfig.Instance.enableV2 ? ".spriteatlasv2" : ".spriteatlas";
        private static string AtlasFolderPath => NormalizeAssetFolderPath(AtlasConfig.Instance.outputAtlasDir, string.Empty);
        private string UIPrefabPath => GetFullAssetFolderPath(AtlasRefWindowSettings.Instance?.UIPrefabFolderPath ?? DEFAULT_UI_PREFAB_FOLDER_PATH, DEFAULT_UI_PREFAB_FOLDER_PATH);

        private static readonly StringBuilder s_hierarchyPathBuilder = new StringBuilder();
        private bool m_showSettings;
        private Vector2 m_settingsScrollPos;

        [UnityEditor.FilePath("ProjectSettings/AtlasRefWindowSettings.asset", UnityEditor.FilePathAttribute.Location.ProjectFolder)]
        private class AtlasRefWindowSettings : UnityEditor.ScriptableSingleton<AtlasRefWindowSettings>
        {
            [SerializeField]
            private string m_uiPrefabFolderPath = DEFAULT_UI_PREFAB_FOLDER_PATH;

            public static AtlasRefWindowSettings Instance => instance;

            public string UIPrefabFolderPath => NormalizeAssetFolderPath(m_uiPrefabFolderPath, DEFAULT_UI_PREFAB_FOLDER_PATH);

            public void SetUIPrefabFolderPath(string path)
            {
                m_uiPrefabFolderPath = NormalizeAssetFolderPath(path, DEFAULT_UI_PREFAB_FOLDER_PATH);
                Save(true);
            }

            public void ResetToDefault()
            {
                m_uiPrefabFolderPath = DEFAULT_UI_PREFAB_FOLDER_PATH;
                Save(true);
            }
        }

        [MenuItem("DGame Tools/性能分析工具/图集引用分析工具")]
        static void OpenWindow()
        {
            AtlasRefWindow window = GetWindow<AtlasRefWindow>();
            window.Init();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("Atlas 引用分析",
                EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            minSize = new Vector2(520f, 380f);
        }

        private void Init()
        {
            ShowTab(0);
        }

        private void ShowTab(int index)
        {
            m_stackData.Clear();
            m_activeTab = index;
            m_lastSelect = null;
            PushStackData(new RefStackData(ROOT_TYPES[index], null, Vector2.zero) { Search = m_tabSearch[index] ?? string.Empty });
        }

        private static string NormalizeAssetFolderPath(string path, string defaultPath)
        {
            if (string.IsNullOrEmpty(path))
            {
                return defaultPath;
            }

            path = path.Replace("\\", "/").TrimEnd('/');
            var dataPath = Application.dataPath.Replace("\\", "/");
            if (path.StartsWith(dataPath, StringComparison.OrdinalIgnoreCase))
            {
                path = "Assets" + path.Substring(dataPath.Length);
            }

            if (path != "Assets" && !path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return defaultPath;
            }

            return path;
        }

        private static string GetFullAssetFolderPath(string assetFolderPath, string defaultPath)
        {
            assetFolderPath = NormalizeAssetFolderPath(assetFolderPath, defaultPath);
            var projectPath = Directory.GetParent(Application.dataPath)?.FullName;
            if (string.IsNullOrEmpty(projectPath))
            {
                return Application.dataPath;
            }

            return Path.GetFullPath(Path.Combine(projectPath, assetFolderPath)).Replace("\\", "/");
        }

        private static bool IsValidAssetFolder(string assetFolderPath)
        {
            return !string.IsNullOrEmpty(assetFolderPath) && AssetDatabase.IsValidFolder(assetFolderPath);
        }

        private bool ValidateAnalysisSettings()
        {
            var settings = AtlasRefWindowSettings.Instance;
            if (settings == null)
            {
                Debug.LogError("AtlasRefWindow设置加载失败");
                return false;
            }

            if (!IsValidAssetFolder(settings.UIPrefabFolderPath))
            {
                Debug.LogError($"AtlasRefWindow UI Prefab目录无效：{settings.UIPrefabFolderPath}");
                return false;
            }

            if (!Directory.Exists(UIPrefabPath))
            {
                Debug.LogError($"AtlasRefWindow UI Prefab目录不存在：{UIPrefabPath}");
                return false;
            }

            if (!IsValidAssetFolder(AtlasFolderPath))
            {
                Debug.LogError($"AtlasRefWindow 图集目录无效：{AtlasFolderPath}");
                return false;
            }

            return true;
        }

        private void AnalyzeReferences()
        {
            if (!ValidateAnalysisSettings())
            {
                m_showSettings = true;
                return;
            }

            s_scanIncomplete = false;
            s_spriteRefDataList.Clear();
            s_spriteRefDataBySprite.Clear();
            s_prefabRefDataList.Clear();
            s_prefabRefDataByPrefab.Clear();
            s_atlasRefDataList.Clear();
            s_atlasRefDataBySpriteFolder.Clear();

            string prefabPath = UIPrefabPath;
            DirectoryInfo dicInfo = new DirectoryInfo(prefabPath);
            FileInfo[] fileInfos = dicInfo.GetFiles("*.prefab", SearchOption.AllDirectories);
            int count = fileInfos.Length;
            for (var index = 0; index < count; index++)
            {
                var file = fileInfos[index];
                var cancel = EditorUtility.DisplayCancelableProgressBar("分析图集", $"分析预制体：{index}/{count}", (float)index / count);
                if (cancel)
                {
                    s_scanIncomplete = true;
                    break;
                }
                string path = file.FullName;
                string assePath = path.Substring(path.IndexOf("Assets", StringComparison.Ordinal));
                GameObject prefab = AssetDatabase.LoadAssetAtPath(assePath, typeof(GameObject)) as GameObject;
                if (prefab != null)
                {
                    var arrImage = prefab.GetComponentsInChildren<Image>(true);
                    for (int i = 0; i < arrImage.Length; i++)
                    {
                        var image = arrImage[i];
                        if (image != null && image.sprite != null)
                        {
                            var sprite = image.sprite;
                            var assetPath = AssetDatabase.GetAssetPath(sprite);
                            var spriteFolderPath = Path.GetDirectoryName(assetPath);
                            var atlas = ResolveSpriteAtlas(sprite);

                            var hierarchyPath = BuildHierarchyPath(image.transform, prefab.transform);

                            // Sprite 数据
                            bool isNewSprite = false;
                            var spriteRefInfo = new SpriteRefInfo(sprite, atlas, prefab, hierarchyPath);
                            if (!s_spriteRefDataBySprite.TryGetValue(sprite, out var spriteRefData))
                            {
                                isNewSprite = true;
                                spriteRefData = new SpriteRefData(sprite, atlas);
                                s_spriteRefDataBySprite.Add(sprite, spriteRefData);
                                s_spriteRefDataList.Add(spriteRefData);
                            }
                            if (!spriteRefData.PrefabInfoList.TryGetValue(prefab, out var spriteRefPrefabInfo))
                            {
                                spriteRefPrefabInfo = new SpriteRefPrefabInfo(sprite, prefab);
                                spriteRefData.PrefabInfoList.Add(prefab, spriteRefPrefabInfo);
                            }
                            spriteRefPrefabInfo.RefList.Add(spriteRefInfo);

                            // Prefab 数据
                            if (!s_prefabRefDataByPrefab.TryGetValue(prefab, out var prefabRefData))
                            {
                                prefabRefData = new PrefabRefData(prefab);
                                s_prefabRefDataByPrefab.Add(prefab, prefabRefData);
                                s_prefabRefDataList.Add(prefabRefData);
                            }
                            if (!prefabRefData.AtlasInfoList.TryGetValue(spriteFolderPath, out var atlasRefInfo))
                            {
                                atlasRefInfo = new PrefabRefAtlasInfo(prefab, atlas);
                                prefabRefData.AtlasInfoList.Add(spriteFolderPath, atlasRefInfo);
                            }
                            atlasRefInfo.RefList.Add(spriteRefInfo);

                            // Atlas 数据
                            if (!s_atlasRefDataBySpriteFolder.TryGetValue(spriteFolderPath, out var atlasRefData))
                            {
                                atlasRefData = new AtlasRefData(spriteFolderPath, atlas);
                                s_atlasRefDataBySpriteFolder.Add(spriteFolderPath, atlasRefData);
                                s_atlasRefDataList.Add(atlasRefData);
                            }
                            if (isNewSprite)
                            {
                                atlasRefData.SpriteList.Add(spriteRefData);
                            }
                            atlasRefData.PrefabInfoList.TryAdd(prefab, atlasRefInfo);
                        }
                    }
                }
            }

            EditorUtility.ClearProgressBar();

            // 补充已发现 Sprite 目录中未被 UI Prefab 引用的顶层 PNG Sprite。
            int atlasCount = s_atlasRefDataList.Count;
            for (var atlasIndex = 0; atlasIndex < atlasCount; atlasIndex++)
            {
                var atlasRefData = s_atlasRefDataList[atlasIndex];
                var cancel = EditorUtility.DisplayCancelableProgressBar("分析图集", $"分析图集：{atlasIndex}/{atlasCount}", (float)atlasIndex / atlasCount);
                if (cancel)
                {
                    s_scanIncomplete = true;
                    break;
                }
                var spriteFolderPath = atlasRefData.SpriteFolderPath;
                DirectoryInfo atlasDirInfo = new DirectoryInfo(spriteFolderPath);
                if (!atlasDirInfo.Exists)
                {
                    continue;
                }
                FileInfo[] spriteFileInfos = atlasDirInfo.GetFiles("*.png", SearchOption.TopDirectoryOnly);
                foreach (var spriteFileInfo in spriteFileInfos)
                {
                    string path = spriteFileInfo.FullName;
                    string assePath = path.Substring(path.IndexOf("Assets", StringComparison.Ordinal));
                    Sprite sprite = AssetDatabase.LoadAssetAtPath(assePath, typeof(Sprite)) as Sprite;
                    if (sprite != null && !s_spriteRefDataBySprite.ContainsKey(sprite))
                    {
                        var spriteRefData = new SpriteRefData(sprite, atlasRefData.Atlas);
                        s_spriteRefDataBySprite.Add(sprite, spriteRefData);
                        s_spriteRefDataList.Add(spriteRefData);
                        atlasRefData.SpriteList.Add(spriteRefData);
                    }
                }
                atlasRefData.SpriteList.Sort((x, y) =>
                {
                    var xSize = x.Sprite.texture.width * x.Sprite.texture.height;
                    var ySize = y.Sprite.texture.width * y.Sprite.texture.height;
                    return ySize - xSize;
                });
            }

            EditorUtility.ClearProgressBar();

            s_spriteRefDataList.Sort((x, y) => -x.PrefabInfoList.Count.CompareTo(y.PrefabInfoList.Count));
            s_prefabRefDataList.Sort((x, y) => -x.AtlasInfoList.Count.CompareTo(y.AtlasInfoList.Count));
            s_atlasRefDataList.Sort((x, y) => -x.PrefabInfoList.Count.CompareTo(y.PrefabInfoList.Count));

            Debug.Log(s_scanIncomplete ? "AtlasRefWindow 引用分析已取消，结果不完整" : "AtlasRefWindow 引用分析完成");
        }

        private void AnalyzeSelectedSceneObject()
        {
            m_selectedObjectReference = null;

            var prefab = Selection.activeGameObject;
            if (prefab != null)
            {
                m_selectedObjectReference = new PrefabRefData(prefab);

                var arrImage = prefab.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < arrImage.Length; i++)
                {
                    var image = arrImage[i];
                    if (image != null && image.sprite != null)
                    {
                        var sprite = image.sprite;
                        var assetPath = AssetDatabase.GetAssetPath(sprite);
                        var spriteFolderPath = Path.GetDirectoryName(assetPath);
                        var atlas = ResolveSpriteAtlas(sprite);

                        var hierarchyPath = BuildHierarchyPath(image.transform, prefab.transform);

                        var spriteRefInfo = new SpriteRefInfo(sprite, atlas, prefab, hierarchyPath);
                        if (!m_selectedObjectReference.AtlasInfoList.TryGetValue(spriteFolderPath, out var atlasRefInfo))
                        {
                            atlasRefInfo = new PrefabRefAtlasInfo(prefab, atlas);
                            m_selectedObjectReference.AtlasInfoList.Add(spriteFolderPath, atlasRefInfo);
                        }
                        atlasRefInfo.RefList.Add(spriteRefInfo);
                    }
                }
            }
        }

        private static SpriteAtlas ResolveSpriteAtlas(Sprite sprite)
        {
            var assetPath = AssetDatabase.GetAssetPath(sprite);
            string atlasName = EditorSpriteSaveInfo.ResolveAtlasName(assetPath);
            if (string.IsNullOrEmpty(atlasName))
            {
                return null;
            }
            var path = $"{AtlasFolderPath}/{atlasName}{AtlasExtension}";
            return AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
        }
        private static string BuildHierarchyPath(Transform target, Transform root = null)
        {
            s_hierarchyPathBuilder.Clear();
            s_hierarchyPathBuilder.Append(target.name);

            var transform = target.parent;
            while (transform != root && transform != null)
            {
                s_hierarchyPathBuilder.Insert(0, transform.name + "/");
                transform = transform.parent;
            }

            return s_hierarchyPathBuilder.ToString();
        }

        private RefStackData Current => m_stackData[m_stackData.Count - 1];

        private void PushStackData(RefStackData data)
        {
            m_stackData.Add(data);
            m_scrollPosition = Vector2.zero;
            m_rowsDirty = true;
        }

        private void PopStackData()
        {
            var data = Current;
            m_stackData.RemoveAt(m_stackData.Count - 1);
            m_lastSelect = data.Data;
            m_scrollPosition = data.LastScrollPos;
            m_rowsDirty = true;
        }

        private void OnSelectionChange()
        {
            if (m_stackData.Count > 0 && Current.ShowType == ShowType.SceneGameObject)
                Repaint();
        }

        private void OnGUI()
        {
            using (DGameEditorGUI.Page())
            {
                if (m_stackData.Count == 0)
                    Init();

                if (m_showSettings)
                {
                    ShowSettings();
                    return;
                }

                if (m_stackData.Count == 1)
                {
                    DrawOverview();
                    if (s_spriteRefDataList.Count == 0)
                        return;
                    if (Current.ShowType == ShowType.SceneGameObject)
                    {
                        DrawSceneSelection();
                        return;
                    }
                }
                else
                {
                    DrawNavigation();
                }

                DrawResults();
            }
        }

        private void DrawOverview()
        {
            var folder = AtlasRefWindowSettings.Instance?.UIPrefabFolderPath ?? DEFAULT_UI_PREFAB_FOLDER_PATH;
            bool scanned = s_scannedPrefabFolder != null;
            bool changed = scanned && (s_scannedPrefabFolder != folder || s_scannedAtlasFolder != AtlasFolderPath);
            var status = s_scanIncomplete ? "结果不完整" : changed ? "目录已变更" : scanned ? "当前索引" : "待分析";
            DGameEditorGUI.Header("图集引用分析", status, changed || s_scanIncomplete ? MessageType.Warning : MessageType.None, "SpriteAtlas Icon");
            if (s_spriteRefDataList.Count > 0)
            {
                DGameEditorGUI.Metrics(("Sprite", s_spriteRefDataList.Count.ToString()),
                    ("引用 Sprite 的 Prefab", s_prefabRefDataList.Count.ToString()), ("图集分组", s_atlasRefDataList.Count.ToString()));
            }

            int index = DGameEditorGUI.Tabs(m_activeTab, INSPECT_TOOLBAR_LABELS);
            if (index != m_activeTab)
                ShowTab(index);

            if (s_spriteRefDataList.Count == 0)
            {
                using (DGameEditorGUI.Panel("扫描范围", AtlasExtension))
                {
                    DGameEditorGUI.KeyValue("UI Prefab 目录", folder, true);
                    DGameEditorGUI.KeyValue("图集输出目录", AtlasFolderPath, true);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (s_spriteRefDataList.Count > 0)
                {
                    GUILayout.Label(new GUIContent(s_scannedPrefabFolder, s_scannedPrefabFolder),
                        DGameEditorGUI.MutedLabel, GUILayout.MinWidth(40f), GUILayout.Height(26f));
                }
                else
                {
                    GUILayout.FlexibleSpace();
                }

                if (GUILayout.Button("扫描设置", DGameEditorGUI.Button, GUILayout.Width(92f)))
                {
                    m_showSettings = true;
                    GUIUtility.ExitGUI();
                }

                var action = Current.ShowType == ShowType.SceneGameObject
                    ? scanned ? "刷新引用索引" : "生成引用索引"
                    : scanned ? "重新分析" : "开始分析";
                if (GUILayout.Button(action, DGameEditorGUI.PrimaryButton, GUILayout.Width(116f)))
                {
                    AnalyzeReferences();
                    if (!m_showSettings)
                    {
                        s_scannedPrefabFolder = folder;
                        s_scannedAtlasFolder = AtlasFolderPath;
                        m_lastSelect = null;
                        m_rows.Clear();
                        m_rowsDirty = true;
                        m_scrollPosition = Vector2.zero;
                    }
                    GUIUtility.ExitGUI();
                }
            }

            if (s_scanIncomplete)
                DGameEditorGUI.Note("扫描已取消，引用数量可能不完整。请重新分析后再判断零引用。", MessageType.Warning);
            else if (changed)
                DGameEditorGUI.Note("结果来自上次扫描，重新分析后会使用新目录。", MessageType.Warning);
            else if (scanned && s_spriteRefDataList.Count == 0)
                DGameEditorGUI.Note("当前扫描结果中没有 Image 引用的 Sprite。");
            else if (!scanned && Current.ShowType == ShowType.SceneGameObject)
                DGameEditorGUI.Note("生成引用索引后，可分析 Hierarchy 中选中的物体。");
        }

        private void ShowSettings()
        {
            DGameEditorGUI.Header("图集引用分析", "扫描设置", icon: "SpriteAtlas Icon");
            var settings = AtlasRefWindowSettings.Instance;
            if (settings == null)
            {
                DGameEditorGUI.Note("无法加载扫描设置，请重新打开窗口。", MessageType.Error);
                return;
            }

            using (var scroll = new EditorGUILayout.ScrollViewScope(m_settingsScrollPos))
            {
                m_settingsScrollPos = scroll.scrollPosition;
                using (DGameEditorGUI.Panel("扫描目录"))
                {
                    var folder = DrawFolderField("UI Prefab 目录", settings.UIPrefabFolderPath, DEFAULT_UI_PREFAB_FOLDER_PATH);
                    if (folder != settings.UIPrefabFolderPath)
                        settings.SetUIPrefabFolderPath(folder);

                    DGameEditorGUI.KeyValue("扫描路径", folder, true);
                    if (!IsValidAssetFolder(folder))
                        DGameEditorGUI.Note($"UI Prefab 目录无效：{folder}", MessageType.Error);

                    if (GUILayout.Button("恢复默认目录", DGameEditorGUI.Button, GUILayout.Width(116f)))
                        settings.ResetToDefault();
                }

                using (DGameEditorGUI.Panel("图集配置", AtlasExtension))
                {
                    DGameEditorGUI.KeyValue("图集输出目录", AtlasFolderPath, true);
                    if (!IsValidAssetFolder(AtlasFolderPath))
                        DGameEditorGUI.Note($"图集目录无效：{AtlasFolderPath}", MessageType.Error);

                    if (GUILayout.Button(new GUIContent("打开图集配置", "图集目录、命名规则和 V2 打包设置来自图集配置"),
                        DGameEditorGUI.Button, GUILayout.Width(116f)))
                        AtlasConfigWindow.ShowWindow();
                }
            }

            if (GUILayout.Button("返回分析结果", DGameEditorGUI.PrimaryButton))
                m_showSettings = false;
        }

        private string DrawFolderField(string label, string folderPath, string defaultPath)
        {
            var folderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folderPath);
            EditorGUI.BeginChangeCheck();
            var newFolderAsset = EditorGUILayout.ObjectField(label, folderAsset, typeof(DefaultAsset), false) as DefaultAsset;
            var result = folderPath;
            if (EditorGUI.EndChangeCheck())
            {
                if (newFolderAsset == null)
                {
                    result = defaultPath;
                }
                else
                {
                    var newPath = AssetDatabase.GetAssetPath(newFolderAsset);
                    if (IsValidAssetFolder(newPath))
                    {
                        result = NormalizeAssetFolderPath(newPath, defaultPath);
                    }
                    else
                    {
                        Debug.LogWarning($"AtlasRefWindow 只支持拖入Assets下的文件夹：{newPath}");
                    }
                }
            }

            return result;
        }

        private void DrawSceneSelection()
        {
            var selection = Selection.activeGameObject;
            using (DGameEditorGUI.Panel("场景选择"))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawObject(GUILayoutUtility.GetRect(80f, 26f, GUILayout.ExpandWidth(true)), selection, "在 Hierarchy 中选择物体");
                    if (GUILayout.Button(selection == null && m_selectedObjectReference != null ? "清除分析结果" : "分析选中物体",
                            DGameEditorGUI.PrimaryButton, GUILayout.Width(116f)))
                    {
                        AnalyzeSelectedSceneObject();
                    }
                }
            }

            if (m_selectedObjectReference?.Prefab == null)
                return;

            var result = m_selectedObjectReference;
            using (DGameEditorGUI.Panel("分析结果", $"{result.AtlasInfoList.Count} 个图集分组"))
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawObject(GUILayoutUtility.GetRect(80f, 26f, GUILayout.ExpandWidth(true)), result.Prefab);
                if (GUILayout.Button("查看引用", DGameEditorGUI.Button, GUILayout.Width(116f)))
                    PushStackData(new RefStackData(ShowType.PrefabAtlas, result, m_scrollPosition));
            }
        }

        private void DrawNavigation()
        {
            string title = Current.ShowType switch
            {
                ShowType.SpritePrefab or ShowType.AtlasPrefab => "引用此资源的 Prefab",
                ShowType.PrefabAtlas => "引用的图集分组",
                ShowType.AtlasSprite => "目录中的 Sprite",
                _ => "Image 引用位置"
            };
            DGameEditorGUI.Header(title, $"第 {m_stackData.Count - 1} 层", icon: "SpriteAtlas Icon");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("返回上一级", DGameEditorGUI.PrimaryButton, GUILayout.Width(100f)))
                {
                    PopStackData();
                    GUIUtility.ExitGUI();
                }
                if (m_stackData.Count > 2 && GUILayout.Button("返回列表", DGameEditorGUI.Button, GUILayout.Width(88f)))
                {
                    while (m_stackData.Count > 1)
                        PopStackData();
                    GUIUtility.ExitGUI();
                }
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("扫描设置", DGameEditorGUI.Button, GUILayout.Width(88f)))
                {
                    m_showSettings = true;
                    GUIUtility.ExitGUI();
                }
            }

            using (DGameEditorGUI.Panel())
            {
                for (int i = 1; i < m_stackData.Count; i++)
                {
                    var page = m_stackData[i];
                    var rect = GUILayoutUtility.GetRect(1f, 23f, GUILayout.ExpandWidth(true));
                    var item = page.Data switch
                    {
                        SpriteRefData sprite => (UnityEngine.Object)sprite.Sprite,
                        SpriteRefPrefabInfo reference => reference.Prefab,
                        PrefabRefData prefab => prefab.Prefab,
                        PrefabRefAtlasInfo atlas when page.ShowType == ShowType.AtlasPrefabReason => atlas.Prefab,
                        PrefabRefAtlasInfo atlas => atlas.Atlas,
                        AtlasRefData group => group.Atlas,
                        _ => null
                    };
                    GUI.Label(new Rect(rect.x, rect.y, 34f, rect.height), $"{i:00}", DGameEditorGUI.MutedLabel);
                    rect.xMin += 34f;
                    DrawObject(rect, item, page.Data is AtlasRefData data ? data.SpriteFolderPath : "未匹配图集");
                }
            }
        }

        private void DrawResults()
        {
            var page = Current;
            bool sprites = page.ShowType is ShowType.Sprite or ShowType.AtlasSprite;
            string placeholder = page.ShowType switch
            {
                ShowType.Sprite or ShowType.AtlasSprite => "按 Sprite 名称筛选",
                ShowType.Atlas => "按 Sprite 目录筛选",
                ShowType.PrefabAtlas => "按图集名称或 Sprite 目录筛选",
                ShowType.SpritePrefabReason or ShowType.PrefabAtlasReason or ShowType.AtlasPrefabReason => "按层级路径、Sprite 或 Prefab 筛选",
                _ => "按 Prefab 名称筛选"
            };
            using (new EditorGUILayout.HorizontalScope())
            {
                string search = DGameEditorGUI.Search(page.Search, placeholder);
                bool unreferenced = sprites
                    ? GUILayout.Toggle(page.UnreferencedOnly, "仅零引用", GUILayout.Width(80f))
                    : page.UnreferencedOnly;
                if (page.Search != search || page.UnreferencedOnly != unreferenced)
                {
                    page.Search = search;
                    if (m_stackData.Count == 1)
                        m_tabSearch[m_activeTab] = search;
                    page.UnreferencedOnly = unreferenced;
                    m_scrollPosition = Vector2.zero;
                    m_rowsDirty = true;
                }

                if (m_rowsDirty)
                    RebuildRows(page);

                GUILayout.Label($"{m_rows.Count} / {m_totalRows} 项", DGameEditorGUI.MutedLabel,
                    GUILayout.ExpandWidth(false), GUILayout.Height(24f));
            }

            if (m_rows.Count == 0)
            {
                DGameEditorGUI.Note(m_totalRows == 0 ? "没有关联记录。" : "没有符合筛选条件的记录。");
                return;
            }

            DrawTable(page.ShowType);
        }

        // 仅在导航、筛选或重新分析时更新可见列表。目录是分析器已有的分组键，可能没有匹配的图集资源。
        private void RebuildRows(RefStackData page)
        {
            m_rows.Clear();
            m_totalRows = 0;
            m_rowsDirty = false;

            void Add(object data, string folder = null)
            {
                m_totalRows++;
                if (page.UnreferencedOnly && data is SpriteRefData sprite && sprite.PrefabInfoList.Count > 0)
                    return;
                if (string.IsNullOrEmpty(page.Search) || Matches(data, folder, page.Search))
                    m_rows.Add((data, folder));
            }

            switch (page.ShowType)
            {
                case ShowType.Sprite:
                    foreach (var data in s_spriteRefDataList)
                        Add(data);
                    break;
                case ShowType.Prefab:
                    foreach (var data in s_prefabRefDataList)
                        Add(data);
                    break;
                case ShowType.Atlas:
                    foreach (var data in s_atlasRefDataList)
                        Add(data, data.SpriteFolderPath);
                    break;
                case ShowType.SpritePrefab:
                    foreach (var data in ((SpriteRefData)page.Data).PrefabInfoList.Values)
                        Add(data);
                    break;
                case ShowType.PrefabAtlas:
                    foreach (var pair in ((PrefabRefData)page.Data).AtlasInfoList)
                        Add(pair.Value, pair.Key);
                    break;
                case ShowType.AtlasSprite:
                    foreach (var data in ((AtlasRefData)page.Data).SpriteList)
                        Add(data);
                    break;
                case ShowType.AtlasPrefab:
                    foreach (var data in ((AtlasRefData)page.Data).PrefabInfoList.Values)
                        Add(data);
                    break;
                case ShowType.SpritePrefabReason:
                    foreach (var data in ((SpriteRefPrefabInfo)page.Data).RefList)
                        Add(data);
                    break;
                case ShowType.PrefabAtlasReason:
                case ShowType.AtlasPrefabReason:
                    foreach (var data in ((PrefabRefAtlasInfo)page.Data).RefList)
                        Add(data);
                    break;
            }
        }

        private static bool Matches(object data, string folder, string search)
        {
            bool Contains(string text) => text != null && text.Contains(search, StringComparison.OrdinalIgnoreCase);
            bool Named(UnityEngine.Object target) => target != null && Contains(target.name);

            return Contains(folder) || (data switch
            {
                SpriteRefData sprite => Named(sprite.Sprite),
                PrefabRefData prefab => Named(prefab.Prefab),
                SpriteRefPrefabInfo reference => Named(reference.Prefab),
                PrefabRefAtlasInfo atlas => folder != null ? Named(atlas.Atlas) : Named(atlas.Prefab),
                SpriteRefInfo image => Contains(image.HierarchyPath) || Named(image.Sprite) || Named(image.Prefab),
                _ => false
            });
        }

        // 每列先保留最小宽度，剩余空间按比例分给名称和路径。宽度不足时整表横向滚动。
        private static readonly (string title, float width, float share)[] SPRITE_COLUMNS =
        {
            ("Sprite", 122, 0.55f), ("所属图集", 112, 0.45f), ("引用 Prefab", 84, 0), ("纹理尺寸", 96, 0), ("", 98, 0)
        };
        private static readonly (string title, float width, float share)[] PREFAB_COLUMNS =
        {
            ("Prefab", 168, 1), ("图集分组", 100, 0), ("", 98, 0)
        };
        private static readonly (string title, float width, float share)[] ATLAS_COLUMNS =
        {
            ("图集", 124, 0.4f), ("Sprite 目录", 150, 0.6f), ("Sprite", 64, 0), ("Prefab", 64, 0), ("", 94, 0), ("", 98, 0)
        };
        private static readonly (string title, float width, float share)[] ATLAS_USAGE_COLUMNS =
        {
            ("图集", 130, 0.4f), ("Sprite 目录", 150, 0.6f), ("引用位置", 86, 0), ("", 94, 0)
        };
        private static readonly (string title, float width, float share)[] PREFAB_USAGE_COLUMNS =
        {
            ("Prefab", 168, 1), ("引用位置", 86, 0), ("", 94, 0)
        };
        private static readonly (string title, float width, float share)[] IMAGE_COLUMNS =
        {
            ("Prefab / 物体", 116, 0.2f), ("图集", 106, 0.16f), ("Sprite", 106, 0.18f), ("引用 Prefab", 86, 0),
            ("层级路径", 158, 0.46f), ("", 58, 0), ("", 58, 0), ("", 94, 0)
        };
        private readonly Rect[] m_cells = new Rect[IMAGE_COLUMNS.Length];
        private const float ROW_HEIGHT = 32f;

        private void DrawTable(ShowType type)
        {
            var columns = type switch
            {
                ShowType.Sprite or ShowType.AtlasSprite => SPRITE_COLUMNS,
                ShowType.Prefab => PREFAB_COLUMNS,
                ShowType.Atlas => ATLAS_COLUMNS,
                ShowType.PrefabAtlas => ATLAS_USAGE_COLUMNS,
                ShowType.AtlasPrefab or ShowType.SpritePrefab => PREFAB_USAGE_COLUMNS,
                _ => IMAGE_COLUMNS
            };
            var area = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (area.height <= 28f)
                return;

            var header = new Rect(area.x, area.y, area.width, 28f);
            area.yMin = header.yMax;
            int count = type == ShowType.SpritePrefabReason ? columns.Length - 1 : columns.Length;
            float minimum = 0f;
            for (int i = 0; i < count; i++)
                minimum += columns[i].width;

            float extra = Mathf.Max(0f, area.width - 16f - minimum);
            var content = new Rect(0, 0, minimum + extra, m_rows.Count * ROW_HEIGHT);
            float x = 0f;
            for (int i = 0; i < count; i++)
            {
                var width = columns[i].width + extra * columns[i].share;
                m_cells[i] = new Rect(x + 5f, 0f, width - 10f, 26f);
                x += width;
            }

            m_scrollPosition = GUI.BeginScrollView(area, m_scrollPosition, content, false, true);
            var scroll = m_scrollPosition;
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / ROW_HEIGHT));
            int end = Mathf.Min(m_rows.Count, Mathf.CeilToInt((scroll.y + area.height) / ROW_HEIGHT));
            for (int index = first; index < end; index++)
            {
                var row = m_rows[index];
                float top = index * ROW_HEIGHT;
                bool selected = row.data == m_lastSelect;
                if (Event.current.type == EventType.Repaint && (selected || index % 2 != 0))
                {
                    var color = selected ? DGameEditorGUI.Accent : DGameEditorGUI.Text;
                    color.a = selected ? 0.14f : 0.035f;
                    EditorGUI.DrawRect(new Rect(0f, top, content.width, ROW_HEIGHT), color);
                }
                for (int i = 0; i < count; i++)
                    m_cells[i].y = top + 3f;

                DrawRow(type, row.data, row.folder);
            }
            GUI.EndScrollView();

            GUI.BeginGroup(header);
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(0f, header.height - 1f, header.width, 1f), DGameEditorGUI.Line);
            for (int i = 0; i < count; i++)
            {
                var rect = m_cells[i];
                rect.x -= scroll.x;
                rect.y = 0f;
                GUI.Label(rect, columns[i].title, DGameEditorGUI.Heading);
            }
            GUI.EndGroup();
        }

        private void DrawRow(ShowType type, object data, string folder)
        {
            var cells = m_cells;
            switch (data)
            {
                case SpriteRefData sprite:
                    DrawObject(cells[0], sprite.Sprite);
                    DrawObject(cells[1], sprite.Atlas, "未匹配图集");
                    GUI.Label(cells[2], sprite.PrefabInfoList.Count.ToString());
                    var texture = sprite.Sprite != null ? sprite.Sprite.texture : null;
                    GUI.Label(cells[3], texture != null ? $"{texture.width} × {texture.height}" : "—", DGameEditorGUI.MutedLabel);
                    DrillDown(cells[4], "查看 Prefab", ShowType.SpritePrefab, sprite);
                    break;

                case PrefabRefData prefab:
                    DrawObject(cells[0], prefab.Prefab);
                    GUI.Label(cells[1], prefab.AtlasInfoList.Count.ToString());
                    DrillDown(cells[2], "查看图集", ShowType.PrefabAtlas, prefab);
                    break;

                case AtlasRefData atlas:
                    DrawObject(cells[0], atlas.Atlas, "未匹配图集");
                    GUI.Label(cells[1], new GUIContent(folder, folder), DGameEditorGUI.MutedLabel);
                    GUI.Label(cells[2], atlas.SpriteList.Count.ToString());
                    GUI.Label(cells[3], atlas.PrefabInfoList.Count.ToString());
                    DrillDown(cells[4], "查看 Sprite", ShowType.AtlasSprite, atlas);
                    DrillDown(cells[5], "查看 Prefab", ShowType.AtlasPrefab, atlas);
                    break;

                case SpriteRefPrefabInfo reference:
                    DrawObject(cells[0], reference.Prefab);
                    GUI.Label(cells[1], reference.RefList.Count.ToString());
                    DrillDown(cells[2], "查看位置", ShowType.SpritePrefabReason, reference);
                    break;

                case PrefabRefAtlasInfo usage when type == ShowType.PrefabAtlas:
                    DrawObject(cells[0], usage.Atlas, "未匹配图集");
                    GUI.Label(cells[1], new GUIContent(folder, folder), DGameEditorGUI.MutedLabel);
                    GUI.Label(cells[2], usage.RefList.Count.ToString());
                    DrillDown(cells[3], "查看位置", ShowType.PrefabAtlasReason, usage);
                    break;

                case PrefabRefAtlasInfo usage:
                    DrawObject(cells[0], usage.Prefab);
                    GUI.Label(cells[1], usage.RefList.Count.ToString());
                    DrillDown(cells[2], "查看位置", ShowType.AtlasPrefabReason, usage);
                    break;

                case SpriteRefInfo image:
                    DrawObject(cells[0], image.Prefab);
                    DrawObject(cells[1], image.Atlas, "未匹配图集");
                    DrawObject(cells[2], image.Sprite);
                    s_spriteRefDataBySprite.TryGetValue(image.Sprite, out var spriteData);
                    GUI.Label(cells[3], spriteData?.PrefabInfoList.Count.ToString() ?? "—");
                    GUI.Label(cells[4], new GUIContent(image.HierarchyPath, image.HierarchyPath));
                    if (GUI.Button(cells[5], new GUIContent("复制", "复制层级路径"), DGameEditorGUI.Button))
                        EditorGUIUtility.systemCopyBuffer = image.HierarchyPath;
                    using (new EditorGUI.DisabledScope(image.Prefab == null))
                    {
                        if (GUI.Button(cells[6], "定位", DGameEditorGUI.Button))
                            LocateImage(image);
                    }
                    if (type != ShowType.SpritePrefabReason)
                    {
                        using (new EditorGUI.DisabledScope(spriteData == null))
                            DrillDown(cells[7], "查看 Sprite", ShowType.SpritePrefab, spriteData);
                    }
                    break;
            }
        }

        private void DrillDown(Rect rect, string text, ShowType next, object data)
        {
            if (GUI.Button(rect, text, DGameEditorGUI.Button))
                PushStackData(new RefStackData(next, data, m_scrollPosition));
        }

        private static void DrawObject(Rect rect, UnityEngine.Object target, string missing = "资源丢失")
        {
            if (target == null)
            {
                GUI.Label(rect, missing, DGameEditorGUI.MutedLabel);
                return;
            }

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                Selection.activeObject = target;
                EditorGUIUtility.PingObject(target);
            }

            if (Event.current.type == EventType.Repaint)
            {
                var icon = EditorGUIUtility.ObjectContent(target, target.GetType()).image;
                if (icon != null)
                {
                    GUI.DrawTexture(new Rect(rect.x, rect.center.y - 8f, 16f, 16f), icon, ScaleMode.ScaleToFit);
                    rect.xMin += 19f;
                }
                var name = target.name;
                GUI.Label(rect, new GUIContent(name, name), EditorStyles.label);
            }
        }

        private void LocateImage(SpriteRefInfo image)
        {
            bool scene = m_stackData[0].ShowType == ShowType.SceneGameObject;
            var root = scene ? m_selectedObjectReference?.Prefab : image.Prefab;
            if (!scene && EditorUtility.IsPersistent(root))
            {
                var path = AssetDatabase.GetAssetPath(root);
                root = PrefabStageUtility.OpenPrefab(path)?.prefabContentsRoot;
            }

            if (root == null)
                return;

            var target = root.transform.Find(image.HierarchyPath);
            if (target == null && image.HierarchyPath == BuildHierarchyPath(root.transform, root.transform))
                target = root.transform;
            if (target != null)
            {
                EditorGUIUtility.PingObject(target.gameObject);
                Selection.activeGameObject = target.gameObject;
            }
        }
    }
}
