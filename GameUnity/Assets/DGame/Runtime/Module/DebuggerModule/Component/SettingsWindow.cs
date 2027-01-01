using UnityEngine;

namespace DGame
{
    public partial class DebuggerDriver
    {
        private class SettingsWindow : ScrollableDebuggerWindowBase
        {
            private DebuggerDriver m_debuggerDriver;
            private float m_lastIconX;
            private float m_lastIconY;
            private float m_lastWindowX;
            private float m_lastWindowY;
            private float m_lastWindowWidth;
            private float m_lastWindowHeight;
            private float m_lastWindowScale;

            // 预设的缩放选项
            private static readonly float[] ScalePresets = { 0.5f, 1.0f, 1.5f, 2.0f, 2.5f, 3.0f };
            private static readonly string[] ScaleLabels = { "0.5x", "1.0x", "1.5x", "2.0x", "2.5x", "3.0x" };

            public override void Initialize(params object[] args)
            {
                m_debuggerDriver = DebuggerDriver.Instance;

                if (m_debuggerDriver == null)
                {
                    DLogger.Fatal("[DGame] DebuggerDriver is null");
                    return;
                }

                m_lastIconX = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_ICON_X, DefaultIconRect.x);
                m_lastIconY = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_ICON_Y, DefaultIconRect.y);
                m_lastWindowX = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_X, DefaultWindowRect.x);
                m_lastWindowY = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_Y, DefaultWindowRect.y);
                m_lastWindowWidth = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_WIDTH, DefaultWindowRect.width);
                m_lastWindowHeight = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_HEIGHT, DefaultWindowRect.height);
                m_lastWindowScale = Utility.PlayerPrefsUtil.GetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_SCALE, DefaultWindowScale);
                m_debuggerDriver.IconRect = new Rect(m_lastIconX, m_lastIconY, DefaultIconRect.width, DefaultIconRect.height);
                m_debuggerDriver.WindowRect = new Rect(m_lastWindowX, m_lastWindowY, m_lastWindowWidth, m_lastWindowHeight);
                m_debuggerDriver.WindowScale = m_lastWindowScale;
            }

            public void SaveIconPosition()
            {
                if (Mathf.Abs(m_lastIconX - m_debuggerDriver.IconRect.x) > 0.01f)
                {
                    m_lastIconX = m_debuggerDriver.IconRect.x;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_ICON_X, m_lastIconX);
                }

                if (Mathf.Abs(m_lastIconY - m_debuggerDriver.IconRect.y) > 0.01f)
                {
                    m_lastIconY = m_debuggerDriver.IconRect.y;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_ICON_Y, m_lastIconY);
                }
            }

            public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
            {
                if (!m_debuggerDriver.m_iconPointerDown)
                {
                    SaveIconPosition();
                }

                if (Mathf.Abs(m_lastWindowX - m_debuggerDriver.WindowRect.x) > 0.01f)
                {
                    m_lastWindowX = m_debuggerDriver.WindowRect.x;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_X, m_lastWindowX);
                }

                if (Mathf.Abs(m_lastWindowY - m_debuggerDriver.WindowRect.y) > 0.01f)
                {
                    m_lastWindowY = m_debuggerDriver.WindowRect.y;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_Y, m_lastWindowY);
                }

                if (Mathf.Abs(m_lastWindowWidth - m_debuggerDriver.WindowRect.width) > 0.01f)
                {
                    m_lastWindowWidth = m_debuggerDriver.WindowRect.width;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_WIDTH, m_lastWindowWidth);
                }

                if (Mathf.Abs(m_lastWindowHeight - m_debuggerDriver.WindowRect.height) > 0.01f)
                {
                    m_lastWindowHeight = m_debuggerDriver.WindowRect.height;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_HEIGHT, m_lastWindowHeight);
                }

                if (Mathf.Abs(m_lastWindowScale - m_debuggerDriver.WindowScale) > 0.01f)
                {
                    m_lastWindowScale = m_debuggerDriver.WindowScale;
                    Utility.PlayerPrefsUtil.SetFloat(Constant.DEFAULT_DEBUGGER_WINDOW_WINDOW_SCALE, m_lastWindowScale);
                }
            }

            protected override void OnDrawScrollableWindow()
            {
                DrawSectionTitle("Window");
                BeginPanel();
                Rect window = m_debuggerDriver.WindowRect;
                float scale = m_debuggerDriver.WindowScale;
                DrawItem("Visible size", $"{m_debuggerDriver.m_drawRect.width:F0} x {m_debuggerDriver.m_drawRect.height:F0}");
                GUILayout.Space(6);
                window.width = DrawSlider("Width", window.width, MinWindowWidth, Mathf.Max(Screen.width, DefaultWindowRect.width), 5f);
                window.height = DrawSlider("Height", window.height, MinWindowHeight, Mathf.Max(Screen.height, DefaultWindowRect.height), 5f);
                m_debuggerDriver.WindowRect = window;
                m_debuggerDriver.WindowScale = DrawSlider("Scale", scale, 0.5f, 4f, 0.05f);
                EndPanel();

                DrawSectionTitle("Scale Presets");
                BeginPanel();
                GUILayout.BeginHorizontal();
                for (int i = 0; i < ScalePresets.Length; i++)
                {
                    bool selected = Mathf.Abs(m_debuggerDriver.WindowScale - ScalePresets[i]) < 0.01f;
                    if (GUILayout.Toggle(selected, ScaleLabels[i], DebuggerStyles.ButtonStyle, GUILayout.Height(DebuggerStyles.ButtonHeight)))
                    {
                        m_debuggerDriver.WindowScale = ScalePresets[i];
                    }
                }
                GUILayout.EndHorizontal();
                EndPanel();

                DrawSectionTitle("Reset");
                BeginPanel();
                GUILayout.BeginHorizontal();
                if (DrawButton("Reset Layout"))
                {
                    m_debuggerDriver.ResetWindowLayout();
                    SaveIconPosition();
                }
                if (DrawButton("Reset Scale Only"))
                {
                    m_debuggerDriver.WindowScale = DefaultWindowScale;
                }
                GUILayout.EndHorizontal();
                EndPanel();

#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Keyboard.current != null)
                {
                    DrawSectionTitle("Keyboard Shortcuts");
                    BeginPanel();
                    ResetRowIndex();
                    DrawItem("F7", "Pause or resume the console");
                    DrawItem("F8", "Expand or minimize");
                    DrawItem("F9", "Next tab");
                    DrawItem("F10", "Next group");
                    DrawItem("Up / Down", "Select a log entry");
                    EndPanel();
                }
#endif
            }

            private static float DrawSlider(string label, float value, float min, float max, float step)
            {
                Rect row = GUILayoutUtility.GetRect(1, 38, GUILayout.ExpandWidth(true));
                GUI.Label(new Rect(row.x + 6, row.y, 54, row.height), label, DebuggerStyles.LabelStyle);
                Rect minus = new Rect(row.x + 62, row.y + 5, 28, 28);
                Rect plus = new Rect(row.xMax - 86, row.y + 5, 28, 28);
                Rect slider = new Rect(minus.xMax + 12, row.center.y - 2, plus.x - minus.xMax - 24, 4);
                float next = GUI.HorizontalSlider(slider, value, min, max);
                if (GUI.RepeatButton(minus, "-", DebuggerStyles.ButtonStyle))
                {
                    next -= step;
                }
                if (GUI.RepeatButton(plus, "+", DebuggerStyles.ButtonStyle))
                {
                    next += step;
                }
                string display = step < 1f ? $"{value:F2}x" : $"{value:F0}";
                GUI.Label(new Rect(plus.xMax + 10, row.y, 48, row.height), display, DebuggerStyles.ValueStyle);
                return next == value ? value : Mathf.Clamp(next, min, max);
            }

            public override void OnExit()
            {
                Utility.PlayerPrefsUtil.Save();
                base.OnExit();
            }
        }
    }
}
