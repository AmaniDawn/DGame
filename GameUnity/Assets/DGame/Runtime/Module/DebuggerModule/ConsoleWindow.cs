using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DGame
{
    public partial class DebuggerDriver
    {
        [Serializable]
        public class ConsoleWindow : IDebuggerWindow
        {
            private readonly Queue<LogNode> m_logNodeQueue = new Queue<LogNode>();
            private readonly List<PrintLogNode> m_logNodes = new List<PrintLogNode>();

            private Vector2 m_logScrollPosition = Vector2.zero;
            private Vector2 m_stackTraceScrollPosition = Vector2.zero;
            private int m_infoCount = 0;
            private int m_warningCount = 0;
            private int m_errorCount = 0;
            private int m_fatalCount = 0;
            private LogNode m_selectedLogNode = null;
            private bool m_lastLockScroll = true;
            private bool m_lastInfoFilter = true;
            private bool m_lastWarningFilter = true;
            private bool m_lastErrorFilter = true;
            private bool m_lastFatalFilter = true;

            [SerializeField] private bool needPrintLog = false;
            [SerializeField] private bool lockScroll = true;
            [SerializeField] private int maxLine = 100;
            [SerializeField] private bool infoFilter = true;
            [SerializeField] private bool warningFilter = true;
            [SerializeField] private bool errorFilter = true;
            [SerializeField] private bool fatalFilter = true;
            [SerializeField] private Color infoColor = Color.white;
            [SerializeField] private Color warningColor = Color.yellow;
            [SerializeField] private Color errorColor = Color.red;
            [SerializeField] private Color fatalColor = new Color(0.7f, 0.2f, 0.2f);

            public bool LockScroll { get => lockScroll; set => lockScroll = value; }
            public int MaxLine { get => maxLine; set => maxLine = value; }
            public bool InfoFilter { get => infoFilter; set => infoFilter = value; }
            public bool WarningFilter { get => warningFilter; set => warningFilter = value; }
            public bool ErrorFilter { get => errorFilter; set => errorFilter = value; }
            public bool FatalFilter { get => fatalFilter; set => fatalFilter = value; }

            public int InfoCount => m_infoCount;
            public int WarningCount => m_warningCount;
            public int ErrorCount => m_errorCount;
            public int FatalCount => m_fatalCount;

            public Color InfoColor { get => infoColor; set => infoColor = value; }
            public Color WarningColor { get => warningColor; set => warningColor = value; }
            public Color ErrorColor { get => errorColor; set => errorColor = value; }
            public Color FatalColor { get => fatalColor; set => fatalColor = value; }

            private const float RowHeight = 32f;
            private readonly List<LogNode> m_visibleLogs = new List<LogNode>();
            private float m_copyUntil;
            private bool m_revealSelection;
            private readonly Queue<LogNode> m_snapshot = new Queue<LogNode>();
            private bool m_paused;
            private bool m_dirty = true;
            private int m_filterMask;
            private string m_query = string.Empty;
            private string m_lastQuery;
            private Queue<LogNode> DisplayedLogs => m_paused ? m_snapshot : m_logNodeQueue;

            public void Initialize(params object[] args)
            {
                Application.logMessageReceived += OnLogMessageReceive;
                lockScroll = m_lastLockScroll = Utility.PlayerPrefsUtil.GetBool(Constant.CONSOLE_WINDOW_LOCK_SCROLL, lockScroll);
                infoFilter = m_lastInfoFilter = Utility.PlayerPrefsUtil.GetBool(Constant.CONSOLE_WINDOW_INFO_FILTER, infoFilter);
                warningFilter = m_lastWarningFilter = Utility.PlayerPrefsUtil.GetBool(Constant.CONSOLE_WINDOW_WARNING_FILTER, warningFilter);
                fatalFilter = m_lastFatalFilter = Utility.PlayerPrefsUtil.GetBool(Constant.CONSOLE_WINDOW_FATAL_FILTER, fatalFilter);
                errorFilter = m_lastErrorFilter = Utility.PlayerPrefsUtil.GetBool(Constant.CONSOLE_WINDOW_ERROR_FILTER, errorFilter);
            }

            private void OnLogMessageReceive(string logMessage, string stacktrace, LogType type)
            {
                if (type == LogType.Assert)
                {
                    type = LogType.Error;
                }

                if (needPrintLog)
                {
                    PrintLogNode logNode = PrintLogNode.Create(type, logMessage, stacktrace);
                    m_logNodes.Add(logNode);
                }

                m_dirty |= !m_paused;
                m_logNodeQueue.Enqueue(LogNode.Create(type, logMessage, stacktrace));
                while (m_logNodeQueue.Count > maxLine)
                {
                    LogNode expired = m_logNodeQueue.Dequeue();
                    if (expired == m_selectedLogNode)
                    {
                        m_selectedLogNode = null;
                    }
                    MemoryObject.Release(expired);
                }
            }

            public void OnEnter()
            {
            }

            public void OnUpdate(float elapseSeconds, float realElapseSeconds)
            {
#if ENABLE_INPUT_SYSTEM
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (Instance != null && Instance.ShowFullWindow && keyboard != null)
                {
                    if (keyboard.f7Key.wasPressedThisFrame)
                    {
                        TogglePause();
                    }
                    if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame)
                    {
                        UpdateVisibleLogs();
                        int index = m_visibleLogs.IndexOf(m_selectedLogNode);
                        bool up = keyboard.upArrowKey.wasPressedThisFrame;
                        int next = index == -1 ? (up ? m_visibleLogs.Count - 1 : 0) : index + (up ? -1 : 1);
                        if (next >= 0 && next < m_visibleLogs.Count)
                        {
                            SelectLog(m_visibleLogs[next]);
                        }
                    }
                }
#endif
                if (m_lastLockScroll != lockScroll)
                {
                    m_lastLockScroll = lockScroll;
                    Utility.PlayerPrefsUtil.SetBool(Constant.CONSOLE_WINDOW_LOCK_SCROLL, m_lastLockScroll);
                }

                if (m_lastInfoFilter != infoFilter)
                {
                    m_lastInfoFilter = infoFilter;
                    Utility.PlayerPrefsUtil.SetBool(Constant.CONSOLE_WINDOW_INFO_FILTER, m_lastInfoFilter);
                }

                if (m_lastWarningFilter != warningFilter)
                {
                    m_lastWarningFilter = warningFilter;
                    Utility.PlayerPrefsUtil.SetBool(Constant.CONSOLE_WINDOW_WARNING_FILTER, m_lastWarningFilter);
                }

                if (m_lastErrorFilter != errorFilter)
                {
                    m_lastErrorFilter = errorFilter;
                    Utility.PlayerPrefsUtil.SetBool(Constant.CONSOLE_WINDOW_ERROR_FILTER, m_lastErrorFilter);
                }

                if (m_lastFatalFilter != fatalFilter)
                {
                    m_lastFatalFilter = fatalFilter;
                    Utility.PlayerPrefsUtil.SetBool(Constant.CONSOLE_WINDOW_FATAL_FILTER, m_lastFatalFilter);
                }
            }

            public void OnDraw()
            {
                RefreshCount(DisplayedLogs);
                DrawToolbar();
                GUILayout.Space(10);
                DrawLogList();

                if (m_selectedLogNode != null)
                {
                    GUILayout.Space(8);
                    DrawLogDetails(m_selectedLogNode);
                }
            }

            private void DrawToolbar()
            {
                Rect bar = GUILayoutUtility.GetRect(1, 64, GUILayout.ExpandWidth(true));
                Rect chip = new Rect(bar.x, bar.y, (bar.width - 92) / 4f, 28);
                DrawFilter(ref chip, ref infoFilter, "Info", m_infoCount, LogType.Log);
                DrawFilter(ref chip, ref warningFilter, "Warn", m_warningCount, LogType.Warning);
                DrawFilter(ref chip, ref errorFilter, "Error", m_errorCount, LogType.Error);
                DrawFilter(ref chip, ref fatalFilter, "Fatal", m_fatalCount, LogType.Exception);

                float actions = needPrintLog ? 256f : 198f;
                Rect search = new Rect(bar.x, bar.yMax - 28, bar.width - actions - 8, 28);
                GUI.SetNextControlName("DebuggerSearch");
                m_query = GUI.TextField(search, m_query, DebuggerStyles.SearchStyle);
                if (m_query.Length == 0 && GUI.GetNameOfFocusedControl() != "DebuggerSearch")
                {
                    GUI.Label(new Rect(search.x + 10, search.y, search.width - 12, 28), "Search logs", DebuggerStyles.LabelStyle);
                }
                else if (m_query.Length > 0 && GUI.Button(new Rect(search.xMax - 26, search.y, 26, 28), "×", DebuggerStyles.TabStyle))
                {
                    m_query = string.Empty;
                    GUI.FocusControl(null);
                }

                Rect action = new Rect(search.xMax + 8, search.y, 68, 28);
                if (GUI.Toggle(action, m_paused, m_paused ? "Resume" : "Pause", DebuggerStyles.ButtonStyle) != m_paused)
                {
                    TogglePause();
                }
                action.x += 74;
                action.width = 64;
                lockScroll = GUI.Toggle(action, lockScroll, "Follow", DebuggerStyles.ButtonStyle);
                action.x += 70;
                action.width = 54;
                if (needPrintLog)
                {
                    if (GUI.Button(action, "Save", DebuggerStyles.ButtonStyle))
                    {
                        SaveLogsToDevice();
                    }
                    action.x += 58;
                }
                if (GUI.Button(action, "Clear", DebuggerStyles.ButtonStyle))
                {
                    Clear();
                }

                UpdateVisibleLogs();
                Rect count = new Rect(bar.xMax - 70, bar.y, 70, 28);
                GUI.Label(count, $"{m_visibleLogs.Count} / {DisplayedLogs.Count}", DebuggerStyles.CenteredLabelStyle);
            }

            private void TogglePause()
            {
                if (m_paused)
                {
                    ReleaseSnapshot();
                }
                else
                {
                    // 只复制元数据，字符串共享。实时队列照常滚动，旧节点可安全回池。
                    foreach (LogNode node in m_logNodeQueue)
                    {
                        LogNode copy = node.Snapshot();
                        m_snapshot.Enqueue(copy);
                        if (node == m_selectedLogNode)
                        {
                            m_selectedLogNode = copy;
                        }
                    }
                }
                m_paused = !m_paused;
                m_dirty = true;
            }

            private void ReleaseSnapshot()
            {
                while (m_snapshot.Count > 0)
                {
                    MemoryObject.Release(m_snapshot.Dequeue());
                }
                m_selectedLogNode = null;
                m_visibleLogs.Clear();
            }

            private void UpdateVisibleLogs()
            {
                int mask = (infoFilter ? 1 : 0) | (warningFilter ? 2 : 0) | (errorFilter ? 4 : 0) | (fatalFilter ? 8 : 0);
                if (!m_dirty && mask == m_filterMask && m_lastQuery == m_query)
                {
                    return;
                }
                m_dirty = false;
                m_filterMask = mask;
                m_lastQuery = m_query;
                m_visibleLogs.Clear();
                foreach (LogNode node in DisplayedLogs)
                {
                    if (ShouldShowLog(node.LogType) && (m_query.Length == 0
                        || node.LogMessage?.IndexOf(m_query, StringComparison.OrdinalIgnoreCase) >= 0
                        || node.StackTrace?.IndexOf(m_query, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        m_visibleLogs.Add(node);
                    }
                }
                if (m_selectedLogNode != null && !m_visibleLogs.Contains(m_selectedLogNode))
                {
                    m_selectedLogNode = null;
                }
            }

            private void DrawFilter(ref Rect rect, ref bool enabled, string label, int count, LogType type)
            {
                enabled = GUI.Toggle(rect, enabled, GUIContent.none, GUIStyle.none);
                if (Event.current.type == EventType.Repaint)
                {
                    Color tint = enabled ? GetLogStringColor(type) : DebuggerStyles.TextSecondaryColor;
                    float alpha = rect.Contains(Event.current.mousePosition) ? 0.24f : 0.14f;
                    Color fill = enabled ? Color.Lerp(DebuggerStyles.BackgroundColor, tint, alpha) : DebuggerStyles.PanelColor;
                    DebuggerStyles.DrawRect(rect, fill, 6);
                    Rect dot = new Rect(rect.x + 9, rect.center.y - 3, 6, 6);
                    DebuggerStyles.DrawRect(dot, tint, 3);
                    if (!enabled)
                    {
                        DebuggerStyles.DrawRect(new Rect(dot.x + 1, dot.y + 1, 4, 4), fill, 2);
                    }
                    GUI.Label(new Rect(rect.x + 20, rect.y, rect.width - 22, rect.height),
                        DebuggerStyles.ColorBoldText($"{label}  {count}", tint), DebuggerStyles.RichLabelStyle);
                }
                rect.x += rect.width + 6;
            }

            private void SelectLog(LogNode node)
            {
                m_selectedLogNode = node;
                m_revealSelection = node != null;
                m_stackTraceScrollPosition = Vector2.zero;
                m_copyUntil = 0f;
            }

            private void DrawLogList()
            {
                Rect box = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                GUI.Box(box, GUIContent.none, DebuggerStyles.BoxStyle);
                bool showFrame = box.width >= 440;
                DrawLogRow(new Rect(box.x, box.y, box.width, RowHeight), null, showFrame);
                DebuggerStyles.DrawRect(new Rect(box.x, box.y + RowHeight - 1, box.width, 1), DebuggerStyles.BorderColor);

                Rect list = new Rect(box.x + 3, box.y + RowHeight, box.width - 6, box.height - RowHeight - 4);
                if (m_visibleLogs.Count == 0)
                {
                    string empty = DisplayedLogs.Count == 0 ? "No logs yet" : "No logs match these filters";
                    GUI.Label(list, empty, DebuggerStyles.CenteredLabelStyle);
                    return;
                }

                float contentHeight = RowHeight * m_visibleLogs.Count;
                float width = list.width - (contentHeight > list.height ? 14 : 0);
                if (m_revealSelection && m_selectedLogNode != null && Event.current.type == EventType.Repaint)
                {
                    m_revealSelection = false;
                    float top = m_visibleLogs.IndexOf(m_selectedLogNode) * RowHeight;
                    m_logScrollPosition.y = Mathf.Clamp(m_logScrollPosition.y, top + RowHeight - list.height, top);
                }
                else if (lockScroll && m_selectedLogNode == null)
                {
                    m_logScrollPosition.y = Mathf.Max(0, contentHeight - list.height);
                }

                m_logScrollPosition = GUI.BeginScrollView(list, m_logScrollPosition, new Rect(0, 0, width, contentHeight));
                int first = Mathf.Max(0, Mathf.FloorToInt(m_logScrollPosition.y / RowHeight));
                int end = Mathf.Min(m_visibleLogs.Count, Mathf.CeilToInt((m_logScrollPosition.y + list.height) / RowHeight));
                for (int i = first; i < end; i++)
                {
                    Rect row = new Rect(0, i * RowHeight, width, RowHeight);
                    LogNode node = m_visibleLogs[i];
                    if (GUI.Button(row, GUIContent.none, GUIStyle.none))
                    {
                        SelectLog(m_selectedLogNode == node ? null : node);
                    }

                    if (m_selectedLogNode == node)
                    {
                        DebuggerStyles.DrawRect(row, DebuggerStyles.SelectedColor, 4);
                        DebuggerStyles.DrawRect(new Rect(0, row.y + 4, 3, RowHeight - 8), DebuggerStyles.PrimaryColor, 1);
                    }
                    else if (row.Contains(Event.current.mousePosition))
                    {
                        DebuggerStyles.DrawRect(row, DebuggerStyles.HoverColor, 4);
                    }
                    else if (i % 2 == 1)
                    {
                        GUI.Box(row, GUIContent.none, DebuggerStyles.TableRowAltStyle);
                    }
                    DrawLogRow(row, node, showFrame);
                }
                GUI.EndScrollView();
            }

            private void DrawLogRow(Rect row, LogNode node, bool showFrame)
            {
                if (Event.current.type != EventType.Repaint)
                {
                    return;
                }

                bool header = node == null;
                float x = row.x + (header ? 13 : 10);
                Rect level = new Rect(x, row.center.y - 9, 49, 18);
                if (header)
                {
                    GUI.Label(level, "LEVEL", DebuggerStyles.CaptionStyle);
                }
                else
                {
                    Color color = GetLogStringColor(node.LogType);
                    DebuggerStyles.DrawRect(level, Color.Lerp(DebuggerStyles.PanelColor, color, 0.14f), 4);
                    Color previous = GUI.contentColor;
                    GUI.contentColor = color;
                    GUI.Label(level, LevelName(node.LogType), DebuggerStyles.BadgeStyle);
                    GUI.contentColor = previous;
                }

                Rect time = new Rect(x + 62, row.y, 86, row.height);
                GUIStyle meta = header ? DebuggerStyles.CaptionStyle : DebuggerStyles.LabelStyle;
                GUI.Label(time, header ? "TIME" : node.Timestamp, meta);
                float messageX = time.xMax;
                if (showFrame)
                {
                    GUI.Label(new Rect(messageX, row.y, 56, row.height), header ? "FRAME" : node.Frame, meta);
                    messageX += 62;
                }
                Rect message = new Rect(messageX, row.y, row.xMax - messageX - 8, row.height);
                GUI.Label(message, header ? "MESSAGE" : node.FitPreview(message.width, DebuggerStyles.MessageStyle),
                    header ? DebuggerStyles.CaptionStyle : DebuggerStyles.MessageStyle);
            }

            private static string LevelName(LogType type)
            {
                switch (type)
                {
                    case LogType.Warning: return "WARN";
                    case LogType.Error: return "ERROR";
                    case LogType.Exception: return "FATAL";
                    default: return "INFO";
                }
            }

            private bool ShouldShowLog(LogType logType)
            {
                switch (logType)
                {
                    case LogType.Error:
                        return errorFilter;
                    case LogType.Warning:
                        return warningFilter;
                    case LogType.Log:
                        return infoFilter;
                    case LogType.Exception:
                        return fatalFilter;
                    default:
                        return true;
                }
            }

            private void DrawLogDetails(LogNode node)
            {
                float height = Mathf.Clamp(Instance.m_drawRect.height * 0.32f, 100, 230);
                GUILayout.BeginVertical(DebuggerStyles.BoxStyle, GUILayout.Height(height));
                GUILayout.BeginHorizontal();
                GUILayout.Label(DebuggerStyles.ColorBoldText(LevelName(node.LogType), GetLogStringColor(node.LogType)),
                    DebuggerStyles.RichLabelStyle, GUILayout.Width(52), GUILayout.Height(30));
                GUILayout.Label($"{node.Timestamp}    Frame {node.Frame}", DebuggerStyles.LabelStyle, GUILayout.Height(30));
                string caption = Time.realtimeSinceStartup < m_copyUntil ? "Copied" : "Copy";
                if (GUILayout.Button(caption, DebuggerStyles.ButtonStyle, GUILayout.Width(64), GUILayout.Height(26)))
                {
                    CopyToClipboard($"{node.LogMessage}{Environment.NewLine}{Environment.NewLine}{node.StackTrace}");
                    m_copyUntil = Time.realtimeSinceStartup + 1.5f;
                }
                if (GUILayout.Button("×", DebuggerStyles.ButtonStyle, GUILayout.Width(28), GUILayout.Height(26)))
                {
                    SelectLog(null);
                }
                GUILayout.EndHorizontal();

                DebuggerStyles.DrawSeparator();
                m_stackTraceScrollPosition = GUILayout.BeginScrollView(m_stackTraceScrollPosition);
                GUILayout.Label(node.LogMessage, DebuggerStyles.RichLabelStyle);
                if (!string.IsNullOrEmpty(node.StackTrace))
                {
                    GUILayout.Space(6);
                    GUILayout.Label(node.StackTrace, DebuggerStyles.DetailsStyle);
                }
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
            }

            public void OnExit()
            {
            }

            public void OnDestroy()
            {
                Application.logMessageReceived -= OnLogMessageReceive;
                Clear();
            }

            private void Clear()
            {
                foreach (LogNode logNode in m_logNodeQueue)
                {
                    MemoryObject.Release(logNode);
                }
                m_logNodeQueue.Clear();
                ReleaseSnapshot();
                m_dirty = true;
                m_paused = false;
                ClearLogNodes();
            }

            public void RefreshCount() => RefreshCount(m_logNodeQueue);

            private void RefreshCount(Queue<LogNode> logs)
            {
                m_infoCount = 0;
                m_warningCount = 0;
                m_errorCount = 0;
                m_fatalCount = 0;
                foreach (LogNode logNode in logs)
                {
                    switch (logNode.LogType)
                    {
                        case LogType.Log:
                            m_infoCount++;
                            break;

                        case LogType.Warning:
                            m_warningCount++;
                            break;

                        case LogType.Error:
                            m_errorCount++;
                            break;

                        case LogType.Exception:
                            m_fatalCount++;
                            break;
                    }
                }
            }

            public void GetRecentLogs(List<LogNode> result)
            {
                if (result == null)
                {
                    DLogger.Error("result无效");
                    return;
                }
                result.Clear();

                foreach (var logNode in m_logNodeQueue)
                {
                    result.Add(logNode);
                }
            }

            public void GetRecentLogs(List<LogNode> results, int count)
            {
                if (results == null)
                {
                    DLogger.Error("result无效");
                    return;
                }

                if (count <= 0)
                {
                    DLogger.Error("数量无效");
                    return;
                }

                int position = m_logNodeQueue.Count - count;
                if (position < 0)
                {
                    position = 0;
                }

                int index = 0;
                results.Clear();
                foreach (LogNode logNode in m_logNodeQueue)
                {
                    if (index++ < position)
                    {
                        continue;
                    }

                    results.Add(logNode);
                }
            }

            // 主题色替换预设的默认值，Inspector 自定义颜色优先。
            internal Color32 GetLogStringColor(LogType logType)
            {
                switch (logType)
                {
                    case LogType.Log:
                        return infoColor == Color.white ? DebuggerStyles.SecondaryColor : infoColor;

                    case LogType.Warning:
                        return warningColor == Color.yellow ? DebuggerStyles.WarningColor : warningColor;

                    case LogType.Error:
                        return errorColor == Color.red ? DebuggerStyles.ErrorColor : errorColor;

                    case LogType.Exception:
                        return fatalColor == new Color(0.7f, 0.2f, 0.2f) ? DebuggerStyles.FatalColor : fatalColor;
                }

                return Color.white;
            }

            private void SaveLogsToDevice()
            {
                if (m_logNodes == null || m_logNodes.Count == 0)
                {
                    return;
                }
                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string filePath = Application.persistentDataPath + $"/game_logs_{timestamp}.txt";
                List<string> fileContentsList = new List<string>();
                DLogger.Info("Saving logs to " + filePath);
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
                for (int i = 0; i < m_logNodes.Count; i++)
                {
                    fileContentsList.Add(m_logNodes[i].LogType + "\n" + m_logNodes[i].LogMessage + "\n" + m_logNodes[i].StackTrace);
                }
                File.WriteAllLines(filePath, fileContentsList.ToArray());
                ClearLogNodes();
            }

            private void ClearLogNodes()
            {
                if (m_logNodes == null || m_logNodes.Count == 0)
                {
                    return;
                }

                foreach (var node in m_logNodes)
                {
                    MemoryObject.Release(node);
                }
                m_logNodes.Clear();
            }
        }
    }
}
