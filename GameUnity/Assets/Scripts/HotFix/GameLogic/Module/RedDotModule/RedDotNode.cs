using System;
using System.Collections.Generic;

namespace GameLogic
{
    /// <summary>
    /// 红点节点 - 高性能数据结构（静态子节点切片 + O(1) 增量聚合 + 零 GC 单槽/懒列表监听）
    /// </summary>
    public sealed class RedDotNode
    {
        #region Fields

        internal readonly RedDotModule m_owner;
        internal int m_staticChildStart;
        internal int m_staticChildCount;
        internal int m_depth;
        internal int m_value;
        internal int m_nonZeroChildCount;
        internal int m_lastNotifiedValue;
        internal bool m_inNotifyQueue;
        internal bool m_needRecalc;
        internal bool m_inRecalcQueue;

        private RedDotAggregateStrategy m_aggregateStrategy;
        private List<RedDotNode> m_dynamicChildren;

        // 0~1 个监听者直接走单槽字段（零集合分配、零多播委托分配）；>=2 时升级到复用的懒分配 List
        private Action<RedDotNode> m_singleListener;
        private List<Action<RedDotNode>> m_listeners;
        private int m_listenerCount;
        private bool m_isNotifying;
        private bool m_hasPendingRemovals;

        #endregion

        #region Properties

        /// <summary>
        /// 节点唯一标识
        /// </summary>
        public int Id { get; private set; }

        /// <summary>
        /// 节点完整路径（如 "Main/Mail/System"）
        /// </summary>
        public string Path { get; private set; }

        /// <summary>
        /// 节点名称（路径最后一段）
        /// </summary>
        public string Name { get; private set; }

        /// <summary>
        /// 红点类型
        /// </summary>
        public RedDotType Type { get; set; }

        /// <summary>
        /// 节点深度（Root 为 0）
        /// </summary>
        public int Depth => m_depth;

        /// <summary>
        /// 聚合策略（运行时修改会自动重新校准当前节点及祖先数值）
        /// </summary>
        public RedDotAggregateStrategy AggregateStrategy
        {
            get => m_aggregateStrategy;
            set
            {
                if (m_aggregateStrategy == value)
                {
                    return;
                }

                m_aggregateStrategy = value;
                if (!IsLeaf)
                {
                    RecalculateImmediateAndPropagate();
                }
            }
        }

        /// <summary>
        /// 红点数值（0表示无红点；支持写后即读强一致）
        /// </summary>
        public int Value
        {
            get
            {
                if (m_owner != null && m_owner.HasPendingRecalc)
                {
                    m_owner.FlushRecalcOnly();
                }

                return m_value;
            }
        }

        /// <summary>
        /// 是否显示红点
        /// </summary>
        public bool IsShow => Value > 0;

        /// <summary>
        /// 是否为叶子节点
        /// </summary>
        public bool IsLeaf => ChildCount == 0;

        /// <summary>
        /// 父节点
        /// </summary>
        public RedDotNode Parent { get; internal set; }

        /// <summary>
        /// 子节点数量
        /// </summary>
        public int ChildCount => m_staticChildCount + (m_dynamicChildren != null ? m_dynamicChildren.Count : 0);

        /// <summary>
        /// 是否存在待结算或待通知的脏状态
        /// </summary>
        public bool IsDirty => m_needRecalc || m_inNotifyQueue;

        /// <summary>
        /// 是否有活跃监听者
        /// </summary>
        internal bool HasListeners => m_listenerCount > 0;

        #endregion

        #region Constructor

        public RedDotNode(int id, string path, string name)
            : this(null, id, path, name, RedDotType.Dot, RedDotAggregateStrategy.Or, 0, 0, 0)
        {
        }

