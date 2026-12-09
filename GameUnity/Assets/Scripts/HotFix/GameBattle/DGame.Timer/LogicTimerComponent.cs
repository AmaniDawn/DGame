using System;
using System.Collections.Generic;
using GameBattle.FixedPoint;

namespace GameBattle
{
    /// <summary>
    /// 基于定点数与逻辑帧的确定性计时器组件，建议挂载在战斗 <see cref="Scene"/> 上。
    /// 支持一次性延时、下一帧调度、周期重复、单计时器暂停/恢复、动态改间隔、取消、重置、剩余时间查询以及宿主 <see cref="IEntity"/> 自动失效保护。
    /// </summary>
    public sealed class LogicTimerComponent : Entity
    {
        private readonly struct HeapEntry
        {
            /// <summary>计时器唯一 Id。</summary>
            public readonly long Id;

            /// <summary>入堆时的版本号，用于惰性过滤已重置、已暂停或已取消的旧条目。</summary>
            public readonly int Version;

            /// <summary>目标触发逻辑时间（秒）。</summary>
            public readonly FixedPoint64 TriggerTime;

            /// <summary>初始化一条最小堆调度记录。</summary>
            /// <param name="id">计时器 Id。</param>
            /// <param name="version">当前版本号。</param>
            /// <param name="triggerTime">目标触发时间。</param>
            public HeapEntry(long id, int version, FixedPoint64 triggerTime)
            {
                Id = id;
                Version = version;
                TriggerTime = triggerTime;
            }
        }

        private sealed class TimerNode : IObjectPool
        {
            /// <summary>计时器唯一 Id。</summary>
            public long Id;

            /// <summary>当前版本号。</summary>
            public int Version;

            /// <summary>下次触发逻辑时间（秒）。</summary>
            public FixedPoint64 TriggerTime;

            /// <summary>周期触发间隔（秒）。</summary>
            public FixedPoint64 Interval;

            /// <summary>暂停时冻结的剩余时间（秒）。</summary>
            public FixedPoint64 PausedRemaining;

            /// <summary>剩余触发次数；小于 0 表示无限循环。</summary>
            public int RemainingCount;

            /// <summary>是否为周期计时器。</summary>
            public bool IsRepeated;

            /// <summary>当前计时器是否处于暂停状态。</summary>
            public bool IsPaused;

            /// <summary>是否绑定了宿主实体。</summary>
            public bool HasOwner;

            /// <summary>绑定的宿主实体。</summary>
            public IEntity Owner;

            /// <summary>绑定时记录的宿主运行时 Id，宿主销毁或被对象池复用后会失效。</summary>
            public long OwnerRuntimeId;

            /// <summary>可选调试来源标签，用于在异常日志中快速定位调用方。</summary>
            public string Tag;

            /// <summary>到期回调。</summary>
            public Action Callback;

            bool IObjectPool.IsRented { get; set; }

            /// <summary>检查绑定宿主是否仍有效。</summary>
            public bool IsOwnerValid => !HasOwner || (Owner != null && Owner.RuntimeId == OwnerRuntimeId && OwnerRuntimeId != 0);

            /// <summary>清空节点字段以供对象池复用。</summary>
            public void Reset()
            {
                Id = 0;
                Version = 0;
                TriggerTime = FixedPoint64.Zero;
                Interval = FixedPoint64.Zero;
                PausedRemaining = FixedPoint64.Zero;
                RemainingCount = 0;
                IsRepeated = false;
                IsPaused = false;
                HasOwner = false;
                Owner = null;
                OwnerRuntimeId = 0;
                Tag = null;
                Callback = null;
            }
        }

        private readonly Dictionary<long, TimerNode> _timersById = new Dictionary<long, TimerNode>();
        private readonly List<HeapEntry> _heap = new List<HeapEntry>();
        private readonly List<HeapEntry> _deferredEntries = new List<HeapEntry>();
        private long _idGenerator;
        private bool _isTicking;

        /// <summary>
        /// 当前组件累计推进的逻辑时间（秒）。
        /// </summary>
        public FixedPoint64 CurrentTime { get; private set; }

        /// <summary>
        /// 当前组件累计推进的逻辑帧数（每次 <see cref="Tick"/> 递增 1）。
        /// </summary>
        public long CurrentFrame { get; private set; }

        /// <summary>
        /// 配合 <see cref="LogicTimerFixedUpdateSystem"/> 使用的固定逻辑步长。
        /// 大于 0 时，每次 <see cref="Scene.FixedUpdate"/> 会自动调用 <see cref="Tick"/> 推进一个步长；为 0 时由外部手动调用 <see cref="Tick"/>。
        /// </summary>
        public FixedPoint64 FixedDeltaTime { get; set; }

