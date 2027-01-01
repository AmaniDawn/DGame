using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    [CustomEditor(typeof(RootModule))]
    internal sealed class RootModuleInspector : DGameInspector
    {
        private const string NONE_OPTION_NAME = "<None>";
        private const string GLOBAL_HELPER_PANEL_KEY = "RootModule.GlobalHelperPanelOpen";
        private const string MEMORY_PANEL_KEY = "RootModule.MemoryPanelOpen";
        private const string PERFORMANCE_PANEL_KEY = "RootModule.PerformancePanelOpen";
        private const string SYSTEM_PANEL_KEY = "RootModule.SystemPanelOpen";
        private const string OVERVIEW_PANEL_KEY = "RootModule.OverviewPanelOpen";

        private static readonly float[] m_gameSpeedArr = new float[] { 0f, 0.01f, 0.1f, 0.25f, 0.5f, 1f, 1.5f, 2f, 4f, 8f };
        private static readonly string[] m_gameSpeedForDisplay = new string[] { "0x", "0.01x", "0.1x", "0.25x", "0.5x", "1x", "1.5x", "2x", "4x", "8x" };

        private static readonly ScreenOrientation[] m_screenOrientationArr = new ScreenOrientation[]
        {
            ScreenOrientation.Portrait,
            ScreenOrientation.PortraitUpsideDown,
            ScreenOrientation.LandscapeLeft,
            ScreenOrientation.LandscapeRight,
            ScreenOrientation.AutoRotation,
        };
        private static readonly string[] m_screenOrientationForDisplay = new string[]
        {
            "竖屏", "竖屏（倒置）", "横屏（左）", "横屏（右）", "自动旋转",
        };

        private SerializedProperty m_stringUtilHelperTypeName = null;
        private SerializedProperty m_logHelperTypeName = null;
        private SerializedProperty m_jsonHelperTypeName = null;
        private SerializedProperty m_gameSpeed = null;
        private SerializedProperty m_frameRate = null;
        private SerializedProperty m_runInBackground = null;
        private SerializedProperty m_neverSleep = null;
        private SerializedProperty m_screenOrientation = null;
        private SerializedProperty m_memoryStrictCheckType = null;
        private SerializedProperty m_editorLanguage = null;

        private string[] m_stringUtilHelperTypeNames = null;
        private int m_stringUtilHelperTypeNameIndex = 0;

        private string[] m_logHelperTypeNames = null;
        private int m_logHelperTypeNameIndex = 0;

        private string[] m_jsonHelperTypeNames = null;
        private int m_jsonHelperTypeNameIndex = 0;

        // UI状态
        private bool m_showGlobalHelperSetting = true;
        private bool m_showMemorySetting = true;
        private bool m_showPerformanceSetting = true;
        private bool m_showSystemSetting = true;
        private bool m_showOverview = true;

        private string[] m_memoryStrictCheckTypeNames = null;
        private int m_memoryStrictCheckTypeIndex = 0;

        private (bool, bool, bool, bool, bool) PanelStates =>
            (m_showGlobalHelperSetting, m_showMemorySetting, m_showPerformanceSetting, m_showSystemSetting, m_showOverview);

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            serializedObject.Update();
            RootModule rootModule = (RootModule)target;

            var panels = PanelStates;
            using (DGameEditorGUI.Page(true))
            {
                bool readOnly = EditorApplication.isPlayingOrWillChangePlaymode;
                int helpers = GetConfiguredHelperCount();
                DGameEditorGUI.Header("游戏根模块", readOnly ? "只读" : helpers == 3 ? "已配置" : "辅助器不全",
                    helpers < 3 ? MessageType.Warning : MessageType.None);

                if (Application.IsPlaying(rootModule))
                {
                    DrawRuntimeInfo(rootModule);
                }

                using (new EditorGUI.DisabledScope(readOnly))
                {
                    DGameEditorGUI.Foldout(() => DrawStatistics(helpers), "配置概览", ref m_showOverview);
                    DGameEditorGUI.Foldout(DrawGlobalHelperSettings, "全局辅助器", ref m_showGlobalHelperSetting,
                        helpers < 3 ? $"缺少 {3 - helpers} 项" : null);
                    DGameEditorGUI.Foldout(DrawMemoryPoolSettings, "内存池", ref m_showMemorySetting);
                    DGameEditorGUI.Foldout(() => DrawPerformanceSettings(rootModule), "帧率与速度",
                        ref m_showPerformanceSetting, m_frameRate.intValue > 0 ? $"每帧 {1000f / m_frameRate.intValue:0.##} ms" : null);
                    DGameEditorGUI.Foldout(() => DrawSystemSettings(rootModule), "系统设置", ref m_showSystemSetting);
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

        private static void DrawRuntimeInfo(RootModule rootModule)
        {
            using (DGameEditorGUI.Panel("运行状态"))
            {
                DGameEditorGUI.Metrics(("目标帧率", Application.targetFrameRate.ToString()),
                    ("实际倍率", $"{Time.timeScale:0.###}×"), ("严格检查", rootModule.EnableStrictCheck ? "开启" : "关闭"));
                DGameEditorGUI.KeyValue("当前屏幕", $"{Screen.width} × {Screen.height}  ·  {Screen.orientation}");
            }
        }

        private void DrawStatistics(int helpers)
        {
            DGameEditorGUI.Metrics(("目标帧率", $"{m_frameRate.intValue} FPS"),
                ("速度倍率", $"{m_gameSpeed.floatValue:0.###}×"), ("辅助器", $"{helpers} / 3"));
            DGameEditorGUI.KeyValue("系统", GetSystemStatusSummary());
            DGameEditorGUI.KeyValue("严格检查", GetMemorySettingStatusSummary());

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("刷新类型", DGameEditorGUI.Button))
                {
                    RefreshTypeNames();
                }

                if (GUILayout.Button("复制摘要", DGameEditorGUI.Button))
                {
                    EditorGUIUtility.systemCopyBuffer =
                        $"目标帧率 {m_frameRate.intValue} FPS  ·  速度 {m_gameSpeed.floatValue}×\n" +
                        $"系统 {GetSystemStatusSummary()}  ·  严格检查 {GetMemorySettingStatusSummary()}\n" +
                        $"字符串 {m_stringUtilHelperTypeName.stringValue}\n日志 {m_logHelperTypeName.stringValue}\n" +
                        $"JSON {m_jsonHelperTypeName.stringValue}";
                }

                if (GUILayout.Button("保存配置", DGameEditorGUI.PrimaryButton))
                {
                    serializedObject.ApplyModifiedProperties();
                    Debug.Log("根模块配置已保存");
                }
            }
        }

        private void DrawGlobalHelperSettings()
        {
            using var labels = new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f
                ? 58f : EditorGUIUtility.labelWidth);
            DrawHelperPopup(new GUIContent("字符串", "字符串处理工具"),
                ref m_stringUtilHelperTypeNameIndex, m_stringUtilHelperTypeNames, m_stringUtilHelperTypeName);
            DrawHelperPopup(new GUIContent("日志", "日志输出工具"),
                ref m_logHelperTypeNameIndex, m_logHelperTypeNames, m_logHelperTypeName);
            DrawHelperPopup(new GUIContent("JSON", "JSON 序列化工具"),
                ref m_jsonHelperTypeNameIndex, m_jsonHelperTypeNames, m_jsonHelperTypeName);
        }

        private void DrawMemoryPoolSettings()
        {
            m_memoryStrictCheckTypeIndex = m_memoryStrictCheckType.enumValueIndex;
            int selected = EditorGUILayout.Popup(new GUIContent("严格检查", "启用严格检查会增加对象回收时的开销。"),
                m_memoryStrictCheckTypeIndex, m_memoryStrictCheckTypeNames);
            if (selected != m_memoryStrictCheckTypeIndex)
            {
                m_memoryStrictCheckTypeIndex = selected;
                m_memoryStrictCheckType.enumValueIndex = selected <= 0 ? 0 : selected;
            }

            if ((MemoryStrictCheckType)m_memoryStrictCheckType.enumValueIndex == MemoryStrictCheckType.AlwaysEnable)
            {
                DGameEditorGUI.Note("发布版本也会执行严格检查，可能影响运行性能。", MessageType.Warning);
            }
        }

        private void DrawPerformanceSettings(RootModule rootModule)
        {
            int frameRate = EditorGUILayout.IntSlider(
                new GUIContent("目标帧率", GetFrameRateAdvice(m_frameRate.intValue)), m_frameRate.intValue, 1, 120);

            if (frameRate != m_frameRate.intValue)
            {
                if (EditorApplication.isPlaying)
                {
                    rootModule.FrameRate = frameRate;
                }
                else
                {
                    m_frameRate.intValue = frameRate;
                }
            }

            float gameSpeed = EditorGUILayout.Slider("速度倍率", m_gameSpeed.floatValue, 0f, 8f);
            gameSpeed = DrawGameSpeedQuickSettings(gameSpeed);

            if (Mathf.Abs(gameSpeed - m_gameSpeed.floatValue) > 0.001f)
            {
                if (EditorApplication.isPlaying)
                {
                    rootModule.GameSpeed = gameSpeed;
                }
                else
                {
                    m_gameSpeed.floatValue = gameSpeed;
                }
            }

            if (Mathf.Approximately(gameSpeed, 0f))
            {
                DGameEditorGUI.Note("倍率为 0，游戏时间将暂停。", MessageType.Warning);
            }
        }

        private void DrawSystemSettings(RootModule rootModule)
        {
            bool runInBackground = EditorGUILayout.ToggleLeft(
                new GUIContent("后台运行", "游戏窗口失去焦点时继续运行"),
                m_runInBackground.boolValue);

            if (runInBackground != m_runInBackground.boolValue)
            {
                if (EditorApplication.isPlaying)
                {
                    rootModule.RunInBackground = runInBackground;
                }
                else
                {
                    m_runInBackground.boolValue = runInBackground;
                }
            }

            bool neverSleep = EditorGUILayout.ToggleLeft(
                new GUIContent("从不休眠", "防止系统进入睡眠模式"),
                m_neverSleep.boolValue);

            if (neverSleep != m_neverSleep.boolValue)
            {
                if (EditorApplication.isPlaying)
                {
                    rootModule.NeverSleep = neverSleep;
                }
                else
                {
                    m_neverSleep.boolValue = neverSleep;
                }
            }

            int orientationIndex = GetScreenOrientationIndex((ScreenOrientation)m_screenOrientation.enumValueIndex);
            int newOrientationIndex = EditorGUILayout.Popup(
                new GUIContent("屏幕朝向", "配置的屏幕朝向。运行时的实际朝向可在概览中查看。"),
                orientationIndex, m_screenOrientationForDisplay);

            if (newOrientationIndex != orientationIndex)
            {
                ScreenOrientation screenOrientation = m_screenOrientationArr[newOrientationIndex];
                if (EditorApplication.isPlaying)
                {
                    rootModule.ScreenOrientation = screenOrientation;
                }
                else
                {
                    m_screenOrientation.enumValueIndex = (int)screenOrientation;
                }
            }
        }

        private void DrawHelperPopup(GUIContent label, ref int selectedIndex, string[] typeNames, SerializedProperty property)
        {
            if (typeNames == null || typeNames.Length <= 0 || property == null)
            {
                DGameEditorGUI.Note($"{label.text}辅助器类型列表未初始化。", MessageType.Warning);
                return;
            }

            selectedIndex = Math.Max(0, Array.IndexOf(typeNames, property.stringValue));
            label.tooltip += $"\n{typeNames[selectedIndex]}";
            int newSelectedIndex = EditorGUILayout.Popup(label, selectedIndex, typeNames);
            if (newSelectedIndex == selectedIndex)
            {
                return;
            }

            selectedIndex = newSelectedIndex;
            property.stringValue = selectedIndex <= 0 ? null : typeNames[selectedIndex];
        }

        private float DrawGameSpeedQuickSettings(float gameSpeed)
        {
            int selected = GetSelectedGameSpeed(gameSpeed);
            int columns = EditorGUIUtility.currentViewWidth < 300f ? 2 : 5;
            const float gap = 3f;
            for (int row = 0; row < m_gameSpeedForDisplay.Length; row += columns)
            {
                Rect rect = EditorGUILayout.GetControlRect(false, 24f);
                float width = (rect.width - (columns - 1) * gap) / columns;
                for (int column = 0; column < columns && row + column < m_gameSpeedForDisplay.Length; column++)
                {
                    int index = row + column;
                    var style = index == selected ? DGameEditorGUI.PrimaryButton : DGameEditorGUI.Button;
                    Rect button = new Rect(rect.x + column * (width + gap), rect.y, width, rect.height);
                    if (GUI.Button(button, m_gameSpeedForDisplay[index], style))
                    {
                        gameSpeed = GetGameSpeed(index);
                    }
                }
            }

            return gameSpeed;
        }

        private void SavePanelStates()
        {
            EditorPrefs.SetBool(GLOBAL_HELPER_PANEL_KEY, m_showGlobalHelperSetting);
            EditorPrefs.SetBool(MEMORY_PANEL_KEY, m_showMemorySetting);
            EditorPrefs.SetBool(PERFORMANCE_PANEL_KEY, m_showPerformanceSetting);
            EditorPrefs.SetBool(SYSTEM_PANEL_KEY, m_showSystemSetting);
            EditorPrefs.SetBool(OVERVIEW_PANEL_KEY, m_showOverview);
        }

        private int GetConfiguredHelperCount()
        {
            int count = 0;
            if (!string.IsNullOrEmpty(m_stringUtilHelperTypeName.stringValue)) count++;
            if (!string.IsNullOrEmpty(m_logHelperTypeName.stringValue)) count++;
            if (!string.IsNullOrEmpty(m_jsonHelperTypeName.stringValue)) count++;
            return count;
        }

        private string GetFrameRateAdvice(int frameRate)
        {
            if (frameRate <= 30) return "低帧率模式 - 适合性能要求低的设备";
            if (frameRate <= 60) return "标准帧率 - 适合大多数游戏";
            if (frameRate <= 90) return "高帧率模式 - 适合动作游戏";
            return "超高帧率 - 适合竞技游戏，消耗更多资源";
        }

        private string GetMemorySettingStatusSummary()
        {
            string tips1 = "未配置";
            switch ((MemoryStrictCheckType)m_memoryStrictCheckType.enumValueIndex)
            {
                case MemoryStrictCheckType.AlwaysEnable:
                    tips1 = "总是开启";
                    break;

                case MemoryStrictCheckType.OnlyEnableWhenDevelopment:
                    tips1 = "仅在开发模式启用";
                    break;

                case MemoryStrictCheckType.OnlyEnableInEditor:
                    tips1 = "仅在编辑器中启用";
                    break;

                case MemoryStrictCheckType.AlwaysDisable:
                    tips1 = "总是禁用";
                    break;
            }
            return tips1;
        }

        private string GetSystemStatusSummary()
        {
            int orientation = GetScreenOrientationIndex((ScreenOrientation)m_screenOrientation.enumValueIndex);
            var status = new List<string> { m_screenOrientationForDisplay[orientation] };
            if (m_runInBackground.boolValue) status.Add("后台运行");
            if (m_neverSleep.boolValue) status.Add("不休眠");

            return string.Join(" · ", status);
        }

        private int GetScreenOrientationIndex(ScreenOrientation screenOrientation)
        {
            for (int i = 0; i < m_screenOrientationArr.Length; i++)
            {
                if (m_screenOrientationArr[i] == screenOrientation)
                {
                    return i;
                }
            }
            // 兜底：字段值不在候选列表（如默认 Unknown）时，落到横屏（左）
            return 2;
        }

        private int GetSelectedGameSpeed(float gameSpeed)
        {
            for (int i = 0; i < m_gameSpeedArr.Length; i++)
            {
                if (Mathf.Approximately(gameSpeed, m_gameSpeedArr[i]))
                {
                    return i;
                }
            }
            return -1;
        }

        private float GetGameSpeed(int selectedGameSpeed)
        {
            if (selectedGameSpeed < 0)
            {
                return m_gameSpeedArr[0];
            }

            if (selectedGameSpeed >= m_gameSpeedArr.Length)
            {
                return m_gameSpeedArr[^1];
            }
            return m_gameSpeedArr[selectedGameSpeed];
        }

        protected override void OnCompileComplete()
        {
            base.OnCompileComplete();
            RefreshTypeNames();
        }

        private void OnEnable()
        {
            if (target == null || serializedObject == null || serializedObject.targetObject == null)
            {
                return;
            }

            m_showGlobalHelperSetting = EditorPrefs.GetBool(GLOBAL_HELPER_PANEL_KEY, m_showGlobalHelperSetting);
            m_showMemorySetting = EditorPrefs.GetBool(MEMORY_PANEL_KEY, m_showMemorySetting);
            m_showPerformanceSetting = EditorPrefs.GetBool(PERFORMANCE_PANEL_KEY, m_showPerformanceSetting);
            m_showSystemSetting = EditorPrefs.GetBool(SYSTEM_PANEL_KEY, m_showSystemSetting);
            m_showOverview = EditorPrefs.GetBool(OVERVIEW_PANEL_KEY, m_showOverview);

            m_stringUtilHelperTypeName = serializedObject?.FindProperty("stringUtilHelperTypeName");
            m_logHelperTypeName = serializedObject?.FindProperty("logHelperTypeName");
            m_jsonHelperTypeName = serializedObject?.FindProperty("jsonHelperTypeName");
            m_gameSpeed = serializedObject?.FindProperty("gameSpeed");
            m_frameRate = serializedObject?.FindProperty("frameRate");
            m_runInBackground = serializedObject?.FindProperty("runInBackground");
            m_neverSleep = serializedObject?.FindProperty("neverSleep");
            m_screenOrientation = serializedObject?.FindProperty("screenOrientation");
            m_memoryStrictCheckType = serializedObject?.FindProperty("m_memoryStrictCheckType");
            m_editorLanguage = serializedObject?.FindProperty("editorLanguage");
            RefreshTypeNames();
        }

        private void RefreshTypeNames()
        {
            List<string> textHelperTypeNames = new List<string>
            {
                NONE_OPTION_NAME
            };

            textHelperTypeNames.AddRange(TypeUtil.GetRuntimeTypeNames(typeof(Utility.StringUtil.IStringUtilHelper)));
            m_stringUtilHelperTypeNames = textHelperTypeNames.ToArray();
            m_stringUtilHelperTypeNameIndex = 0;
            if (!string.IsNullOrEmpty(m_stringUtilHelperTypeName.stringValue))
            {
                m_stringUtilHelperTypeNameIndex = textHelperTypeNames.IndexOf(m_stringUtilHelperTypeName.stringValue);
                if (m_stringUtilHelperTypeNameIndex <= 0)
                {
                    m_stringUtilHelperTypeNameIndex = 0;
                    m_stringUtilHelperTypeName.stringValue = null;
                }
            }

            List<string> logHelperTypeNames = new List<string>
            {
                NONE_OPTION_NAME
            };

            logHelperTypeNames.AddRange(TypeUtil.GetRuntimeTypeNames(typeof(DGameLog.ILogHelper)));
            m_logHelperTypeNames = logHelperTypeNames.ToArray();
            m_logHelperTypeNameIndex = 0;
            if (!string.IsNullOrEmpty(m_logHelperTypeName.stringValue))
            {
                m_logHelperTypeNameIndex = logHelperTypeNames.IndexOf(m_logHelperTypeName.stringValue);
                if (m_logHelperTypeNameIndex <= 0)
                {
                    m_logHelperTypeNameIndex = 0;
                    m_logHelperTypeName.stringValue = null;
                }
            }

            List<string> jsonHelperTypeNames = new List<string>
            {
                NONE_OPTION_NAME
            };

            jsonHelperTypeNames.AddRange(TypeUtil.GetRuntimeTypeNames(typeof(Utility.IJsonHelper)));
            m_jsonHelperTypeNames = jsonHelperTypeNames.ToArray();
            m_jsonHelperTypeNameIndex = 0;
            if (!string.IsNullOrEmpty(m_jsonHelperTypeName.stringValue))
            {
                m_jsonHelperTypeNameIndex = jsonHelperTypeNames.IndexOf(m_jsonHelperTypeName.stringValue);
                if (m_jsonHelperTypeNameIndex <= 0)
                {
                    m_jsonHelperTypeNameIndex = 0;
                    m_jsonHelperTypeName.stringValue = null;
                }
            }

            List<string> tempList = new List<string>();
            System.Type enumType = typeof(MemoryStrictCheckType);
            // Array enumValues = Enum.GetValues(typeof(MemoryStrictCheckType));
            string[] enumNames = Enum.GetNames(enumType);
            for (int i = 0; i < enumNames.Length; i++)
            {
                var enumName = enumNames[i];

                if (enumName == "AlwaysEnable")
                {
                    tempList.Add("总是启用");
                }
                else if (enumName == "OnlyEnableWhenDevelopment")
                {
                    tempList.Add("仅在开发模式启用");
                }
                else if (enumName == "OnlyEnableInEditor")
                {
                    tempList.Add("仅在编辑器中启用");
                }
                else if (enumName == "AlwaysDisable")
                {
                    tempList.Add("总是禁用");
                }
            }

            m_memoryStrictCheckTypeNames = tempList.ToArray();
            m_memoryStrictCheckTypeIndex = m_memoryStrictCheckType.enumValueIndex;
            if (m_memoryStrictCheckType.enumValueIndex <= 0)
            {
                m_memoryStrictCheckTypeIndex = m_memoryStrictCheckType.enumValueIndex  = 0;
            }

            serializedObject.ApplyModifiedProperties();
        }
    }
}
