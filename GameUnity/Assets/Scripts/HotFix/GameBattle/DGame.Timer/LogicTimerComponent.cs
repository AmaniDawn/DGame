using System;
using System.Collections.Generic;
using GameBattle.FixedPoint;

namespace GameBattle
{
    /// <summary>
    /// 基于定点数与逻辑帧的确定性计时器组件，建议挂载在战斗 <see cref="Scene"/> 上。
    /// 自身不累加时间与帧号：由 <see cref="Tick"/> 接收外部传入的逻辑时间与逻辑帧号（通常为 <see cref="Scene.LogicTime"/> 与 <see cref="Scene.LogicFrame"/>），只负责比较与触发。
    /// 支持按时间（秒）的一次性延时与周期重复、按帧数的一次性延时与周期重复、下一帧调度、逐帧回调、单计时器暂停/恢复、动态改间隔、取消、重置、剩余量查询以及宿主 <see cref="IEntity"/> 自动失效保护。
    /// 取消、暂停和重置都会立即从调度堆中摘除对应条目，不保留墓碑。
    /// </summary>
    public sealed class LogicTimerComponent : Entity
    {
        private enum TimerKind : byte
        {
            Time,
            Frame,
            EveryFrame
        }

        private readonly struct TimeHeapEntry
        {
            /// <summary>对应的计时器节点。</summary>
            public readonly TimerNode Node;

            /// <summary>入堆时的版本号，用于过滤已暂停或已重置的旧条目。</summary>
            public readonly int Version;

            /// <summary>目标触发逻辑时间（秒）。</summary>
            public readonly FixedPoint64 TriggerTime;

            /// <summary>初始化一条时间最小堆调度记录。</summary>
            public TimeHeapEntry(TimerNode node, int version, FixedPoint64 triggerTime)
            {
                Node = node;
                Version = version;
                TriggerTime = triggerTime;
            }
        }

        private readonly struct FrameHeapEntry
        {
            /// <summary>对应的计时器节点。</summary>
            public readonly TimerNode Node;

            /// <summary>入堆时的版本号，用于过滤已暂停或已重置的旧条目。</summary>
            public readonly int Version;

            /// <summary>目标触发逻辑帧号。</summary>
            public readonly long TriggerFrame;

            /// <summary>初始化一条帧数最小堆调度记录。</summary>
            public FrameHeapEntry(TimerNode node, int version, long triggerFrame)
            {
                Node = node;
                Version = version;
                TriggerFrame = triggerFrame;
            }
        }

        private readonly struct EveryFrameEntry
        {
            /// <summary>逐帧计时器节点。</summary>
            public readonly TimerNode Node;

            /// <summary>快照时的版本号，用于过滤执行过程中被取消或复用的节点。</summary>
            public readonly int Version;

            /// <summary>初始化一条逐帧执行快照。</summary>
            public EveryFrameEntry(TimerNode node, int version)
            {
                Node = node;
                Version = version;
            }
        }

        private sealed class TimerNode : IObjectPool
        {
            /// <summary>计时器唯一 Id。</summary>
            public long Id;

            /// <summary>当前版本号，每次重排或状态变化都会递增。</summary>
            public int Version;

            /// <summary>计时器调度类型。</summary>
            public TimerKind Kind;

            /// <summary>下次触发逻辑时间（秒），仅 <see cref="TimerKind.Time"/> 使用。</summary>
            public FixedPoint64 TriggerTime;

            /// <summary>周期触发间隔（秒），仅 <see cref="TimerKind.Time"/> 使用。</summary>
            public FixedPoint64 Interval;

            /// <summary>暂停时冻结的剩余时间（秒），仅 <see cref="TimerKind.Time"/> 使用。</summary>
            public FixedPoint64 PausedRemaining;

            /// <summary>下次触发逻辑帧号，仅 <see cref="TimerKind.Frame"/> 使用。</summary>
            public long TriggerFrame;

            /// <summary>周期触发间隔（帧），仅 <see cref="TimerKind.Frame"/> 使用。</summary>
            public int IntervalFrames;

            /// <summary>暂停时冻结的剩余帧数，仅 <see cref="TimerKind.Frame"/> 使用。</summary>
            public long PausedRemainingFrames;

            /// <summary>剩余触发次数；小于 0 表示无限循环。</summary>
            public int RemainingCount;

            /// <summary>是否为周期计时器。</summary>
            public bool IsRepeated;

            /// <summary>当前计时器是否处于暂停状态。</summary>
            public bool IsPaused;

            /// <summary>在所属调度堆中的下标；不在堆中时为 -1。</summary>
            public int HeapIndex;

            /// <summary>是否绑定了宿主实体。</summary>
            public bool HasOwner;

            /// <summary>绑定的宿主实体。</summary>
            public IEntity Owner;

            /// <summary>绑定时记录的宿主运行时 Id，宿主销毁或被对象池复用后会失效。</summary>
            public long OwnerRuntimeId;

            /// <summary>可选调试来源标签，用于在异常日志中快速定位调用方。</summary>
            public string Tag;

            /// <summary>无参到期回调。</summary>
            public Action Callback;

            /// <summary>带宿主与数值参数的零闭包到期回调。</summary>
            public Action<IEntity, long> OwnerCallback;

            /// <summary>透传给 <see cref="OwnerCallback"/> 的自定义数值参数。</summary>
            public long Param;

            bool IObjectPool.IsRented { get; set; }

            /// <summary>检查绑定宿主是否仍有效。</summary>
            public bool IsOwnerValid => !HasOwner || (Owner != null && Owner.RuntimeId == OwnerRuntimeId && OwnerRuntimeId != 0);

            /// <summary>清空节点字段以供对象池复用。</summary>
            public void Reset()
            {
                Id = 0;
                Version = 0;
                Kind = TimerKind.Time;
                TriggerTime = FixedPoint64.Zero;
                Interval = FixedPoint64.Zero;
                PausedRemaining = FixedPoint64.Zero;
                TriggerFrame = 0;
                IntervalFrames = 0;
                PausedRemainingFrames = 0;
                RemainingCount = 0;
                IsRepeated = false;
                IsPaused = false;
                HeapIndex = -1;
                HasOwner = false;
                Owner = null;
                OwnerRuntimeId = 0;
                Tag = null;
                Callback = null;
                OwnerCallback = null;
                Param = 0;
            }
        }