        internal RedDotNode(
            RedDotModule owner,
            int id,
            string path,
            string name,
            RedDotType type,
            RedDotAggregateStrategy strategy,
            int depth,
            int staticChildStart,
            int staticChildCount)
        {
            m_owner = owner;
            Id = id;
            Path = path;
            Name = name;
            Type = type;
            m_aggregateStrategy = strategy;
            m_depth = depth;
            m_staticChildStart = staticChildStart;
            m_staticChildCount = staticChildCount;
            m_value = 0;
            m_nonZeroChildCount = 0;
            m_lastNotifiedValue = 0;
        }

        #endregion

        #region Tree Operations

        /// <summary>
        /// 添加动态子节点
        /// </summary>
        public void AddChild(RedDotNode child)
        {
            if (child == null || child == this || child.Parent == this)
            {
                return;
            }

            if (ContainsChild(child))
            {
                return;
            }

            bool wasLeafWithValue = IsLeaf && m_value > 0;
            int prevValue = m_value;

            m_dynamicChildren ??= new List<RedDotNode>(4);
            m_dynamicChildren.Add(child);
            child.Parent = this;
            child.UpdateSubtreeDepth(m_depth + 1);

            if (wasLeafWithValue)
            {
                // 从有值的叶子转变为父节点，重新按子节点聚合
                RecalculateImmediateAndPropagate();
            }
            else if (child.m_value > 0)
            {
                OnChildValueChanged(0, child.m_value);
            }
            else if (prevValue != m_value)
            {
                EnqueueNotifyIfNeeded();
            }
        }

        /// <summary>
        /// 移除子节点
        /// </summary>
        public void RemoveChild(RedDotNode child)
        {
            if (child == null)
            {
                return;
            }

            bool removed = false;
            if (m_dynamicChildren != null && m_dynamicChildren.Remove(child))
            {
                removed = true;
            }
            else if (m_staticChildCount > 0 && m_owner != null)
            {
                // 极少发生的静态子节点移除：将剩余静态子节点迁入动态列表以保持结构完整
                int foundIndex = -1;
                for (int i = 0; i < m_staticChildCount; i++)
                {
                    if (m_owner.GetStaticChild(m_staticChildStart + i) == child)
                    {
                        foundIndex = i;
                        break;
                    }
                }

                if (foundIndex >= 0)
                {
                    m_dynamicChildren ??= new List<RedDotNode>(Math.Max(4, m_staticChildCount - 1));
                    for (int i = 0; i < m_staticChildCount; i++)
                    {
                        if (i != foundIndex)
                        {
                            m_dynamicChildren.Add(m_owner.GetStaticChild(m_staticChildStart + i));
                        }
                    }
                    m_staticChildStart = 0;
                    m_staticChildCount = 0;
                    removed = true;
                }
            }

            if (!removed)
            {
                return;
            }

            int removedChildValue = child.Value;
            child.Parent = null;

            if (removedChildValue > 0)
            {
                OnChildValueChanged(removedChildValue, 0);
            }
        }

        /// <summary>
        /// 获取指定下标的子节点
        /// </summary>
        public RedDotNode GetChild(int index)
        {
            if (index < 0)
            {
                return null;
            }

            if (index < m_staticChildCount)
            {
                return m_owner.GetStaticChild(m_staticChildStart + index);
            }

            int dynIndex = index - m_staticChildCount;
            if (m_dynamicChildren != null && dynIndex < m_dynamicChildren.Count)
            {
                return m_dynamicChildren[dynIndex];
            }

            return null;
        }

        /// <summary>
        /// 根据名称获取子节点
        /// </summary>
        public RedDotNode GetChildByName(string name)
        {
            for (int i = 0; i < m_staticChildCount; i++)
            {
                var child = m_owner.GetStaticChild(m_staticChildStart + i);
                if (child != null && child.Name == name)
                {
                    return child;
                }
            }

            if (m_dynamicChildren != null)
            {
                for (int i = 0; i < m_dynamicChildren.Count; i++)
                {
                    if (m_dynamicChildren[i].Name == name)
                    {
                        return m_dynamicChildren[i];
                    }
                }
            }

            return null;
        }