        /// <summary>
        /// 是否暂停整个计时器组件的时间推进；为 true 时 <see cref="Tick"/> 与固定步长更新不推进时间。
        /// </summary>
        public bool IsPaused { get; set; }

        /// <summary>
        /// 当前仍处于活跃状态的计时器数量（含单独暂停中的计时器）。
        /// </summary>
        public int ActiveCount => _timersById.Count;

        /// <summary>
        /// 注册一个一次性延时计时器。在回调内注册 <paramref name="delay"/> 小于等于 0 的计时器时，会安全延后到下一逻辑帧触发以防同帧重入。
        /// </summary>
        /// <param name="delay">延迟时长（秒）；小于等于 0 时在下一次 <see cref="Tick"/> 触发。</param>
        /// <param name="callback">到期时执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后该计时器自动失效且不再触发回调。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long Once(FixedPoint64 delay, Action callback, IEntity owner = null, string tag = null)
        {
            if (callback == null || IsDisposed)
            {
                return 0;
            }

            if (owner != null && owner.IsDisposed)
            {
                return 0;
            }

            var actualDelay = delay < FixedPoint64.Zero ? FixedPoint64.Zero : delay;
            var node = RentNode(actualDelay, FixedPoint64.Zero, 1, false, callback, owner, tag);
            EnqueueEntry(new HeapEntry(node.Id, node.Version, node.TriggerTime));
            return node.Id;
        }

        /// <summary>
        /// 注册一个在下一逻辑帧触发一次的计时器。
        /// </summary>
        /// <param name="callback">下一逻辑帧执行的回调。</param>
        /// <param name="owner">可选绑定宿主；宿主销毁后自动失效。</param>
        /// <param name="tag">可选调试来源标签，用于日志定位。</param>
        /// <returns>计时器唯一 Id；参数无效或宿主已销毁时返回 0。</returns>
        public long OnceNextFrame(Action callback, IEntity owner = null, string tag = null)
        {
            return Once(FixedPoint64.Zero, callback, owner, tag);
        }

        /// <summary>
        /// 注册一个周期性重复计时器。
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
            if (interval <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "周期计时器的间隔必须大于 0。");
            }

            if (callback == null || repeatCount == 0 || IsDisposed)
            {
                return 0;
            }

            if (owner != null && owner.IsDisposed)
            {
                return 0;
            }

