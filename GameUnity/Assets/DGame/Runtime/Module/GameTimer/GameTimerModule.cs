using System;
using System.Collections.Generic;

namespace DGame
{
    internal sealed class GameTimerModule : Module, IUpdateModule, IGameTimerModule
    {
        private const float MIN_LOOP_INTERVAL = 0.0001f;

        private readonly struct HeapEntry
        {
            public readonly TimerNode Node;
            public readonly int Version;
            public readonly double ExpireTime;

            public HeapEntry(TimerNode node, int version, double expireTime)
            {
                Node = node;
                Version = version;
                ExpireTime = expireTime;
            }
        }

        private sealed class TimerNode
        {
            public int TimerID;
            public int HeapVersion;
            public int HeapIndex;
            public float IntervalTime;
            public double ExpireTime;
            public double PausedRemaining;
            public int LoopCount;
            public bool IsLoop;
            public bool HasLoopCount;
            public bool IsRunning;
            public bool IsUnscaled;
            public TimerHandler LegacyHandler;
            public object[] Args;
            public Action ActionHandler;
            public Action<object, long> StateHandler;
            public object State;
            public long Param;

            public void Reset()
            {
                TimerID = 0;
                HeapVersion = 0;
                HeapIndex = -1;
                IntervalTime = 0f;
                ExpireTime = 0d;
                PausedRemaining = 0d;
                LoopCount = 0;
                IsLoop = false;
                HasLoopCount = false;
                IsRunning = false;
                IsUnscaled = false;
                LegacyHandler = null;
                Args = null;
                ActionHandler = null;
                StateHandler = null;
                State = null;
                Param = 0;
            }
        }

        private int m_timerID;
        private int m_versionGenerator;
        private double m_scaledTime;
        private double m_unscaledTime;
        private bool m_isUpdatingScaled;
        private bool m_isUpdatingUnscaled;

        private readonly Dictionary<int, TimerNode> m_timersById = new Dictionary<int, TimerNode>();
        private readonly Stack<TimerNode> m_nodePool = new Stack<TimerNode>();
        private readonly List<HeapEntry> m_scaledHeap = new List<HeapEntry>();
        private readonly List<HeapEntry> m_unscaledHeap = new List<HeapEntry>();
        private readonly List<HeapEntry> m_deferredScaled = new List<HeapEntry>();
        private readonly List<HeapEntry> m_deferredUnscaled = new List<HeapEntry>();

        public int GlobalTimerID => ++m_timerID;

        public int ActiveCount => m_timersById.Count;

        public int ScheduledCount => m_scaledHeap.Count + m_unscaledHeap.Count;

        #region override

        public override void OnCreate()
        {
        }

        public void Update(float elapseSeconds, float realElapseSeconds)
        {
            if (elapseSeconds > 0f)
            {
                m_scaledTime += elapseSeconds;
            }

            if (realElapseSeconds > 0f)
            {
                m_unscaledTime += realElapseSeconds;
            }

            UpdateHeap(m_scaledHeap, m_deferredScaled, m_scaledTime, false);
            UpdateHeap(m_unscaledHeap, m_deferredUnscaled, m_unscaledTime, true);
        }

        public override void OnDestroy()
        {
            DestroyAllGameTimer();
            DestroyAllSystemTimer();
            m_nodePool.Clear();
            m_scaledTime = 0d;
            m_unscaledTime = 0d;
            m_timerID = 0;
            m_versionGenerator = 0;
        }

        #endregion

        #region Control & Query

        public bool IsValid(GameTimer timer)
        {
            return timer.TimerID > 0 && m_timersById.ContainsKey(timer.TimerID);
        }

        public void Pause(GameTimer timer)
        {
            if (!TryGetNode(timer, out var node) || !node.IsRunning)
            {
                return;
            }

            var now = node.IsUnscaled ? m_unscaledTime : m_scaledTime;
            var remaining = node.ExpireTime - now;
            node.PausedRemaining = remaining > 0d ? remaining : 0d;
            node.IsRunning = false;
            node.HeapVersion++;
            RemoveFromHeap(GetHeap(node.IsUnscaled), node);
        }

