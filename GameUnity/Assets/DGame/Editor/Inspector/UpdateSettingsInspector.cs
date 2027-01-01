using System;
using System.Collections.Generic;
using System.Linq;
using HybridCLR;
using HybridCLR.Settings;
using UnityEditor;
using UnityEngine;
using YooAsset.Editor;

namespace DGame
{
    [CustomEditor(typeof(UpdateSettings), true)]
    public class UpdateSettingsInspector : UnityEditor.Editor
    {
        private const string BASIC_PANEL_KEY = "UpdateSettings.BasicPanelOpen";
        private const string ASSEMBLY_PANEL_KEY = "UpdateSettings.AssemblyPanelOpen";
        private const string HOT_UPDATE_ASSEMBLIES_PANEL_KEY = "UpdateSettings.HotUpdateAssembliesPanelOpen";
        private const string AOT_META_ASSEMBLIES_PANEL_KEY = "UpdateSettings.AotMetaAssembliesPanelOpen";
        private const string UPDATE_PANEL_KEY = "UpdateSettings.UpdatePanelOpen";
        private const string RESOURCE_PANEL_KEY = "UpdateSettings.ResourcePanelOpen";
        private const string ADVANCED_PANEL_KEY = "UpdateSettings.AdvancedPanelOpen";
        private const string UPDATE_PROCEDURE_PANEL_KEY = "UpdateSettings.UpdateProcedurePanelOpen";
        private const string STATISTICS_PANEL_KEY = "UpdateSettings.StatisticsPanelOpen";

        private SerializedProperty m_projectName;
        private SerializedProperty m_hotUpdateAssemblies;
        private SerializedProperty m_aotMetaAssemblies;
        private SerializedProperty m_logicMainDllName;
        private SerializedProperty m_assemblyTextAssetExtension;
        private SerializedProperty m_assemblyTextAssetPath;
        private SerializedProperty m_updateStyle;
        private SerializedProperty m_updateNotice;
        private SerializedProperty m_resDownloadPath;
        private SerializedProperty m_fallbackResDownloadPath;
        private SerializedProperty m_loadResWayWebGL;
        private SerializedProperty m_isAutoAssetCopyToBuildAddress;
        private SerializedProperty m_buildAddress;
        private SerializedProperty m_replaceAssetPathWithAddress;
        private SerializedProperty m_forceGenerateAtlas;
        private SerializedProperty m_packageVersionMode;
        private SerializedProperty m_manualBuildVersion;
        private SerializedProperty m_updateUIDefineConfigPath;
        private SerializedProperty m_enableAddressable;
        private SerializedProperty m_packageName;

        private int m_packageNameIndex;
        private string[] m_packageNames;
        public static List<string> HotUpdateAssembliesList;
        public static List<string> AotMetaAssembliesList;
        private int m_logicMainDllNameIndex;

        // UI状态
        private bool m_showBasicSettings = true;
        private bool m_showAssemblySettings = true;
        private bool m_showHotUpdateAssemblies = true;
        private bool m_showAotMetaAssemblies = true;
        private bool m_showUpdateSettings = true;
        private bool m_showResourceSettings = true;
        private bool m_showAdvancedSettings = true;
        private bool m_showUpdateProcedureSettings = true;
        private bool m_showStatistics = true;


