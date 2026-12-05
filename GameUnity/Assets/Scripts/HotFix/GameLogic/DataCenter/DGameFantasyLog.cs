using DGame;
using Fantasy;

namespace GameLogic
{
    /// <summary>
    /// 把 Fantasy 框架内部的日志转给 DGame 的 DLogger，
    /// 这样框架的日志和项目日志走同一套开关：打包时 DLogger 的日志被裁掉，框架日志也一并不输出。
    /// </summary>
    public sealed class DGameFantasyLog : ILog
    {
        public void Initialize()
        {
        }

        public void Trace(string message) => DLogger.Log(message);

        public void Debug(string message) => DLogger.Log(message);

        public void Info(string message) => DLogger.Info(message);

        public void Warning(string message) => DLogger.Warning(message);

        public void Error(string message) => DLogger.Error(message);

        public void Trace(string sceneName, string message) => DLogger.Log($"[{sceneName}] {message}");

        public void Debug(string sceneName, string message) => DLogger.Log($"[{sceneName}] {message}");

        public void Info(string sceneName, string message) => DLogger.Info($"[{sceneName}] {message}");

        public void Warning(string sceneName, string message) => DLogger.Warning($"[{sceneName}] {message}");

        public void Error(string sceneName, string message) => DLogger.Error($"[{sceneName}] {message}");

        public void Trace(string message, params object[] args) => DLogger.Log(string.Format(message, args));

        public void Debug(string message, params object[] args) => DLogger.Log(string.Format(message, args));

        public void Info(string message, params object[] args) => DLogger.Info(string.Format(message, args));

        public void Warning(string message, params object[] args) => DLogger.Warning(string.Format(message, args));

        public void Error(string message, params object[] args) => DLogger.Error(string.Format(message, args));

        public void Trace(string sceneName, string message, params object[] args) => Trace(sceneName, string.Format(message, args));

        public void Debug(string sceneName, string message, params object[] args) => Debug(sceneName, string.Format(message, args));

        public void Info(string sceneName, string message, params object[] args) => Info(sceneName, string.Format(message, args));

        public void Warning(string sceneName, string message, params object[] args) => Warning(sceneName, string.Format(message, args));

        public void Error(string sceneName, string message, params object[] args) => Error(sceneName, string.Format(message, args));
    }
}
