using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using YooAsset.Editor;

namespace DGame
{
    [CustomEditor(typeof(ResourceModuleDriver))]
    internal sealed class ResourceModuleDriverInspector : DGameInspector
    {
        private const string BASIC_PANEL_KEY = "ResourceModuleDriver.BasicPanelOpen";
        private const string RESOURCE_POOL_PANEL_KEY = "ResourceModuleDriver.ResourcePoolPanelOpen";
        private const string DOWNLOAD_PANEL_KEY = "ResourceModuleDriver.DownloadPanelOpen";
        private const string ADVANCED_PANEL_KEY = "ResourceModuleDriver.AdvancedPanelOpen";
        private const string RUNTIME_INFO_PANEL_KEY = "ResourceModuleDriver.RuntimeInfoPanelOpen";
        private const string OVERVIEW_PANEL_KEY = "ResourceModuleDriver.OverviewPanelOpen";

        private static readonly string[] m_playModeNames = new string[]
        {
            "编辑器模拟",
            "单机离线",
            "联机运行",
            "WebGL"
        };

        private static readonly string[] m_encryptionNames = new string[]
        {
            "无加密",
            "文件偏移加密",
            "文件流加密",
        };

        private SerializedProperty m_playMode;
        private SerializedProperty m_encryptionType;
        private SerializedProperty m_updatableWhilePlaying;
        private SerializedProperty m_milliseconds;
        private SerializedProperty m_autoUnloadBundleWhenUnused;
        private SerializedProperty m_minUnloadUnusedAssetsInterval;
        private SerializedProperty m_maxUnloadUnusedAssetsInterval;
        private SerializedProperty m_useSystemUnloadUnusedAssets;
        private SerializedProperty m_assetAutoReleaseInterval;
        private SerializedProperty m_assetPoolCapacity;
        private SerializedProperty m_assetExpireTime;
        private SerializedProperty m_assetPoolPriority;
        private SerializedProperty m_failedTryAgain;
        private SerializedProperty m_packageName;
        private SerializedProperty m_downloadingMaxNum;
        private int m_encryptionNameIndex;
        private AssetBundleCollectorSetting m_collector;
        private string m_collectorIssue;

        // UI状态
        private bool m_showBasicSettings = true;
        private bool m_showResourcePoolSettings = true;
        private bool m_showDownloadSettings = true;
        private bool m_showAdvancedSettings = true;
        private bool m_showRuntimeInfo = true;
        private bool m_showOverview = true;

        private (bool, bool, bool, bool, bool, bool) PanelStates =>
            (m_showBasicSettings, m_showResourcePoolSettings, m_showDownloadSettings, m_showAdvancedSettings,
                m_showRuntimeInfo, m_showOverview);

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            serializedObject.Update();
            var t = (ResourceModuleDriver)target;

            var panels = PanelStates;
            using (DGameEditorGUI.Page(true))
            {
                bool readOnly = EditorApplication.isPlayingOrWillChangePlaymode;
                int mode = m_playMode.enumValueIndex;
                string modeName = mode >= 0 && mode < m_playModeNames.Length ? m_playModeNames[mode] : "未知模式";
                DGameEditorGUI.Header("资源模块", readOnly ? "只读" : "YooAsset");
                DGameEditorGUI.Foldout(() => DrawStatistics(t), "配置概览", ref m_showOverview, modeName);
                DrawRuntimeInfo(t);

                using (new EditorGUI.DisabledScope(readOnly))
                {
                    DGameEditorGUI.Foldout(() => DrawBasicSettings(t), "资源包设置", ref m_showBasicSettings);
                    DGameEditorGUI.Foldout(() => DrawResourcePoolSettings(t), "回收与对象池", ref m_showResourcePoolSettings);
                    DGameEditorGUI.Foldout(() => DrawDownloadSettings(t), "下载设置", ref m_showDownloadSettings,
                        $"并发 {m_downloadingMaxNum.intValue} · 重试 {m_failedTryAgain.intValue}");
                    DGameEditorGUI.Foldout(() => DrawAdvancedSettings(t), "异步加载", ref m_showAdvancedSettings);
                }
            }