        public void Resume(GameTimer timer)
        {
            if (!TryGetNode(timer, out var node) || node.IsRunning)
            {
                return;
            }

            var now = node.IsUnscaled ? m_unscaledTime : m_scaledTime;
            node.IsRunning = true;
            node.HeapVersion++;
            node.ExpireTime = now + node.PausedRemaining;
            node.PausedRemaining = 0d;
            EnqueueEntry(node, now);
        }

        public bool IsRunning(GameTimer timer)
        {
            return TryGetNode(timer, out var node) && node.IsRunning;
        }

        public float GetTimerLeft(GameTimer timer)
        {
            if (!TryGetNode(timer, out var node))
            {
                return 0f;
            }

            if (!node.IsRunning)
            {
                return (float)node.PausedRemaining;
            }

            var now = node.IsUnscaled ? m_unscaledTime : m_scaledTime;
            var remaining = node.ExpireTime - now;
            return remaining > 0d ? (float)remaining : 0f;
        }

        public void Restart(GameTimer timer)
        {
            if (!TryGetNode(timer, out var node))
            {
                return;
            }

            var now = node.IsUnscaled ? m_unscaledTime : m_scaledTime;
            RemoveFromHeap(GetHeap(node.IsUnscaled), node);
            node.IsRunning = true;
            node.PausedRemaining = 0d;
            node.HeapVersion++;
            node.ExpireTime = now + node.IntervalTime;
            EnqueueEntry(node, now);
        }

        public void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled, TimerHandler handler)
        {
            if (!TryGetNode(timer, out var node))
            {
                return;
            }

            node.LegacyHandler = handler;
            node.ActionHandler = null;
            node.StateHandler = null;
            node.State = null;
            node.Param = 0;
            ResetNodeSchedule(node, interval, isLoop, isUnscaled);
        }

