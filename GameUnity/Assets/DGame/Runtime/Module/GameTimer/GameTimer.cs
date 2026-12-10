using System;

namespace DGame
{
    public delegate void TimerHandler(object[] args);

    /// <summary>
    /// 轻量级计时器值类型句柄（4 字节），避免堆分配与过期引用误删（ABA）问题。
    /// 句柄仅标识计时器 Id；查询计时器当前是否仍存活于模块中请使用 <see cref="IGameTimerModule.IsValid"/>。
    /// </summary>
    [Serializable]
    public readonly struct GameTimer : IEquatable<GameTimer>
    {
        /// <summary>
        /// 空句柄。
        /// </summary>
        public static readonly GameTimer None = default;

        /// <summary>
        /// 计时器唯一 Id（大于 0 为非空句柄）。
        /// </summary>
        public readonly int TimerID;

        internal GameTimer(int timerID)
        {
            TimerID = timerID;
        }

        /// <summary>
        /// 是否为非空句柄（不代表计时器尚未到期，查存活请调用 <see cref="IGameTimerModule.IsValid"/>）。
        /// </summary>
        public bool IsValid => TimerID > 0;

        /// <summary>
        /// 判断句柄是否为空。
        /// </summary>
        public static bool IsNull(GameTimer timer)
        {
            return timer.TimerID <= 0;
        }

        public bool Equals(GameTimer other)
        {
            return TimerID == other.TimerID;
        }

        public override bool Equals(object obj)
        {
            return obj is GameTimer other && Equals(other);
        }

        public override int GetHashCode()
        {
            return TimerID;
        }

        public static bool operator ==(GameTimer left, GameTimer right)
        {
            return left.TimerID == right.TimerID;
        }

        public static bool operator !=(GameTimer left, GameTimer right)
        {
            return left.TimerID != right.TimerID;
        }

        public override string ToString()
        {
            return TimerID > 0 ? $"GameTimer#{TimerID}" : "GameTimer.None";
        }
    }
}
