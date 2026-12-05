using Fantasy;
using Fantasy.Network;

namespace Hotfix;

/// <summary>
/// Session 相关的扩展方法。
/// </summary>
public static class SessionHelper
{
    /// <summary>
    /// 延迟一段时间后断开连接，用于回复完成后不需要保持的连接（例如鉴权）。
    /// </summary>
    /// <param name="session">目标会话。</param>
    /// <param="timeOut">延迟时间，单位毫秒。</param>
    public static void SetLifeTime(this Session session, int timeOut)
    {
        if (timeOut <= 0)
        {
            return;
        }

        session.Scene.TimerScheduler.OnceTimer(timeOut, () =>
        {
            if (!session.IsDisposed)
            {
                session.Dispose();
            }
        });
    }
}