        private bool ContainsChild(RedDotNode target)
        {
            for (int i = 0; i < m_staticChildCount; i++)
            {
                if (m_owner.GetStaticChild(m_staticChildStart + i) == target)
                {
                    return true;
                }
            }

            return m_dynamicChildren != null && m_dynamicChildren.Contains(target);
        }

        private void UpdateSubtreeDepth(int newDepth)
        {
            m_depth = newDepth;
            if (m_owner != null && newDepth > m_owner.MaxDepth)
            {
                m_owner.MaxDepth = newDepth;
            }

            int count = ChildCount;
            for (int i = 0; i < count; i++)
            {
                GetChild(i)?.UpdateSubtreeDepth(newDepth + 1);
            }
        }

        #endregion

        #region Value Operations

        /// <summary>
        /// 设置红点数值（仅叶子节点可调用）
        /// </summary>
        public void SetValue(int value)
        {
            if (!IsLeaf)
            {
                DGame.DLogger.Warning($"[RedDot] 只有叶子节点可以直接设置数值: {Path}");
                return;
            }

            if (value < 0)
            {
                value = 0;
            }

            int oldValue = m_value;
            if (oldValue == value)
            {
                return;
            }

            m_value = value;
            EnqueueNotifyIfNeeded();
            Parent?.OnChildValueChanged(oldValue, value);
        }

        /// <summary>
        /// 增加红点数值
        /// </summary>
        public void AddValue(int delta)
        {
            SetValue(m_value + delta);
        }

        /// <summary>
        /// 清除红点
        /// </summary>
        public void Clear()
        {
            SetValue(0);
        }

        /// <summary>
        /// 原地恢复静态节点至初始编译期状态（用于 Reset/Re-init 零 GC 复用）
        /// </summary>
        internal void ResetStaticState(
            RedDotType type,
            RedDotAggregateStrategy strategy,
            int depth,
            int staticChildStart,
            int staticChildCount,
            RedDotNode parent)
        {
            RemoveAllListeners();
            m_dynamicChildren?.Clear();
            Type = type;
            m_aggregateStrategy = strategy;
            m_depth = depth;
            m_staticChildStart = staticChildStart;
            m_staticChildCount = staticChildCount;
            Parent = parent;
            m_value = 0;
            m_nonZeroChildCount = 0;
            m_lastNotifiedValue = 0;
            m_inNotifyQueue = false;
            m_needRecalc = false;
            m_inRecalcQueue = false;
        }

        /// <summary>
        /// ClearAll 专用极速清零（由 RedDotModule 统一清零全树，避免逐个叶子冒泡）
        /// </summary>
        internal void ForceClearForResetAll()
        {
            bool changed = m_value != 0;
            m_value = 0;
            m_nonZeroChildCount = 0;
            m_needRecalc = false;
            m_inRecalcQueue = false;
            if (changed)
            {
                EnqueueNotifyIfNeeded();
            }
        }

        #endregion

        #region Aggregation & Deferred Dirty Update

