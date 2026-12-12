using System;
using System.Collections.Generic;
using System.Text;
using DGame;

namespace GameLogic
{
    /// <summary>
    /// 红点树管理模块（静态扁平数组 O(1) 寻址 + ILateUpdate 帧末脏标记合批）
    /// </summary>
    public sealed partial class RedDotModule : Singleton<RedDotModule>, ILateUpdate
    {
        #region Constants

        public const char PATH_SEPARATOR = '/';
        public const string ROOT_PATH = "Root";
        public const int ROOT_ID = 0;
        private const int DYNAMIC_ID_START = 10000;
        private const int MAX_FLUSH_PASSES = 8;

        #endregion

        #region Fields

        private RedDotNode[] m_staticNodes = Array.Empty<RedDotNode>();
        private int[] m_staticChildIds = Array.Empty<int>();

        private readonly Dictionary<int, RedDotNode> m_dynamicNodeDict = new Dictionary<int, RedDotNode>(16);
        private readonly Dictionary<string, int> m_dynamicPathToIdMap = new Dictionary<string, int>(16);
        private readonly List<string> m_pathCache = new List<string>(8);
        private readonly StringBuilder m_stringBuilder = new StringBuilder(128);

        // 帧末合批队列（双缓冲防止回调期间再次入队错乱）
        private List<RedDotNode> m_notifyQueue = new List<RedDotNode>(32);
        private List<RedDotNode> m_notifySwap = new List<RedDotNode>(32);
        private readonly List<RedDotNode> m_recalcQueue = new List<RedDotNode>(16);
        private readonly List<RedDotNode> m_unregisterBuffer = new List<RedDotNode>(16);

        private int m_nextAutoId = DYNAMIC_ID_START;

        #endregion

        #region Properties

        public RedDotNode Root { get; private set; }

        public int NodeCount => m_staticNodes.Length + m_dynamicNodeDict.Count;

        internal int MaxDepth { get; set; }

        internal bool HasPendingRecalc => m_recalcQueue.Count > 0;

        public bool HasPendingDirty => m_recalcQueue.Count > 0 || m_notifyQueue.Count > 0;

        #endregion

        #region Initialization & Lifecycle

        partial void RegisterAllStaticNodes();
        partial void TryGetStaticIdByPath(string path, ref int id, ref bool found);

        protected override void OnInit()
        {
            RegisterAllStaticNodes();
            if (Root == null)
            {
                InitFallbackRootOnly();
            }
        }

        /// <summary>
        /// 由编译期 Source Generator 生成的 RedDotPathDefine.RegisterAll() 调用，扁平直建整棵静态树。
        /// 已分配过静态节点数组时原地重置复用，实现 0 GC 重建。
        /// </summary>
        internal void InitializeStaticTree(RedDotStaticNodeDesc[] staticNodes, int[] staticChildIds, int maxDepth)
        {
            ClearPendingQueues();
            ClearDynamicNodes();

            if (staticNodes == null || staticNodes.Length == 0)
            {
                InitFallbackRootOnly();
                return;
            }

            int count = staticNodes.Length;
            m_staticChildIds = staticChildIds ?? Array.Empty<int>();
            MaxDepth = maxDepth;

            bool canReuse = m_staticNodes != null && m_staticNodes.Length == count;
            RedDotNode[] nodes = canReuse ? m_staticNodes : new RedDotNode[count];

            if (!canReuse)
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly var desc = ref staticNodes[i];
                    nodes[i] = new RedDotNode(
                        this,
                        desc.Id,
                        desc.Path,
                        desc.Name,
                        desc.Type,
                        desc.Strategy,
                        desc.Depth,
                        desc.ChildStart,
                        desc.ChildCount);
                }

                for (int i = 1; i < count; i++)
                {
                    int parentId = staticNodes[i].ParentId;
                    if ((uint)parentId < (uint)count)
                    {
                        nodes[i].Parent = nodes[parentId];
                    }
                }