        private readonly Dictionary<long, TimerNode> m_timersById = new Dictionary<long, TimerNode>();
        private readonly List<TimerNode> m_everyFrameTimers = new List<TimerNode>();
        private readonly List<EveryFrameEntry> m_everyFrameSnapshot = new List<EveryFrameEntry>();
        private readonly List<TimeHeapEntry> m_timeHeap = new List<TimeHeapEntry>();
        private readonly List<FrameHeapEntry> m_frameHeap = new List<FrameHeapEntry>();
        private readonly List<TimeHeapEntry> m_deferredTimeEntries = new List<TimeHeapEntry>();
        private readonly List<FrameHeapEntry> m_deferredFrameEntries = new List<FrameHeapEntry>();
        private long m_idGenerator;
        private int m_versionGenerator;
        private bool m_isTicking;
        private FixedPoint64 m_now;
        private long m_frame;

        /// <summary>
        /// 当前仍处于活跃状态的计时器数量（含单独暂停中的计时器）。
        /// </summary>
        public int ActiveCount => m_timersById.Count;

        /// <summary>
        /// 时间调度堆与帧数调度堆中待触发的条目总数；取消、暂停和重置会立即摘除，可用于排查内存增长。
        /// </summary>
        public int ScheduledCount => m_timeHeap.Count + m_frameHeap.Count;

        /// <summary>
        /// 注册一个按逻辑时间触发的一次性延时计时器。在回调内注册 <paramref name="delay"/> 小于等于 0 的计时器时，会安全延后到下一次 <see cref="Tick"/> 触发以防同帧重入。
        /// </summary>
        /// <param name="delay">延迟时长（秒）；小于等于 0 时在下一次 <see cref="Tick"/> 触发。</param>
        /// <param name="callback">到期时执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long Once(FixedPoint64 delay, Action callback, IEntity owner = null, string tag = null)
        {
            return RegisterTimeOnce(delay, callback, null, owner, 0, tag);
        }

        /// <summary>
        /// 注册一个按逻辑时间触发的零闭包一次性延时计时器，推荐配合 <c>static (owner, param) =&gt; ...</c> 避免堆分配。
        /// </summary>
        /// <param name="delay">延迟时长（秒）；小于等于 0 时在下一次 <see cref="Tick"/> 触发。</param>
        /// <param name="callback">到期时执行的带参回调，接收绑定宿主与自定义参数。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="param">透传给回调的自定义数值参数（如技能 Id、目标 RuntimeId 等）。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long Once(FixedPoint64 delay, Action<IEntity, long> callback, IEntity owner = null, long param = 0, string tag = null)
        {
            return RegisterTimeOnce(delay, null, callback, owner, param, tag);
        }

        /// <summary>
        /// 注册一个按逻辑帧数延迟触发的一次性计时器，精确按 <see cref="Scene.LogicFrame"/> 计数，不受定点数步长截断误差影响。
        /// </summary>
        /// <param name="delayFrames">延迟帧数；小于等于 0 时按 1 帧处理（下一逻辑帧触发）。</param>
        /// <param name="callback">到达目标帧时执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long OnceFrames(int delayFrames, Action callback, IEntity owner = null, string tag = null)
        {
            return RegisterFrameOnce(delayFrames, callback, null, owner, 0, tag);
        }

        /// <summary>
        /// 注册一个按逻辑帧数延迟触发的零闭包一次性计时器，推荐配合 <c>static (owner, param) =&gt; ...</c> 避免堆分配。
        /// </summary>
        /// <param name="delayFrames">延迟帧数；小于等于 0 时按 1 帧处理（下一逻辑帧触发）。</param>
        /// <param name="callback">到达目标帧时执行的带参回调，接收绑定宿主与自定义参数。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="param">透传给回调的自定义数值参数。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long OnceFrames(int delayFrames, Action<IEntity, long> callback, IEntity owner = null, long param = 0, string tag = null)
        {
            return RegisterFrameOnce(delayFrames, null, callback, owner, param, tag);
        }

        /// <summary>
        /// 注册一个在下一逻辑帧触发一次的计时器，等价于 <see cref="OnceFrames(int, Action, IEntity, string)"/> 延迟 1 帧。
        /// </summary>
        /// <param name="callback">下一逻辑帧执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后自动失效。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long OnceNextFrame(Action callback, IEntity owner = null, string tag = null)
        {
            return OnceFrames(1, callback, owner, tag);
        }

        /// <summary>
        /// 注册一个在下一逻辑帧触发一次的零闭包计时器，等价于 <see cref="OnceFrames(int, Action{IEntity, long}, IEntity, long, string)"/> 延迟 1 帧。
        /// </summary>
        /// <param name="callback">下一逻辑帧执行的带参回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后自动失效。</param>
        /// <param name="param">透传给回调的自定义数值参数。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long OnceNextFrame(Action<IEntity, long> callback, IEntity owner = null, long param = 0, string tag = null)
        {
            return OnceFrames(1, callback, owner, param, tag);
        }

        /// <summary>
        /// 注册一个每个新逻辑帧（<see cref="Tick"/> 传入更大帧号时）执行一次的计时器，不依赖逻辑时间是否推进。
        /// 回调内新注册的逐帧计时器从下一帧开始执行；执行过程中可以安全取消自己或后续计时器。
        /// </summary>
        /// <param name="callback">每个逻辑帧执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long EveryFrame(Action callback, IEntity owner = null, string tag = null)
        {
            return RegisterEveryFrame(callback, null, owner, 0, tag);
        }

