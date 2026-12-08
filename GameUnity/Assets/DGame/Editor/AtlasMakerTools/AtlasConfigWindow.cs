#if UNITY_EDITOR

using System;
using System.Collections;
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
        private int[] m_paddingPopup = new int[] { 2, 4, 8 };
        private bool m_showExcludeKeyword = false;
        private bool m_showSingleAtlasPath = false;
        private bool m_showRootDirAtlasPath = false;
        private bool m_showSourceAtlasRootPath = false;
        private bool m_showExcludeAtlasPath = false;
        private SerializedObject m_serializedObject;
        private ReorderableList m_sourceAtlasRootList;
        private ReorderableList m_excludeFolderList;
        private ReorderableList m_rootChildAtlasList;
        private ReorderableList m_singleAtlasList;
        private ReorderableList m_excludeKeywordList;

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
            EditorGUI.BeginChangeCheck();

            DrawFolderSettings(config);
            DrawPlatformSettings(config);
            DrawPackingSettings(config);
            DrawSpriteImportSettings(config);
            DrawAdvancedSettings(config);

            if (EditorGUI.EndChangeCheck())
            {
                AtlasConfig.Save();
                AssetDatabase.Refresh();
            }

            DrawBottomButtons();
            DrawStatusBar();
        }

        private void DrawHeader()
        {
            // 标题区域背景
            // Rect headerRect = EditorGUILayout.GetControlRect(false, 60);
            // EditorGUI.DrawRect(new Rect(headerRect.x, headerRect.y, position.width, 60),
            //     new Color(0.1f, 0.1f, 0.1f, 0.8f));

            GUILayout.Space(10);

            // 主标题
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

            // 副标题
            // var subtitleStyle = new GUIStyle(EditorStyles.miniLabel)
            // {
            //     alignment = TextAnchor.MiddleCenter,
            //     normal = { textColor = new Color(0.8f, 0.8f, 0.8f, 1f) }
            // };

            // EditorGUILayout.LabelField("高效管理您的UI图集资源", subtitleStyle);
            GUILayout.Space(5);

            // 分隔线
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
                }
            }
            GUI.color = originalColor;

            if (GUILayout.Button(new GUIContent("重新生成有变动的图集数据", EditorGUIUtility.IconContent("Refresh").image), GUILayout.ExpandWidth(true), GUILayout.Height(30)))
            {
                EditorSpriteSaveInfo.ForceGenerateAll();
            }

            if (GUILayout.Button(new GUIContent(" 清空缓存", EditorGUIUtility.IconContent("TreeEditor.Trash").image), GUILayout.ExpandWidth(true), GUILayout.Height(30)))
            {
                EditorSpriteSaveInfo.ClearCache();
            }
        }

        private void DrawSpriteImportSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" Sprite导入设置", EditorGUIUtility.IconContent("Sprite Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            var checkMipmapsContent = new GUIContent(" 检查Mipmap导入设置", EditorGUIUtility.IconContent("LODGroup Icon").image);
            config.checkMipmaps = EditorGUILayout.Toggle(checkMipmapsContent, config.checkMipmaps);
            if (config.checkMipmaps)
            {
                var enableMipmapsContent = new GUIContent(" 允许Mipmap", EditorGUIUtility.IconContent("FilterByType").image);
                config.enableMipmaps = EditorGUILayout.Toggle(enableMipmapsContent, config.enableMipmaps);
            }
            var compressionContent = new GUIContent(" Compression", EditorGUIUtility.IconContent("Texture Icon").image);
            var textureCompressionValue = DrawIntPopup(compressionContent, (int)config.textureCompression,
                TEXTURE_COMPRESSION_NAMES, TEXTURE_COMPRESSION_VALUES);
            config.textureCompression = (TextureImporterCompression)textureCompressionValue;
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private void DrawAdvancedSettings(AtlasConfig config)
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
            DrawList("排除关键词", m_excludeKeywordList, ref m_showExcludeKeyword);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private void DrawPackingSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 图集设置", EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            var spritePackerModeContent = new GUIContent(" Sprite Packer Mode", EditorGUIUtility.IconContent("SpriteAtlas Icon").image);
            var spritePackerModeValue = DrawIntPopup(spritePackerModeContent, (int)EditorSettings.spritePackerMode,
                SPRITE_PACKER_MODE_NAMES, SPRITE_PACKER_MODE_VALUES);
            var spritePackerMode = (SpritePackerMode)spritePackerModeValue;
            if (spritePackerMode != EditorSettings.spritePackerMode)
            {
                EditorSettings.spritePackerMode = spritePackerMode;
            }
            var paddingContent = new GUIContent(" Padding", EditorGUIUtility.IconContent("RectTransformBlueprint").image);
            config.padding = DrawIntPopup(paddingContent, config.padding, Array.ConvertAll(m_paddingPopup, x => x.ToString()), m_paddingPopup);
            var offsetContent = new GUIContent(" Block Offset", EditorGUIUtility.IconContent("MoveTool").image);
            config.blockOffset = EditorGUILayout.IntField(offsetContent, config.blockOffset);
            var rotationContent = new GUIContent(" Enable Rotation", EditorGUIUtility.IconContent("RotateTool").image);
            config.enableRotation = EditorGUILayout.Toggle(rotationContent, config.enableRotation);
            var tightPackingContent = new GUIContent(" 剔除透明区域", EditorGUIUtility.IconContent("ViewToolOrbit").image);
            config.tightPacking = EditorGUILayout.Toggle(tightPackingContent, config.tightPacking);
            var alphaDilationContent = new GUIContent(" Alpha扩张", EditorGUIUtility.IconContent("ViewToolOrbit").image);
            config.alphaDilation = EditorGUILayout.Toggle(alphaDilationContent, config.alphaDilation);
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
            var compressionContent = new GUIContent(" 压缩质量", EditorGUIUtility.IconContent("MeshRenderer Icon").image);
            config.compressionQuality = EditorGUILayout.IntSlider(compressionContent, config.compressionQuality, 0, 100);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
        }

        private void DrawFolderSettings(AtlasConfig config)
        {
            EditorGUILayout.BeginVertical("HelpBox");
            var labelGUIContent = new GUIContent(" 目录设置", EditorGUIUtility.IconContent("Folder Icon").image);
            GUILayout.Label(labelGUIContent, EditorStyles.boldLabel, GUILayout.ExpandWidth(true), GUILayout.Height(20));
            config.usePathObjectPicker = EditorGUILayout.Toggle(
                new GUIContent("拖曳选择路径", "勾选后路径改为可拖曳的项目内文件夹"),
                config.usePathObjectPicker);
            config.outputAtlasDir = DrawFolderField("输出目录", "FolderOpened Icon", config.outputAtlasDir);
            // config.excludeFolder = DrawFolderField("排除目录", "FolderEmpty On Icon", config.excludeFolder);

            // config.sourceAtlasRootDir = DrawFolderField("收集目录", "FolderOpened Icon", config.sourceAtlasRootDir);

            DrawList("收集目录", m_sourceAtlasRootList, ref m_showSourceAtlasRootPath);
            DrawList("排除目录", m_excludeFolderList, ref m_showExcludeAtlasPath);
            DrawList("以根目录的子级目录生成图集", m_rootChildAtlasList, ref m_showRootDirAtlasPath);
            DrawList("每张图都单独生成图集的目录", m_singleAtlasList, ref m_showSingleAtlasPath);

            // EditorGUILayout.Space(5);
            // EditorGUILayout.BeginHorizontal();
            // m_showSingleAtlasPath = EditorGUILayout.BeginFoldoutHeaderGroup(m_showSingleAtlasPath, "每张图都单独生成图集的路径");
            // // GUILayout.Label("", EditorStyles.boldLabel, GUILayout.ExpandWidth(true));
            // if (m_showSingleAtlasPath)
            // {
            //     GUILayout.Label("数量:", GUILayout.ExpandWidth(false));
            //     int newSize = EditorGUILayout.IntField(config.singleAtlasDir.Length, GUILayout.Width(40));
            //     newSize = Mathf.Max(0, newSize);
            //     if (newSize != config.singleAtlasDir.Length)
            //     {
            //         Array.Resize(ref config.singleAtlasDir, newSize);
            //     }
            //     if (GUILayout.Button(EditorGUIUtility.IconContent("Toolbar Plus"), GUILayout.Width(25), GUILayout.Height(20)))
            //     {
            //         Array.Resize(ref config.singleAtlasDir, config.singleAtlasDir.Length + 1);
            //     }
            //     if (GUILayout.Button(EditorGUIUtility.IconContent("Toolbar Minus"), GUILayout.Width(25), GUILayout.Height(20)) && config.singleAtlasDir.Length > 0)
            //     {
            //         Array.Resize(ref config.singleAtlasDir, config.singleAtlasDir.Length - 1);
            //     }
            // }
            // EditorGUILayout.EndHorizontal();
            // if (m_showSingleAtlasPath)
            // {
            //     EditorGUILayout.BeginVertical("box");
            //     for (int i = 0; i < config.singleAtlasDir.Length; i++)
            //     {
            //         config.singleAtlasDir[i] = DrawFolderField($"单张图集路径[{i}]", "FolderOpened Icon", config.singleAtlasDir[i]);
            //         // var keywordsContent = new GUIContent($" 关键词 [{i}]", EditorGUIUtility.IconContent("FilterByLabel").image);
            //         // config.excludeKeywords[i] = EditorGUILayout.TextField(keywordsContent, config.excludeKeywords[i]);
            //     }
            //     GUILayout.Space(2);
            //     if (GUILayout.Button(new GUIContent(" 清空", EditorGUIUtility.IconContent("TreeEditor.Trash").image), GUILayout.Height(25)))
            //     {
            //         config.singleAtlasDir = Array.Empty<string>();
            //     }
            //     EditorGUILayout.EndVertical();
            // }
            // EditorGUILayout.EndFoldoutHeaderGroup();

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space();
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

        private void DrawList(string label, ReorderableList list, ref bool expanded)
        {
            EditorGUILayout.Space(5);
            bool configChanged = GUI.changed;
            expanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, label);
            if (expanded)
            {
                // 其他控件直接修改 config，每个列表都单独同步并提交。
                m_serializedObject.Update();
                list.DoLayoutList();
                configChanged |= m_serializedObject.ApplyModifiedProperties();
            }
            EditorGUILayout.EndFoldoutHeaderGroup();
            GUI.changed = configChanged;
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

            selected = selected.Replace('\\', '/').TrimEnd('/');
            var assetsRoot = Application.dataPath;
            var comparison = Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (selected.Equals(assetsRoot, comparison) || selected.StartsWith(assetsRoot + "/", comparison))
            {
                var assetPath = "Assets" + selected.Substring(assetsRoot.Length);
                GUI.changed |= assetPath != path;
                return assetPath;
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
                // GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField(config.autoGenerate ? "自动生成: 开启" : "自动生成: 关闭",
                    EditorStyles.miniLabel);
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}

#endif