        private void OnEnable()
        {
            m_showBasicSettings = EditorPrefs.GetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            m_showAssemblySettings = EditorPrefs.GetBool(ASSEMBLY_PANEL_KEY, m_showAssemblySettings);
            m_showHotUpdateAssemblies = EditorPrefs.GetBool(HOT_UPDATE_ASSEMBLIES_PANEL_KEY, m_showHotUpdateAssemblies);
            m_showAotMetaAssemblies = EditorPrefs.GetBool(AOT_META_ASSEMBLIES_PANEL_KEY, m_showAotMetaAssemblies);
            m_showUpdateSettings = EditorPrefs.GetBool(UPDATE_PANEL_KEY, m_showUpdateSettings);
            m_showResourceSettings = EditorPrefs.GetBool(RESOURCE_PANEL_KEY, m_showResourceSettings);
            m_showAdvancedSettings = EditorPrefs.GetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            m_showUpdateProcedureSettings = EditorPrefs.GetBool(UPDATE_PROCEDURE_PANEL_KEY, m_showUpdateProcedureSettings);
            m_showStatistics = EditorPrefs.GetBool(STATISTICS_PANEL_KEY, m_showStatistics);

            SyncFromHybridCLR();
            m_projectName = serializedObject.FindProperty("projectName");
            m_hotUpdateAssemblies = serializedObject.FindProperty("HotUpdateAssemblies");
            m_aotMetaAssemblies = serializedObject.FindProperty("AOTMetaAssemblies");
            m_logicMainDllName = serializedObject.FindProperty("LogicMainDllName");
            m_assemblyTextAssetExtension = serializedObject.FindProperty("AssemblyTextAssetExtension");
            m_assemblyTextAssetPath = serializedObject.FindProperty("AssemblyTextAssetPath");
            m_updateStyle = serializedObject.FindProperty("UpdateStyle");
            m_updateNotice = serializedObject.FindProperty("UpdateNotice");
            m_resDownloadPath = serializedObject.FindProperty("m_resDownloadPath");
            m_fallbackResDownloadPath = serializedObject.FindProperty("m_fallbackResDownloadPath");
            m_loadResWayWebGL = serializedObject.FindProperty("m_loadResWayWebGL");
            m_isAutoAssetCopyToBuildAddress = serializedObject.FindProperty("m_isAutoAssetCopyToBuildAddress");
            m_buildAddress = serializedObject.FindProperty("m_buildAddress");
            m_replaceAssetPathWithAddress = serializedObject.FindProperty("m_replaceAssetPathWithAddress");
            m_forceGenerateAtlas = serializedObject.FindProperty("m_forceGenerateAtlas");
            m_packageVersionMode = serializedObject.FindProperty("m_packageVersionMode");
            m_manualBuildVersion = serializedObject.FindProperty("m_manualBuildVersion");
            m_updateUIDefineConfigPath = serializedObject.FindProperty("updateUIDefineConfigPath");
            m_enableAddressable = serializedObject.FindProperty("m_enableAddressable");
            m_packageName = serializedObject.FindProperty("packageName");

            UpdateSettings updateSettings = (UpdateSettings)target;

            if (updateSettings != null)
            {
                HotUpdateAssembliesList = new List<string>(updateSettings.HotUpdateAssemblies);
                AotMetaAssembliesList = new List<string>(updateSettings.AOTMetaAssemblies);
            }
        }

        public override void OnInspectorGUI()
        {
            using var page = DGameEditorGUI.Page(true);
            var updateSettings = (UpdateSettings)target;
            DGameEditorGUI.Header("热更新设置", EditorApplication.isPlayingOrWillChangePlaymode
                ? "只读" : updateSettings.Enable ? "热更宏已启用" : "热更宏已关闭");

            EditorGUI.BeginChangeCheck();

            serializedObject.Update();
            EditorGUI.BeginDisabledGroup(EditorApplication.isPlayingOrWillChangePlaymode);
            {
                DrawSettingsFoldout(() => DrawBasicSettings(updateSettings), "基础设置", ref m_showBasicSettings,
                    m_logicMainDllName.stringValue);
                DrawSettingsFoldout(DrawAssemblySettings, "程序集设置", ref m_showAssemblySettings,
                    $"热更 {m_hotUpdateAssemblies.arraySize}  ·  AOT {m_aotMetaAssemblies.arraySize}");
                DrawSettingsFoldout(DrawUpdateSettings, "更新策略", ref m_showUpdateSettings,
                    GetUpdateSummary(m_updateStyle, m_updateNotice));
                DrawSettingsFoldout(DrawResourceSettings, "资源服务器", ref m_showResourceSettings,
                    GetServerSummary(m_resDownloadPath, m_fallbackResDownloadPath));
                DrawSettingsFoldout(DrawAdvancedSettings, "打包设置", ref m_showAdvancedSettings,
                    updateSettings.GetBuildPackageVersion());
                DrawSettingsFoldout(DrawUpdateProcedureSettings, "热更流程", ref m_showUpdateProcedureSettings,
                    m_packageName.stringValue);
                DrawSettingsFoldout(() => DrawConfigurationSummary(updateSettings, m_projectName.stringValue,
                    m_resDownloadPath, m_fallbackResDownloadPath), "配置统计", ref m_showStatistics);
            }
            EditorGUI.EndDisabledGroup();

            serializedObject.ApplyModifiedProperties();
            EditorGUI.BeginDisabledGroup(EditorApplication.isPlayingOrWillChangePlaymode);
            {
                // 底部操作按钮
                DrawActionButtons();
            }
            EditorGUI.EndDisabledGroup();

            if (EditorGUI.EndChangeCheck())
            {
                HandleSettingsChange(updateSettings);
            }

            if (GUI.changed)
            {
                SavePanelStates();
            }
        }