        /// <summary>
        /// 注册一个每个新逻辑帧执行一次的零闭包计时器，推荐配合 <c>static (owner, param) =&gt; ...</c> 避免堆分配。
        /// </summary>
        /// <param name="callback">每个逻辑帧执行的带参回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="param">透传给回调的自定义数值参数。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long EveryFrame(Action<IEntity, long> callback, IEntity owner = null, long param = 0, string tag = null)
        {
            return RegisterEveryFrame(null, callback, owner, param, tag);
        }

        /// <summary>
        /// 注册一个按逻辑时间周期性重复触发的计时器。到期后按固定节奏重排：落后超过一整轮时从当前逻辑时间重新计时，不会在单次 <see cref="Tick"/> 内连发。
        /// </summary>
        /// <param name="interval">触发周期（秒），必须大于 0。</param>
        /// <param name="callback">每次到期时执行的回调。</param>
        /// <param name="repeatCount">重复次数；小于 0 表示无限循环，等于 0 时不注册。</param>
        /// <param name="initialDelay">首次触发延迟（秒）；小于等于 0 时与 <paramref name="interval"/> 相同。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long Repeated(
            FixedPoint64 interval,
            Action callback,
            int repeatCount = -1,
            FixedPoint64 initialDelay = default,
            IEntity owner = null,
            string tag = null)
        {
            return RegisterTimeRepeated(interval, callback, null, repeatCount, initialDelay, owner, 0, tag);
        }

