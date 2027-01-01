using System;
using System.Text.RegularExpressions;
using UnityEngine;

namespace DGame
{
    public sealed partial class DebuggerDriver
    {
        public sealed class LogNode : MemoryObject
        {
            private DateTime m_logTime = default(DateTime);
            private int m_logFrameCount;
            private LogType m_logType = LogType.Error;
            private string m_logMessage;
            private string m_stackTrace;

            public DateTime LogTime => m_logTime;
            public int LogFrameCount => m_logFrameCount;
            public LogType LogType => m_logType;
            public string LogMessage => m_logMessage;
            public string StackTrace => m_stackTrace;

            private static readonly char[] s_lineBreaks = { '\r', '\n' };
            private string m_preview;
            private string m_fittedPreview;
            private float m_previewWidth;
            private string m_timestamp;
            private string m_frame;

            internal string Timestamp => m_timestamp ??= m_logTime.ToString("HH:mm:ss.fff");
            internal string Frame => m_frame ??= m_logFrameCount.ToString();
            internal string Preview => m_preview ??= GetPreview();

            // 仅清理预览里的 Unity 富文本和重复的 DLogger 级别前缀，保留泛型和原始消息。
            private string GetPreview()
            {
                string text = m_logMessage ?? string.Empty;
                int end = text.IndexOfAny(s_lineBreaks);
                int length = Math.Min(end < 0 ? text.Length : end, 500);
                string line = text.Substring(0, length);
                if (line.Contains("<"))
                {
                    line = Regex.Replace(line, @"</?(?:color|size|b|i)(?:=[^>]+)?>", string.Empty, RegexOptions.IgnoreCase);
                }
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    line = Regex.Replace(line, @"^\[(?:INFO|WARNING|ERROR|EXCEPTION)\] ►\s*- ", string.Empty);
                }
                if (m_logType == LogType.Exception && line.StartsWith("Exception: ", StringComparison.Ordinal))
                {
                    line = line.Substring("Exception: ".Length);
                }
                if (line.StartsWith("====", StringComparison.Ordinal) && line.Trim('=').Length > 0)
                {
                    line = line.Trim('=').Trim();
                }
                return length < text.Length ? line + "..." : line;
            }

            internal string FitPreview(float width, GUIStyle style)
            {
                if (m_fittedPreview != null && m_previewWidth == width)
                {
                    return m_fittedPreview;
                }

                m_previewWidth = width;
                m_fittedPreview = Preview;
                var content = new GUIContent(Preview);
                Vector2 size = style.CalcSize(content);
                if (size.x > width)
                {
                    int end = style.GetCursorStringIndex(new Rect(Vector2.zero, size), content,
                        new Vector2(width - 18f, size.y * 0.5f));
                    if (end > 0 && char.IsHighSurrogate(Preview[end - 1]))
                    {
                        end--;
                    }
                    m_fittedPreview = Preview.Substring(0, end) + "...";
                }
                return m_fittedPreview;
            }

            internal LogNode Snapshot()
            {
                var copy = Spawn<LogNode>();
                copy.m_logTime = m_logTime;
                copy.m_logFrameCount = m_logFrameCount;
                copy.m_logType = m_logType;
                copy.m_logMessage = m_logMessage;
                copy.m_stackTrace = m_stackTrace;
                return copy;
            }

            public static LogNode Create(LogType logType, string logMessage, string stackTrace)
            {
                LogNode logNode = MemoryObject.Spawn<LogNode>();
                logNode.m_logTime = DateTime.Now;
                logNode.m_logFrameCount = GameTime.FrameCount;
                logNode.m_logType = logType;
                logNode.m_logMessage = logMessage;
                logNode.m_stackTrace = stackTrace;
                return logNode;
            }

            public override void OnRelease()
            {
                m_preview = m_fittedPreview = m_timestamp = m_frame = null;
                m_logTime = default(DateTime);
                m_logFrameCount = 0;
                m_logType = LogType.Error;
                m_logMessage = null;
                m_stackTrace = null;
            }
        }

        public sealed class PrintLogNode : MemoryObject
        {
            private DateTime m_logTime;
            private int m_logFrameCount;
            private LogType m_logType;
            private string m_logMessage;
            private string m_stackTrace;

            public DateTime LogTime => m_logTime;
            public int LogFrameCount => m_logFrameCount;
            public LogType LogType => m_logType;
            public string LogMessage => m_logMessage;
            public string StackTrace => m_stackTrace;

            public static PrintLogNode Create(LogType logType, string logMessage, string stackTrace)
            {
                var node = MemoryObject.Spawn<PrintLogNode>();
                node.m_logTime = DateTime.Now;
                node.m_logFrameCount = GameTime.FrameCount;
                node.m_logType = logType;
                node.m_logMessage = logMessage;
                node.m_stackTrace = stackTrace;
                return node;
            }

            public override void OnRelease()
            {
                m_logTime = default;
                m_logFrameCount = 0;
                m_logType = LogType.Error;
                m_logMessage = string.Empty;
                m_stackTrace = string.Empty;
            }
        }
    }
}
