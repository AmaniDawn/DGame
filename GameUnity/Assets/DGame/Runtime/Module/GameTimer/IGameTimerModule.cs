using System;

namespace DGame
{
    public interface IGameTimerModule
    {
        /// <summary>
        /// 当前活跃的计时器总数（含暂停中的计时器）。
        /// </summary>
        int ActiveCount { get; }

        /// <summary>
        /// 当前调度堆中待触发的计时器总数（暂停与取消会立即摘除）。
        /// </summary>
        int ScheduledCount { get; }

        /// <summary>
        /// 查询计时器句柄是否仍存活于模块中（未到期且未销毁）。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        bool IsValid(GameTimer timer);

        /// <summary>
        /// 暂停计时器。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        void Pause(GameTimer timer);

        /// <summary>
        /// 恢复计时器。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        void Resume(GameTimer timer);

        /// <summary>
        /// 计时器是否在运行中。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        bool IsRunning(GameTimer timer);

        /// <summary>
        /// 计时器距离下次触发的剩余时间（秒）。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        float GetTimerLeft(GameTimer timer);

        /// <summary>
        /// 重置计时器到初始间隔并恢复运行。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        void Restart(GameTimer timer);

        /// <summary>
        /// 重置计时器，可重新设置间隔、循环、时间缩放与回调。
        /// </summary>
        void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled, TimerHandler handler);

        /// <summary>
        /// 重置计时器，可重新设置间隔、循环、时间缩放与无参回调。
        /// </summary>
        void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled, Action handler);

        /// <summary>
        /// 重置计时器，可重新设置间隔、循环与时间缩放。
        /// </summary>
        void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled);

        /// <summary>
        /// 创建受时间缩放影响的指定次数循环计时器。
        /// </summary>
        GameTimer CreateLoopCountGameTimer(float interval, int loopCount, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建受时间缩放影响的指定次数循环计时器（无参回调）。
        /// </summary>
        GameTimer CreateLoopCountGameTimer(float interval, int loopCount, Action handler);

        /// <summary>
        /// 创建受时间缩放影响的指定次数循环计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateLoopCountGameTimer(float interval, int loopCount, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 创建不受时间缩放影响的指定次数循环计时器。
        /// </summary>
        GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建不受时间缩放影响的指定次数循环计时器（无参回调）。
        /// </summary>
        GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, Action handler);

        /// <summary>
        /// 创建不受时间缩放影响的指定次数循环计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 创建受时间缩放影响的无限循环计时器。
        /// </summary>
        GameTimer CreateLoopGameTimer(float interval, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建受时间缩放影响的无限循环计时器（无参回调）。
        /// </summary>
        GameTimer CreateLoopGameTimer(float interval, Action handler);

        /// <summary>
        /// 创建受时间缩放影响的无限循环计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateLoopGameTimer(float interval, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 创建受时间缩放影响的一次性计时器。
        /// </summary>
        GameTimer CreateOnceGameTimer(float interval, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建受时间缩放影响的一次性计时器（无参回调）。
        /// </summary>
        GameTimer CreateOnceGameTimer(float interval, Action handler);

        /// <summary>
        /// 创建受时间缩放影响的一次性计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateOnceGameTimer(float interval, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 创建不受时间缩放影响的无限循环计时器。
        /// </summary>
        GameTimer CreateUnscaledLoopGameTimer(float interval, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建不受时间缩放影响的无限循环计时器（无参回调）。
        /// </summary>
        GameTimer CreateUnscaledLoopGameTimer(float interval, Action handler);

        /// <summary>
        /// 创建不受时间缩放影响的无限循环计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateUnscaledLoopGameTimer(float interval, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 创建不受时间缩放影响的一次性计时器。
        /// </summary>
        GameTimer CreateUnscaledOnceGameTimer(float interval, TimerHandler handler, object[] args = null);

        /// <summary>
        /// 创建不受时间缩放影响的一次性计时器（无参回调）。
        /// </summary>
        GameTimer CreateUnscaledOnceGameTimer(float interval, Action handler);

        /// <summary>
        /// 创建不受时间缩放影响的一次性计时器（零闭包带参回调，推荐配合 static lambda 使用）。
        /// </summary>
        GameTimer CreateUnscaledOnceGameTimer(float interval, Action<object, long> handler, object state, long param = 0);

        /// <summary>
        /// 销毁指定计时器，立即从调度堆摘除。
        /// </summary>
        /// <param name="timer">计时器句柄。</param>
        void DestroyGameTimer(GameTimer timer);

        /// <summary>
        /// 销毁并回收全部计时器。
        /// </summary>
        void DestroyAllGameTimer();
    }
}