        private void DrawSettingsFoldout(Action draw, string title, ref bool open, string detail = null)
        {
            bool previous = open;
            DGameEditorGUI.Foldout(draw, title, ref open, detail);
            if (previous != open)
            {
                SavePanelStates();
            }
        }

        private void DrawBasicSettings(UpdateSettings updateSettings)
        {
            EditorGUILayout.PropertyField(m_projectName, new GUIContent("项目名称", "项目标识名称"));
            m_logicMainDllNameIndex =
                updateSettings.HotUpdateAssemblies.IndexOf(m_logicMainDllName.stringValue);

            if (m_logicMainDllNameIndex < 0 && updateSettings.HotUpdateAssemblies.Count > 0)
            {
                m_logicMainDllNameIndex = 0;
                m_logicMainDllName.stringValue = updateSettings.HotUpdateAssemblies[0];
            }

            if (updateSettings.HotUpdateAssemblies.Count > 0)
            {
                m_logicMainDllNameIndex = EditorGUILayout.Popup(
                    new GUIContent("主业务逻辑DLL", "游戏主要逻辑所在的DLL"),
                    m_logicMainDllNameIndex, updateSettings.HotUpdateAssemblies.ToArray());

                if (m_logicMainDllName.stringValue !=
                    updateSettings.HotUpdateAssemblies[m_logicMainDllNameIndex])
                {
                    m_logicMainDllName.stringValue =
                        updateSettings.HotUpdateAssemblies[m_logicMainDllNameIndex];
                }
            }
            else
            {
                DGameEditorGUI.Note("热更程序集列表为空，无法选择主逻辑 DLL。", MessageType.Warning);
            }
        }

        private void DrawAssemblySettings()
        {
            DrawArrayPropertyFoldout(m_hotUpdateAssemblies,
                "热更 DLL", "需要热更新的程序集文件", ref m_showHotUpdateAssemblies);
            DrawArrayPropertyFoldout(m_aotMetaAssemblies,
                "AOT 元数据 DLL", "AOT 泛型补充元数据程序集", ref m_showAotMetaAssemblies);

            EditorGUILayout.Space(4f);
            EditorGUILayout.PropertyField(m_assemblyTextAssetExtension,
                new GUIContent("DLL 打包后缀", "DLL 转换为 TextAsset 的后缀名"));
            EditorGUILayout.PropertyField(m_assemblyTextAssetPath,
                new GUIContent("DLL 资源目录", "DLL TextAsset 资源的存放路径"));
        }

        private static readonly GUIContent[] UpdateModes =
        {
            new GUIContent("强制更新", "完成更新后才能进入游戏"),
            new GUIContent("可选更新", "可以跳过更新进入游戏")
        };

        private void DrawUpdateSettings() => DrawUpdatePolicy(m_updateStyle, m_updateNotice);

        public static void DrawUpdatePolicy(SerializedProperty style, SerializedProperty notice)
        {
            // 完整的 InspectorName 在窄面板下会被下拉箭头截断。
            var rect = EditorGUILayout.GetControlRect();
            var label = new GUIContent("更新类型", "强制更新要求下载完成后进入游戏，可选更新允许跳过。");
            using (new EditorGUI.PropertyScope(rect, label, style))
            {
                int selected = EditorGUI.Popup(rect, label, style.enumValueIndex, UpdateModes);
                if (selected != style.enumValueIndex)
                    style.enumValueIndex = selected;
            }
            EditorGUILayout.PropertyField(notice, new GUIContent("更新提示", "是否显示更新提示对话框"));
        }