        /// <summary>
        /// 注册一个按逻辑时间周期性重复触发的零闭包计时器，推荐配合 <c>static (owner, param) =&gt; ...</c> 避免堆分配。
        /// </summary>
        /// <param name="interval">触发周期（秒），必须大于 0。</param>
        /// <param name="callback">每次到期时执行的带参回调。</param>
        /// <param name="repeatCount">重复次数；小于 0 表示无限循环，等于 0 时不注册。</param>
        /// <param name="initialDelay">首次触发延迟（秒）；小于等于 0 时与 <paramref name="interval"/> 相同。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="param">透传给回调的自定义数值参数。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long Repeated(
            FixedPoint64 interval,
            Action<IEntity, long> callback,
            int repeatCount = -1,
            FixedPoint64 initialDelay = default,
            IEntity owner = null,
            long param = 0,
            string tag = null)
        {
            return RegisterTimeRepeated(interval, null, callback, repeatCount, initialDelay, owner, param, tag);
        }

        /// <summary>
        /// 注册一个按逻辑帧数周期性重复触发的计时器（适合精确帧判定与按 N 帧错峰降频）。
        /// 到期后按固定帧节奏重排：跳帧落后超过一整轮时从当前逻辑帧重新计数，不会在单次 <see cref="Tick"/> 内连发。
        /// </summary>
        /// <param name="intervalFrames">触发周期（帧），必须大于 0。</param>
        /// <param name="callback">每次到达目标帧时执行的回调。</param>
        /// <param name="repeatCount">重复次数；小于 0 表示无限循环，等于 0 时不注册。</param>
        /// <param name="initialDelayFrames">首次触发延迟帧数；小于等于 0 时与 <paramref name="intervalFrames"/> 相同。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long RepeatedFrames(
            int intervalFrames,
            Action callback,
            int repeatCount = -1,
            int initialDelayFrames = 0,
            IEntity owner = null,
            string tag = null)
        {
            return RegisterFrameRepeated(intervalFrames, callback, null, repeatCount, initialDelayFrames, owner, 0, tag);
        }

        /// <summary>
        /// 注册一个按逻辑帧数周期性重复触发的零闭包计时器，推荐配合 <c>static (owner, param) =&gt; ...</c> 避免堆分配。
        /// </summary>
        /// <param name="intervalFrames">触发周期（帧），必须大于 0。</param>
        /// <param name="callback">每次到达目标帧时执行的带参回调。</param>
        /// <param name="repeatCount">重复次数；小于 0 表示无限循环，等于 0 时不注册。</param>
        /// <param name="initialDelayFrames">首次触发延迟帧数；小于等于 0 时与 <paramref name="intervalFrames"/> 相同。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="param">透传给回调的自定义数值参数。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long RepeatedFrames(
            int intervalFrames,
            Action<IEntity, long> callback,
            int repeatCount = -1,
            int initialDelayFrames = 0,
            IEntity owner = null,
            long param = 0,
            string tag = null)
        {
            return RegisterFrameRepeated(intervalFrames, null, callback, repeatCount, initialDelayFrames, owner, param, tag);
        }

        /// <summary>
        /// 取消指定 Id 的计时器，并立即从调度堆或逐帧列表中摘除。
        /// </summary>
        /// <param name="timerId">要取消的计时器 Id。</param>
        /// <returns>成功取消返回 true，不存在或已结束返回 false。</returns>
        public bool Cancel(long timerId)
        {
            if (timerId <= 0 || !m_timersById.Remove(timerId, out var node))
            {
                return false;
            }

            DetachNode(node);
            ReturnNode(node);
            return true;
        }

        /// <summary>
        /// 暂停单个计时器并冻结其当前剩余时间或剩余帧数。
        /// </summary>
        /// <param name="timerId">要暂停的计时器 Id。</param>
        /// <returns>成功暂停返回 true，不存在、已暂停或宿主已销毁返回 false。</returns>
        public bool Pause(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node) || node.IsPaused)
            {
                return false;
            }

            if (node.Kind == TimerKind.Time)
            {
                var remaining = node.TriggerTime - m_now;
                node.PausedRemaining = remaining > FixedPoint64.Zero ? remaining : FixedPoint64.Zero;
                RemoveFromTimeHeap(node);
            }
            else if (node.Kind == TimerKind.Frame)
            {
                var remainingFrames = node.TriggerFrame - m_frame;
                node.PausedRemainingFrames = remainingFrames > 0 ? remainingFrames : 0;
                RemoveFromFrameHeap(node);
            }

            node.IsPaused = true;
            node.Version++;
            return true;
        }

        /// <summary>
        /// 恢复单个已暂停的计时器，从暂停时冻结的剩余时间或剩余帧数继续倒计时。
        /// </summary>
        /// <param name="timerId">要恢复的计时器 Id。</param>
        /// <returns>成功恢复返回 true，不存在、未暂停或宿主已销毁返回 false。</returns>
        public bool Resume(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node) || !node.IsPaused)
            {
                return false;
            }

            node.IsPaused = false;
            node.Version++;

            if (node.Kind == TimerKind.Time)
            {
                node.TriggerTime = m_now + node.PausedRemaining;
                node.PausedRemaining = FixedPoint64.Zero;
                EnqueueTimeEntry(new TimeHeapEntry(node, node.Version, node.TriggerTime));
            }
            else if (node.Kind == TimerKind.Frame)
            {
                node.TriggerFrame = m_frame + node.PausedRemainingFrames;
                node.PausedRemainingFrames = 0;
                EnqueueFrameEntry(new FrameHeapEntry(node, node.Version, node.TriggerFrame));
            }

            return true;
        }

        /// <summary>
        /// 查询指定单个计时器是否处于暂停状态。
        /// </summary>
        /// <param name="timerId">计时器 Id。</param>
        /// <returns>有效且处于暂停状态返回 true，否则返回 false。</returns>
        public bool IsTimerPaused(long timerId)
        {
            return TryGetValidNode(timerId, out var node) && node.IsPaused;
        }

        /// <summary>
        /// 动态修改按时间周期计时器的触发间隔（例如受攻速或减速 Buff 影响）。
        /// </summary>
        /// <param name="timerId">时间周期计时器 Id。</param>
        /// <param name="newInterval">新的触发间隔（秒），必须大于 0。</param>
        /// <param name="rescheduleCurrent">true 立即按新间隔重排本轮到期时间；false 保持本轮到期时间不变，从下一轮生效。</param>
        /// <returns>修改成功返回 true，不存在、非时间周期计时器或宿主已销毁返回 false。</returns>
        public bool ChangeInterval(long timerId, FixedPoint64 newInterval, bool rescheduleCurrent = false)
        {
            if (newInterval <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(newInterval), "周期计时器的间隔必须大于 0。");
            }

            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Time || !node.IsRepeated)
            {
                return false;
            }

            node.Interval = newInterval;

            if (!rescheduleCurrent)
            {
                return true;
            }

            node.Version++;

            if (node.IsPaused)
            {
                node.PausedRemaining = newInterval;
                return true;
            }

            RemoveFromTimeHeap(node);
            node.TriggerTime = m_now + newInterval;
            EnqueueTimeEntry(new TimeHeapEntry(node, node.Version, node.TriggerTime));
            return true;
        }

        /// <summary>
        /// 动态修改按帧周期计时器的触发间隔帧数。
        /// </summary>
        /// <param name="timerId">按帧周期计时器 Id。</param>
        /// <param name="newIntervalFrames">新的触发间隔（帧），必须大于 0。</param>
        /// <param name="rescheduleCurrent">true 立即按新间隔重排本轮到期帧；false 保持本轮到期帧不变，从下一轮生效。</param>
        /// <returns>修改成功返回 true，不存在、非按帧周期计时器或宿主已销毁返回 false。</returns>
        public bool ChangeIntervalFrames(long timerId, int newIntervalFrames, bool rescheduleCurrent = false)
        {
            if (newIntervalFrames <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(newIntervalFrames), "按帧周期计时器的间隔帧数必须大于 0。");
            }

            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Frame || !node.IsRepeated)
            {
                return false;
            }

            node.IntervalFrames = newIntervalFrames;

            if (!rescheduleCurrent)
            {
                return true;
            }

            node.Version++;

            if (node.IsPaused)
            {
                node.PausedRemainingFrames = newIntervalFrames;
                return true;
            }

            RemoveFromFrameHeap(node);
            node.TriggerFrame = m_frame + newIntervalFrames;
            EnqueueFrameEntry(new FrameHeapEntry(node, node.Version, node.TriggerFrame));
            return true;
        }

        /// <summary>
        /// 重置按时间计时器的下次到期时间（例如 Buff 续期或技能倒计时刷新）。
        /// </summary>
        /// <param name="timerId">目标时间计时器 Id。</param>
        /// <param name="newDelay">新的延迟时长（秒）；小于等于 0 时使用该周期计时器原本的间隔。</param>
        /// <returns>重置成功返回 true；计时器不存在、宿主已销毁或非按时间计时器时返回 false。</returns>
        public bool Reset(long timerId, FixedPoint64 newDelay = default)
        {
            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Time)
            {
                return false;
            }

            var delay = newDelay > FixedPoint64.Zero
                ? newDelay
                : (node.IsRepeated ? node.Interval : FixedPoint64.Zero);

            node.Version++;

            if (node.IsPaused)
            {
                node.PausedRemaining = delay;
                return true;
            }

            RemoveFromTimeHeap(node);
            node.TriggerTime = m_now + delay;
            EnqueueTimeEntry(new TimeHeapEntry(node, node.Version, node.TriggerTime));
            return true;
        }

        /// <summary>
        /// 重置按帧计时器的下次到期帧号。
        /// </summary>
        /// <param name="timerId">目标按帧计时器 Id。</param>
        /// <param name="newDelayFrames">新的延迟帧数；小于等于 0 时，周期计时器使用原间隔帧数，一次性计时器按 1 帧处理。</param>
        /// <returns>重置成功返回 true；计时器不存在、宿主已销毁或非按帧计时器时返回 false。</returns>
        public bool ResetFrames(long timerId, int newDelayFrames = 0)
        {
            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Frame)
            {
                return false;
            }

            var delayFrames = newDelayFrames > 0
                ? newDelayFrames
                : (node.IsRepeated ? node.IntervalFrames : 1);

            node.Version++;

            if (node.IsPaused)
            {
                node.PausedRemainingFrames = delayFrames;
                return true;
            }

            RemoveFromFrameHeap(node);
            node.TriggerFrame = m_frame + delayFrames;
            EnqueueFrameEntry(new FrameHeapEntry(node, node.Version, node.TriggerFrame));
            return true;
        }

        /// <summary>
        /// 查询指定计时器是否仍处于活跃有效状态。
        /// </summary>
        /// <param name="timerId">计时器 Id。</param>
        /// <returns>仍有效返回 true，否则返回 false。</returns>
        public bool Exists(long timerId)
        {
            return TryGetValidNode(timerId, out _);
        }

        /// <summary>
        /// 获取指定按时间计时器距离下次触发的剩余时间（秒）；暂停中的计时器返回冻结时的剩余时间，非按时间计时器、不存在或已到期时返回 0。
        /// </summary>
        /// <param name="timerId">计时器 Id。</param>
        /// <returns>剩余逻辑时间（秒）。</returns>
        public FixedPoint64 GetRemaining(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Time)
            {
                return FixedPoint64.Zero;
            }

            if (node.IsPaused)
            {
                return node.PausedRemaining;
            }

            var remaining = node.TriggerTime - m_now;
            return remaining > FixedPoint64.Zero ? remaining : FixedPoint64.Zero;
        }

        /// <summary>
        /// 获取指定按帧计时器距离下次触发的剩余帧数；暂停中的计时器返回冻结时的剩余帧数，非按帧计时器、不存在或已到期时返回 0。
        /// </summary>
        /// <param name="timerId">计时器 Id。</param>
        /// <returns>剩余逻辑帧数。</returns>
        public long GetRemainingFrames(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node) || node.Kind != TimerKind.Frame)
            {
                return 0;
            }

            if (node.IsPaused)
            {
                return node.PausedRemainingFrames;
            }

            var remainingFrames = node.TriggerFrame - m_frame;
            return remainingFrames > 0 ? remainingFrames : 0;
        }

        /// <summary>
        /// 传入当前逻辑时间与逻辑帧号，按确定性顺序依次触发到期的时间计时器（按到期时间、Id）、到期的按帧计时器（按到期帧号、Id）以及逐帧计时器。
        /// 组件不累加时间与帧号：<paramref name="now"/> 与 <paramref name="frame"/> 由外部提供（标准驱动为 <see cref="Scene.LogicTime"/> 与 <see cref="Scene.LogicFrame"/>），必须单调不减。
        /// 同帧重复调用（<paramref name="frame"/> 等于上次帧号）不会重复触发按帧计时器与逐帧计时器。
        /// </summary>
        /// <param name="now">当前逻辑时间（秒）；早于上次推进时间时记录错误并忽略本次推进。</param>
        /// <param name="frame">当前逻辑帧号（通常从 1 开始递增）；小于上次推进帧号时记录错误并忽略本次推进。</param>
        public void Tick(FixedPoint64 now, long frame)
        {
            if (IsDisposed)
            {
                return;
            }

            if (now < m_now || frame < m_frame)
            {
                BLogger.Error($"LogicTimerComponent 收到倒退的逻辑时钟：当前 ({m_now}, frame={m_frame})，传入 ({now}, frame={frame})，本次推进已忽略。");
                return;
            }

            var frameAdvanced = frame > m_frame;
            m_now = now;
            m_frame = frame;
            m_isTicking = true;

            try
            {
                TickTimed();

                if (frameAdvanced && !IsDisposed)
                {
                    TickFrameScheduled();
                }

                if (frameAdvanced && !IsDisposed)
                {
                    TickEveryFrame();
                }
            }
            finally
            {
                m_isTicking = false;
                FlushDeferredEntries();
            }
        }

        /// <summary>
        /// 清空全部活跃计时器并回收节点到对象池，但不重置累计时间与帧号。
        /// </summary>
        public void Clear()
        {
            if (m_timersById.Count > 0)
            {
                foreach (var node in m_timersById.Values)
                {
                    ReturnNode(node);
                }

                m_timersById.Clear();
            }

            m_everyFrameTimers.Clear();
            m_everyFrameSnapshot.Clear();
            m_timeHeap.Clear();
            m_frameHeap.Clear();
            m_deferredTimeEntries.Clear();
            m_deferredFrameEntries.Clear();
        }

        /// <summary>
        /// 销毁计时器组件，清理全部计时器并重置运行时状态以便对象池复用。
        /// </summary>
        public override void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            Clear();
            m_now = FixedPoint64.Zero;
            m_frame = 0;
            m_idGenerator = 0;
            m_versionGenerator = 0;
            m_isTicking = false;
            base.Dispose();
        }

        private void TickTimed()
        {
            while (m_timeHeap.Count > 0 && !IsDisposed)
            {
                var top = m_timeHeap[0];

                if (top.TriggerTime > m_now)
                {
                    break;
                }

                var node = top.Node;
                PopTimeHeap();

                if (node.Version != top.Version || node.IsPaused)
                {
                    continue;
                }

                if (!node.IsOwnerValid)
                {
                    m_timersById.Remove(node.Id);
                    ReturnNode(node);
                    continue;
                }

                var id = node.Id;
                var callback = node.Callback;
                var ownerCallback = node.OwnerCallback;
                var owner = node.Owner;
                var param = node.Param;
                var tag = node.Tag;

                if (node.IsRepeated)
                {
                    if (node.RemainingCount > 0)
                    {
                        node.RemainingCount--;
                    }

                    if (node.RemainingCount == 0)
                    {
                        m_timersById.Remove(id);
                        ReturnNode(node);
                    }
                    else
                    {
                        // 保持固定节奏；落后超过一整轮时从当前逻辑时间重新计时，避免单帧连发。
                        var next = node.TriggerTime + node.Interval;

                        if (next <= m_now)
                        {
                            next = m_now + node.Interval;
                        }

                        node.TriggerTime = next;
                        PushTimeHeap(new TimeHeapEntry(node, node.Version, next));
                    }
                }
                else
                {
                    m_timersById.Remove(id);
                    ReturnNode(node);
                }

                InvokeCallback(id, callback, ownerCallback, owner, param, tag, "Timer");
            }
        }

        private void TickFrameScheduled()
        {
            while (m_frameHeap.Count > 0 && !IsDisposed)
            {
                var top = m_frameHeap[0];

                if (top.TriggerFrame > m_frame)
                {
                    break;
                }

                var node = top.Node;
                PopFrameHeap();

                if (node.Version != top.Version || node.IsPaused)
                {
                    continue;
                }

                if (!node.IsOwnerValid)
                {
                    m_timersById.Remove(node.Id);
                    ReturnNode(node);
                    continue;
                }

                var id = node.Id;
                var callback = node.Callback;
                var ownerCallback = node.OwnerCallback;
                var owner = node.Owner;
                var param = node.Param;
                var tag = node.Tag;

                if (node.IsRepeated)
                {
                    if (node.RemainingCount > 0)
                    {
                        node.RemainingCount--;
                    }

                    if (node.RemainingCount == 0)
                    {
                        m_timersById.Remove(id);
                        ReturnNode(node);
                    }
                    else
                    {
                        // 保持固定帧节奏；跳帧落后超过一整轮时从当前帧重新计数，避免单次 Tick 连发。
                        var next = node.TriggerFrame + node.IntervalFrames;

                        if (next <= m_frame)
                        {
                            next = m_frame + node.IntervalFrames;
                        }

                        node.TriggerFrame = next;
                        PushFrameHeap(new FrameHeapEntry(node, node.Version, next));
                    }
                }
                else
                {
                    m_timersById.Remove(id);
                    ReturnNode(node);
                }

                InvokeCallback(id, callback, ownerCallback, owner, param, tag, "FrameScheduledTimer");
            }
        }

        private void TickEveryFrame()
        {
            var count = m_everyFrameTimers.Count;

            if (count == 0)
            {
                return;
            }

            // 先快照本帧要执行的节点：回调里取消或新注册都不会影响本轮顺序。
            m_everyFrameSnapshot.Clear();

            for (var index = 0; index < count; index++)
            {
                var node = m_everyFrameTimers[index];
                m_everyFrameSnapshot.Add(new EveryFrameEntry(node, node.Version));
            }

            for (var index = 0; index < m_everyFrameSnapshot.Count && !IsDisposed; index++)
            {
                var entry = m_everyFrameSnapshot[index];
                var node = entry.Node;

                if (node.Version != entry.Version ||
                    node.IsPaused ||
                    !m_timersById.TryGetValue(node.Id, out var current) ||
                    current != node)
                {
                    continue;
                }

                if (!node.IsOwnerValid)
                {
                    m_timersById.Remove(node.Id);
                    m_everyFrameTimers.Remove(node);
                    ReturnNode(node);
                    continue;
                }

                InvokeCallback(node.Id, node.Callback, node.OwnerCallback, node.Owner, node.Param, node.Tag, "EveryFrameTimer");
            }
        }

        private static void InvokeCallback(
            long id,
            Action callback,
            Action<IEntity, long> ownerCallback,
            IEntity owner,
            long param,
            string tag,
            string kindLabel)
        {
            try
            {
                if (ownerCallback != null)
                {
                    ownerCallback(owner, param);
                }
                else
                {
                    callback();
                }
            }
            catch (Exception e)
            {
                var label = string.IsNullOrEmpty(tag) ? $"#{id}" : $"#{id}({tag})";
                BLogger.Error($"LogicTimerComponent {kindLabel} {label} Error {e}");
            }
        }

        private long RegisterTimeOnce(
            FixedPoint64 delay,
            Action callback,
            Action<IEntity, long> ownerCallback,
            IEntity owner,
            long param,
            string tag)
        {
            if (!TryCreateNode(TimerKind.Time, 1, false, callback, ownerCallback, owner, param, tag, out var node))
            {
                return 0;
            }

            node.TriggerTime = m_now + delay;
            m_timersById.Add(node.Id, node);
            EnqueueTimeEntry(new TimeHeapEntry(node, node.Version, node.TriggerTime));
            return node.Id;
        }

        private long RegisterFrameOnce(
            int delayFrames,
            Action callback,
            Action<IEntity, long> ownerCallback,
            IEntity owner,
            long param,
            string tag)
        {
            if (!TryCreateNode(TimerKind.Frame, 1, false, callback, ownerCallback, owner, param, tag, out var node))
            {
                return 0;
            }

            var frames = delayFrames > 0 ? delayFrames : 1;
            node.TriggerFrame = m_frame + frames;
            m_timersById.Add(node.Id, node);
            EnqueueFrameEntry(new FrameHeapEntry(node, node.Version, node.TriggerFrame));
            return node.Id;
        }

        private long RegisterEveryFrame(
            Action callback,
            Action<IEntity, long> ownerCallback,
            IEntity owner,
            long param,
            string tag)
        {
            if (!TryCreateNode(TimerKind.EveryFrame, -1, false, callback, ownerCallback, owner, param, tag, out var node))
            {
                return 0;
            }

            m_timersById.Add(node.Id, node);
            m_everyFrameTimers.Add(node);
            return node.Id;
        }

        private long RegisterTimeRepeated(
            FixedPoint64 interval,
            Action callback,
            Action<IEntity, long> ownerCallback,
            int repeatCount,
            FixedPoint64 initialDelay,
            IEntity owner,
            long param,
            string tag)
        {
            if (interval <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "周期计时器的间隔必须大于 0。");
            }

            if (repeatCount == 0)
            {
                return 0;
            }

            var firstDelay = initialDelay > FixedPoint64.Zero ? initialDelay : interval;

            if (!TryCreateNode(TimerKind.Time, repeatCount, true, callback, ownerCallback, owner, param, tag, out var node))
            {
                return 0;
            }

            node.Interval = interval;
            node.TriggerTime = m_now + firstDelay;
            m_timersById.Add(node.Id, node);
            EnqueueTimeEntry(new TimeHeapEntry(node, node.Version, node.TriggerTime));
            return node.Id;
        }

        private long RegisterFrameRepeated(
            int intervalFrames,
            Action callback,
            Action<IEntity, long> ownerCallback,
            int repeatCount,
            int initialDelayFrames,
            IEntity owner,
            long param,
            string tag)
        {
            if (intervalFrames <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(intervalFrames), "按帧周期计时器的间隔帧数必须大于 0。");
            }

            if (repeatCount == 0)
            {
                return 0;
            }

            var firstDelayFrames = initialDelayFrames > 0 ? initialDelayFrames : intervalFrames;

            if (!TryCreateNode(TimerKind.Frame, repeatCount, true, callback, ownerCallback, owner, param, tag, out var node))
            {
                return 0;
            }

            node.IntervalFrames = intervalFrames;
            node.TriggerFrame = m_frame + firstDelayFrames;
            m_timersById.Add(node.Id, node);
            EnqueueFrameEntry(new FrameHeapEntry(node, node.Version, node.TriggerFrame));
            return node.Id;
        }

        private void FlushDeferredEntries()
        {
            if (IsDisposed)
            {
                m_deferredTimeEntries.Clear();
                m_deferredFrameEntries.Clear();
                return;
            }

            if (m_deferredTimeEntries.Count > 0)
            {
                for (var index = 0; index < m_deferredTimeEntries.Count; index++)
                {
                    var entry = m_deferredTimeEntries[index];

                    if (!m_timersById.TryGetValue(entry.Node.Id, out var node) ||
                        node != entry.Node ||
                        node.Version != entry.Version ||
                        node.IsPaused)
                    {
                        continue;
                    }

                    PushTimeHeap(entry);
                }

                m_deferredTimeEntries.Clear();
            }

            if (m_deferredFrameEntries.Count > 0)
            {
                for (var index = 0; index < m_deferredFrameEntries.Count; index++)
                {
                    var entry = m_deferredFrameEntries[index];

                    if (!m_timersById.TryGetValue(entry.Node.Id, out var node) ||
                        node != entry.Node ||
                        node.Version != entry.Version ||
                        node.IsPaused)
                    {
                        continue;
                    }

                    PushFrameHeap(entry);
                }

                m_deferredFrameEntries.Clear();
            }
        }

        private void DetachNode(TimerNode node)
        {
            if (node.Kind == TimerKind.Time)
            {
                RemoveFromTimeHeap(node);
            }
            else if (node.Kind == TimerKind.Frame)
            {
                RemoveFromFrameHeap(node);
            }
            else
            {
                m_everyFrameTimers.Remove(node);
            }
        }

        private bool TryGetValidNode(long timerId, out TimerNode node)
        {
            if (timerId <= 0)
            {
                node = null;
                return false;
            }

            if (!m_timersById.TryGetValue(timerId, out node))
            {
                node = null;
                return false;
            }

            if (!node.IsOwnerValid)
            {
                Cancel(timerId);
                node = null;
                return false;
            }

            return true;
        }

        private bool TryCreateNode(
            TimerKind kind,
            int repeatCount,
            bool isRepeated,
            Action callback,
            Action<IEntity, long> ownerCallback,
            IEntity owner,
            long param,
            string tag,
            out TimerNode node)
        {
            node = null;

            if ((callback == null && ownerCallback == null) || IsDisposed)
            {
                return false;
            }

            if (owner != null && owner.IsDisposed)
            {
                return false;
            }

            node = ObjectPool<TimerNode>.Rent();
            node.Id = ++m_idGenerator;
            node.Version = ++m_versionGenerator;
            node.Kind = kind;
            node.TriggerTime = FixedPoint64.Zero;
            node.Interval = FixedPoint64.Zero;
            node.PausedRemaining = FixedPoint64.Zero;
            node.TriggerFrame = 0;
            node.IntervalFrames = 0;
            node.PausedRemainingFrames = 0;
            node.RemainingCount = repeatCount;
            node.IsRepeated = isRepeated;
            node.IsPaused = false;
            node.HeapIndex = -1;
            node.HasOwner = owner != null;
            node.Owner = owner;
            node.OwnerRuntimeId = owner != null ? owner.RuntimeId : 0;
            node.Tag = tag;
            node.Callback = callback;
            node.OwnerCallback = ownerCallback;
            node.Param = param;
            return true;
        }

        private static void ReturnNode(TimerNode node)
        {
            node.Reset();
            ObjectPool<TimerNode>.Return(node);
        }

        private void EnqueueTimeEntry(TimeHeapEntry entry)
        {
            // 在 Tick 回调内新建或恢复的零延迟条目延后到本帧结束后入堆，避免同帧重入死循环。
            if (m_isTicking && entry.TriggerTime <= m_now)
            {
                m_deferredTimeEntries.Add(entry);
                return;
            }

            PushTimeHeap(entry);
        }

        private void EnqueueFrameEntry(FrameHeapEntry entry)
        {
            // 在 Tick 回调内恢复的零剩余帧条目延后到本帧结束后入堆，避免同帧重入。
            if (m_isTicking && entry.TriggerFrame <= m_frame)
            {
                m_deferredFrameEntries.Add(entry);
                return;
            }

            PushFrameHeap(entry);
        }

        private void PushTimeHeap(TimeHeapEntry entry)
        {
            var index = m_timeHeap.Count;
            entry.Node.HeapIndex = index;
            m_timeHeap.Add(entry);
            SiftUpTime(index);
        }

        private void PopTimeHeap()
        {
            var lastIndex = m_timeHeap.Count - 1;

            if (lastIndex <= 0)
            {
                if (lastIndex == 0)
                {
                    m_timeHeap[0].Node.HeapIndex = -1;
                }

                m_timeHeap.Clear();
                return;
            }

            m_timeHeap[0].Node.HeapIndex = -1;
            m_timeHeap[0] = m_timeHeap[lastIndex];
            m_timeHeap.RemoveAt(lastIndex);
            m_timeHeap[0].Node.HeapIndex = 0;
            SiftDownTime(0);
        }

        private void RemoveFromTimeHeap(TimerNode node)
        {
            var index = node.HeapIndex;

            if (index < 0)
            {
                return;
            }

            var lastIndex = m_timeHeap.Count - 1;
            node.HeapIndex = -1;

            if (index == lastIndex)
            {
                m_timeHeap.RemoveAt(lastIndex);
                return;
            }

            m_timeHeap[index] = m_timeHeap[lastIndex];
            m_timeHeap.RemoveAt(lastIndex);
            m_timeHeap[index].Node.HeapIndex = index;

            if (index > 0 && IsBeforeTime(m_timeHeap[index], m_timeHeap[(index - 1) >> 1]))
            {
                SiftUpTime(index);
            }
            else
            {
                SiftDownTime(index);
            }
        }

        private void SiftUpTime(int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) >> 1;

                if (!IsBeforeTime(m_timeHeap[index], m_timeHeap[parent]))
                {
                    break;
                }

                var temp = m_timeHeap[parent];
                m_timeHeap[parent] = m_timeHeap[index];
                m_timeHeap[index] = temp;
                m_timeHeap[parent].Node.HeapIndex = parent;
                m_timeHeap[index].Node.HeapIndex = index;
                index = parent;
            }
        }

        private void SiftDownTime(int index)
        {
            var count = m_timeHeap.Count;

            while (true)
            {
                var left = (index << 1) + 1;

                if (left >= count)
                {
                    break;
                }

                var smallest = left;
                var right = left + 1;

                if (right < count && IsBeforeTime(m_timeHeap[right], m_timeHeap[left]))
                {
                    smallest = right;
                }

                if (!IsBeforeTime(m_timeHeap[smallest], m_timeHeap[index]))
                {
                    break;
                }

                var temp = m_timeHeap[index];
                m_timeHeap[index] = m_timeHeap[smallest];
                m_timeHeap[smallest] = temp;
                m_timeHeap[smallest].Node.HeapIndex = smallest;
                m_timeHeap[index].Node.HeapIndex = index;
                index = smallest;
            }
        }

        private static bool IsBeforeTime(TimeHeapEntry a, TimeHeapEntry b)
        {
            if (a.TriggerTime != b.TriggerTime)
            {
                return a.TriggerTime < b.TriggerTime;
            }

            return a.Node.Id < b.Node.Id;
        }

        private void PushFrameHeap(FrameHeapEntry entry)
        {
            var index = m_frameHeap.Count;
            entry.Node.HeapIndex = index;
            m_frameHeap.Add(entry);
            SiftUpFrame(index);
        }

        private void PopFrameHeap()
        {
            var lastIndex = m_frameHeap.Count - 1;

            if (lastIndex <= 0)
            {
                if (lastIndex == 0)
                {
                    m_frameHeap[0].Node.HeapIndex = -1;
                }

                m_frameHeap.Clear();
                return;
            }

            m_frameHeap[0].Node.HeapIndex = -1;
            m_frameHeap[0] = m_frameHeap[lastIndex];
            m_frameHeap.RemoveAt(lastIndex);
            m_frameHeap[0].Node.HeapIndex = 0;
            SiftDownFrame(0);
        }

        private void RemoveFromFrameHeap(TimerNode node)
        {
            var index = node.HeapIndex;

            if (index < 0)
            {
                return;
            }

            var lastIndex = m_frameHeap.Count - 1;
            node.HeapIndex = -1;

            if (index == lastIndex)
            {
                m_frameHeap.RemoveAt(lastIndex);
                return;
            }

            m_frameHeap[index] = m_frameHeap[lastIndex];
            m_frameHeap.RemoveAt(lastIndex);
            m_frameHeap[index].Node.HeapIndex = index;

            if (index > 0 && IsBeforeFrame(m_frameHeap[index], m_frameHeap[(index - 1) >> 1]))
            {
                SiftUpFrame(index);
            }
            else
            {
                SiftDownFrame(index);
            }
        }

        private void SiftUpFrame(int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) >> 1;

                if (!IsBeforeFrame(m_frameHeap[index], m_frameHeap[parent]))
                {
                    break;
                }

                var temp = m_frameHeap[parent];
                m_frameHeap[parent] = m_frameHeap[index];
                m_frameHeap[index] = temp;
                m_frameHeap[parent].Node.HeapIndex = parent;
                m_frameHeap[index].Node.HeapIndex = index;
                index = parent;
            }
        }

        private void SiftDownFrame(int index)
        {
            var count = m_frameHeap.Count;

            while (true)
            {
                var left = (index << 1) + 1;

                if (left >= count)
                {
                    break;
                }

                var smallest = left;
                var right = left + 1;

                if (right < count && IsBeforeFrame(m_frameHeap[right], m_frameHeap[left]))
                {
                    smallest = right;
                }

                if (!IsBeforeFrame(m_frameHeap[smallest], m_frameHeap[index]))
                {
                    break;
                }

                var temp = m_frameHeap[index];
                m_frameHeap[index] = m_frameHeap[smallest];
                m_frameHeap[smallest] = temp;
                m_frameHeap[smallest].Node.HeapIndex = smallest;
                m_frameHeap[index].Node.HeapIndex = index;
                index = smallest;
            }
        }

        private static bool IsBeforeFrame(FrameHeapEntry a, FrameHeapEntry b)
        {
            if (a.TriggerFrame != b.TriggerFrame)
            {
                return a.TriggerFrame < b.TriggerFrame;
            }

            return a.Node.Id < b.Node.Id;
        }
    }

    /// <summary>
    /// 驱动 <see cref="LogicTimerComponent"/> 随 <see cref="Scene.FixedUpdate"/> 自动推进的固定帧系统。
    /// 只把 <see cref="Scene.LogicTime"/> 与 <see cref="Scene.LogicFrame"/> 传给计时器，本身不持有时间和帧号。
    /// </summary>
    [Entity]
    public sealed class LogicTimerFixedUpdateSystem : FixedUpdateSystem<LogicTimerComponent>
    {
        protected override void FixedUpdate(LogicTimerComponent self)
        {
            self.Tick(self.Scene.LogicTime, self.Scene.LogicFrame);
        }
    }
}