            var firstDelay = initialDelay > FixedPoint64.Zero ? initialDelay : interval;
            var node = RentNode(firstDelay, interval, repeatCount, true, callback, owner, tag);
            EnqueueEntry(new HeapEntry(node.Id, node.Version, node.TriggerTime));
            return node.Id;
        }

        /// <summary>
        /// 取消指定 Id 的计时器。
        /// </summary>
        /// <param name="timerId">要取消的计时器 Id。</param>
        /// <returns>成功取消返回 true，不存在或已结束返回 false。</returns>
        public bool Cancel(long timerId)
        {
            if (timerId <= 0 || !_timersById.Remove(timerId, out var node))
            {
                return false;
            }

            ReturnNode(node);
            return true;
        }

        /// <summary>
        /// 暂停单个计时器并冻结其当前剩余时间。
        /// </summary>
        /// <param name="timerId">要暂停的计时器 Id。</param>
        /// <returns>成功暂停返回 true，不存在、已暂停或宿主已销毁返回 false。</returns>
        public bool Pause(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node) || node.IsPaused)
            {
                return false;
            }

            var remaining = node.TriggerTime - CurrentTime;
            node.PausedRemaining = remaining > FixedPoint64.Zero ? remaining : FixedPoint64.Zero;
            node.IsPaused = true;
            node.Version++;
            return true;
        }

        /// <summary>
        /// 恢复单个已暂停的计时器，从暂停时冻结的剩余时间继续倒计时。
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
            node.TriggerTime = CurrentTime + node.PausedRemaining;
            node.PausedRemaining = FixedPoint64.Zero;
            EnqueueEntry(new HeapEntry(node.Id, node.Version, node.TriggerTime));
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
        /// 动态修改周期计时器的触发间隔（例如受攻速或减速 Buff 影响）。
        /// </summary>
        /// <param name="timerId">周期计时器 Id。</param>
        /// <param name="newInterval">新的触发间隔（秒），必须大于 0。</param>
        /// <param name="rescheduleCurrent">true 立即按新间隔重排本轮到期时间；false 保持本轮到期时间不变，从下一轮生效。</param>
        /// <returns>修改成功返回 true，不存在、非周期计时器或宿主已销毁返回 false。</returns>
        public bool ChangeInterval(long timerId, FixedPoint64 newInterval, bool rescheduleCurrent = false)
        {
            if (newInterval <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(newInterval), "周期计时器的间隔必须大于 0。");
            }

            if (!TryGetValidNode(timerId, out var node) || !node.IsRepeated)
            {
                return false;
            }

            node.Interval = newInterval;

            if (rescheduleCurrent)
            {
                node.Version++;

                if (node.IsPaused)
                {
                    node.PausedRemaining = newInterval;
                }
                else
                {
                    node.TriggerTime = CurrentTime + newInterval;
                    EnqueueEntry(new HeapEntry(node.Id, node.Version, node.TriggerTime));
                }
            }

            return true;
        }

        /// <summary>
        /// 重置指定计时器的下次到期时间（例如 Buff 续期或技能倒计时刷新）。
        /// </summary>
        /// <param name="timerId">目标计时器 Id。</param>
        /// <param name="newDelay">新的延迟时长（秒）；小于等于 0 时使用该周期计时器原本的间隔。</param>
        /// <returns>重置成功返回 true，计时器不存在或宿主已销毁返回 false。</returns>
        public bool Reset(long timerId, FixedPoint64 newDelay = default)
        {
            if (!TryGetValidNode(timerId, out var node))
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

            node.TriggerTime = CurrentTime + delay;
            EnqueueEntry(new HeapEntry(node.Id, node.Version, node.TriggerTime));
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
        /// 获取指定计时器距离下次触发的剩余时间（秒）；暂停中的计时器返回冻结时的剩余时间，不存在或已到期时返回 0。
        /// </summary>
        /// <param name="timerId">计时器 Id。</param>
        /// <returns>剩余逻辑时间（秒）。</returns>
        public FixedPoint64 GetRemaining(long timerId)
        {
            if (!TryGetValidNode(timerId, out var node))
            {
                return FixedPoint64.Zero;
            }

            if (node.IsPaused)
            {
                return node.PausedRemaining;
            }

            var remaining = node.TriggerTime - CurrentTime;
            return remaining > FixedPoint64.Zero ? remaining : FixedPoint64.Zero;
        }

        /// <summary>
        /// 推进逻辑时间，并按（到期时间、计时器 Id）的确定性顺序触发所有到期计时器。
        /// </summary>
        /// <param name="deltaTime">本次推进的逻辑步长（秒），小于 0 时不处理。</param>
        public void Tick(FixedPoint64 deltaTime)
        {
            if (IsDisposed || IsPaused || deltaTime < FixedPoint64.Zero)
            {
                return;
            }

            CurrentTime += deltaTime;
            CurrentFrame++;
            _isTicking = true;

            try
            {
                while (_heap.Count > 0 && !IsDisposed)
                {
                    var top = _heap[0];

                    if (top.TriggerTime > CurrentTime)
                    {
                        break;
                    }

                    PopHeap();

                    if (!_timersById.TryGetValue(top.Id, out var node) || node.Version != top.Version || node.IsPaused)
                    {
                        continue;
                    }

                    if (!node.IsOwnerValid)
                    {
                        _timersById.Remove(top.Id);
                        ReturnNode(node);
                        continue;
                    }

                    var callback = node.Callback;
                    var tag = node.Tag;

                    if (node.IsRepeated)
                    {
                        if (node.RemainingCount > 0)
                        {
                            node.RemainingCount--;
                        }

                        if (node.RemainingCount == 0)
                        {
                            _timersById.Remove(top.Id);
                            ReturnNode(node);
                        }
                        else
                        {
                            node.TriggerTime += node.Interval;
                            PushHeap(new HeapEntry(node.Id, node.Version, node.TriggerTime));
                        }
                    }
                    else
                    {
                        _timersById.Remove(top.Id);
                        ReturnNode(node);
                    }

                    try
                    {
                        callback();
                    }
                    catch (Exception e)
                    {
                        var label = string.IsNullOrEmpty(tag) ? $"#{top.Id}" : $"#{top.Id}({tag})";
                        BLogger.Error($"LogicTimerComponent Timer {label} Error {e}");
                    }
                }
            }
            finally
            {
                _isTicking = false;

                if (!IsDisposed && _deferredEntries.Count > 0)
                {
                    for (var i = 0; i < _deferredEntries.Count; i++)
                    {
                        PushHeap(_deferredEntries[i]);
                    }

                    _deferredEntries.Clear();
                }
            }
        }

        /// <summary>
        /// 清空全部活跃计时器并回收节点到对象池，但不重置累计时间与帧号。
        /// </summary>
        public void Clear()
        {
            if (_timersById.Count > 0)
            {
                foreach (var node in _timersById.Values)
                {
                    ReturnNode(node);
                }

                _timersById.Clear();
            }

            _heap.Clear();
            _deferredEntries.Clear();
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
            CurrentTime = FixedPoint64.Zero;
            CurrentFrame = 0;
            FixedDeltaTime = FixedPoint64.Zero;
            IsPaused = false;
            _idGenerator = 0;
            _isTicking = false;
            base.Dispose();
        }

        private bool TryGetValidNode(long timerId, out TimerNode node)
        {
            if (timerId <= 0 || !_timersById.TryGetValue(timerId, out node))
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

        private TimerNode RentNode(
            FixedPoint64 delay,
            FixedPoint64 interval,
            int repeatCount,
            bool isRepeated,
            Action callback,
            IEntity owner,
            string tag)
        {
            var node = ObjectPool<TimerNode>.Rent();
            node.Id = ++_idGenerator;
            node.Version = 1;
            node.TriggerTime = CurrentTime + delay;
            node.Interval = interval;
            node.PausedRemaining = FixedPoint64.Zero;
            node.RemainingCount = repeatCount;
            node.IsRepeated = isRepeated;
            node.IsPaused = false;
            node.HasOwner = owner != null;
            node.Owner = owner;
            node.OwnerRuntimeId = owner != null ? owner.RuntimeId : 0;
            node.Tag = tag;
            node.Callback = callback;
            _timersById.Add(node.Id, node);
            return node;
        }

        private static void ReturnNode(TimerNode node)
        {
            node.Reset();
            ObjectPool<TimerNode>.Return(node);
        }

        private void EnqueueEntry(HeapEntry entry)
        {
            // 在 Tick 回调内新建或恢复的零延迟条目延后到本帧结束后入堆，避免同帧重入死循环。
            if (_isTicking && entry.TriggerTime <= CurrentTime)
            {
                _deferredEntries.Add(entry);
                return;
            }

            PushHeap(entry);
        }

        private void PushHeap(HeapEntry entry)
        {
            var index = _heap.Count;
            _heap.Add(entry);

            while (index > 0)
            {
                var parent = (index - 1) >> 1;

                if (!IsBefore(_heap[index], _heap[parent]))
                {
                    break;
                }

                var temp = _heap[parent];
                _heap[parent] = _heap[index];
                _heap[index] = temp;
                index = parent;
            }
        }

        private void PopHeap()
        {
            var lastIndex = _heap.Count - 1;

            if (lastIndex <= 0)
            {
                _heap.Clear();
                return;
            }

            _heap[0] = _heap[lastIndex];
            _heap.RemoveAt(lastIndex);

            var index = 0;
            var count = _heap.Count;

            while (true)
            {
                var left = (index << 1) + 1;

                if (left >= count)
                {
                    break;
                }

                var smallest = left;
                var right = left + 1;

                if (right < count && IsBefore(_heap[right], _heap[left]))
                {
                    smallest = right;
                }

                if (!IsBefore(_heap[smallest], _heap[index]))
                {
                    break;
                }

                var temp = _heap[index];
                _heap[index] = _heap[smallest];
                _heap[smallest] = temp;
                index = smallest;
            }
        }

        private static bool IsBefore(HeapEntry a, HeapEntry b)
        {
            if (a.TriggerTime != b.TriggerTime)
            {
                return a.TriggerTime < b.TriggerTime;
            }

            return a.Id < b.Id;
        }
    }

    /// <summary>
    /// 驱动 <see cref="LogicTimerComponent"/> 随 <see cref="Scene.FixedUpdate"/> 自动推进的固定帧系统。
    /// 仅当 <see cref="LogicTimerComponent.FixedDeltaTime"/> 大于 0 且未暂停时执行推进。
    /// </summary>
    [Entity]
    public sealed class LogicTimerFixedUpdateSystem : FixedUpdateSystem<LogicTimerComponent>
    {
        protected override void FixedUpdate(LogicTimerComponent self)
        {
            if (self.FixedDeltaTime > FixedPoint64.Zero && !self.IsPaused)
            {
                self.Tick(self.FixedDeltaTime);
            }
        }
    }
}