        private void DrawResourceSettings()
        {
            EditorGUILayout.PropertyField(m_resDownloadPath, new GUIContent("主地址", "资源下载主服务器地址"));
            EditorGUILayout.PropertyField(m_fallbackResDownloadPath, new GUIContent("备用地址", "主服务器不可用时的备用地址"));
            EditorGUILayout.PropertyField(m_loadResWayWebGL, new GUIContent("WebGL 加载方式", "WebGL 平台资源加载方式"));
            DrawServerWarning(m_resDownloadPath, m_fallbackResDownloadPath);
        }

        private void DrawAdvancedSettings()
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
            EditorGUILayout.PropertyField(m_packageVersionMode,
                new GUIContent("AB 版本模式", "自动使用时间戳或手动指定 YooAsset PackageVersion"));
            if ((PackageVersionMode)m_packageVersionMode.enumValueIndex == PackageVersionMode.Manual)
            {
                EditorGUILayout.PropertyField(m_manualBuildVersion,
                    new GUIContent("手动 AB 版本", "例如 1.1、1.2、1.2.3"));
                if (string.IsNullOrWhiteSpace(m_manualBuildVersion.stringValue))
                {
                    DGameEditorGUI.Note("手动版本为空，打包时会回退到自动时间戳。下载地址仍按手动版本拼接。",
                        MessageType.Warning);
                }
            }

            DrawBuildAddress(m_buildAddress);
            if (m_isAutoAssetCopyToBuildAddress.boolValue && string.IsNullOrWhiteSpace(m_buildAddress.stringValue))
            {
                DGameEditorGUI.Note("已启用自动复制，请填写内置资源路径。", MessageType.Warning);
            }
        }

        public static void DrawBuildAddress(SerializedProperty address)
        {
            var label = new GUIContent("内置资源路径", $"StreamingAssets 资源文件复制目标地址\n{address.stringValue}");
            if (EditorGUIUtility.currentViewWidth < 400f)
            {
                EditorGUILayout.LabelField(label);
                EditorGUILayout.PropertyField(address, GUIContent.none);
            }
            else
            {
                EditorGUILayout.PropertyField(address, label);
            }
        }

        private void DrawUpdateProcedureSettings()
        {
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
            DrawUpdateTextStatus(m_updateUIDefineConfigPath.stringValue);
        }

        private void DrawArrayPropertyFoldout(SerializedProperty property, string label, string tooltip, ref bool isOpen)
        {
            if (property == null)
            {
                return;
            }

            bool previousChanged = GUI.changed;
            bool open;
            using (new EditorGUI.IndentLevelScope())
            {
                open = EditorGUILayout.Foldout(isOpen, new GUIContent($"{label}  ({property.arraySize})", tooltip), true);
            }
            GUI.changed = previousChanged;
            if (open != isOpen)
            {
                isOpen = open;
                SavePanelStates();
            }

            if (open)
            {
                EditorGUILayout.PropertyField(property.FindPropertyRelative("Array.size"), new GUIContent("数量"));
                for (int i = 0; i < property.arraySize; i++)
                {
                    var element = property.GetArrayElementAtIndex(i);
                    using var row = new EditorGUILayout.HorizontalScope();
                    GUILayout.Label(new GUIContent($"{i + 1:00}", element.stringValue), DGameEditorGUI.MutedLabel,
                        GUILayout.Width(26), GUILayout.Height(EditorGUIUtility.singleLineHeight));
                    EditorGUILayout.PropertyField(element, GUIContent.none);
                }
            }
        }

