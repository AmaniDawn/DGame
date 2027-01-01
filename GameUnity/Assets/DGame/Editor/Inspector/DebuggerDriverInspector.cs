using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    [CustomEditor(typeof(DebuggerDriver))]
    internal sealed class DebuggerDriverInspector : Editor
    {
        private const string BASIC_PANEL_KEY = "DebuggerDriver.BasicPanelOpen";
        private const string WINDOW_PANEL_KEY = "DebuggerDriver.WindowPanelOpen";
        private const string MODULE_PANEL_KEY = "DebuggerDriver.ModulePanelOpen";
        private const string CONSOLE_WINDOW_PANEL_KEY = "DebuggerDriver.ConsoleWindowPanelOpen";
        private const string ADVANCED_PANEL_KEY = "DebuggerDriver.AdvancedPanelOpen";
        private const string OVERVIEW_PANEL_KEY = "DebuggerDriver.OverviewPanelOpen";

        private SerializedProperty m_reporterScrollerSkin;
        private SerializedProperty m_activeWindowType;
        private SerializedProperty m_showFullWindow;
        private SerializedProperty m_consoleWindow;

        // UI状态
        private readonly List<DebuggerDriver.LogNode> m_recentLogs = new List<DebuggerDriver.LogNode>();
        private int m_windowIndex;
        private bool m_showBasicSettings = true;
        private bool m_showWindowSettings = true;
        private bool m_showModuleSettings = true;
        private bool m_showConsoleWindowSettings = true;
        private bool m_showAdvancedSettings = true;
        private bool m_showOverview = true;

        // 使用 DebuggerDriver.Start 注册的完整路径，兼容界面上简写的 Settings 标签。
        private static readonly (string title, string path)[] s_windows =
        {
            ("控制台", "Console"),
            ("系统信息", "Information/System"),
            ("输入概览", "Information/Input/Summary"),
            ("场景信息", "Information/Other/Scene"),
            ("路径信息", "Information/Other/Path"),
            ("性能概览", "Profiler/Summary"),
            ("内存概览", "Profiler/Memory/Summary"),
            ("对象池", "Profiler/Object Pool"),
            ("游戏对象池", "Profiler/GameObject Pool"),
            ("引用池", "Profiler/Reference Pool"),
            ("窗口设置", "Other/Settings")
        };
        private static readonly string[] s_windowTitles = Array.ConvertAll(s_windows, item => item.title);

        // 调试窗口类型选项
        private static readonly string[] m_activeWindowTypeNames = new string[]
        {
            "始终开启",
            "仅开发版本开启",
            "仅编辑器开启",
            "始终关闭"
        };

        private (bool, bool, bool, bool, bool, bool) PanelStates =>
            (m_showBasicSettings, m_showWindowSettings, m_showModuleSettings, m_showConsoleWindowSettings,
                m_showAdvancedSettings, m_showOverview);

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var driver = (DebuggerDriver)target;
            bool running = Application.IsPlaying(driver) && DebuggerDriver.Instance == driver;
            int index = m_activeWindowType.enumValueIndex;
            string mode = index >= 0 && index < m_activeWindowTypeNames.Length ? m_activeWindowTypeNames[index] : "未知模式";

            var panels = PanelStates;
            using (DGameEditorGUI.Page(true))
            {
                string state = running ? (driver.isActiveAndEnabled ? "运行中" : "已停用") : mode;
                DGameEditorGUI.Header("运行时调试器", state);
                DGameEditorGUI.Foldout(() => DrawStatistics(driver, running), "调试概览", ref m_showOverview,
                    running ? mode : null);
                DGameEditorGUI.Foldout(DrawBasicSettings, "启动条件", ref m_showBasicSettings);
                DGameEditorGUI.Foldout(() => DrawWindowSettings(driver), "窗口布局", ref m_showWindowSettings);
                DGameEditorGUI.Foldout(DrawConsoleWindowSettings, "控制台日志", ref m_showConsoleWindowSettings);
                DGameEditorGUI.Foldout(() => DrawModuleSettings(driver, running), "调试模块", ref m_showModuleSettings);
                DGameEditorGUI.Foldout(DrawAdvancedSettings, "操作与快捷键", ref m_showAdvancedSettings);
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

        private void DrawStatistics(DebuggerDriver driver, bool running)
        {
            Rect icon = driver.IconRect;
            Rect window = driver.WindowRect;
            DGameEditorGUI.Metrics(("显示方式", m_showFullWindow.boolValue ? "完整窗口" : "悬浮图标"),
                ("缩放", $"{driver.WindowScale:0.##}×"), ("窗口尺寸", $"{window.width:0}×{window.height:0}"));
            DGameEditorGUI.KeyValue("图标 / 窗口", $"({icon.x:0}, {icon.y:0})  /  ({window.x:0}, {window.y:0})");
            if (running)
            {
                DrawLogCounts(driver);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("测试调试器", DGameEditorGUI.Button))
                {
                    if (running)
                    {
                        driver.ActiveWindow = true;
                        Debug.Log("调试器已激活");
                    }
                    else
                    {
                        Debug.Log("请在运行模式下选中当前游戏的调试器实例。");
                    }
                }

                if (GUILayout.Button("保存配置", DGameEditorGUI.PrimaryButton))
                {
                    serializedObject.ApplyModifiedProperties();
                    PlayerPrefs.Save();
                    Debug.Log("调试器配置已保存");
                }
            }
        }

        private void DrawLogCounts(DebuggerDriver driver)
        {
            // 读取实时队列，避免改动运行时控制台的暂停快照和筛选统计。
            driver.GetRecentLogs(m_recentLogs);
            int info = 0;
            int warnings = 0;
            int errors = 0;
            int exceptions = 0;
            foreach (var log in m_recentLogs)
            {
                switch (log.LogType)
                {
                    case LogType.Warning: warnings++; break;
                    case LogType.Assert:
                    case LogType.Error: errors++; break;
                    case LogType.Exception: exceptions++; break;
                    default: info++; break;
                }
            }
            m_recentLogs.Clear();

            DGameEditorGUI.Subheading("实时日志缓存");
            DGameEditorGUI.Metrics(("信息", info.ToString()), ("警告", warnings.ToString()),
                ("错误", errors.ToString()), ("异常", exceptions.ToString()));
        }

        private void DrawBasicSettings()
        {
            int selectedIndex = EditorGUILayout.Popup(
                new GUIContent("开启条件", GetActiveWindowTypeDescription(m_activeWindowType.enumValueIndex)),
                m_activeWindowType.enumValueIndex, m_activeWindowTypeNames);
            if (selectedIndex != m_activeWindowType.enumValueIndex)
            {
                m_activeWindowType.enumValueIndex = selectedIndex;
            }

            bool showFullWindow = EditorGUILayout.ToggleLeft(
                new GUIContent("默认展开完整窗口", "关闭时显示悬浮图标，轻点图标可展开。"), m_showFullWindow.boolValue);
            if (showFullWindow != m_showFullWindow.boolValue)
            {
                m_showFullWindow.boolValue = showFullWindow;
            }
        }

        private void DrawWindowSettings(DebuggerDriver driver)
        {
            Rect icon = driver.IconRect;
            Vector2 iconPosition = DrawPair("图标坐标", "X", "Y", icon.position);
            if (Mathf.Abs(iconPosition.x - icon.x) > 0.1f || Mathf.Abs(iconPosition.y - icon.y) > 0.1f)
            {
                driver.IconRect = new Rect(iconPosition, icon.size);
            }

            Rect window = driver.WindowRect;
            Vector2 position = DrawPair("窗口坐标", "X", "Y", window.position);
            Vector2 size = DrawPair("窗口尺寸", "宽", "高", window.size);
            if (Mathf.Abs(position.x - window.x) > 0.1f || Mathf.Abs(position.y - window.y) > 0.1f ||
                Mathf.Abs(size.x - window.width) > 0.1f || Mathf.Abs(size.y - window.height) > 0.1f)
            {
                driver.WindowRect = new Rect(position, size);
            }

            // 运行时设置页允许更大的倍率。仅在用户操作滑块时回写。
            EditorGUI.BeginChangeCheck();
            float windowScale = EditorGUILayout.Slider("窗口缩放", driver.WindowScale, 0.5f, 3f);
            if (EditorGUI.EndChangeCheck() && Mathf.Abs(windowScale - driver.WindowScale) > 0.01f)
            {
                driver.WindowScale = windowScale;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重置布局", DGameEditorGUI.Button))
                {
                    driver.ResetWindowLayout();
                    Debug.Log("调试器窗口布局已重置");
                }

                if (GUILayout.Button(new GUIContent("保存窗口位置", "保存已写入的窗口偏好设置"), DGameEditorGUI.Button))
                {
                    PlayerPrefs.Save();
                    Debug.Log("窗口位置已保存");
                }
            }
        }

        private static Vector2 DrawPair(string label, string first, string second, Vector2 value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                GUILayout.Label(first, DGameEditorGUI.MutedLabel, GUILayout.Width(14));
                float x = EditorGUILayout.FloatField(value.x, GUILayout.MinWidth(24));
                GUILayout.Label(second, DGameEditorGUI.MutedLabel, GUILayout.Width(14));
                float y = EditorGUILayout.FloatField(value.y, GUILayout.MinWidth(24));
                return new Vector2(x, y);
            }
        }

        private void DrawConsoleWindowSettings()
        {
            if (m_consoleWindow == null)
            {
                DGameEditorGUI.Note("找不到控制台序列化字段。", MessageType.Warning);
                return;
            }

            DrawPropertyChildren(m_consoleWindow);
        }

        private static void DrawPropertyChildren(SerializedProperty property)
        {
            using var iterator = property.Copy();
            using var endProperty = iterator.GetEndProperty();
            bool enterChildren = true;
            bool anyFilter = false;
            while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, endProperty))
            {
                enterChildren = false;
                switch (iterator.name)
                {
                    case "needPrintLog":
                        EditorGUILayout.PropertyField(iterator, new GUIContent("允许保存日志", "在 Console 中显示 Save，按时间戳导出日志。"));
                        if (iterator.boolValue)
                        {
                            DGameEditorGUI.KeyValue("保存目录", Application.persistentDataPath, true);
                        }
                        break;
                    case "lockScroll":
                        EditorGUILayout.PropertyField(iterator, new GUIContent("跟随最新日志", "对应控制台的 Follow 开关。"));
                        break;
                    case "maxLine":
                        EditorGUILayout.PropertyField(iterator, new GUIContent("缓存行数", "实时队列最多保留的日志条数。"));
                        if (iterator.intValue < 0)
                        {
                            DGameEditorGUI.Note("缓存行数不能为负，否则收到日志时会从空队列取值。", MessageType.Error);
                        }
                        else if (iterator.intValue == 0)
                        {
                            DGameEditorGUI.Note("缓存行数为 0，实时队列不会保留日志。", MessageType.Warning);
                        }
                        break;
                    case "infoFilter":
                    case "warningFilter":
                    case "errorFilter":
                    case "fatalFilter":
                        if (iterator.name == "infoFilter")
                        {
                            DGameEditorGUI.Subheading("显示级别与颜色");
                        }
                        DrawLogLevel(property, iterator);
                        anyFilter |= iterator.boolValue;
                        break;
                    case "infoColor":
                    case "warningColor":
                    case "errorColor":
                    case "fatalColor":
                        // 颜色和对应的筛选开关共用一行。
                        break;
                    default:
                        EditorGUILayout.PropertyField(iterator, true);
                        break;
                }
            }

            if (!anyFilter)
            {
                DGameEditorGUI.Note("所有级别都已隐藏，控制台列表将为空。", MessageType.Warning);
            }
        }

        private static void DrawLogLevel(SerializedProperty property, SerializedProperty filter)
        {
            string label = filter.name switch
            {
                "infoFilter" => "信息",
                "warningFilter" => "警告",
                "errorFilter" => "错误",
                _ => "异常"
            };
            using var color = property.FindPropertyRelative(filter.name.Replace("Filter", "Color"));
            Rect row = EditorGUILayout.GetControlRect();
            Rect toggle = row;
            toggle.width = Mathf.Min(row.width - 48f, EditorGUIUtility.labelWidth + 24f);
            EditorGUI.PropertyField(toggle, filter, new GUIContent(label, filter.displayName));
            row.xMin = toggle.xMax;
            EditorGUI.PropertyField(row, color, GUIContent.none);
        }

        private void DrawModuleSettings(DebuggerDriver driver, bool running)
        {
            using var labels = new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f
                ? 72f : EditorGUIUtility.labelWidth);
            EditorGUILayout.PropertyField(m_reporterScrollerSkin, new GUIContent("界面皮肤", "调试器 GUI 皮肤配置"));
            bool wasChanged = GUI.changed;
            m_windowIndex = EditorGUILayout.Popup(new GUIContent("常用窗口", "查看并复制注册路径，不切换运行中的窗口。"),
                m_windowIndex, s_windowTitles);
            GUI.changed = wasChanged;
            string path = s_windows[m_windowIndex].path;
            DGameEditorGUI.KeyValue("注册路径", path, true);
            if (running && GUILayout.Button("在游戏中打开所选窗口", DGameEditorGUI.Button))
            {
                var root = ModuleSystem.GetModule<IDebuggerModule>()?.DebuggerWindowRoot;
                if (root?.GetDebuggerWindow(path) == null)
                {
                    Debug.LogWarning($"调试窗口尚未注册  {path}");
                    return;
                }

                // 一次切换完整路径，避免在逐层选中父组时短暂进入其他子窗口。
                root.OnExit();
                var group = root;
                foreach (string name in path.Split('/'))
                {
                    group.SelectedIndex = Array.IndexOf(group.GetDebuggerWindowNames(), name);
                    group = group.SelectedWindow as IDebuggerWindowGroup;
                }
                driver.ActiveWindow = true;
                driver.ShowFullWindow = true;
                root.OnEnter();
            }
        }

        private static void DrawAdvancedSettings()
        {
            DGameEditorGUI.KeyValue("帧率采样", $"每 {DebuggerDriver.Constant.DEFAULT_DEBUGGER_WINDOW_FPS_UPDATE_INTERVAL} 秒更新");
            DGameEditorGUI.KeyValue("悬浮图标", "轻点展开，长按后拖动");
            DGameEditorGUI.KeyValue("完整窗口", "拖动标题栏移动窗口");
#if ENABLE_INPUT_SYSTEM
            DGameEditorGUI.KeyValue("F7 / F8", "暂停或恢复日志 / 展开或收起");
            DGameEditorGUI.KeyValue("F9 / F10", "切换主标签 / 切换子分组");
            DGameEditorGUI.KeyValue("上 / 下键", "选择上一条或下一条日志");
#endif
        }

        private void SavePanelStates()
        {
            EditorPrefs.SetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            EditorPrefs.SetBool(WINDOW_PANEL_KEY, m_showWindowSettings);
            EditorPrefs.SetBool(MODULE_PANEL_KEY, m_showModuleSettings);
            EditorPrefs.SetBool(CONSOLE_WINDOW_PANEL_KEY, m_showConsoleWindowSettings);
            EditorPrefs.SetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            EditorPrefs.SetBool(OVERVIEW_PANEL_KEY, m_showOverview);
        }

        private string GetActiveWindowTypeDescription(int index)
        {
            switch (index)
            {
                case 0: return "调试窗口始终开启，适合开发和测试阶段";
                case 1: return "在编辑器和开发版本中开启";
                case 2: return "仅在 Unity 编辑器中开启";
                case 3: return "调试窗口始终关闭，适合发布版本";
                default: return "未知开启模式";
            }
        }

        private void OnEnable()
        {
            m_showBasicSettings = EditorPrefs.GetBool(BASIC_PANEL_KEY, m_showBasicSettings);
            m_showWindowSettings = EditorPrefs.GetBool(WINDOW_PANEL_KEY, m_showWindowSettings);
            m_showModuleSettings = EditorPrefs.GetBool(MODULE_PANEL_KEY, m_showModuleSettings);
            m_showConsoleWindowSettings = EditorPrefs.GetBool(CONSOLE_WINDOW_PANEL_KEY, m_showConsoleWindowSettings);
            m_showAdvancedSettings = EditorPrefs.GetBool(ADVANCED_PANEL_KEY, m_showAdvancedSettings);
            m_showOverview = EditorPrefs.GetBool(OVERVIEW_PANEL_KEY, m_showOverview);

            m_reporterScrollerSkin = serializedObject.FindProperty("reporterScrollerSkin");
            m_activeWindowType = serializedObject.FindProperty("activeWindowType");
            m_showFullWindow = serializedObject.FindProperty("m_showFullWindow");
            m_consoleWindow = serializedObject.FindProperty("m_consoleWindow");
        }
    }
}