            serializedObject.ApplyModifiedProperties();
            if (GUI.changed || panels != PanelStates)
            {
                SavePanelStates();
            }
        }

        public override bool RequiresConstantRepaint()
        {
            return EditorApplication.isPlaying;
        }

        private void DrawStatistics(ResourceModuleDriver t)
        {
            DGameEditorGUI.Metrics(("边玩边下", m_updatableWhilePlaying.boolValue ? "开启" : "关闭"),
                ("模块回收", m_useSystemUnloadUnusedAssets.boolValue ? "开启" : "关闭"),
                ("池容量", m_assetPoolCapacity.intValue.ToString()));
            DGameEditorGUI.KeyValue("资源包", m_packageName.stringValue, true);
            if ((int)t.PlayMode != m_playMode.intValue)
            {
                DGameEditorGUI.Note($"工具栏覆盖了运行模式，编辑器使用 {t.PlayMode}。", MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("刷新配置", DGameEditorGUI.Button))
                {
                    RefreshTypeNames();
                    RefreshEncryptionIndex();
                }

                if (GUILayout.Button("保存配置", DGameEditorGUI.PrimaryButton))
                {
                    serializedObject.ApplyModifiedProperties();
                    Debug.Log("资源模块配置已保存");
                }
            }
        }

        private void DrawRuntimeInfo(ResourceModuleDriver t)
        {
            if (EditorApplication.isPlaying && IsPrefabInHierarchy(t.gameObject))
            {
                DGameEditorGUI.Foldout(() =>
                {
                    DGameEditorGUI.KeyValue("实际模式", t.PlayMode.ToString());
                    DGameEditorGUI.KeyValue("回收计时",
                        $"{t.LastUnloadUnusedAssetsOperationElapsedSeconds:F2} / {t.MaxUnloadUnusedAssetsInterval:F2} 秒");
                    DGameEditorGUI.KeyValue("适用游戏版本",
                        string.IsNullOrEmpty(t.ApplicableGameVersion) ? "未提供" : t.ApplicableGameVersion);
                    if (!string.IsNullOrEmpty(t.PackageVersion))
                    {
                        DGameEditorGUI.KeyValue("资源包版本", t.PackageVersion, true);
                    }
                }, "运行状态", ref m_showRuntimeInfo);
            }
        }

        private void DrawBasicSettings(ResourceModuleDriver t)
        {
            if (EditorApplication.isPlaying && IsPrefabInHierarchy(t.gameObject))
            {
                EditorGUILayout.EnumPopup("当前模式", t.PlayMode);
                EditorGUILayout.EnumPopup("当前加密", t.EncryptionType);
            }
            else
            {
                int currentIndex = m_playMode.enumValueIndex;
                int selectedIndex = EditorGUILayout.Popup(new GUIContent("运行模式", GetPlayModeDescription(currentIndex)),
                    currentIndex, m_playModeNames);
                if (selectedIndex != currentIndex)
                {
                    m_playMode.enumValueIndex = selectedIndex;
                }

                RefreshEncryptionIndex();
                selectedIndex = EditorGUILayout.Popup("加密方式", m_encryptionNameIndex, m_encryptionNames);
                if (selectedIndex != m_encryptionNameIndex)
                {
                    m_encryptionNameIndex = selectedIndex;
                    m_encryptionType.enumValueIndex = selectedIndex;
                }
            }

            if (m_collector == null)
            {
                DGameEditorGUI.Note(m_collectorIssue ?? "资源收集配置已失效，请刷新配置。", MessageType.Warning);
                return;
            }

            string[] names = GetBuildPackageNames().ToArray();
            if (names.Length == 0)
            {
                DGameEditorGUI.Note("YooAsset 收集配置中没有资源包。", MessageType.Warning);
                return;
            }

            int packageIndex = Array.IndexOf(names, m_packageName.stringValue);
            int selected = EditorGUILayout.Popup("资源包名", packageIndex, names);
            if (selected >= 0 && selected < names.Length && selected != packageIndex)
            {
                m_packageName.stringValue = names[selected];
            }
            else if (packageIndex < 0)
            {
                DGameEditorGUI.Note("当前包名在收集配置中不存在，请从列表重新选择。", MessageType.Warning);
            }
        }

