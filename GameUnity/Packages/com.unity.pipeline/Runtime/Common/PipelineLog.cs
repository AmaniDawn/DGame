using UnityEngine;

namespace Unity.Pipeline
{
    /// <summary>
    /// Writes a Pipeline message, prefixed with <c>[Pipeline]</c>, to the Console and the log file
    /// without Unity's stack trace of the call site. For an unexpected exception, put the exception
    /// itself in the message, so its own stack is logged.
    /// </summary>
    internal static class PipelineLog
    {
        public static void Info(string message) => Write(LogType.Log, message);

        public static void Warning(string message) => Write(LogType.Warning, message);

        public static void Error(string message) => Write(LogType.Error, message);

        static void Write(LogType type, string message) =>
            Debug.LogFormat(type, LogOption.NoStacktrace, null, "[Pipeline] {0}", message);
    }
}