        internal void OnChildValueChanged(int oldChildValue, int newChildValue)
        {
            if (oldChildValue == 0 && newChildValue > 0)
            {
                m_nonZeroChildCount++;
            }
            else if (oldChildValue > 0 && newChildValue == 0)
            {
                if (m_nonZeroChildCount > 0)
                {
                    m_nonZeroChildCount--;
                }
            }

            if (m_needRecalc)
            {
                return;
            }

            switch (m_aggregateStrategy)
            {
                case RedDotAggregateStrategy.Sum:
                    {
                        int oldVal = m_value;
                        int newVal = oldVal + (newChildValue - oldChildValue);
                        if (newVal < 0)
                        {
                            newVal = 0;
                        }

                        if (oldVal != newVal)
                        {
                            m_value = newVal;
                            EnqueueNotifyIfNeeded();
                            Parent?.OnChildValueChanged(oldVal, newVal);
                        }
                        break;
                    }

                case RedDotAggregateStrategy.Or:
                    {
                        int oldVal = m_value;
                        int newVal = m_nonZeroChildCount > 0 ? 1 : 0;
                        if (oldVal != newVal)
                        {
                            m_value = newVal;
                            EnqueueNotifyIfNeeded();
                            Parent?.OnChildValueChanged(oldVal, newVal);
                        }
                        break;
                    }

                case RedDotAggregateStrategy.Max:
                    {
                        int oldVal = m_value;
                        if (newChildValue > oldVal)
                        {
                            m_value = newChildValue;
                            EnqueueNotifyIfNeeded();
                            Parent?.OnChildValueChanged(oldVal, newChildValue);
                        }
                        else if (oldChildValue == oldVal && newChildValue < oldVal)
                        {
                            MarkNeedRecalc();
                        }
                        break;
                    }
            }
        }

        /// <summary>
        /// 重新计算数值（供手动调用或框架按深度结算 Max 下降时使用）
        /// </summary>
        public void Recalculate()
        {
            if (IsLeaf)
            {
                m_needRecalc = false;
                return;
            }

            RecalculateImmediateAndPropagate();
        }

        internal void ExecuteDeferredRecalc()
        {
            m_inRecalcQueue = false;
            if (!m_needRecalc)
            {
                return;
            }

            m_needRecalc = false;
            if (IsLeaf)
            {
                return;
            }

            int oldVal = m_value;
            int newVal = ComputeAggregatedValueAndSyncNonZero();
            if (oldVal != newVal)
            {
                m_value = newVal;
                EnqueueNotifyIfNeeded();
                Parent?.OnChildValueChanged(oldVal, newVal);
            }
        }

        private void RecalculateImmediateAndPropagate()
        {
            m_needRecalc = false;
            int oldVal = m_value;
            int newVal = ComputeAggregatedValueAndSyncNonZero();
            if (oldVal != newVal)
            {
                m_value = newVal;
                EnqueueNotifyIfNeeded();
                Parent?.OnChildValueChanged(oldVal, newVal);
            }
        }

        private int ComputeAggregatedValueAndSyncNonZero()
        {
            int nonZero = 0;
            int sum = 0;
            int max = 0;

            for (int i = 0; i < m_staticChildCount; i++)
            {
                int v = m_owner.GetStaticChild(m_staticChildStart + i).m_value;
                if (v > 0)
                {
                    nonZero++;
                    sum += v;
                    if (v > max)
                    {
                        max = v;
                    }
                }
            }

            if (m_dynamicChildren != null)
            {
                for (int i = 0; i < m_dynamicChildren.Count; i++)
                {
                    int v = m_dynamicChildren[i].m_value;
                    if (v > 0)
                    {
                        nonZero++;
                        sum += v;
                        if (v > max)
                        {
                            max = v;
                        }
                    }
                }
            }

            m_nonZeroChildCount = nonZero;

            switch (m_aggregateStrategy)
            {
                case RedDotAggregateStrategy.Sum:
                    return sum;
                case RedDotAggregateStrategy.Or:
                    return nonZero > 0 ? 1 : 0;
                case RedDotAggregateStrategy.Max:
                    return max;
                default:
                    return 0;
            }
        }

        private void MarkNeedRecalc()
        {
            if (m_needRecalc)
            {
                return;
            }

            m_needRecalc = true;
            if (m_owner != null)
            {
                m_owner.EnqueueRecalc(this);
            }
            else
            {
                // 独立构造未挂属 RedDotModule 时直接同步重算
                RecalculateImmediateAndPropagate();
            }
        }