                m_staticNodes = nodes;
            }
            else
            {
                // 补齐可能曾被 Unregister 置空的静态槽位
                for (int i = 0; i < count; i++)
                {
                    if (nodes[i] == null)
                    {
                        ref readonly var desc = ref staticNodes[i];
                        nodes[i] = new RedDotNode(
                            this,
                            desc.Id,
                            desc.Path,
                            desc.Name,
                            desc.Type,
                            desc.Strategy,
                            desc.Depth,
                            desc.ChildStart,
                            desc.ChildCount);
                    }
                }

                for (int i = 0; i < count; i++)
                {
                    ref readonly var desc = ref staticNodes[i];
                    RedDotNode parent = (uint)desc.ParentId < (uint)count ? nodes[desc.ParentId] : null;
                    nodes[i].ResetStaticState(
                        desc.Type,
                        desc.Strategy,
                        desc.Depth,
                        desc.ChildStart,
                        desc.ChildCount,
                        parent);
                }
            }

            Root = nodes[ROOT_ID];
        }

        /// <summary>
        /// 重置红点树（原地复用静态节点数组，零 GC；并清空全部动态节点与监听）
        /// </summary>
        public void Reset()
        {
            ClearPendingQueues();
            ClearDynamicNodes();

            if (m_staticNodes != null && m_staticNodes.Length > 0)
            {
                RegisterAllStaticNodes();
                return;
            }

            InitFallbackRootOnly();
        }

        private void ClearDynamicNodes()
        {
            if (m_dynamicNodeDict.Count > 0)
            {
                foreach (var kvp in m_dynamicNodeDict)
                {
                    kvp.Value?.RemoveAllListeners();
                }
                m_dynamicNodeDict.Clear();
            }

            if (m_dynamicPathToIdMap.Count > 0)
            {
                m_dynamicPathToIdMap.Clear();
            }

            m_nextAutoId = DYNAMIC_ID_START;
        }

        protected override void OnDestroy()
        {
            Reset();
        }

        /// <summary>
        /// 帧末统一结算所有脏红点并派发合批 UI 回调（由 SingletonSystem ILateUpdate 自动驱动）
        /// </summary>
        public void OnLateUpdate()
        {
            FlushDirty();
        }

        private void InitFallbackRootOnly()
        {
            var root = new RedDotNode(this, ROOT_ID, ROOT_PATH, ROOT_PATH, RedDotType.Dot, RedDotAggregateStrategy.Or, 0, 0, 0);
            m_staticNodes = new RedDotNode[] { root };
            m_staticChildIds = Array.Empty<int>();
            MaxDepth = 0;
            Root = root;
        }

        private void ClearPendingQueues()
        {
            for (int i = 0; i < m_notifyQueue.Count; i++)
            {
                m_notifyQueue[i].m_inNotifyQueue = false;
            }
            m_notifyQueue.Clear();

            for (int i = 0; i < m_recalcQueue.Count; i++)
            {
                m_recalcQueue[i].m_needRecalc = false;
                m_recalcQueue[i].m_inRecalcQueue = false;
            }
            m_recalcQueue.Clear();
        }

        internal RedDotNode GetStaticChild(int flatIndex)
        {
            return m_staticNodes[m_staticChildIds[flatIndex]];
        }

        #endregion

        #region Deferred Flush

        internal void EnqueueNotify(RedDotNode node)
        {
            if (node.m_inNotifyQueue)
            {
                return;
            }

            node.m_inNotifyQueue = true;
            m_notifyQueue.Add(node);
        }

        internal void EnqueueRecalc(RedDotNode node)
        {
            if (node.m_inRecalcQueue)
            {
                return;
            }

            node.m_inRecalcQueue = true;
            m_recalcQueue.Add(node);
        }

        /// <summary>
        /// 仅结算需要重算的节点数值（用于写后即读一致性，不提前破坏帧末回调合批）
        /// </summary>
        internal void FlushRecalcOnly()
        {
            if (m_recalcQueue.Count == 0)
            {
                return;
            }

            // 按深度从深到浅结算，确保子节点先于父节点完成重算
            int pass = 0;
            while (m_recalcQueue.Count > 0 && pass++ < MAX_FLUSH_PASSES)
            {
                int currentMaxDepth = 0;
                for (int i = 0; i < m_recalcQueue.Count; i++)
                {
                    int d = m_recalcQueue[i].m_depth;
                    if (d > currentMaxDepth)
                    {
                        currentMaxDepth = d;
                    }
                }

                for (int depth = currentMaxDepth; depth >= 0 && m_recalcQueue.Count > 0; depth--)
                {
                    for (int i = m_recalcQueue.Count - 1; i >= 0; i--)
                    {
                        var node = m_recalcQueue[i];
                        if (node.m_depth == depth)
                        {
                            int last = m_recalcQueue.Count - 1;
                            m_recalcQueue[i] = m_recalcQueue[last];
                            m_recalcQueue.RemoveAt(last);
                            node.ExecuteDeferredRecalc();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 立即结算全部待重算节点并派发合批监听回调。
        /// 正常情况下无需手动调用，帧末 OnLateUpdate 会自动执行。
        /// </summary>
        public void FlushDirty()
        {
            if (m_recalcQueue.Count == 0 && m_notifyQueue.Count == 0)
            {
                return;
            }

            int pass = 0;
            while ((m_recalcQueue.Count > 0 || m_notifyQueue.Count > 0) && pass++ < MAX_FLUSH_PASSES)
            {
                if (m_recalcQueue.Count > 0)
                {
                    FlushRecalcOnly();
                }

                if (m_notifyQueue.Count == 0)
                {
                    break;
                }

                // 双缓冲交换，允许回调中再次修改红点进入下一轮
                var batch = m_notifyQueue;
                m_notifyQueue = m_notifySwap;
                m_notifySwap = batch;
                m_notifyQueue.Clear();

                int count = batch.Count;
                for (int i = 0; i < count; i++)
                {
                    var node = batch[i];
                    node.m_inNotifyQueue = false;
                    if (node.m_value != node.m_lastNotifiedValue)
                    {
                        node.m_lastNotifiedValue = node.m_value;
                        node.NotifyValueChanged();
                    }
                }

                batch.Clear();
            }
        }

        #endregion

        #region Node Operations

        /// <summary>
        /// 注册动态红点节点（兼容模式，使用指定 ID）
        /// </summary>
        public RedDotNode Register(int id, string path, string[] segments,
            RedDotType type = RedDotType.Dot, RedDotAggregateStrategy strategy = RedDotAggregateStrategy.Or)
        {
            if (string.IsNullOrEmpty(path) || segments == null || segments.Length == 0)
            {
                DLogger.Error("[RedDotModule] Path and segments cannot be empty");
                return null;
            }

            var existingNode = GetNode(id);
            if (existingNode != null)
            {
                return existingNode;
            }

            return InternalRegisterDynamic(id, segments, type, strategy);
        }

        /// <summary>
        /// 注册动态红点节点（兼容模式，自动分配 ID）
        /// </summary>
        public RedDotNode Register(string path, RedDotType type = RedDotType.Dot,
            RedDotAggregateStrategy strategy = RedDotAggregateStrategy.Or)
        {
            if (string.IsNullOrEmpty(path))
            {
                DLogger.Error("[RedDotModule] Path cannot be empty");
                return null;
            }

            var existing = GetNode(path);
            if (existing != null)
            {
                return existing;
            }

            SplitPath(path, m_pathCache);
            return InternalRegisterDynamic(-1, m_pathCache, type, strategy);
        }

        /// <summary>
        /// 注册动态红点节点（使用预计算的路径分段，兼容模式）
        /// </summary>
        public RedDotNode Register(string path, string[] segments, RedDotType type = RedDotType.Dot,
            RedDotAggregateStrategy strategy = RedDotAggregateStrategy.Or)
        {
            if (string.IsNullOrEmpty(path) || segments == null || segments.Length == 0)
            {
                DLogger.Error("[RedDotModule] Path and segments cannot be empty");
                return null;
            }

            var existing = GetNode(path);
            if (existing != null)
            {
                return existing;
            }

            return InternalRegisterDynamic(-1, segments, type, strategy);
        }

        private RedDotNode InternalRegisterDynamic(int explicitLeafId, IList<string> segments,
            RedDotType type, RedDotAggregateStrategy strategy)
        {
            RedDotNode parent = Root;
            m_stringBuilder.Clear();

            for (int i = 0; i < segments.Count; i++)
            {
                string segment = segments[i];
                if (m_stringBuilder.Length > 0)
                {
                    m_stringBuilder.Append(PATH_SEPARATOR);
                }
                m_stringBuilder.Append(segment);

                string currentPath = m_stringBuilder.ToString();
                bool isLast = i == segments.Count - 1;

                RedDotNode node = GetNode(currentPath);
                if (node == null)
                {
                    int newId = (isLast && explicitLeafId >= 0) ? explicitLeafId : AllocateDynamicId();
                    node = new RedDotNode(
                        this,
                        newId,
                        currentPath,
                        segment,
                        isLast ? type : RedDotType.Dot,
                        isLast ? strategy : RedDotAggregateStrategy.Or,
                        parent.m_depth + 1,
                        0,
                        0);

                    m_dynamicNodeDict.Add(newId, node);
                    m_dynamicPathToIdMap.Add(currentPath, newId);
                    parent.AddChild(node);
                }
                else if (isLast)
                {
                    node.Type = type;
                    node.AggregateStrategy = strategy;
                }

                parent = node;
            }

            return parent;
        }

        private int AllocateDynamicId()
        {
            while ((uint)m_nextAutoId < (uint)m_staticNodes.Length || m_dynamicNodeDict.ContainsKey(m_nextAutoId))
            {
                m_nextAutoId++;
            }

            return m_nextAutoId++;
        }

        /// <summary>
        /// 获取节点（通过 ID，静态节点直接 O(1) 数组下标访问）
        /// </summary>
        public RedDotNode GetNode(int id)
        {
            if ((uint)id < (uint)m_staticNodes.Length)
            {
                return m_staticNodes[id];
            }

            if (m_dynamicNodeDict.Count > 0 && m_dynamicNodeDict.TryGetValue(id, out var node))
            {
                return node;
            }

            return null;
        }

        /// <summary>
        /// 获取节点（通过路径：静态路径走编译期 switch 零字典查表，动态路径走动态映射表）
        /// </summary>
        public RedDotNode GetNode(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            int staticId = -1;
            bool foundStatic = false;
            TryGetStaticIdByPath(path, ref staticId, ref foundStatic);
            if (foundStatic && (uint)staticId < (uint)m_staticNodes.Length)
            {
                return m_staticNodes[staticId];
            }

            if (m_dynamicPathToIdMap.Count > 0 && m_dynamicPathToIdMap.TryGetValue(path, out int dynId))
            {
                return GetNode(dynId);
            }

            return null;
        }

        /// <summary>
        /// 检查节点是否存在（通过 ID）
        /// </summary>
        public bool HasNode(int id) => GetNode(id) != null;

        /// <summary>
        /// 检查节点是否存在（通过路径）
        /// </summary>
        public bool HasNode(string path) => GetNode(path) != null;

        /// <summary>
        /// 注销节点及其完整子树（通过 ID）
        /// </summary>
        public void Unregister(int id)
        {
            if (id == ROOT_ID)
            {
                DLogger.Warning("[RedDotModule] Cannot unregister Root node");
                return;
            }

            RedDotNode target = GetNode(id);
            if (target == null)
            {
                return;
            }

            // 先从父节点摘除，一次性更新祖先数值
            target.Parent?.RemoveChild(target);

            // 收集并彻底清理整个子树，防止悬空节点与监听泄漏
            m_unregisterBuffer.Clear();
            CollectSubtreeNodes(target, m_unregisterBuffer);

            for (int i = 0; i < m_unregisterBuffer.Count; i++)
            {
                var node = m_unregisterBuffer[i];
                node.RemoveAllListeners();
                node.Parent = null;
                node.m_needRecalc = false;
                node.m_inRecalcQueue = false;
                node.m_inNotifyQueue = false;

                if ((uint)node.Id < (uint)m_staticNodes.Length && m_staticNodes[node.Id] == node)
                {
                    m_staticNodes[node.Id] = null;
                }
                else
                {
                    m_dynamicNodeDict.Remove(node.Id);
                    m_dynamicPathToIdMap.Remove(node.Path);
                }
            }

            m_unregisterBuffer.Clear();
        }

        /// <summary>
        /// 注销节点及其完整子树（通过路径）
        /// </summary>
        public void Unregister(string path)
        {
            var node = GetNode(path);
            if (node != null)
            {
                Unregister(node.Id);
            }
        }

        private static void CollectSubtreeNodes(RedDotNode node, List<RedDotNode> result)
        {
            result.Add(node);
            int childCount = node.ChildCount;
            for (int i = 0; i < childCount; i++)
            {
                var child = node.GetChild(i);
                if (child != null)
                {
                    CollectSubtreeNodes(child, result);
                }
            }
        }

        #endregion

        #region Value Operations

        /// <summary>
        /// 设置红点数值（通过 ID）
        /// </summary>
        public void SetValue(int id, int value)
        {
            RedDotNode node = GetNode(id);
            if (node == null)
            {
                DLogger.Warning($"[RedDotModule] Node not found: {id}");
                return;
            }

            node.SetValue(value);
        }

        /// <summary>
        /// 设置红点数值（通过路径）
        /// </summary>
        public void SetValue(string path, int value)
        {
            RedDotNode node = GetNode(path);
            if (node == null)
            {
                DLogger.Warning($"[RedDotModule] Node not found: {path}");
                return;
            }

            node.SetValue(value);
        }

        /// <summary>
        /// 增加红点数值（通过 ID）
        /// </summary>
        public void AddValue(int id, int delta)
        {
            RedDotNode node = GetNode(id);
            if (node == null)
            {
                DLogger.Warning($"[RedDotModule] Node not found: {id}");
                return;
            }

            node.AddValue(delta);
        }

        /// <summary>
        /// 增加红点数值（通过路径）
        /// </summary>
        public void AddValue(string path, int delta)
        {
            RedDotNode node = GetNode(path);
            if (node == null)
            {
                DLogger.Warning($"[RedDotModule] Node not found: {path}");
                return;
            }

            node.AddValue(delta);
        }

        /// <summary>
        /// 获取红点数值（通过 ID）
        /// </summary>
        public int GetValue(int id)
        {
            RedDotNode node = GetNode(id);
            return node != null ? node.Value : 0;
        }

        /// <summary>
        /// 获取红点数值（通过路径）
        /// </summary>
        public int GetValue(string path)
        {
            RedDotNode node = GetNode(path);
            return node != null ? node.Value : 0;
        }

        /// <summary>
        /// 检查是否显示红点（通过 ID）
        /// </summary>
        public bool IsShow(int id) => GetValue(id) > 0;

        /// <summary>
        /// 检查是否显示红点（通过路径）
        /// </summary>
        public bool IsShow(string path) => GetValue(path) > 0;

        /// <summary>
        /// 清除红点（通过 ID）
        /// </summary>
        public void ClearNodeValue(int id) => SetValue(id, 0);

        /// <summary>
        /// 清除红点（通过路径）
        /// </summary>
        public void ClearNodeValue(string path) => SetValue(path, 0);

        /// <summary>
        /// 清除所有红点（O(N) 一次扫平，帧末合批回调一次）
        /// </summary>
        public void ClearAll()
        {
            m_recalcQueue.Clear();

            var staticNodes = m_staticNodes;
            for (int i = 0; i < staticNodes.Length; i++)
            {
                staticNodes[i]?.ForceClearForResetAll();
            }

            if (m_dynamicNodeDict.Count > 0)
            {
                foreach (var kvp in m_dynamicNodeDict)
                {
                    kvp.Value?.ForceClearForResetAll();
                }
            }
        }

        #endregion

        #region Listener Operations

        /// <summary>
        /// 添加监听（通过 ID）
        /// </summary>
        public void AddListener(int id, Action<RedDotNode> callback)
        {
            GetNode(id)?.AddListener(callback);
        }

        /// <summary>
        /// 添加监听（通过路径）
        /// </summary>
        public void AddListener(string path, Action<RedDotNode> callback)
        {
            GetNode(path)?.AddListener(callback);
        }

        /// <summary>
        /// 移除监听（通过 ID）
        /// </summary>
        public void RemoveListener(int id, Action<RedDotNode> callback)
        {
            GetNode(id)?.RemoveListener(callback);
        }

        /// <summary>
        /// 移除监听（通过路径）
        /// </summary>
        public void RemoveListener(string path, Action<RedDotNode> callback)
        {
            GetNode(path)?.RemoveListener(callback);
        }

        #endregion

        #region Utility

        private void SplitPath(string path, List<string> result)
        {
            result.Clear();
            int start = 0;

            for (int i = 0; i < path.Length; i++)
            {
                if (path[i] == PATH_SEPARATOR)
                {
                    if (i > start)
                    {
                        result.Add(path.Substring(start, i - start));
                    }

                    start = i + 1;
                }
            }

            if (start < path.Length)
            {
                result.Add(path.Substring(start));
            }
        }

        /// <summary>
        /// 获取所有叶子节点
        /// </summary>
        public List<RedDotNode> GetAllLeafNodes()
        {
            var result = new List<RedDotNode>(m_staticNodes.Length);
            for (int i = 0; i < m_staticNodes.Length; i++)
            {
                var node = m_staticNodes[i];
                if (node != null && node.IsLeaf)
                {
                    result.Add(node);
                }
            }

            if (m_dynamicNodeDict.Count > 0)
            {
                foreach (var kvp in m_dynamicNodeDict)
                {
                    if (kvp.Value != null && kvp.Value.IsLeaf)
                    {
                        result.Add(kvp.Value);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// 获取所有节点
        /// </summary>
        public IEnumerable<RedDotNode> GetAllNodes()
        {
            for (int i = 0; i < m_staticNodes.Length; i++)
            {
                if (m_staticNodes[i] != null)
                {
                    yield return m_staticNodes[i];
                }
            }

            if (m_dynamicNodeDict.Count > 0)
            {
                foreach (var kvp in m_dynamicNodeDict)
                {
                    if (kvp.Value != null)
                    {
                        yield return kvp.Value;
                    }
                }
            }
        }

#if UNITY_EDITOR

        /// <summary>
        /// 打印树形结构（调试用）
        /// </summary>
        public void PrintTree()
        {
            DLogger.Log("[RedDotModule] RedDot Tree Structure:");
            PrintNode(Root, 0);
        }

        private void PrintNode(RedDotNode node, int depth)
        {
            if (node == null)
            {
                return;
            }

            string indent = new string('-', depth * 2);
            DLogger.Log($"{indent}{node.Name} [Value={node.Value}, Type={node.Type}]");

            for (int i = 0; i < node.ChildCount; i++)
            {
                PrintNode(node.GetChild(i), depth + 1);
            }
        }

#endif

        #endregion
    }
}