        private void DrawResourcePoolSettings(ResourceModuleDriver t)
        {
            bool useSystemUnloadUnusedAssets = EditorGUILayout.ToggleLeft(
                new GUIContent("使用资源模块自动回收", "按最小间隔检查失效引用，完整扫描时同步释放未使用的资源。"),
                m_useSystemUnloadUnusedAssets.boolValue);

            if (useSystemUnloadUnusedAssets != m_useSystemUnloadUnusedAssets.boolValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.UseSystemUnloadUnusedAssets = useSystemUnloadUnusedAssets;
                }
                else
                {
                    m_useSystemUnloadUnusedAssets.boolValue = useSystemUnloadUnusedAssets;
                }
            }

            if (useSystemUnloadUnusedAssets)
            {
                float minUnloadUnusedAssetsInterval = EditorGUILayout.Slider(
                    new GUIContent("最小间隔（秒）", "检查失效引用的最小间隔，设置为 0 时跳过检查。"),
                    m_minUnloadUnusedAssetsInterval.floatValue, 0f, 3600f);

                if (Mathf.Abs(minUnloadUnusedAssetsInterval - m_minUnloadUnusedAssetsInterval.floatValue) > 0.01f)
                {
                    if (EditorApplication.isPlaying)
                    {
                        t.MinUnloadUnusedAssetsInterval = minUnloadUnusedAssetsInterval;
                    }
                    else
                    {
                        m_minUnloadUnusedAssetsInterval.floatValue = minUnloadUnusedAssetsInterval;
                    }
                }

                float maxUnloadUnusedAssetsInterval = EditorGUILayout.Slider(
                    new GUIContent("最大间隔（秒）", "触发完整卸载扫描的间隔。"),
                    m_maxUnloadUnusedAssetsInterval.floatValue, 0f, 3600f);

                if (Mathf.Abs(maxUnloadUnusedAssetsInterval - m_maxUnloadUnusedAssetsInterval.floatValue) > 0.01f)
                {
                    if (EditorApplication.isPlaying)
                    {
                        t.MaxUnloadUnusedAssetsInterval = maxUnloadUnusedAssetsInterval;
                    }
                    else
                    {
                        m_maxUnloadUnusedAssetsInterval.floatValue = maxUnloadUnusedAssetsInterval;
                    }
                }
            }

            if (m_maxUnloadUnusedAssetsInterval.floatValue <= 0f)
            {
                DGameEditorGUI.Note("最大间隔小于或等于 0，上一轮全局扫描完成后会立即触发下一轮。", MessageType.Warning);
            }
            else if (useSystemUnloadUnusedAssets &&
                     m_minUnloadUnusedAssetsInterval.floatValue >= m_maxUnloadUnusedAssetsInterval.floatValue)
            {
                DGameEditorGUI.Note("最小间隔达到或超过最大间隔，将先触发完整扫描。", MessageType.Warning);
            }

            DGameEditorGUI.Subheading("资源对象池");
            float assetAutoReleaseInterval = EditorGUILayout.FloatField(
                new GUIContent("释放间隔（秒）", "资源对象池自动释放对象的时间间隔"),
                m_assetAutoReleaseInterval.floatValue);

            if (Mathf.Abs(assetAutoReleaseInterval - m_assetAutoReleaseInterval.floatValue) > 0.01f)
            {
                if (EditorApplication.isPlaying)
                {
                    t.AssetAutoReleaseInterval = assetAutoReleaseInterval;
                }
                else
                {
                    m_assetAutoReleaseInterval.floatValue = assetAutoReleaseInterval;
                }
            }

            int assetCapacity = EditorGUILayout.IntField(
                new GUIContent("对象池容量", "资源对象池的最大容量"),
                m_assetPoolCapacity.intValue);