        private void EnqueueNotifyIfNeeded()
        {
            if (m_listenerCount <= 0)
            {
                return;
            }

            if (m_owner != null)
            {
                m_owner.EnqueueNotify(this);
            }
            else
            {
                if (m_value != m_lastNotifiedValue)
                {
                    m_lastNotifiedValue = m_value;
                    NotifyValueChanged();
                }
            }
        }

        #endregion

        #region Event Listeners (Zero-GC)

        /// <summary>
        /// 添加值变化监听（零多播委托分配）
        /// </summary>
        public void AddListener(Action<RedDotNode> callback)
        {
            if (callback == null)
            {
                return;
            }

            if (m_listenerCount == 0 && !m_inNotifyQueue)
            {
                m_lastNotifiedValue = m_value;
            }

            if (m_listeners == null)
            {
                if (m_singleListener == null)
                {
                    m_singleListener = callback;
                    m_listenerCount = 1;
                    return;
                }

                if (m_singleListener == callback)
                {
                    return;
                }

                m_listeners = new List<Action<RedDotNode>>(4)
                {
                    m_singleListener,
                    callback
                };
                m_singleListener = null;
                m_listenerCount = 2;
                return;
            }

            for (int i = 0; i < m_listeners.Count; i++)
            {
                if (m_listeners[i] == callback)
                {
                    return;
                }
            }

            m_listeners.Add(callback);
            m_listenerCount++;
        }

        /// <summary>
        /// 移除值变化监听（零 GC，支持回调执行期间安全移除）
        /// </summary>
        public void RemoveListener(Action<RedDotNode> callback)
        {
            if (callback == null || m_listenerCount <= 0)
            {
                return;
            }

            if (m_listeners == null)
            {
                if (m_singleListener == callback)
                {
                    m_singleListener = null;
                    m_listenerCount = 0;
                }
                return;
            }

            for (int i = 0; i < m_listeners.Count; i++)
            {
                if (m_listeners[i] == callback)
                {
                    if (m_isNotifying)
                    {
                        m_listeners[i] = null;
                        m_hasPendingRemovals = true;
                    }
                    else
                    {
                        int lastIndex = m_listeners.Count - 1;
                        m_listeners[i] = m_listeners[lastIndex];
                        m_listeners.RemoveAt(lastIndex);
                    }
                    m_listenerCount--;
                    return;
                }
            }
        }

        /// <summary>
        /// 移除所有监听
        /// </summary>
        public void RemoveAllListeners()
        {
            m_singleListener = null;
            if (m_listeners != null)
            {
                if (m_isNotifying)
                {
                    for (int i = 0; i < m_listeners.Count; i++)
                    {
                        m_listeners[i] = null;
                    }
                    m_hasPendingRemovals = true;
                }
                else
                {
                    m_listeners.Clear();
                }
            }
            m_listenerCount = 0;
        }

        /// <summary>
        /// 通知值变化（由 FlushDirty 调用）
        /// </summary>
        internal void NotifyValueChanged()
        {
            if (m_listenerCount <= 0)
            {
                return;
            }

            if (m_listeners == null)
            {
                m_singleListener?.Invoke(this);
                return;
            }

            m_isNotifying = true;
            try
            {
                int count = m_listeners.Count;
                for (int i = 0; i < count; i++)
                {
                    m_listeners[i]?.Invoke(this);
                }
            }
            finally
            {
                m_isNotifying = false;
                if (m_hasPendingRemovals)
                {
                    m_hasPendingRemovals = false;
                    for (int i = m_listeners.Count - 1; i >= 0; i--)
                    {
                        if (m_listeners[i] == null)
                        {
                            int last = m_listeners.Count - 1;
                            m_listeners[i] = m_listeners[last];
                            m_listeners.RemoveAt(last);
                        }
                    }
                }
            }
        }

        #endregion

        #region Utility

        public override string ToString()
        {
            return $"[RedDotNode] Path={Path}, Value={Value}, Type={Type}, IsLeaf={IsLeaf}, ChildCount={ChildCount}";
        }

        #endregion
    }
}