        public void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled, Action handler)
        {
            if (!TryGetNode(timer, out var node))
            {
                return;
            }

            node.LegacyHandler = null;
            node.Args = null;
            node.ActionHandler = handler;
            node.StateHandler = null;
            node.State = null;
            node.Param = 0;
            ResetNodeSchedule(node, interval, isLoop, isUnscaled);
        }

        public void Reset(GameTimer timer, float interval, bool isLoop, bool isUnscaled)
        {
            if (!TryGetNode(timer, out var node))
            {
                return;
            }

            ResetNodeSchedule(node, interval, isLoop, isUnscaled);
        }

        #endregion

        #region CreateTimer

        public GameTimer CreateLoopCountGameTimer(float interval, int loopCount, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, false, true, true, loopCount, handler, args, null, null, null, 0);
        }

        public GameTimer CreateLoopCountGameTimer(float interval, int loopCount, Action handler)
        {
            return CreateTimer(interval, false, true, true, loopCount, null, null, handler, null, null, 0);
        }

        public GameTimer CreateLoopCountGameTimer(float interval, int loopCount, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, false, true, true, loopCount, null, null, null, handler, state, param);
        }

        public GameTimer CreateLoopGameTimer(float interval, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, false, true, false, 0, handler, args, null, null, null, 0);
        }

        public GameTimer CreateLoopGameTimer(float interval, Action handler)
        {
            return CreateTimer(interval, false, true, false, 0, null, null, handler, null, null, 0);
        }

        public GameTimer CreateLoopGameTimer(float interval, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, false, true, false, 0, null, null, null, handler, state, param);
        }

        public GameTimer CreateOnceGameTimer(float interval, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, false, false, false, 0, handler, args, null, null, null, 0);
        }

        public GameTimer CreateOnceGameTimer(float interval, Action handler)
        {
            return CreateTimer(interval, false, false, false, 0, null, null, handler, null, null, 0);
        }

        public GameTimer CreateOnceGameTimer(float interval, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, false, false, false, 0, null, null, null, handler, state, param);
        }

        public GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, true, true, true, loopCount, handler, args, null, null, null, 0);
        }

        public GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, Action handler)
        {
            return CreateTimer(interval, true, true, true, loopCount, null, null, handler, null, null, 0);
        }

        public GameTimer CreateUnscaledLoopCountGameTimer(float interval, int loopCount, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, true, true, true, loopCount, null, null, null, handler, state, param);
        }

        public GameTimer CreateUnscaledLoopGameTimer(float interval, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, true, true, false, 0, handler, args, null, null, null, 0);
        }

        public GameTimer CreateUnscaledLoopGameTimer(float interval, Action handler)
        {
            return CreateTimer(interval, true, true, false, 0, null, null, handler, null, null, 0);
        }

        public GameTimer CreateUnscaledLoopGameTimer(float interval, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, true, true, false, 0, null, null, null, handler, state, param);
        }

        public GameTimer CreateUnscaledOnceGameTimer(float interval, TimerHandler handler, object[] args = null)
        {
            return CreateTimer(interval, true, false, false, 0, handler, args, null, null, null, 0);
        }

        public GameTimer CreateUnscaledOnceGameTimer(float interval, Action handler)
        {
            return CreateTimer(interval, true, false, false, 0, null, null, handler, null, null, 0);
        }

        public GameTimer CreateUnscaledOnceGameTimer(float interval, Action<object, long> handler, object state, long param = 0)
        {
            return CreateTimer(interval, true, false, false, 0, null, null, null, handler, state, param);
        }

        #endregion

        #region DestroyGameTimer

        public void DestroyGameTimer(GameTimer timer)
        {
            if (timer.TimerID <= 0 || !m_timersById.Remove(timer.TimerID, out var node))
            {
                return;
            }

            RemoveFromHeap(GetHeap(node.IsUnscaled), node);
            ReturnNode(node);
        }

        public void DestroyAllGameTimer()
        {
            if (m_timersById.Count > 0)
            {
                foreach (var node in m_timersById.Values)
                {
                    ReturnNode(node);
                }

                m_timersById.Clear();
            }

            m_scaledHeap.Clear();
            m_unscaledHeap.Clear();
            m_deferredScaled.Clear();
            m_deferredUnscaled.Clear();
        }

        #endregion

        #region Core Scheduling

        private GameTimer CreateTimer(
            float interval,
            bool isUnscaled,
            bool isLoop,
            bool hasLoopCount,
            int loopCount,
            TimerHandler legacyHandler,
            object[] args,
            Action actionHandler,
            Action<object, long> stateHandler,
            object state,
            long param)
        {
            if (legacyHandler == null && actionHandler == null && stateHandler == null)
            {
                return GameTimer.None;
            }

            if (hasLoopCount && loopCount <= 0)
            {
                return GameTimer.None;
            }

            if (isLoop && interval <= 0f)
            {
                DLogger.Warning($"GameTimerModule 循环计时器间隔必须大于 0，已自动修正为 {MIN_LOOP_INTERVAL}s（原值 {interval}）。");
                interval = MIN_LOOP_INTERVAL;
            }

            var delay = interval > 0f ? interval : 0f;
            var now = isUnscaled ? m_unscaledTime : m_scaledTime;

            var node = RentNode();
            node.TimerID = GlobalTimerID;
            node.HeapVersion = ++m_versionGenerator;
            node.HeapIndex = -1;
            node.IntervalTime = delay;
            node.ExpireTime = now + delay;
            node.PausedRemaining = 0d;
            node.LoopCount = hasLoopCount ? loopCount : 0;
            node.IsLoop = isLoop;
            node.HasLoopCount = hasLoopCount;
            node.IsRunning = true;
            node.IsUnscaled = isUnscaled;
            node.LegacyHandler = legacyHandler;
            node.Args = args;
            node.ActionHandler = actionHandler;
            node.StateHandler = stateHandler;
            node.State = state;
            node.Param = param;

            m_timersById.Add(node.TimerID, node);
            EnqueueEntry(node, now);
            return new GameTimer(node.TimerID);
        }

        private void ResetNodeSchedule(TimerNode node, float interval, bool isLoop, bool isUnscaled)
        {
            if (isLoop && interval <= 0f)
            {
                DLogger.Warning($"GameTimerModule 循环计时器间隔必须大于 0，已自动修正为 {MIN_LOOP_INTERVAL}s（原值 {interval}）。");
                interval = MIN_LOOP_INTERVAL;
            }

            RemoveFromHeap(GetHeap(node.IsUnscaled), node);

            var delay = interval > 0f ? interval : 0f;
            var now = isUnscaled ? m_unscaledTime : m_scaledTime;
            node.IntervalTime = delay;
            node.IsLoop = isLoop;
            node.HasLoopCount = false;
            node.LoopCount = 0;
            node.IsUnscaled = isUnscaled;
            node.IsRunning = true;
            node.PausedRemaining = 0d;
            node.HeapVersion++;
            node.ExpireTime = now + delay;
            EnqueueEntry(node, now);
        }

        private void UpdateHeap(List<HeapEntry> heap, List<HeapEntry> deferred, double now, bool isUnscaled)
        {
            if (isUnscaled)
            {
                m_isUpdatingUnscaled = true;
            }
            else
            {
                m_isUpdatingScaled = true;
            }

            try
            {
                while (heap.Count > 0)
                {
                    var top = heap[0];

                    if (top.ExpireTime > now)
                    {
                        break;
                    }

                    var node = top.Node;
                    PopHeap(heap);

                    if (node.HeapVersion != top.Version || !node.IsRunning)
                    {
                        continue;
                    }

                    var timerId = node.TimerID;
                    var legacyHandler = node.LegacyHandler;
                    var args = node.Args;
                    var actionHandler = node.ActionHandler;
                    var stateHandler = node.StateHandler;
                    var state = node.State;
                    var param = node.Param;

                    if (node.IsLoop)
                    {
                        if (node.HasLoopCount)
                        {
                            node.LoopCount--;

                            if (node.LoopCount <= 0)
                            {
                                m_timersById.Remove(timerId);
                                ReturnNode(node);
                            }
                            else
                            {
                                RescheduleLoop(heap, node, now);
                            }
                        }
                        else
                        {
                            RescheduleLoop(heap, node, now);
                        }
                    }
                    else
                    {
                        m_timersById.Remove(timerId);
                        ReturnNode(node);
                    }

                    InvokeCallback(timerId, legacyHandler, args, actionHandler, stateHandler, state, param);
                }
            }
            finally
            {
                if (isUnscaled)
                {
                    m_isUpdatingUnscaled = false;
                }
                else
                {
                    m_isUpdatingScaled = false;
                }

                FlushDeferred(heap, deferred, isUnscaled);
            }
        }

        private static void RescheduleLoop(List<HeapEntry> heap, TimerNode node, double now)
        {
            // 正常节奏按固定周期推进；卡顿落后超过一整轮时从当前时间重排，避免单帧连发。
            var next = node.ExpireTime + node.IntervalTime;

            if (next <= now)
            {
                next = now + node.IntervalTime;
            }

            node.ExpireTime = next;
            PushHeap(heap, new HeapEntry(node, node.HeapVersion, next));
        }

        private static void InvokeCallback(
            int timerId,
            TimerHandler legacyHandler,
            object[] args,
            Action actionHandler,
            Action<object, long> stateHandler,
            object state,
            long param)
        {
            try
            {
                if (stateHandler != null)
                {
                    stateHandler(state, param);
                }
                else if (actionHandler != null)
                {
                    actionHandler();
                }
                else
                {
                    legacyHandler?.Invoke(args);
                }
            }
            catch (Exception e)
            {
                DLogger.Error($"GameTimerModule Timer #{timerId} Callback Error: {e}");
            }
        }

        private void FlushDeferred(List<HeapEntry> heap, List<HeapEntry> deferred, bool isUnscaled)
        {
            if (deferred.Count == 0)
            {
                return;
            }

            for (var index = 0; index < deferred.Count; index++)
            {
                var entry = deferred[index];

                if (!m_timersById.TryGetValue(entry.Node.TimerID, out var node) ||
                    node != entry.Node ||
                    node.HeapVersion != entry.Version ||
                    !node.IsRunning ||
                    node.IsUnscaled != isUnscaled)
                {
                    continue;
                }

                PushHeap(heap, entry);
            }

            deferred.Clear();
        }

        private void EnqueueEntry(TimerNode node, double now)
        {
            var entry = new HeapEntry(node, node.HeapVersion, node.ExpireTime);
            var isUpdating = node.IsUnscaled ? m_isUpdatingUnscaled : m_isUpdatingScaled;

            // 在 Update 回调内新建或恢复的零延迟条目延后到本帧结束后入堆，防止同帧重入死循环。
            if (isUpdating && entry.ExpireTime <= now)
            {
                var deferred = node.IsUnscaled ? m_deferredUnscaled : m_deferredScaled;
                deferred.Add(entry);
                return;
            }

            PushHeap(GetHeap(node.IsUnscaled), entry);
        }

        private List<HeapEntry> GetHeap(bool isUnscaled)
        {
            return isUnscaled ? m_unscaledHeap : m_scaledHeap;
        }

        private bool TryGetNode(GameTimer timer, out TimerNode node)
        {
            if (timer.TimerID <= 0)
            {
                node = null;
                return false;
            }

            return m_timersById.TryGetValue(timer.TimerID, out node);
        }

        private TimerNode RentNode()
        {
            return m_nodePool.Count > 0 ? m_nodePool.Pop() : new TimerNode();
        }

        private void ReturnNode(TimerNode node)
        {
            node.Reset();
            m_nodePool.Push(node);
        }

        private static void PushHeap(List<HeapEntry> heap, HeapEntry entry)
        {
            var index = heap.Count;
            entry.Node.HeapIndex = index;
            heap.Add(entry);
            SiftUp(heap, index);
        }

        private static void PopHeap(List<HeapEntry> heap)
        {
            var lastIndex = heap.Count - 1;

            if (lastIndex <= 0)
            {
                if (lastIndex == 0)
                {
                    heap[0].Node.HeapIndex = -1;
                }

                heap.Clear();
                return;
            }

            heap[0].Node.HeapIndex = -1;
            heap[0] = heap[lastIndex];
            heap.RemoveAt(lastIndex);
            heap[0].Node.HeapIndex = 0;
            SiftDown(heap, 0);
        }

        private static void RemoveFromHeap(List<HeapEntry> heap, TimerNode node)
        {
            var index = node.HeapIndex;

            if (index < 0)
            {
                return;
            }

            var lastIndex = heap.Count - 1;
            node.HeapIndex = -1;

            if (index == lastIndex)
            {
                heap.RemoveAt(lastIndex);
                return;
            }

            heap[index] = heap[lastIndex];
            heap.RemoveAt(lastIndex);
            heap[index].Node.HeapIndex = index;

            if (index > 0 && IsBefore(heap[index], heap[(index - 1) >> 1]))
            {
                SiftUp(heap, index);
            }
            else
            {
                SiftDown(heap, index);
            }
        }

        private static void SiftUp(List<HeapEntry> heap, int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) >> 1;

                if (!IsBefore(heap[index], heap[parent]))
                {
                    break;
                }

                var temp = heap[parent];
                heap[parent] = heap[index];
                heap[index] = temp;
                heap[parent].Node.HeapIndex = parent;
                heap[index].Node.HeapIndex = index;
                index = parent;
            }
        }

        private static void SiftDown(List<HeapEntry> heap, int index)
        {
            var count = heap.Count;

            while (true)
            {
                var left = (index << 1) + 1;

                if (left >= count)
                {
                    break;
                }

                var smallest = left;
                var right = left + 1;

                if (right < count && IsBefore(heap[right], heap[left]))
                {
                    smallest = right;
                }

                if (!IsBefore(heap[smallest], heap[index]))
                {
                    break;
                }

                var temp = heap[index];
                heap[index] = heap[smallest];
                heap[smallest] = temp;
                heap[smallest].Node.HeapIndex = smallest;
                heap[index].Node.HeapIndex = index;
                index = smallest;
            }
        }

        private static bool IsBefore(HeapEntry a, HeapEntry b)
        {
            if (a.ExpireTime != b.ExpireTime)
            {
                return a.ExpireTime < b.ExpireTime;
            }

            return a.Node.TimerID < b.Node.TimerID;
        }

        #endregion

        #region SystemTimer

        private readonly List<System.Timers.Timer> m_tickers = new List<System.Timers.Timer>();

        /// <summary>
        /// 创建一个一秒触发一次的Loop系统计时器。
        /// </summary>
        /// <param name="callback">计时器回调。</param>
        public System.Timers.Timer CreateSystemTimer(Action<object, System.Timers.ElapsedEventArgs> callback)
        {
            int interval = 1000;
            var timerTick = new System.Timers.Timer(interval);
            timerTick.AutoReset = true;
            timerTick.Enabled = true;
            timerTick.Elapsed += new System.Timers.ElapsedEventHandler(callback);
            m_tickers.Add(timerTick);
            return timerTick;
        }

        public void DestroyAllSystemTimer()
        {
            foreach (var ticker in m_tickers)
            {
                if (ticker != null)
                {
                    ticker.Stop();
                    ticker.Dispose();
                }
            }

            m_tickers.Clear();
        }

        #endregion
    }
}
