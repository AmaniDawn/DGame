using System;
using System.Collections.Generic;
using DGame;
using HybridCLR.Settings;
using UnityEditor;
using UnityEngine;
using YooAsset.Editor;

public static class DGameHotfixSettingsProvider
{
    private static SerializedProperty m_projectName;
    private static SerializedProperty m_hotUpdateAssemblies;
    private static SerializedProperty m_aotMetaAssemblies;
    private static SerializedProperty m_logicMainDllName;
    private static SerializedProperty m_assemblyTextAssetExtension;
    private static SerializedProperty m_assemblyTextAssetPath;
    private static SerializedProperty m_updateStyle;
    private static SerializedProperty m_updateNotice;
    private static SerializedProperty m_resDownloadPath;
    private static SerializedProperty m_fallbackResDownloadPath;
    private static SerializedProperty m_loadResWayWebGL;
    private static SerializedProperty m_isAutoAssetCopyToBuildAddress;
    private static SerializedProperty m_buildAddress;
    private static SerializedProperty m_replaceAssetPathWithAddress;
    private static SerializedProperty m_forceGenerateAtlas;
    private static SerializedProperty m_updateUIDefineConfigPath;
    private static SerializedProperty m_enableAddressable;
    private static SerializedProperty m_packageName;

    private static int m_logicMainDllNameIndex;
    private static SerializedObject m_serializedObject;
    private static int m_packageNameIndex;
    private static string[] m_packageNames;
    private static bool m_isHybridClrSettingsEnabled;

    // UI状态
    private static Vector2 m_scrollPosition;
    private static bool m_showBasicSettings = true;
    private static bool m_showUpdateSettings = true;
    private static bool m_showResourceSettings = true;
    private static bool m_showAdvancedSettings = true;

    private const string HOTFIX_SETTINGS_PATH = "Project/DGame/HotfixSettings";

    [MenuItem("DGame Tools/Settings/Hotfix Settings", priority = 0)]
    public static void OpenHotfixSettings() => SettingsService.OpenProjectSettings(HOTFIX_SETTINGS_PATH);