        private void DrawActionButtons()
        {
            using var panel = DGameEditorGUI.Panel();
            using var row = EditorGUIUtility.currentViewWidth >= 460f ? new EditorGUILayout.HorizontalScope() : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("同步到HybridCLR", "强制同步程序集配置到HybridCLR"),
                        DGameEditorGUI.Button))
                {
                    ForceUpdateAssemblies();
                    Debug.Log("程序集配置已同步到HybridCLR");
                }

                if (GUILayout.Button(new GUIContent("从HybridCLR同步", "从HybridCLR设置同步程序集"),
                        DGameEditorGUI.Button))
                {
                    ForceUpdateAssemblies2();
                    Debug.Log("已从HybridCLR同步程序集配置");
                }
            }

            if (GUILayout.Button(new GUIContent("保存配置", "保存当前所有设置"), DGameEditorGUI.PrimaryButton))
            {
                UpdateSettingsInspector.ForceUpdateAssemblies();
                Debug.Log("热更新配置已保存");
            }
        }

        private List<string> GetBuildPackageNames()
        {
            List<string> packageNames = new List<string>();

            foreach (var package in AssetBundleCollectorSettingData.Setting.Packages)
            {
                packageNames.Add(package.PackageName);
            }
            return packageNames;
        }

        // 项目设置与 Inspector 共用状态摘要。只读取已有配置，不触发程序集同步或保存。
        public static string GetUpdateSummary(SerializedProperty style, SerializedProperty notice)
        {
            string policy = ((UpdateStyle)style.enumValueIndex) switch
            {
                UpdateStyle.Force => "强制",
                UpdateStyle.Optional => "可选",
                _ => "未知策略"
            };
            string prompt = ((UpdateNotice)notice.enumValueIndex) switch
            {
                UpdateNotice.Notice => "提示",
                UpdateNotice.NoNotice => "静默",
                _ => "未知提示"
            };
            return $"{policy}  ·  {prompt}";
        }

        public static string GetServerSummary(SerializedProperty primary, SerializedProperty fallback)
        {
            bool hasPrimary = !string.IsNullOrWhiteSpace(primary.stringValue);
            bool hasFallback = !string.IsNullOrWhiteSpace(fallback.stringValue);
            return hasPrimary ? (hasFallback ? "主备已填" : "仅主地址") : (hasFallback ? "仅备用地址" : "未配置");
        }

        public static void DrawServerWarning(SerializedProperty primary, SerializedProperty fallback)
        {
            if (string.IsNullOrWhiteSpace(primary.stringValue))
            {
                DGameEditorGUI.Note("主地址为空，请在远程下载资源前填写。", MessageType.Warning);
            }
            else if (primary.stringValue.Trim() == fallback.stringValue?.Trim())
            {
                DGameEditorGUI.Note("主地址与备用地址相同。", MessageType.Warning);
            }
        }

        public static void DrawUpdateTextStatus(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath))
            {
                DGameEditorGUI.Note("未配置更新文本路径。", MessageType.Warning);
                return;
            }

            string path = $"Resources/{configPath}.json";
            if (!System.IO.File.Exists($"{Application.dataPath}/{path}"))
            {
                DGameEditorGUI.Note("未找到更新文本文件，请核对 Resources 下的路径。", MessageType.Warning);
            }

            bool previousChanged = GUI.changed;
            DGameEditorGUI.KeyValue("文本文件", $"Assets/{path}", true);
            GUI.changed = previousChanged;
        }

        public static void DrawConfigurationSummary(UpdateSettings settings, string projectName,
            SerializedProperty primary, SerializedProperty fallback)
        {
            bool previousChanged = GUI.changed;
            DGameEditorGUI.Metrics(("热更 DLL", settings.HotUpdateAssemblies.Count.ToString()),
                ("AOT DLL", settings.AOTMetaAssemblies.Count.ToString()), ("服务器", GetServerSummary(primary, fallback)));
            DGameEditorGUI.KeyValue("项目名称", projectName);
            DGameEditorGUI.KeyValue("资源包", settings.PackageName, true);
            DGameEditorGUI.KeyValue("主逻辑 DLL", settings.LogicMainDllName, true);
            if (!settings.HotUpdateAssemblies.Contains(settings.LogicMainDllName))
            {
                DGameEditorGUI.Note("主逻辑 DLL 未列入热更程序集。", MessageType.Warning);
            }
            else if (!settings.EnableAddressable && !string.IsNullOrEmpty(settings.LogicMainDllName))
            {
                string directory = settings.AssemblyTextAssetPath;
                string file = settings.LogicMainDllName + settings.AssemblyTextAssetExtension;
                var invalid = System.IO.Path.GetInvalidPathChars();
                if (string.IsNullOrWhiteSpace(directory) || directory.IndexOfAny(invalid) >= 0 || file.IndexOfAny(invalid) >= 0)
                {
                    DGameEditorGUI.Note("请核对 DLL 目录、文件名和后缀。", MessageType.Warning);
                }
                else
                {
                    string location = System.IO.Path.Combine("Assets", directory, file);
                    DGameEditorGUI.KeyValue("DLL 加载路径", Utility.PathUtil.GetRegularPath(location), true);
                }
            }

            DrawAssemblyWarning("热更", settings.HotUpdateAssemblies);
            DrawAssemblyWarning("AOT", settings.AOTMetaAssemblies);
            GUI.changed = previousChanged;
        }

        private static void DrawAssemblyWarning(string group, List<string> names)
        {
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    DGameEditorGUI.Note($"{group} 列表第 {i + 1} 项需要填写完整的 .dll 文件名。", MessageType.Warning);
                    return;
                }

                int first = names.IndexOf(name);
                if (first != i)
                {
                    DGameEditorGUI.Note($"{group} 列表第 {first + 1} 项和第 {i + 1} 项重复使用了 {name}。",
                        MessageType.Warning);
                    return;
                }
            }
        }

        private void SavePanelStates()
        {
            EditorPrefs.SetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            EditorPrefs.SetBool(ASSEMBLY_PANEL_KEY, m_showAssemblySettings);
            EditorPrefs.SetBool(HOT_UPDATE_ASSEMBLIES_PANEL_KEY, m_showHotUpdateAssemblies);
            EditorPrefs.SetBool(AOT_META_ASSEMBLIES_PANEL_KEY, m_showAotMetaAssemblies);
            EditorPrefs.SetBool(UPDATE_PANEL_KEY, m_showUpdateSettings);
            EditorPrefs.SetBool(RESOURCE_PANEL_KEY, m_showResourceSettings);
            EditorPrefs.SetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            EditorPrefs.SetBool(UPDATE_PROCEDURE_PANEL_KEY, m_showUpdateProcedureSettings);
            EditorPrefs.SetBool(STATISTICS_PANEL_KEY, m_showStatistics);
        }

        // 名称编辑过程中可能还没有输入扩展名，不能对 -1 截取子串。
        private static string WithoutExtension(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        public static void HandleSettingsChange(UpdateSettings updateSettings)
        {
            EditorUtility.SetDirty(updateSettings);
            bool isHotChanged = !HotUpdateAssembliesList.SequenceEqual(updateSettings.HotUpdateAssemblies);
            bool isAOTChanged = !AotMetaAssembliesList.SequenceEqual(updateSettings.AOTMetaAssemblies);

            if (isHotChanged)
            {
                HotUpdateAssembliesList = new List<string>(updateSettings.HotUpdateAssemblies);
                SettingsUtil.HybridCLRSettings.hotUpdateAssemblies = updateSettings.HotUpdateAssemblies.ToArray();

                for (int i = 0; i < updateSettings.HotUpdateAssemblies.Count; i++)
                {
                    var assemblyName = updateSettings.HotUpdateAssemblies[i];

                    if (assemblyName.Length <= 0)
                    {
                        continue;
                    }
                    string assemblyNameWithoutExtension = WithoutExtension(assemblyName);
                    SettingsUtil.HybridCLRSettings.hotUpdateAssemblies[i] = assemblyNameWithoutExtension;
                }

                DLogger.Info("======== HybridCLR => 热更程序集发生变化 ========");
            }

            if (isAOTChanged)
            {
                AotMetaAssembliesList = new List<string>(updateSettings.AOTMetaAssemblies);
                DLogger.Info("======== DGame => AOT程序集发生变化 ========");
            }

            if (isHotChanged)
            {
                EditorUtility.SetDirty(SettingsUtil.HybridCLRSettings);
                HybridCLRSettings.Save();
            }
            AssetDatabase.SaveAssets();
        }

        public static void ForceUpdateAssemblies()
        {
            UpdateSettings updateSettings = null;
            string[] guids = AssetDatabase.FindAssets("t:UpdateSettings");

            if (guids.Length > 0)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                updateSettings = AssetDatabase.LoadAssetAtPath<UpdateSettings>(path);
            }

            if (updateSettings == null)
            {
                DLogger.Error("======== 没有找到 updateSettings SO 文件 ========");
                return;
            }

            HybridCLRSettings.instance.hotUpdateAssemblies = updateSettings.HotUpdateAssemblies.ToArray();

            for (int i = 0; i < updateSettings.HotUpdateAssemblies.Count; i++)
            {
                var assemblyName = updateSettings.HotUpdateAssemblies[i];
                if (assemblyName.Length <= 0)
                {
                    continue;
                }
                string assemblyNameWithoutExtension = WithoutExtension(assemblyName);
                HybridCLRSettings.instance.hotUpdateAssemblies[i] = assemblyNameWithoutExtension;
            }

            // HybridCLR 9 不再维护 AOT 补充清单，保留 DGame UpdateSettings 中的配置。
            DLogger.Info("======== HybridCLR => 热更程序集发生变化 ========");
            EditorUtility.SetDirty(HybridCLRSettings.instance);
            EditorUtility.SetDirty(updateSettings);
            HybridCLRSettings.Save();
            AssetDatabase.SaveAssets();
        }

        public static void ForceUpdateAssemblies2() => SyncFromHybridCLR(true);

        // 两个编辑入口共享快照。打开视图时只同步实际差异，显式同步仍按原流程保存。
        public static void SyncFromHybridCLR(bool force = false)
        {
            UpdateSettings updateSettings = null;
            string[] guids = AssetDatabase.FindAssets("t:UpdateSettings");

            if (guids.Length > 0)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[0]);
                updateSettings = AssetDatabase.LoadAssetAtPath<UpdateSettings>(path);
            }

            if (updateSettings == null)
            {
                DLogger.Error("======== 没有找到 updateSettings SO 文件 ========");
                return;
            }

            var names = HybridCLRSettings.instance.hotUpdateAssemblies.Select(name => name + ".dll").ToList();
            if (!force && names.SequenceEqual(updateSettings.HotUpdateAssemblies))
            {
                return;
            }
            updateSettings.HotUpdateAssemblies = names;
            DLogger.Info("======== 同步HybridCLR的热更程序集设置 ========");
            EditorUtility.SetDirty(updateSettings);
            AssetDatabase.SaveAssets();
        }
    }

    // [InitializeOnLoad]
    // public static class HybridCLRSettingsSyncUpdateSettings
    // {
    //     private static List<string> m_lastHotUpdateAssemblies;
    //     private static List<string> m_lastAOTAssemblies;
    //
    //     static HybridCLRSettingsSyncUpdateSettings()
    //     {
    //         m_lastHotUpdateAssemblies = new List<string>(HybridCLRSettings.Instance.hotUpdateAssemblies);
    //         m_lastAOTAssemblies = new List<string>(HybridCLRSettings.Instance.patchAOTAssemblies);
    //         EditorApplication.update += OnEditorUpdate;
    //     }
    //
    //     private static void OnEditorUpdate()
    //     {
    //         if (HybridCLRSettings.Instance == null)
    //         {
    //             return;
    //         }
    //
    //         if (!m_lastHotUpdateAssemblies.SequenceEqual(HybridCLRSettings.Instance.hotUpdateAssemblies)
    //             || !m_lastAOTAssemblies.SequenceEqual(HybridCLRSettings.Instance.patchAOTAssemblies))
    //         {
    //             UpdateSettingsInspector.ForceUpdateAssemblies2();
    //             m_lastHotUpdateAssemblies = new List<string>(HybridCLRSettings.Instance.hotUpdateAssemblies);
    //             m_lastAOTAssemblies = new List<string>(HybridCLRSettings.Instance.patchAOTAssemblies);
    //         }
    //     }
    // }
}
