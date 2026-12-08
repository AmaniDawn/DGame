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
        private List<(string name, int count, string status, string assetPath)> m_preview;
        private SerializedObject m_serializedObject;
        private ReorderableList m_sourceAtlasRootList;
        private ReorderableList m_excludeFolderList;
        private ReorderableList m_rootChildAtlasList;
        private ReorderableList m_singleAtlasList;
        private ReorderableList m_excludeKeywordList;
        private ReorderableList m_tightPackingOverrideList;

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
            DrawHeader();
            using var scrollScope = new EditorGUILayout.ScrollViewScope(m_scrollPos);
            m_scrollPos = scrollScope.scrollPosition;

            bool pathsChanged = false;
            bool overrideChanged = false;
            EditorGUI.BeginChangeCheck();

            pathsChanged |= DrawFolderSettings(config);
            DrawPlatformSettings(config);
            overrideChanged |= DrawPackingSettings(config);
            DrawSpriteImportSettings(config);
            pathsChanged |= DrawAdvancedSettings(config);

            bool settingsChanged = EditorGUI.EndChangeCheck() || overrideChanged;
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
            DrawStatusBar();
        }

        private void DrawHeader()
        {
            GUILayout.Space(10);

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();

            var titleStyle = new GUIStyle(EditorStyles.largeLabel)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };

            EditorGUILayout.LabelField(new GUIContent("图集配置窗口", "DGame Atlas Configuration System"),
                titleStyle, GUILayout.Height(30));

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            GUILayout.Space(5);
            EditorGUILayout.LabelField("", GUI.skin.horizontalSlider);
            GUILayout.Space(10);
        }

        private void DrawBottomButtons()
        {
            using var horizontalScope = new EditorGUILayout.HorizontalScope();
            Color originalColor = GUI.color;
            GUI.color = Color.yellow;
            if (GUILayout.Button(new GUIContent(" 立即全量刷新", EditorGUIUtility.IconContent("Refresh").image), GUILayout.ExpandWidth(true), GUILayout.Height(30)))
            {
                if (EditorUtility.DisplayDialog("确认重新生成",
                        "此操作将原地更新全部图集，并在成功后清理失效图集。现有图集 GUID 将保持不变，确定继续吗？",
                        "重新生成", "取消"))
                {
                    EditorSpriteSaveInfo.ForceGenerateAll(true);
                    m_preview = null;
                }
            }
            GUI.color = originalColor;

            if (GUILayout.Button(new GUIContent("重新生成有变动的图集数据", EditorGUIUtility.IconContent("Refresh").image), GUILayout.ExpandWidth(true), GUILayout.Height(30)))
            {
                EditorSpriteSaveInfo.ForceGenerateAll();
                m_preview = null;
            }

            if (GUILayout.Button(new GUIContent(" 清空缓存", EditorGUIUtility.IconContent("TreeEditor.Trash").image), GUILayout.ExpandWidth(true), GUILayout.Height(30)))
            {
                EditorSpriteSaveInfo.ClearCache();
                m_preview = null;
            }
        }

        private void DrawSpriteImportSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" Sprite导入设置", EditorGUIUtility.IconContent("Sprite Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            var compressionContent = new GUIContent(" Compression", EditorGUIUtility.IconContent("Texture Icon").image);
            var textureCompressionValue = DrawIntPopup(compressionContent, (int)config.textureCompression,
                TEXTURE_COMPRESSION_NAMES, TEXTURE_COMPRESSION_VALUES);
            config.textureCompression = (TextureImporterCompression)textureCompressionValue;
            var disableMipmapsContent = new GUIContent(" 禁用Mipmaps", EditorGUIUtility.IconContent("LODGroup Icon").image);
            config.disableMipmaps = EditorGUILayout.Toggle(disableMipmapsContent, config.disableMipmaps);
            var disableReadWriteContent = new GUIContent(" 禁用读写", EditorGUIUtility.IconContent("FilterByType").image);
            config.disableReadWrite = EditorGUILayout.Toggle(disableReadWriteContent, config.disableReadWrite);
            var disablePhysicsContent = new GUIContent(" 禁用默认物理形状", EditorGUIUtility.IconContent("FilterByType").image);
            config.disableFallbackPhysicsShape = EditorGUILayout.Toggle(disablePhysicsContent, config.disableFallbackPhysicsShape);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private bool DrawAdvancedSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 高级设置", EditorGUIUtility.IconContent("ToolHandleGlobal").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            var autoGenerateContent = new GUIContent(" 自动生成", EditorGUIUtility.IconContent("PlayButton").image);
            config.autoGenerate = EditorGUILayout.Toggle(autoGenerateContent, config.autoGenerate);
            var enableLoggingContent = new GUIContent(" 启用日志", EditorGUIUtility.IconContent("UnityEditor.ConsoleWindow").image);
            config.enableLogging = EditorGUILayout.Toggle(enableLoggingContent, config.enableLogging);
            var enableV2Content = new GUIContent(" 启用V2打包", EditorGUIUtility.IconContent("CollabNew").image);
            config.enableV2 = EditorGUILayout.Toggle(enableV2Content, config.enableV2);
            var autoDeleteContent = new GUIContent(" 自动删除空格和重名源图", EditorGUIUtility.IconContent("TreeEditor.Trash").image);
            config.autoDeleteInvalidSprite = EditorGUILayout.Toggle(autoDeleteContent, config.autoDeleteInvalidSprite);
            bool keywordChanged = DrawList("排除关键词", m_excludeKeywordList, ref m_showExcludeKeyword);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
            return keywordChanged;
        }

        private bool DrawPackingSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 图集设置", EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            DrawPackerMode(config);
            var paddingContent = new GUIContent(" Padding", EditorGUIUtility.IconContent("RectTransformBlueprint").image);
            config.padding = DrawIntPopup(paddingContent, config.padding, PADDING_NAMES, PADDING_VALUES);
            var offsetContent = new GUIContent(" Block Offset", EditorGUIUtility.IconContent("MoveTool").image);
            config.blockOffset = EditorGUILayout.IntField(offsetContent, config.blockOffset);
            var rotationContent = new GUIContent(" Enable Rotation", EditorGUIUtility.IconContent("RotateTool").image);
            config.enableRotation = EditorGUILayout.Toggle(rotationContent, config.enableRotation);
            var tightPackingContent = new GUIContent(" 剔除透明区域", EditorGUIUtility.IconContent("ViewToolOrbit").image);
            config.tightPacking = EditorGUILayout.Toggle(tightPackingContent, config.tightPacking);
            bool overrideChanged = DrawList("剔除透明区域目录覆盖", m_tightPackingOverrideList, ref m_showTightPackingOverrides);
            var alphaDilationContent = new GUIContent(" Alpha扩张", EditorGUIUtility.IconContent("ViewToolOrbit").image);
            config.alphaDilation = EditorGUILayout.Toggle(alphaDilationContent, config.alphaDilation);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
            return overrideChanged;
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

            EditorGUILayout.HelpBox($"工程打包模式与图集配置 V{(config.enableV2 ? 2 : 1)} 不一致。", MessageType.Warning);
            if (GUILayout.Button("对齐工程打包模式"))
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
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 图集预览", EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));

            m_showPreview = EditorGUILayout.BeginFoldoutHeaderGroup(m_showPreview, "查看命中图集与状态");
            if (m_showPreview)
            {
                if (GUILayout.Button(new GUIContent(" 扫描预览", EditorGUIUtility.IconContent("Refresh").image), GUILayout.Height(24)))
                {
                    m_preview = EditorSpriteSaveInfo.ScanPreview();
                }

                if (m_preview != null)
                {
                    if (m_preview.Count == 0)
                    {
                        EditorGUILayout.LabelField("没有命中的图集", EditorStyles.miniLabel);
                    }
                    else
                    {
                        EditorGUILayout.BeginVertical("box");
                        for (int i = 0; i < m_preview.Count; i++)
                        {
                            var row = m_preview[i];
                            using var line = new EditorGUILayout.HorizontalScope();
                            using (new EditorGUI.DisabledScope(row.assetPath == null))
                            {
                                if (GUILayout.Button(row.name, EditorStyles.linkLabel))
                                {
                                    EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(row.assetPath));
                                }
                            }
                            GUILayout.Label($"{row.count} Sprite", GUILayout.Width(68));
                            GUILayout.Label(row.status, GUILayout.Width(44));
                            if (GUILayout.Button("刷新", GUILayout.Width(44)))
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
                        EditorGUILayout.EndVertical();
                    }
                }
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private static int DrawIntPopup(GUIContent label, int selectedValue, string[] displayedOptions, int[] optionValues)
        {
            using var horizontalScope = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.PrefixLabel(label);
            return EditorGUILayout.IntPopup(selectedValue, displayedOptions, optionValues);
        }

        private void DrawPlatformSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 平台设置", EditorGUIUtility.IconContent("BuildSettings.Standalone").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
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
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private bool DrawFolderSettings(AtlasConfig config)
        {
            bool changed = false;
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 目录设置", EditorGUIUtility.IconContent("Folder Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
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

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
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
            m_tightPackingOverrideList = CreateTightPackingOverrideList();
        }

        private ReorderableList CreateTightPackingOverrideList()
        {
            var array = m_serializedObject.FindProperty(nameof(AtlasConfig.tightPackingOverrides));
            var list = new ReorderableList(m_serializedObject, array, true, true, true, true);
            var icon = EditorGUIUtility.IconContent("Folder Icon").image;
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
                var folderProp = element.FindPropertyRelative(nameof(TightPackingOverride.folder));
                var tightProp = element.FindPropertyRelative(nameof(TightPackingOverride.tightPacking));

                const float toggleWidth = 64f;
                var toggleRect = new Rect(rect.xMax - toggleWidth, rect.y, toggleWidth, rect.height);
                var folderRect = new Rect(rect.x, rect.y, rect.width - toggleWidth - 6f, rect.height);
                var label = new GUIContent($"目录[{index}]", icon);
                string newFolder = DrawFolderField(folderRect, label, folderProp.stringValue);
                if (newFolder != folderProp.stringValue)
                {
                    folderProp.stringValue = newFolder;
                }
                tightProp.boolValue = EditorGUI.ToggleLeft(toggleRect, "剔除", tightProp.boolValue);
            };
            list.onAddCallback = addedList =>
            {
                int index = array.arraySize;
                array.arraySize = index + 1;
                var element = array.GetArrayElementAtIndex(index);
                element.FindPropertyRelative(nameof(TightPackingOverride.folder)).stringValue = string.Empty;
                element.FindPropertyRelative(nameof(TightPackingOverride.tightPacking)).boolValue = !AtlasConfig.Instance.tightPacking;
                addedList.index = index;
            };
            return list;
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
            expanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, label);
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

        private void DrawStatusBar()
        {
            EditorGUILayout.Space(5);
            EditorGUILayout.BeginHorizontal("Box");
            {
                var config = AtlasConfig.Instance;
                int totalPaths = config.sourceAtlasRootDir.Length + config.rootChildAtlasDir.Length +
                                 config.singleAtlasDir.Length + config.excludeFolder.Length;

                EditorGUILayout.LabelField($"监控目录: {totalPaths} 个", EditorStyles.miniLabel);
                EditorGUILayout.LabelField(config.autoGenerate ? "自动生成: 开启" : "自动生成: 关闭",
                    EditorStyles.miniLabel);
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}

#endif