    [SettingsProvider]
    public static SettingsProvider CreateHotfixSettingsProvider()
    {
        return new SettingsProvider(HOTFIX_SETTINGS_PATH, SettingsScope.Project)
        {
            label = "[DGame] 热更新设置",
            deactivateHandler = () =>
            {
                m_serializedObject?.Dispose();
                m_serializedObject = null;
            },
            activateHandler = (searchContext, rootElement) =>
            {
                RefreshHybridClrState();
                UpdateSettingsInspector.SyncFromHybridCLR();
                var settings = Settings.UpdateSettings;
                if (settings == null)
                {
                    return;
                }
                UpdateSettingsInspector.HotUpdateAssembliesList = new List<string>(settings.HotUpdateAssemblies);
                UpdateSettingsInspector.AotMetaAssembliesList = new List<string>(settings.AOTMetaAssemblies);
                m_serializedObject = new SerializedObject(settings);
                if (m_serializedObject == null)
                {
                    return;
                }
                InitializeProperties();
            },
            guiHandler = (searchContext) =>
            {
                using var page = DGameEditorGUI.Page();
                if (m_serializedObject == null)
                {
                    DGameEditorGUI.Note("未找到热更新设置文件。", MessageType.Error);
                    return;
                }

                var updateSettings = Settings.UpdateSettings;
                if (updateSettings == null)
                {
                    DGameEditorGUI.Note("热更新设置文件无效。", MessageType.Error);
                    return;
                }

                m_serializedObject.Update();
                DGameEditorGUI.Header("热更新设置", EditorApplication.isPlayingOrWillChangePlaymode
                    ? "播放模式" : m_projectName.stringValue);
                using var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPosition);
                m_scrollPosition = scroll.scrollPosition;
                EditorGUI.BeginChangeCheck();
                EditorGUI.BeginDisabledGroup(EditorApplication.isPlayingOrWillChangePlaymode);
                {
                    DrawHybridCLRSettings();
                    DGameEditorGUI.Foldout(() => DrawBasicSettings(updateSettings), "基础设置", ref m_showBasicSettings,
                        m_logicMainDllName.stringValue);
                    DrawAssemblySettings();
                    DGameEditorGUI.Foldout(DrawUpdateSettings, "更新策略", ref m_showUpdateSettings,
                        UpdateSettingsInspector.GetUpdateSummary(m_updateStyle, m_updateNotice));
                    DGameEditorGUI.Foldout(DrawResourceSettings, "资源服务器", ref m_showResourceSettings,
                        UpdateSettingsInspector.GetServerSummary(m_resDownloadPath, m_fallbackResDownloadPath));
                    DGameEditorGUI.Foldout(DrawAdvancedSettings, "打包设置", ref m_showAdvancedSettings,
                        updateSettings.GetBuildPackageVersion());
                    DrawUpdateProcedureSettings();
                    using (DGameEditorGUI.Panel("配置概览"))
                    {
                        UpdateSettingsInspector.DrawConfigurationSummary(updateSettings, m_projectName.stringValue,
                            m_resDownloadPath, m_fallbackResDownloadPath);
                    }
                }
                EditorGUI.EndDisabledGroup();
                m_serializedObject.ApplyModifiedProperties();
                if (EditorGUI.EndChangeCheck())
                {
                    UpdateSettingsInspector.HandleSettingsChange(updateSettings);
                }
                DrawActionButtons();
            },
            keywords = new HashSet<string>(new[] { "DGame", "Settings", "Hotfix", "HybridCLR", "热更新", "程序集", "资源更新" })
        };
    }

    private static void InitializeProperties()
    {
        m_projectName = m_serializedObject.FindProperty("projectName");
        m_hotUpdateAssemblies = m_serializedObject.FindProperty("HotUpdateAssemblies");
        m_aotMetaAssemblies = m_serializedObject.FindProperty("AOTMetaAssemblies");
        m_logicMainDllName = m_serializedObject.FindProperty("LogicMainDllName");
        m_assemblyTextAssetExtension = m_serializedObject.FindProperty("AssemblyTextAssetExtension");
        m_assemblyTextAssetPath = m_serializedObject.FindProperty("AssemblyTextAssetPath");
        m_updateStyle = m_serializedObject.FindProperty("UpdateStyle");
        m_updateNotice = m_serializedObject.FindProperty("UpdateNotice");
        m_resDownloadPath = m_serializedObject.FindProperty("m_resDownloadPath");
        m_fallbackResDownloadPath = m_serializedObject.FindProperty("m_fallbackResDownloadPath");
        m_loadResWayWebGL = m_serializedObject.FindProperty("m_loadResWayWebGL");
        m_isAutoAssetCopyToBuildAddress = m_serializedObject.FindProperty("m_isAutoAssetCopyToBuildAddress");
        m_buildAddress = m_serializedObject.FindProperty("m_buildAddress");
        m_replaceAssetPathWithAddress = m_serializedObject.FindProperty("m_replaceAssetPathWithAddress");
        m_forceGenerateAtlas = m_serializedObject.FindProperty("m_forceGenerateAtlas");
        m_updateUIDefineConfigPath = m_serializedObject.FindProperty("updateUIDefineConfigPath");
        m_enableAddressable = m_serializedObject.FindProperty("m_enableAddressable");
        m_packageName = m_serializedObject.FindProperty("packageName");
    }

    private static void DrawHybridCLRSettings()
    {
#if ENABLE_HYBRIDCLR
        bool isHybridClrDefineEnabled = true;
#else
        bool isHybridClrDefineEnabled = false;
#endif
        bool consistent = isHybridClrDefineEnabled == m_isHybridClrSettingsEnabled;
        string status = consistent ? (m_isHybridClrSettingsEnabled ? "已启用" : "已关闭") : "状态不一致";
        using var panel = DGameEditorGUI.Panel("HybridCLR", status);
        DGameEditorGUI.Metrics(("设置开关", m_isHybridClrSettingsEnabled ? "启用" : "禁用"),
            ("编译宏", isHybridClrDefineEnabled ? "已定义" : "未定义"));
        if (!consistent)
        {
            DGameEditorGUI.Note("HybridCLRSettings.enable 与 ENABLE_HYBRIDCLR 编译宏不一致。", MessageType.Warning);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("启用 HybridCLR", "启用热更新功能"),
                DGameEditorGUI.PrimaryButton))
            {
                if (EditorUtility.DisplayDialog("启用 HybridCLR", "确定要启用 HybridCLR 热更新功能吗？", "确定", "取消"))
                {
                    HybridCLRDefineSymbols.EnableHybridCLR();
                    RefreshHybridClrState();
                    Debug.Log("HybridCLR 已启用");
                }
            }

            if (GUILayout.Button(new GUIContent("禁用 HybridCLR", "禁用热更新功能"),
                DGameEditorGUI.DangerButton))
            {
                if (EditorUtility.DisplayDialog("禁用 HybridCLR", "确定要禁用 HybridCLR 热更新功能吗？", "确定", "取消"))
                {
                    HybridCLRDefineSymbols.DisableHybridCLR();
                    RefreshHybridClrState();
                    Debug.Log("HybridCLR 已禁用");
                }
            }
        }
    }

    private static void RefreshHybridClrState()
    {
        HybridCLRSettings settings = HybridCLRSettings.instance;
        m_isHybridClrSettingsEnabled = settings != null && settings.enable;
    }

    private static void DrawBasicSettings(UpdateSettings updateSettings)
    {
        EditorGUILayout.PropertyField(m_projectName,
            new GUIContent("项目名称", "项目标识名称，用于版本管理和资源识别"));
        if (updateSettings.HotUpdateAssemblies.Count > 0)
        {
            m_logicMainDllNameIndex = updateSettings.HotUpdateAssemblies.IndexOf(m_logicMainDllName.stringValue);
            if (m_logicMainDllNameIndex < 0)
            {
                m_logicMainDllNameIndex = 0;
                m_logicMainDllName.stringValue = updateSettings.HotUpdateAssemblies[0];
            }

            m_logicMainDllNameIndex = EditorGUILayout.Popup(
                new GUIContent("主业务逻辑DLL", "游戏主要逻辑所在的DLL文件"),
                m_logicMainDllNameIndex, updateSettings.HotUpdateAssemblies.ToArray());

            if (m_logicMainDllName.stringValue != updateSettings.HotUpdateAssemblies[m_logicMainDllNameIndex])
            {
                m_logicMainDllName.stringValue = updateSettings.HotUpdateAssemblies[m_logicMainDllNameIndex];
            }
        }
        else
        {
            DGameEditorGUI.Note("热更程序集列表为空，无法选择主逻辑 DLL。", MessageType.Warning);
        }
    }

    private static void DrawAssemblySettings()
    {
        using var panel = DGameEditorGUI.Panel("程序集设置",
            $"热更 {m_hotUpdateAssemblies.arraySize}  ·  AOT {m_aotMetaAssemblies.arraySize}");
        using (new EditorGUI.IndentLevelScope())
        {
            EditorGUILayout.PropertyField(m_hotUpdateAssemblies,
                new GUIContent("热更 DLL", "需要热更新的程序集文件列表"));
            EditorGUILayout.PropertyField(m_aotMetaAssemblies,
                new GUIContent("AOT 元数据 DLL", "AOT 泛型补充元数据程序集列表"));
        }

        EditorGUILayout.Space(4f);
        EditorGUILayout.PropertyField(m_assemblyTextAssetExtension,
            new GUIContent("DLL 打包后缀", "DLL 转换为 TextAsset 的后缀名"));
        EditorGUILayout.PropertyField(m_assemblyTextAssetPath,
            new GUIContent("DLL 资源目录", "DLL TextAsset 资源的存放路径"));
    }

    private static void DrawUpdateSettings()
    {
        UpdateSettingsInspector.DrawUpdatePolicy(m_updateStyle, m_updateNotice);
    }

    private static void DrawResourceSettings()
    {
        EditorGUILayout.PropertyField(m_resDownloadPath, new GUIContent("主地址", "资源下载主服务器地址"));
        EditorGUILayout.PropertyField(m_fallbackResDownloadPath, new GUIContent("备用地址", "主服务器不可用时的备用地址"));
        EditorGUILayout.PropertyField(m_loadResWayWebGL, new GUIContent("WebGL 加载方式", "WebGL 平台资源加载方式"));
        UpdateSettingsInspector.DrawServerWarning(m_resDownloadPath, m_fallbackResDownloadPath);
    }

    private static void DrawAdvancedSettings()
    {
        bool isAutoAssetCopyToBuildAddress = EditorGUILayout.ToggleLeft(
            new GUIContent("自动复制内置资源", "构建时自动复制StreamingAssets资源文件"),
            m_isAutoAssetCopyToBuildAddress.boolValue);

        if (isAutoAssetCopyToBuildAddress != m_isAutoAssetCopyToBuildAddress.boolValue)
        {
            m_isAutoAssetCopyToBuildAddress.boolValue = isAutoAssetCopyToBuildAddress;
        }

        bool replaceAssetPathWithAddress = EditorGUILayout.ToggleLeft(
            new GUIContent("用资源地址替代路径", "说明：开启此项可以节省运行时清单占用的内存！"),
            m_replaceAssetPathWithAddress.boolValue);

        if (replaceAssetPathWithAddress != m_replaceAssetPathWithAddress.boolValue)
        {
            m_replaceAssetPathWithAddress.boolValue = replaceAssetPathWithAddress;
        }

        bool forceGenerateAtlas = EditorGUILayout.ToggleLeft(
            new GUIContent("构建 AB 前强制刷新图集"),
            m_forceGenerateAtlas.boolValue);

        if (forceGenerateAtlas != m_forceGenerateAtlas.boolValue)
        {
            m_forceGenerateAtlas.boolValue = forceGenerateAtlas;
        }

        EditorGUILayout.Space(4f);
        UpdateSettingsInspector.DrawBuildAddress(m_buildAddress);
        if (m_isAutoAssetCopyToBuildAddress.boolValue && string.IsNullOrWhiteSpace(m_buildAddress.stringValue))
        {
            DGameEditorGUI.Note("已启用自动复制，请填写内置资源路径。", MessageType.Warning);
        }
    }

    private static void DrawUpdateProcedureSettings()
    {
        using var panel = DGameEditorGUI.Panel("热更流程", m_packageName.stringValue);
        m_packageNames = GetBuildPackageNames().ToArray();
        if (m_packageNames.Length == 0)
        {
            DGameEditorGUI.Note("YooAsset 收集器中没有资源包，请先配置资源包。", MessageType.Warning);
        }
        else
        {
            m_packageNameIndex = Array.IndexOf(m_packageNames, m_packageName.stringValue);
            var setting = AssetBundleCollectorSettingData.Setting;

            if (m_packageNameIndex < 0)
            {
                m_packageNameIndex = 0;
            }

            m_packageNameIndex = EditorGUILayout.Popup("资源包名", m_packageNameIndex, m_packageNames);

            if (m_packageName.stringValue != m_packageNames[m_packageNameIndex])
            {
                m_packageName.stringValue = m_packageNames[m_packageNameIndex];

                var package = setting.GetPackage(m_packageName.stringValue);

                if (package != null)
                {
                    m_enableAddressable.boolValue = package.EnableAddressable;
                }
            }

            bool enableAddressable = EditorGUILayout.ToggleLeft(
                new GUIContent("AB资源是否支持可寻址"), m_enableAddressable.boolValue);

            if (enableAddressable != m_enableAddressable.boolValue)
            {
                m_enableAddressable.boolValue = enableAddressable;
                var package = setting.GetPackage(m_packageName.stringValue);

                if (package != null)
                {
                    package.EnableAddressable = m_enableAddressable.boolValue;
                }
            }

            if (setting.Packages[m_packageNameIndex].EnableAddressable != m_enableAddressable.boolValue)
            {
                DGameEditorGUI.Note("可寻址开关与当前 YooAsset 资源包的设置不一致。", MessageType.Warning);
            }
        }

        EditorGUILayout.PropertyField(m_updateUIDefineConfigPath,
            new GUIContent("更新文本路径", "相对于 Resources 目录，不含 .json 扩展名"));
        UpdateSettingsInspector.DrawUpdateTextStatus(m_updateUIDefineConfigPath.stringValue);
    }

    private static List<string> GetBuildPackageNames()
    {
        List<string> packageNames = new List<string>();

        foreach (var package in AssetBundleCollectorSettingData.Setting.Packages)
        {
            packageNames.Add(package.PackageName);
        }
        return packageNames;
    }

    private static void DrawActionButtons()
    {
        using var row = new EditorGUILayout.HorizontalScope();
        if (GUILayout.Button(new GUIContent("同步到HybridCLR", "强制同步程序集配置到HybridCLR"), DGameEditorGUI.Button))
        {
            UpdateSettingsInspector.ForceUpdateAssemblies();
            Debug.Log("程序集配置已同步到HybridCLR");
        }

        if (GUILayout.Button(new GUIContent("保存配置", "保存当前所有设置"), DGameEditorGUI.PrimaryButton))
        {
            m_serializedObject.ApplyModifiedProperties();
            UpdateSettingsInspector.ForceUpdateAssemblies();
            Debug.Log("热更新配置已保存");
        }
    }
}
