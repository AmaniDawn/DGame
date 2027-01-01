#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace DGame
{
    public class AtlasConfigWindow : EditorWindow
    {
        [MenuItem("DGame Tools/图集工具/图集配置窗口")]
        public static void ShowWindow()
        {
            var window = GetWindow<AtlasConfigWindow>();
            window.titleContent = new GUIContent(" 图集配置窗口", EditorGUIUtility.IconContent("Settings").image);
            window.minSize = new Vector2(450, 400);
        }

        private Vector2 m_scrollPos = Vector2.zero;
        private bool m_showExcludeKeyword;
        private bool m_showSingleAtlasPath;
        private bool m_showRootDirAtlasPath;
        private bool m_showSourceAtlasRootPath;
        private bool m_showExcludeAtlasPath;
        private bool m_showTightPackingOverrides;
        private bool m_showPreview;
        private bool m_onlyPending;
        private string m_previewQuery = string.Empty;
        private List<(string name, int count, string status, string assetPath)> m_preview;
        private SerializedObject m_serializedObject;
        private ReorderableList m_sourceAtlasRootList;
        private ReorderableList m_excludeFolderList;
        private ReorderableList m_rootChildAtlasList;
        private ReorderableList m_singleAtlasList;
        private ReorderableList m_excludeKeywordList;

        private static readonly int[] PADDING_VALUES = { 2, 4, 8 };
        private static readonly string[] PADDING_NAMES = Array.ConvertAll(PADDING_VALUES, value => value.ToString());
        private static readonly int[] MAX_TEXTURE_SIZES = { 256, 512, 1024, 2048, 4096 };
        private static readonly string[] MAX_TEXTURE_SIZE_NAMES = Array.ConvertAll(MAX_TEXTURE_SIZES, value => value.ToString());

        private static readonly string[] SPRITE_PACKER_MODE_NAMES =
        {
            "Disabled",
            "Sprite Atlas V1 - Enabled For Builds",
            "Sprite Atlas V1 - Always Enabled",
#if UNITY_2022_1_OR_NEWER
            "Sprite Atlas V2 - Enabled",
            "Sprite Atlas V2 - Enabled for Builds"
#else
            "Sprite Atlas V2 (Experimental) - Enabled"
#endif
        };

        private static readonly int[] SPRITE_PACKER_MODE_VALUES =
        {
            (int)SpritePackerMode.Disabled,
            (int)SpritePackerMode.BuildTimeOnlyAtlas,
            (int)SpritePackerMode.AlwaysOnAtlas,
            (int)SpritePackerMode.SpriteAtlasV2,
#if UNITY_2022_1_OR_NEWER
            (int)SpritePackerMode.SpriteAtlasV2Build
#endif
        };

        private static readonly string[] TEXTURE_COMPRESSION_NAMES =
        {
            "None",
            "Low Quality",
            "Normal Quality",
            "High Quality"
        };

        private static readonly int[] TEXTURE_COMPRESSION_VALUES =
        {
            (int)TextureImporterCompression.Uncompressed,
            (int)TextureImporterCompression.CompressedLQ,
            (int)TextureImporterCompression.Compressed,
            (int)TextureImporterCompression.CompressedHQ
        };

        private void OnGUI()
        {
            var config = AtlasConfig.Instance;
            EnsureLists(config);
            using var page = DGameEditorGUI.Page();
            DGameEditorGUI.Header("图集配置", config.autoGenerate ? "自动生成" : "手动生成");
            using var scrollScope = new EditorGUILayout.ScrollViewScope(m_scrollPos);
            m_scrollPos = scrollScope.scrollPosition;

            int total = config.sourceAtlasRootDir.Length + config.rootChildAtlasDir.Length +
                        config.singleAtlasDir.Length + config.excludeFolder.Length;
            DGameEditorGUI.Metrics(("目录规则", total.ToString()), ("排除目录", config.excludeFolder.Length.ToString()),
                ("纹理上限", $"{config.maxTextureSize} px"), ("压缩质量", config.compressionQuality.ToString()));

            bool pathsChanged = false;
            bool overrideChanged = false;
            EditorGUI.BeginChangeCheck();

            pathsChanged |= DrawFolderSettings(config);
            DrawPlatformSettings(config);
            overrideChanged |= DrawPackingSettings(config);
            DrawSpriteImportSettings(config);
            pathsChanged |= DrawAdvancedSettings(config);

            bool settingsChanged = EditorGUI.EndChangeCheck() || overrideChanged;
            if (pathsChanged)
            {
                config.PruneTightPackingOverrides();
            }
            if (pathsChanged || settingsChanged)
            {
                AtlasConfig.Save();
                if (pathsChanged)
                {
                    EditorSpriteSaveInfo.ClearCache();
                }
                m_preview = null;
            }

            DrawPreviewSettings();
            DrawBottomButtons();
        }

        private void DrawBottomButtons()
        {
            using var horizontalScope = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button(new GUIContent("全量刷新", "原地更新全部图集，成功后清理失效图集"),
                    DGameEditorGUI.DangerButton))
            {
                if (EditorUtility.DisplayDialog("确认重新生成",
                        "此操作将原地更新全部图集，并在成功后清理失效图集。现有图集 GUID 将保持不变，确定继续吗？",
                        "重新生成", "取消"))
                {
                    EditorSpriteSaveInfo.ForceGenerateAll(true);
                    m_preview = null;
                }
            }

            if (GUILayout.Button("重新生成有变动的图集", DGameEditorGUI.PrimaryButton))
            {
                EditorSpriteSaveInfo.ForceGenerateAll();
                m_preview = null;
            }

            if (GUILayout.Button("清空缓存", DGameEditorGUI.Button))
            {
                EditorSpriteSaveInfo.ClearCache();
                m_preview = null;
            }
        }

        private void DrawSpriteImportSettings(AtlasConfig config)
        {
            using var panel = DGameEditorGUI.Panel("精灵导入");
            var compression = DrawIntPopup(new GUIContent("纹理压缩"), (int)config.textureCompression,
                TEXTURE_COMPRESSION_NAMES, TEXTURE_COMPRESSION_VALUES);
            config.textureCompression = (TextureImporterCompression)compression;
            config.disableMipmaps = EditorGUILayout.Toggle("禁用 Mipmaps", config.disableMipmaps);
            config.disableReadWrite = EditorGUILayout.Toggle("禁用读写", config.disableReadWrite);
            config.disableFallbackPhysicsShape = EditorGUILayout.Toggle("禁用默认物理形状", config.disableFallbackPhysicsShape);
        }

        private bool DrawAdvancedSettings(AtlasConfig config)
        {
            using var panel = DGameEditorGUI.Panel("自动化与清理");
            config.autoGenerate = EditorGUILayout.Toggle("自动生成", config.autoGenerate);
            config.enableLogging = EditorGUILayout.Toggle("启用日志", config.enableLogging);
            config.enableV2 = EditorGUILayout.Toggle("启用 V2 打包", config.enableV2);
            config.autoDeleteInvalidSprite = EditorGUILayout.Toggle("自动删除空格和重名源图", config.autoDeleteInvalidSprite);
            if (config.autoDeleteInvalidSprite)
            {
                DGameEditorGUI.Note("已开启源图自动删除，导入前请检查重名和空格。", MessageType.Warning);
            }
            return DrawList("排除关键词", m_excludeKeywordList, ref m_showExcludeKeyword);
        }

        private bool DrawPackingSettings(AtlasConfig config)
        {
            using var panel = DGameEditorGUI.Panel("图集打包", config.enableV2 ? "V2" : "V1");
            DrawPackerMode(config);
            config.padding = DrawIntPopup(new GUIContent("间距（px）"), config.padding, PADDING_NAMES, PADDING_VALUES);
            config.blockOffset = EditorGUILayout.IntField("块偏移", config.blockOffset);
            config.enableRotation = EditorGUILayout.Toggle("允许旋转", config.enableRotation);
            config.tightPacking = EditorGUILayout.Toggle("剔除透明区域", config.tightPacking);
            bool overrideChanged = DrawTightPackingOverrides(config);
            config.alphaDilation = EditorGUILayout.Toggle("Alpha 扩张", config.alphaDilation);
            return overrideChanged;
        }

        private bool DrawTightPackingOverrides(AtlasConfig config)
        {
            EditorGUILayout.Space(5);
            bool prevChanged = GUI.changed;
            bool changed = false;
            m_showTightPackingOverrides = EditorGUILayout.BeginFoldoutHeaderGroup(m_showTightPackingOverrides, "剔除透明区域目录覆盖");
            if (m_showTightPackingOverrides)
            {
                var folders = config.GetConfiguredAtlasFolders();
                if (folders.Length == 0)
                {
                    EditorGUILayout.LabelField("未配置图集源目录", EditorStyles.miniLabel);
                }
                else
                {
                    var folderIcon = EditorGUIUtility.IconContent("Folder Icon").image;
                    EditorGUILayout.BeginVertical("box");
                    foreach (string folder in folders)
                    {
                        var rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                        const float toggleWidth = 54f;
                        var buttonRect = new Rect(rect.x, rect.y, rect.width - toggleWidth - 6f, rect.height);
                        var toggleRect = new Rect(rect.xMax - toggleWidth, rect.y, toggleWidth, rect.height);
                        var folderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
                        using (new EditorGUI.DisabledScope(folderAsset == null))
                        {
                            if (GUI.Button(buttonRect, new GUIContent(" " + folder, folderIcon), EditorStyles.label))
                            {
                                EditorGUIUtility.PingObject(folderAsset);
                            }
                        }
                        bool current = config.GetFolderTightPacking(folder);
                        bool updated = EditorGUI.ToggleLeft(toggleRect, "剔除", current);
                        if (updated != current)
                        {
                            changed |= config.SetFolderTightPacking(folder, updated);
                        }
                    }
                    EditorGUILayout.EndVertical();
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            GUI.changed = prevChanged;
            return changed;
        }

        private void DrawPackerMode(AtlasConfig config)
        {
            bool prevChanged = GUI.changed;
            var mode = EditorSettings.spritePackerMode;
            var spritePackerModeContent = new GUIContent(" Sprite Packer Mode", EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            var selected = (SpritePackerMode)DrawIntPopup(spritePackerModeContent, (int)mode,
                SPRITE_PACKER_MODE_NAMES, SPRITE_PACKER_MODE_VALUES);
            if (selected != mode)
            {
                EditorSettings.spritePackerMode = selected;
                m_preview = null;
            }
            GUI.changed = prevChanged;

            bool v1 = selected == SpritePackerMode.BuildTimeOnlyAtlas || selected == SpritePackerMode.AlwaysOnAtlas;
            bool v2 = selected == SpritePackerMode.SpriteAtlasV2;
#if UNITY_2022_1_OR_NEWER
            v2 |= selected == SpritePackerMode.SpriteAtlasV2Build;
#endif
            if (config.enableV2 ? v2 : v1)
            {
                return;
            }

            DGameEditorGUI.Note($"工程打包模式与图集配置 V{(config.enableV2 ? 2 : 1)} 不一致。", MessageType.Warning);
            if (GUILayout.Button("对齐工程打包模式", DGameEditorGUI.Button))
            {
                var target = config.enableV2 ? SpritePackerMode.SpriteAtlasV2 : SpritePackerMode.AlwaysOnAtlas;
#if UNITY_2022_1_OR_NEWER
                if (selected == SpritePackerMode.BuildTimeOnlyAtlas || selected == SpritePackerMode.SpriteAtlasV2Build)
                {
                    target = config.enableV2 ? SpritePackerMode.SpriteAtlasV2Build : SpritePackerMode.BuildTimeOnlyAtlas;
                }
#endif
                EditorSettings.spritePackerMode = target;
                m_preview = null;
            }
        }

        private void DrawPreviewSettings()
        {
            DGameEditorGUI.Foldout(DrawPreview, "图集预览", ref m_showPreview, m_preview == null ? null : $"{m_preview.Count} 项");
        }

        private void DrawPreview()
        {
            if (GUILayout.Button("扫描预览", DGameEditorGUI.Button))
            {
                m_preview = EditorSpriteSaveInfo.ScanPreview();
            }
            if (m_preview == null)
            {
                return;
            }

            int sprites = 0;
            int pending = 0;
            foreach (var row in m_preview)
            {
                sprites += row.count;
                if (row.status != "最新")
                {
                    pending++;
                }
            }
            DGameEditorGUI.Metrics(("图集", m_preview.Count.ToString()), ("精灵", sprites.ToString()), ("缺失或待更新", pending.ToString()));
            using (new EditorGUILayout.HorizontalScope())
            {
                m_previewQuery = DGameEditorGUI.Search(m_previewQuery, "搜索图集名称或路径");
                m_onlyPending = GUILayout.Toggle(m_onlyPending, "仅看需要更新", GUILayout.Width(108));
            }

            int visible = 0;
            for (int i = 0; i < m_preview.Count; i++)
            {
                var row = m_preview[i];
                if ((m_onlyPending && row.status == "最新") ||
                    (m_previewQuery.Length > 0 && row.name.IndexOf(m_previewQuery, StringComparison.OrdinalIgnoreCase) < 0 &&
                     (row.assetPath == null || row.assetPath.IndexOf(m_previewQuery, StringComparison.OrdinalIgnoreCase) < 0)))
                {
                    continue;
                }

                visible++;
                using var line = new EditorGUILayout.HorizontalScope();
                using (new EditorGUI.DisabledScope(row.assetPath == null))
                {
                    var label = new GUIContent(row.name, row.assetPath ?? row.name);
                    if (GUILayout.Button(label, EditorStyles.linkLabel, GUILayout.MinWidth(72), GUILayout.ExpandWidth(true)))
                    {
                        EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(row.assetPath));
                    }
                }
                GUILayout.Label($"{row.count} 张", DGameEditorGUI.MutedLabel, GUILayout.Width(64), GUILayout.Height(20));
                GUILayout.Label(row.status, GUILayout.Width(52));
                if (GUILayout.Button("刷新", DGameEditorGUI.CompactButton, GUILayout.Width(48)))
                {
                    EditorSpriteSaveInfo.RefreshAtlas(row.name);
                    var updated = EditorSpriteSaveInfo.GetPreview(row.name);
                    if (updated.count == 0)
                    {
                        m_preview.RemoveAt(i--);
                    }
                    else
                    {
                        m_preview[i] = updated;
                    }
                }
            }
            if (visible == 0)
            {
                DGameEditorGUI.Note(m_preview.Count == 0 ? "没有命中的图集。" : "当前筛选没有匹配的图集。", MessageType.None);
            }
        }

        private static int DrawIntPopup(GUIContent label, int selectedValue, string[] displayedOptions, int[] optionValues)
        {
            using var horizontalScope = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.PrefixLabel(label);
            return EditorGUILayout.IntPopup(selectedValue, displayedOptions, optionValues);
        }

        private void DrawPlatformSettings(AtlasConfig config)
        {
            using var panel = DGameEditorGUI.Panel("平台纹理");
            var androidContent = new GUIContent(" Android 格式", EditorGUIUtility.IconContent("BuildSettings.Android.Small").image);
            config.androidFormat = (TextureImporterFormat)EditorGUILayout.EnumPopup(androidContent, config.androidFormat);
            var iosContent = new GUIContent(" iOS 格式", EditorGUIUtility.IconContent("BuildSettings.iPhone.Small").image);
            config.iosFormat = (TextureImporterFormat)EditorGUILayout.EnumPopup(iosContent, config.iosFormat);
            var webGLContent = new GUIContent(" WebGL 格式", EditorGUIUtility.IconContent("BuildSettings.WebGL.Small").image);
            config.webGLFormat = (TextureImporterFormat)EditorGUILayout.EnumPopup(webGLContent, config.webGLFormat);
            var maxSizeContent = new GUIContent(" 最大纹理尺寸", EditorGUIUtility.IconContent("Texture Icon").image);
            config.maxTextureSize = DrawIntPopup(maxSizeContent, config.maxTextureSize, MAX_TEXTURE_SIZE_NAMES, MAX_TEXTURE_SIZES);
            var compressionContent = new GUIContent(" 压缩质量", EditorGUIUtility.IconContent("MeshRenderer Icon").image);
            config.compressionQuality = EditorGUILayout.IntSlider(compressionContent, config.compressionQuality, 0, 100);
        }

        private bool DrawFolderSettings(AtlasConfig config)
        {
            bool changed = false;
            using var panel = DGameEditorGUI.Panel("图集目录");
            config.usePathObjectPicker = EditorGUILayout.Toggle(
                new GUIContent("拖曳选择路径", "勾选后路径改为可拖曳的项目内文件夹"),
                config.usePathObjectPicker);
            string outputDir = DrawFolderField("输出目录", "FolderOpened Icon", config.outputAtlasDir);
            if (outputDir != config.outputAtlasDir)
            {
                config.outputAtlasDir = outputDir;
                changed = true;
            }

            changed |= DrawList("收集目录", m_sourceAtlasRootList, ref m_showSourceAtlasRootPath);
            changed |= DrawList("排除目录", m_excludeFolderList, ref m_showExcludeAtlasPath);
            changed |= DrawList("以根目录的子级目录生成图集", m_rootChildAtlasList, ref m_showRootDirAtlasPath);
            changed |= DrawList("每张图都单独生成图集的目录", m_singleAtlasList, ref m_showSingleAtlasPath);

            if (string.IsNullOrWhiteSpace(outputDir))
            {
                DGameEditorGUI.Note("输出目录为空。", MessageType.Warning);
            }
            return changed;
        }

        private void EnsureLists(AtlasConfig config)
        {
            if (m_serializedObject != null && m_serializedObject.targetObject == config)
            {
                return;
            }

            m_serializedObject?.Dispose();
            m_serializedObject = new SerializedObject(config);
            m_sourceAtlasRootList = CreateList(nameof(AtlasConfig.sourceAtlasRootDir), "收集目录[{0}]", "Collab.FolderAdded", DrawFolderField);
            m_excludeFolderList = CreateList(nameof(AtlasConfig.excludeFolder), "排除目录[{0}]", "Collab.FolderIgnored", DrawFolderField);
            m_rootChildAtlasList = CreateList(nameof(AtlasConfig.rootChildAtlasDir), "根目录[{0}]", "Collab.FolderAdded", DrawFolderField);
            m_singleAtlasList = CreateList(nameof(AtlasConfig.singleAtlasDir), "单张图集目录[{0}]", "Collab.FolderAdded", DrawFolderField);
            m_excludeKeywordList = CreateList(nameof(AtlasConfig.excludeKeywords), "关键词 [{0}]", "FilterByLabel", EditorGUI.TextField);
        }

        private void OnDisable()
        {
            m_serializedObject?.Dispose();
            m_serializedObject = null;
        }

        private ReorderableList CreateList(string fieldName, string itemLabelFormat, string iconName,
            Func<Rect, GUIContent, string, string> drawField)
        {
            var array = m_serializedObject.FindProperty(fieldName);
            var list = new ReorderableList(m_serializedObject, array, true, true, true, true);
            var icon = EditorGUIUtility.IconContent(iconName).image;
            list.drawHeaderCallback = rect =>
            {
                EditorGUI.LabelField(rect, $"{array.arraySize} 项");
                var clearRect = new Rect(rect.xMax - 42, rect.y, 42, rect.height);
                using var disabled = new EditorGUI.DisabledScope(array.arraySize == 0);
                if (GUI.Button(clearRect, "清空", EditorStyles.miniButton))
                {
                    array.ClearArray();
                    list.ClearSelection();
                }
            };
            list.drawElementCallback = (rect, index, isActive, isFocused) =>
            {
                rect.y += (rect.height - EditorGUIUtility.singleLineHeight) * 0.5f;
                rect.height = EditorGUIUtility.singleLineHeight;
                var element = array.GetArrayElementAtIndex(index);
                var label = new GUIContent(string.Format(itemLabelFormat, index), icon);
                var value = element.stringValue;
                var newValue = drawField(rect, label, value);
                if (newValue != value)
                {
                    element.stringValue = newValue;
                }
            };
            list.onAddCallback = addedList =>
            {
                int index = array.arraySize;
                array.arraySize = index + 1;
                array.GetArrayElementAtIndex(index).stringValue = string.Empty;
                addedList.index = index;
            };
            return list;
        }

        private bool DrawList(string label, ReorderableList list, ref bool expanded)
        {
            EditorGUILayout.Space(5);
            bool configChanged = GUI.changed;
            bool listChanged = false;
            expanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, $"{label}    {list.count}");
            if (expanded)
            {
                // 其他控件直接修改 config，每个列表都单独同步并提交。
                m_serializedObject.Update();
                list.DoLayoutList();
                listChanged = m_serializedObject.ApplyModifiedProperties();
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            GUI.changed = configChanged;
            return listChanged;
        }

        private static string DrawFolderField(string label, string labelIcon, string path)
        {
            var content = new GUIContent(" " + label, EditorGUIUtility.IconContent(labelIcon).image);
            return DrawFolderField(EditorGUILayout.GetControlRect(), content, path);
        }

        private static string DrawFolderField(Rect rect, GUIContent label, string path)
        {
            if (AtlasConfig.Instance.usePathObjectPicker)
            {
                var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<DefaultAsset>(path);
                var picked = (DefaultAsset)EditorGUI.ObjectField(rect, label, current, typeof(DefaultAsset), false);
                if (picked == current)
                {
                    return path;
                }

                if (picked != null)
                {
                    var pickedPath = AssetDatabase.GetAssetPath(picked);
                    if (AssetDatabase.IsValidFolder(pickedPath))
                    {
                        return pickedPath;
                    }
                    Debug.LogWarning($"只能选择项目内的文件夹：{pickedPath}");
                }
                else if (current != null)
                {
                    return string.Empty;
                }
                return path;
            }

            var buttonRect = new Rect(rect.xMax - 60, rect.y, 60, rect.height);
            rect.xMax = buttonRect.xMin - EditorGUIUtility.standardVerticalSpacing;
            path = EditorGUI.TextField(rect, label, path);
            if (!GUI.Button(buttonRect, new GUIContent("选择", EditorGUIUtility.IconContent("Folder Icon").image)))
            {
                return path;
            }

            var selected = EditorUtility.OpenFolderPanel(label.text, Application.dataPath, string.Empty);
            if (string.IsNullOrEmpty(selected))
            {
                return path;
            }

            selected = AtlasConfig.NormalizePath(selected);
            var assetsRoot = Application.dataPath;
            if (selected.Equals(assetsRoot, StringComparison.OrdinalIgnoreCase) || AtlasConfig.IsUnderFolder(selected, assetsRoot))
            {
                return "Assets" + selected.Substring(assetsRoot.Length);
            }

            Debug.LogError("路径不在Unity项目内: " + selected);
            return path;
        }


    }
}

#endif