            if (assetCapacity != m_assetPoolCapacity.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.AssetCapacity = assetCapacity;
                }
                else
                {
                    m_assetPoolCapacity.intValue = assetCapacity;
                }
            }

            float assetExpireTime = EditorGUILayout.FloatField(
                new GUIContent("过期时间（秒）", "资源在对象池中的过期时间"),
                m_assetExpireTime.floatValue);

            if (Mathf.Abs(assetExpireTime - m_assetExpireTime.floatValue) > 0.01f)
            {
                if (EditorApplication.isPlaying)
                {
                    t.AssetExpireTime = assetExpireTime;
                }
                else
                {
                    m_assetExpireTime.floatValue = assetExpireTime;
                }
            }

            int assetPoolPriority = EditorGUILayout.IntField(
                new GUIContent("对象池优先级", "资源对象池的优先级"),
                m_assetPoolPriority.intValue);

            if (assetPoolPriority != m_assetPoolPriority.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.AssetPriority = assetPoolPriority;
                }
                else
                {
                    m_assetPoolPriority.intValue = assetPoolPriority;
                }
            }

            if (assetCapacity < 0 || assetExpireTime < 0)
            {
                DGameEditorGUI.Note("对象池容量或过期时间为负，运行时无法应用。", MessageType.Error);
            }
        }

        private void DrawDownloadSettings(ResourceModuleDriver t)
        {
            bool updatableWhilePlaying = EditorGUILayout.ToggleLeft(
                new GUIContent("允许边玩边下", "游戏运行时允许下载资源"),
                m_updatableWhilePlaying.boolValue);

            if (updatableWhilePlaying != m_updatableWhilePlaying.boolValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.updatableWhilePlaying = updatableWhilePlaying;
                }
                else
                {
                    m_updatableWhilePlaying.boolValue = updatableWhilePlaying;
                }
            }

            int downloadingMaxNum = EditorGUILayout.IntSlider(
                new GUIContent("并发下载数", "同时进行的最大下载任务数"),
                m_downloadingMaxNum.intValue, 1, 48);

            if (downloadingMaxNum != m_downloadingMaxNum.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.DownloadingMaxNum = downloadingMaxNum;
                }
                else
                {
                    m_downloadingMaxNum.intValue = downloadingMaxNum;
                }
            }

            int failedTryAgain = EditorGUILayout.IntSlider(
                new GUIContent("失败重试次数", "下载失败时的重试次数"),
                m_failedTryAgain.intValue, 1, 48);

            if (failedTryAgain != m_failedTryAgain.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.FailedTryAgain = failedTryAgain;
                }
                else
                {
                    m_failedTryAgain.intValue = failedTryAgain;
                }
            }
        }

        private void DrawAdvancedSettings(ResourceModuleDriver t)
        {
            int milliseconds = EditorGUILayout.IntSlider(
                new GUIContent("每帧预算（ms）", "每帧异步处理资源操作的最大时间"),
                m_milliseconds.intValue, 1, 100);

            if (milliseconds != m_milliseconds.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.milliseconds = milliseconds;
                }
                else
                {
                    m_milliseconds.intValue = milliseconds;
                }
            }

            bool autoUnloadBundleWhenUnused = EditorGUILayout.ToggleLeft(
                new GUIContent("自动释放零引用资源包", "自动释放资源引用计数为0的资源包"),
                m_autoUnloadBundleWhenUnused.boolValue);

            if (autoUnloadBundleWhenUnused != m_autoUnloadBundleWhenUnused.boolValue)
            {
                if (EditorApplication.isPlaying)
                {
                    t.autoUnloadBundleWhenUnused = autoUnloadBundleWhenUnused;
                }
                else
                {
                    m_autoUnloadBundleWhenUnused.boolValue = autoUnloadBundleWhenUnused;
                }
            }
        }

        private void SavePanelStates()
        {
            EditorPrefs.SetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            EditorPrefs.SetBool(RESOURCE_POOL_PANEL_KEY, m_showResourcePoolSettings);
            EditorPrefs.SetBool(DOWNLOAD_PANEL_KEY, m_showDownloadSettings);
            EditorPrefs.SetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            EditorPrefs.SetBool(RUNTIME_INFO_PANEL_KEY, m_showRuntimeInfo);
            EditorPrefs.SetBool(OVERVIEW_PANEL_KEY, m_showOverview);
        }

        private string GetPlayModeDescription(int modeIndex)
        {
            switch (modeIndex)
            {
                case 0: return "EditorSimulateMode · 使用编辑器资源进行调试";
                case 1: return "OfflinePlayMode · 使用本地资源";
                case 2: return "HostPlayMode · 支持从远端更新资源";
                case 3: return "WebPlayMode · 用于 WebGL";
                default: return "未知运行模式";
            }
        }

        protected override void OnCompileComplete()
        {
            base.OnCompileComplete();
            RefreshTypeNames();
        }

        private List<string> GetBuildPackageNames()
        {
            List<string> packageNames = new List<string>();

            foreach (var package in m_collector.Packages)
            {
                if (package != null && !string.IsNullOrEmpty(package.PackageName))
                {
                    packageNames.Add(package.PackageName);
                }
            }
            return packageNames;
        }

        private void OnEnable()
        {
            m_showBasicSettings = EditorPrefs.GetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            m_showResourcePoolSettings = EditorPrefs.GetBool(RESOURCE_POOL_PANEL_KEY, m_showResourcePoolSettings);
            m_showDownloadSettings = EditorPrefs.GetBool(DOWNLOAD_PANEL_KEY, m_showDownloadSettings);
            m_showAdvancedSettings = EditorPrefs.GetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            m_showRuntimeInfo = EditorPrefs.GetBool(RUNTIME_INFO_PANEL_KEY, m_showRuntimeInfo);
            m_showOverview = EditorPrefs.GetBool(OVERVIEW_PANEL_KEY, m_showOverview);

            m_playMode = serializedObject.FindProperty("playMode");
            m_encryptionType = serializedObject.FindProperty("encryptionType");
            m_updatableWhilePlaying = serializedObject.FindProperty("updatableWhilePlaying");
            m_milliseconds = serializedObject.FindProperty("milliseconds");
            m_autoUnloadBundleWhenUnused = serializedObject.FindProperty("autoUnloadBundleWhenUnused");
            m_minUnloadUnusedAssetsInterval = serializedObject.FindProperty("minUnloadUnusedAssetsInterval");
            m_maxUnloadUnusedAssetsInterval = serializedObject.FindProperty("maxUnloadUnusedAssetsInterval");
            m_useSystemUnloadUnusedAssets = serializedObject.FindProperty("useSystemUnloadUnusedAssets");
            m_assetAutoReleaseInterval = serializedObject.FindProperty("assetAutoReleaseInterval");
            m_assetPoolCapacity = serializedObject.FindProperty("assetPoolCapacity");
            m_assetExpireTime = serializedObject.FindProperty("assetExpireTime");
            m_assetPoolPriority = serializedObject.FindProperty("assetPoolPriority");
            m_failedTryAgain = serializedObject.FindProperty("failedTryAgain");
            m_packageName = serializedObject.FindProperty("packageName");
            m_downloadingMaxNum = serializedObject.FindProperty("downloadingMaxNum");

            RefreshEncryptionIndex();
            RefreshTypeNames();
        }

        private void RefreshTypeNames()
        {
            serializedObject.ApplyModifiedProperties();

            // YooAsset 的 Setting 在配置缺失时会新建资产。Inspector 仅查找和读取已有配置。
            string[] guids = AssetDatabase.FindAssets($"t:{nameof(AssetBundleCollectorSetting)}");
            m_collector = guids.Length == 1
                ? AssetDatabase.LoadAssetAtPath<AssetBundleCollectorSetting>(AssetDatabase.GUIDToAssetPath(guids[0]))
                : null;
            m_collectorIssue = guids.Length switch
            {
                0 => "找不到 YooAsset 收集配置，请检查后刷新配置。",
                1 => null,
                _ => $"发现 {guids.Length} 份 YooAsset 收集配置，请确认唯一配置后刷新。"
            };
        }

        private void RefreshEncryptionIndex()
        {
            m_encryptionNameIndex = m_encryptionType.enumValueIndex > 0 ? m_encryptionType.enumValueIndex : 0;
        }
    }
}
