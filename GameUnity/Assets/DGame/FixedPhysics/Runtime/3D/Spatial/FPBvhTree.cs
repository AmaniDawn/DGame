using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 基于紧凑值类型数组实现的层次包围盒树（BVH），支持静态批量构建与动态 Fat AABB 增量维护。
    /// </summary>
    /// <remarks>
    /// 节点全部存储在扁平 <see cref="Node"/> 数组中，使用整数索引代替对象引用，降低托管堆碎片并提升缓存局部性。
    /// 全部运算均使用定点数与整数，确保帧同步双端严格确定性。
    /// </remarks>
    internal sealed class FPBvhTree
    {
        internal const int NullNode = -1;

        internal struct Node
        {
            public FixedPointVector3 Min;
            public FixedPointVector3 Max;
            public int ParentOrNext;
            public int Left;
            public int Right;
            public int Height;

            public bool IsLeaf
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get => Left == NullNode;
            }
        }

        private Node[] m_nodes;
        private FPCollider[] m_leafColliders;
        private int m_root = NullNode;
        private int m_nodeCount;
        private int m_nodeCapacity;
        private int m_freeList;
        private int m_leafCount;
        private readonly FixedPoint64 m_fatMargin;

        internal struct RayStackEntry
        {
            public int NodeId;
            public FixedPoint64 EntryT;
        }

        private struct RaySlabContext
        {
            public FixedPointVector3 Origin;
            public FixedPointVector3 Direction;
            public FixedPoint64 InvDirX;
            public FixedPoint64 InvDirY;
            public FixedPoint64 InvDirZ;
            public bool HasInvX;
            public bool HasInvY;
            public bool HasInvZ;
            public FixedPoint64 InflateRadius;
        }

        private const long MinSafeInvDirRaw = FixedPoint64.ONE >> 10; // 1/1024

        // 复用的非递归遍历栈，避免查询期间堆分配。
        private int[] m_queryStack = new int[256];
        private RayStackEntry[] m_rayStack = new RayStackEntry[256];

        // 静态批量构建使用的临时索引数组。
        private int[] m_buildIndices = Array.Empty<int>();
        private FPCollider[] m_buildSource = Array.Empty<FPCollider>();

        public int Root => m_root;
        public int LeafCount => m_leafCount;
        public int NodeCapacity => m_nodeCapacity;

        public FPBvhTree(int initialCapacity = 64, FixedPoint64 fatMargin = default)
        {
            m_fatMargin = fatMargin;
            AllocatePool(Math.Max(16, initialCapacity));
        }

        private void AllocatePool(int capacity)
        {
            m_nodeCapacity = capacity;
            m_nodes = new Node[capacity];
            m_leafColliders = new FPCollider[capacity];
            for (var i = 0; i < capacity - 1; i++)
            {
                m_nodes[i].ParentOrNext = i + 1;
                m_nodes[i].Height = -1;
            }

            m_nodes[capacity - 1].ParentOrNext = NullNode;
            m_nodes[capacity - 1].Height = -1;
            m_freeList = 0;
            m_root = NullNode;
            m_nodeCount = 0;
            m_leafCount = 0;
        }

        public void Clear()
        {
            if (m_nodeCount == 0 && m_root == NullNode)
            {
                return;
            }

            Array.Clear(m_leafColliders, 0, m_nodeCapacity);
            for (var i = 0; i < m_nodeCapacity - 1; i++)
            {
                m_nodes[i].ParentOrNext = i + 1;
                m_nodes[i].Height = -1;
            }

            m_nodes[m_nodeCapacity - 1].ParentOrNext = NullNode;
            m_nodes[m_nodeCapacity - 1].Height = -1;
            m_freeList = 0;
            m_root = NullNode;
            m_nodeCount = 0;
            m_leafCount = 0;
        }

        private int AllocateNode()
        {
            if (m_freeList == NullNode)
            {
                var oldCapacity = m_nodeCapacity;
                var newCapacity = oldCapacity * 2;
                Array.Resize(ref m_nodes, newCapacity);
                Array.Resize(ref m_leafColliders, newCapacity);

                for (var i = oldCapacity; i < newCapacity - 1; i++)
                {
                    m_nodes[i].ParentOrNext = i + 1;
                    m_nodes[i].Height = -1;
                }

                m_nodes[newCapacity - 1].ParentOrNext = NullNode;
                m_nodes[newCapacity - 1].Height = -1;
                m_freeList = oldCapacity;
                m_nodeCapacity = newCapacity;
            }

            var nodeId = m_freeList;
            m_freeList = m_nodes[nodeId].ParentOrNext;
            m_nodes[nodeId].ParentOrNext = NullNode;
            m_nodes[nodeId].Left = NullNode;
            m_nodes[nodeId].Right = NullNode;
            m_nodes[nodeId].Height = 0;
            m_leafColliders[nodeId] = null;
            m_nodeCount++;
            return nodeId;
        }

        private void FreeNode(int nodeId)
        {
            m_leafColliders[nodeId] = null;
            m_nodes[nodeId].ParentOrNext = m_freeList;
            m_nodes[nodeId].Height = -1;
            m_freeList = nodeId;
            m_nodeCount--;
        }

        /// <summary>
        /// 插入一个碰撞器叶子节点并返回其句柄。
        /// </summary>
        public int Insert(FPCollider collider, in FixedPointVector3 tightMin, in FixedPointVector3 tightMax)
        {
            var leaf = AllocateNode();
            m_leafColliders[leaf] = collider;

            if (m_fatMargin.RawValue > 0)
            {
                var margin = new FixedPointVector3(m_fatMargin, m_fatMargin, m_fatMargin);
                m_nodes[leaf].Min = tightMin - margin;
                m_nodes[leaf].Max = tightMax + margin;
            }
            else
            {
                m_nodes[leaf].Min = tightMin;
                m_nodes[leaf].Max = tightMax;
            }

            m_nodes[leaf].Height = 0;
            InsertLeaf(leaf);
            m_leafCount++;
            return leaf;
        }

        /// <summary>
        /// 移除指定句柄对应的叶子节点。
        /// </summary>
        public void Remove(int proxyId)
        {
            if (proxyId < 0 || proxyId >= m_nodeCapacity || m_nodes[proxyId].Height < 0)
            {
                return;
            }

            RemoveLeaf(proxyId);
            FreeNode(proxyId);
            m_leafCount--;
        }

        /// <summary>
        /// 更新已有叶子节点的包围盒。当新包围盒仍在 Fat AABB 内时直接跳过树结构修改。
        /// </summary>
        public bool Update(
            int proxyId,
            in FixedPointVector3 tightMin,
            in FixedPointVector3 tightMax,
            in FixedPointVector3 displacement)
        {
            ref var node = ref m_nodes[proxyId];
            if (IsInside(in tightMin, in tightMax, in node.Min, in node.Max))
            {
                return false;
            }

            RemoveLeaf(proxyId);

            var fatMin = tightMin;
            var fatMax = tightMax;
            if (m_fatMargin.RawValue > 0)
            {
                var margin = new FixedPointVector3(m_fatMargin, m_fatMargin, m_fatMargin);
                fatMin -= margin;
                fatMax += margin;
            }

            // 沿位移方向预测扩展，减少连续移动时的重插频率。
            var dx = displacement.x + displacement.x;
            var dy = displacement.y + displacement.y;
            var dz = displacement.z + displacement.z;
            if (dx.RawValue < 0)
            {
                fatMin.x += dx;
            }
            else if (dx.RawValue > 0)
            {
                fatMax.x += dx;
            }

            if (dy.RawValue < 0)
            {
                fatMin.y += dy;
            }
            else if (dy.RawValue > 0)
            {
                fatMax.y += dy;
            }

            if (dz.RawValue < 0)
            {
                fatMin.z += dz;
            }
            else if (dz.RawValue > 0)
            {
                fatMax.z += dz;
            }

            m_nodes[proxyId].Min = fatMin;
            m_nodes[proxyId].Max = fatMax;
            InsertLeaf(proxyId);
            return true;
        }

        /// <summary>
        /// 批量自顶向下构建平衡 BVH（推荐用于静态场景碰撞器集合）。
        /// </summary>
        public void BuildBulk(List<FPCollider> colliders)
        {
            Clear();
            var count = colliders.Count;
            if (count == 0)
            {
                return;
            }

            var requiredNodes = count * 2;
            if (m_nodeCapacity < requiredNodes)
            {
                AllocatePool(Math.Max(requiredNodes, m_nodeCapacity * 2));
            }

            if (m_buildIndices.Length < count)
            {
                m_buildIndices = new int[count];
                m_buildSource = new FPCollider[count];
            }

            for (var i = 0; i < count; i++)
            {
                m_buildIndices[i] = i;
                m_buildSource[i] = colliders[i];
            }

            m_root = BuildBulkRecursive(0, count, NullNode);
            m_leafCount = count;
            Array.Clear(m_buildSource, 0, count);
        }

        private int BuildBulkRecursive(int start, int count, int parent)
        {
            if (count == 1)
            {
                var collider = m_buildSource[m_buildIndices[start]];
                var leaf = AllocateNode();
                m_leafColliders[leaf] = collider;
                m_nodes[leaf].Min = collider.min;
                m_nodes[leaf].Max = collider.max;
                m_nodes[leaf].ParentOrNext = parent;
                m_nodes[leaf].Height = 0;
                collider.spatialHandle = leaf;
                return leaf;
            }

            var cMinX = long.MaxValue;
            var cMinY = long.MaxValue;
            var cMinZ = long.MaxValue;
            var cMaxX = long.MinValue;
            var cMaxY = long.MinValue;
            var cMaxZ = long.MinValue;

            for (var i = start; i < start + count; i++)
            {
                var c = m_buildSource[m_buildIndices[i]];
                var cx = (c.min.x.RawValue >> 1) + (c.max.x.RawValue >> 1);
                var cy = (c.min.y.RawValue >> 1) + (c.max.y.RawValue >> 1);
                var cz = (c.min.z.RawValue >> 1) + (c.max.z.RawValue >> 1);
                if (cx < cMinX)
                {
                    cMinX = cx;
                }
                if (cx > cMaxX)
                {
                    cMaxX = cx;
                }
                if (cy < cMinY)
                {
                    cMinY = cy;
                }
                if (cy > cMaxY)
                {
                    cMaxY = cy;
                }
                if (cz < cMinZ)
                {
                    cMinZ = cz;
                }
                if (cz > cMaxZ)
                {
                    cMaxZ = cz;
                }
            }

            var extX = cMaxX - cMinX;
            var extY = cMaxY - cMinY;
            var extZ = cMaxZ - cMinZ;
            var axis = extX >= extY && extX >= extZ ? 0 : (extY >= extZ ? 1 : 2);
            var mid = start + count / 2;

            if (extX > 0 || extY > 0 || extZ > 0)
            {
                var pivot = axis == 0
                    ? cMinX + (extX >> 1)
                    : (axis == 1 ? cMinY + (extY >> 1) : cMinZ + (extZ >> 1));
                var split = PartitionByCentroid(start, start + count - 1, axis, pivot);
                if (split > start && split < start + count)
                {
                    mid = split;
                }
            }

            var nodeId = AllocateNode();
            var left = BuildBulkRecursive(start, mid - start, nodeId);
            var right = BuildBulkRecursive(mid, start + count - mid, nodeId);

            ref var node = ref m_nodes[nodeId];
            node.ParentOrNext = parent;
            node.Left = left;
            node.Right = right;
            CombineAabb(in m_nodes[left].Min, in m_nodes[left].Max,
                in m_nodes[right].Min, in m_nodes[right].Max,
                out node.Min, out node.Max);
            node.Height = 1 + Math.Max(m_nodes[left].Height, m_nodes[right].Height);
            return nodeId;
        }

        private int PartitionByCentroid(int left, int right, int axis, long pivot)
        {
            var i = left;
            var j = right;
            while (i <= j)
            {
                while (i <= j && GetCentroidAxisRaw(m_buildSource[m_buildIndices[i]], axis) < pivot)
                {
                    i++;
                }

                while (i <= j && GetCentroidAxisRaw(m_buildSource[m_buildIndices[j]], axis) >= pivot)
                {
                    j--;
                }

                if (i < j)
                {
                    (m_buildIndices[i], m_buildIndices[j]) = (m_buildIndices[j], m_buildIndices[i]);
                    i++;
                    j--;
                }
            }

            return i;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long GetCentroidAxisRaw(FPCollider collider, int axis)
        {
            if (axis == 0)
            {
                return (collider.min.x.RawValue >> 1) + (collider.max.x.RawValue >> 1);
            }

            if (axis == 1)
            {
                return (collider.min.y.RawValue >> 1) + (collider.max.y.RawValue >> 1);
            }

            return (collider.min.z.RawValue >> 1) + (collider.max.z.RawValue >> 1);
        }

        private void InsertLeaf(int leaf)
        {
            if (m_root == NullNode)
            {
                m_root = leaf;
                m_nodes[m_root].ParentOrNext = NullNode;
                return;
            }

            var leafMin = m_nodes[leaf].Min;
            var leafMax = m_nodes[leaf].Max;
            var index = m_root;

            while (!m_nodes[index].IsLeaf)
            {
                var left = m_nodes[index].Left;
                var right = m_nodes[index].Right;

                var area = HalfSurfaceArea(in m_nodes[index].Min, in m_nodes[index].Max);
                CombineAabb(in m_nodes[index].Min, in m_nodes[index].Max, in leafMin, in leafMax,
                    out var combinedMin, out var combinedMax);
                var combinedArea = HalfSurfaceArea(in combinedMin, in combinedMax);

                var cost = 2L * combinedArea;
                var inheritanceCost = 2L * (combinedArea - area);

                long costLeft;
                CombineAabb(in leafMin, in leafMax, in m_nodes[left].Min, in m_nodes[left].Max,
                    out var leftMin, out var leftMax);
                if (m_nodes[left].IsLeaf)
                {
                    costLeft = HalfSurfaceArea(in leftMin, in leftMax) + inheritanceCost;
                }
                else
                {
                    var oldArea = HalfSurfaceArea(in m_nodes[left].Min, in m_nodes[left].Max);
                    var newArea = HalfSurfaceArea(in leftMin, in leftMax);
                    costLeft = (newArea - oldArea) + inheritanceCost;
                }

                long costRight;
                CombineAabb(in leafMin, in leafMax, in m_nodes[right].Min, in m_nodes[right].Max,
                    out var rightMin, out var rightMax);
                if (m_nodes[right].IsLeaf)
                {
                    costRight = HalfSurfaceArea(in rightMin, in rightMax) + inheritanceCost;
                }
                else
                {
                    var oldArea = HalfSurfaceArea(in m_nodes[right].Min, in m_nodes[right].Max);
                    var newArea = HalfSurfaceArea(in rightMin, in rightMax);
                    costRight = (newArea - oldArea) + inheritanceCost;
                }

                if (cost < costLeft && cost < costRight)
                {
                    break;
                }

                index = costLeft < costRight ? left : right;
            }

            var sibling = index;
            var oldParent = m_nodes[sibling].ParentOrNext;
            var newParent = AllocateNode();
            m_nodes[newParent].ParentOrNext = oldParent;
            CombineAabb(in leafMin, in leafMax, in m_nodes[sibling].Min, in m_nodes[sibling].Max,
                out m_nodes[newParent].Min, out m_nodes[newParent].Max);
            m_nodes[newParent].Height = m_nodes[sibling].Height + 1;

            if (oldParent != NullNode)
            {
                if (m_nodes[oldParent].Left == sibling)
                {
                    m_nodes[oldParent].Left = newParent;
                }
                else
                {
                    m_nodes[oldParent].Right = newParent;
                }

                m_nodes[newParent].Left = sibling;
                m_nodes[newParent].Right = leaf;
                m_nodes[sibling].ParentOrNext = newParent;
                m_nodes[leaf].ParentOrNext = newParent;
            }
            else
            {
                m_nodes[newParent].Left = sibling;
                m_nodes[newParent].Right = leaf;
                m_nodes[sibling].ParentOrNext = newParent;
                m_nodes[leaf].ParentOrNext = newParent;
                m_root = newParent;
            }

            FixUpwards(m_nodes[leaf].ParentOrNext);
        }

        private void RemoveLeaf(int leaf)
        {
            if (leaf == m_root)
            {
                m_root = NullNode;
                return;
            }

            var parent = m_nodes[leaf].ParentOrNext;
            var grandParent = m_nodes[parent].ParentOrNext;
            var sibling = m_nodes[parent].Left == leaf ? m_nodes[parent].Right : m_nodes[parent].Left;

            if (grandParent != NullNode)
            {
                if (m_nodes[grandParent].Left == parent)
                {
                    m_nodes[grandParent].Left = sibling;
                }
                else
                {
                    m_nodes[grandParent].Right = sibling;
                }

                m_nodes[sibling].ParentOrNext = grandParent;
                FreeNode(parent);
                FixUpwards(grandParent);
            }
            else
            {
                m_root = sibling;
                m_nodes[sibling].ParentOrNext = NullNode;
                FreeNode(parent);
            }
        }

        private void FixUpwards(int index)
        {
            while (index != NullNode)
            {
                index = Balance(index);

                var left = m_nodes[index].Left;
                var right = m_nodes[index].Right;

                m_nodes[index].Height = 1 + Math.Max(m_nodes[left].Height, m_nodes[right].Height);
                CombineAabb(in m_nodes[left].Min, in m_nodes[left].Max,
                    in m_nodes[right].Min, in m_nodes[right].Max,
                    out m_nodes[index].Min, out m_nodes[index].Max);

                index = m_nodes[index].ParentOrNext;
            }
        }

        private int Balance(int iA)
        {
            if (m_nodes[iA].IsLeaf || m_nodes[iA].Height < 2)
            {
                return iA;
            }

            var iB = m_nodes[iA].Left;
            var iC = m_nodes[iA].Right;
            var balance = m_nodes[iC].Height - m_nodes[iB].Height;

            if (balance > 1)
            {
                var iF = m_nodes[iC].Left;
                var iG = m_nodes[iC].Right;

                m_nodes[iC].Left = iA;
                m_nodes[iC].ParentOrNext = m_nodes[iA].ParentOrNext;
                m_nodes[iA].ParentOrNext = iC;

                var cParent = m_nodes[iC].ParentOrNext;
                if (cParent != NullNode)
                {
                    if (m_nodes[cParent].Left == iA)
                    {
                        m_nodes[cParent].Left = iC;
                    }
                    else
                    {
                        m_nodes[cParent].Right = iC;
                    }
                }
                else
                {
                    m_root = iC;
                }

                if (m_nodes[iF].Height > m_nodes[iG].Height)
                {
                    m_nodes[iC].Right = iF;
                    m_nodes[iA].Right = iG;
                    m_nodes[iG].ParentOrNext = iA;
                    CombineAabb(in m_nodes[iB].Min, in m_nodes[iB].Max,
                        in m_nodes[iG].Min, in m_nodes[iG].Max,
                        out m_nodes[iA].Min, out m_nodes[iA].Max);
                    CombineAabb(in m_nodes[iA].Min, in m_nodes[iA].Max,
                        in m_nodes[iF].Min, in m_nodes[iF].Max,
                        out m_nodes[iC].Min, out m_nodes[iC].Max);
                    m_nodes[iA].Height = 1 + Math.Max(m_nodes[iB].Height, m_nodes[iG].Height);
                    m_nodes[iC].Height = 1 + Math.Max(m_nodes[iA].Height, m_nodes[iF].Height);
                }
                else
                {
                    m_nodes[iC].Right = iG;
                    m_nodes[iA].Right = iF;
                    m_nodes[iF].ParentOrNext = iA;
                    CombineAabb(in m_nodes[iB].Min, in m_nodes[iB].Max,
                        in m_nodes[iF].Min, in m_nodes[iF].Max,
                        out m_nodes[iA].Min, out m_nodes[iA].Max);
                    CombineAabb(in m_nodes[iA].Min, in m_nodes[iA].Max,
                        in m_nodes[iG].Min, in m_nodes[iG].Max,
                        out m_nodes[iC].Min, out m_nodes[iC].Max);
                    m_nodes[iA].Height = 1 + Math.Max(m_nodes[iB].Height, m_nodes[iF].Height);
                    m_nodes[iC].Height = 1 + Math.Max(m_nodes[iA].Height, m_nodes[iG].Height);
                }

                return iC;
            }

            if (balance < -1)
            {
                var iD = m_nodes[iB].Left;
                var iE = m_nodes[iB].Right;

                m_nodes[iB].Left = iA;
                m_nodes[iB].ParentOrNext = m_nodes[iA].ParentOrNext;
                m_nodes[iA].ParentOrNext = iB;

                var bParent = m_nodes[iB].ParentOrNext;
                if (bParent != NullNode)
                {
                    if (m_nodes[bParent].Left == iA)
                    {
                        m_nodes[bParent].Left = iB;
                    }
                    else
                    {
                        m_nodes[bParent].Right = iB;
                    }
                }
                else
                {
                    m_root = iB;
                }

                if (m_nodes[iD].Height > m_nodes[iE].Height)
                {
                    m_nodes[iB].Right = iD;
                    m_nodes[iA].Left = iE;
                    m_nodes[iE].ParentOrNext = iA;
                    CombineAabb(in m_nodes[iC].Min, in m_nodes[iC].Max,
                        in m_nodes[iE].Min, in m_nodes[iE].Max,
                        out m_nodes[iA].Min, out m_nodes[iA].Max);
                    CombineAabb(in m_nodes[iA].Min, in m_nodes[iA].Max,
                        in m_nodes[iD].Min, in m_nodes[iD].Max,
                        out m_nodes[iB].Min, out m_nodes[iB].Max);
                    m_nodes[iA].Height = 1 + Math.Max(m_nodes[iC].Height, m_nodes[iE].Height);
                    m_nodes[iB].Height = 1 + Math.Max(m_nodes[iA].Height, m_nodes[iD].Height);
                }
                else
                {
                    m_nodes[iB].Right = iE;
                    m_nodes[iA].Left = iD;
                    m_nodes[iD].ParentOrNext = iA;
                    CombineAabb(in m_nodes[iC].Min, in m_nodes[iC].Max,
                        in m_nodes[iD].Min, in m_nodes[iD].Max,
                        out m_nodes[iA].Min, out m_nodes[iA].Max);
                    CombineAabb(in m_nodes[iA].Min, in m_nodes[iA].Max,
                        in m_nodes[iE].Min, in m_nodes[iE].Max,
                        out m_nodes[iB].Min, out m_nodes[iB].Max);
                    m_nodes[iA].Height = 1 + Math.Max(m_nodes[iC].Height, m_nodes[iD].Height);
                    m_nodes[iB].Height = 1 + Math.Max(m_nodes[iA].Height, m_nodes[iE].Height);
                }

                return iB;
            }

            return iA;
        }

        /// <summary>
        /// 使用 AABB 非递归查询重叠的候选碰撞器，通过值类型访客零分配内联回调。
        /// </summary>
        public void QueryAabb<TVisitor>(
            in FixedPointVector3 queryMin,
            in FixedPointVector3 queryMax,
            int layerMask,
            bool includeTrigger,
            ref TVisitor visitor) where TVisitor : struct, IFPColliderVisitor
        {
            if (m_root == NullNode)
            {
                return;
            }

            var qMinX = queryMin.x.RawValue;
            var qMinY = queryMin.y.RawValue;
            var qMinZ = queryMin.z.RawValue;
            var qMaxX = queryMax.x.RawValue;
            var qMaxY = queryMax.y.RawValue;
            var qMaxZ = queryMax.z.RawValue;
            var checkLayer = layerMask != -1;

            var stack = m_queryStack;
            var sp = 0;
            stack[sp++] = m_root;
            var nodes = m_nodes;
            var colliders = m_leafColliders;

            while (sp > 0)
            {
                var nodeId = stack[--sp];
                ref var node = ref nodes[nodeId];

                if (qMaxX < node.Min.x.RawValue || qMinX > node.Max.x.RawValue ||
                    qMaxZ < node.Min.z.RawValue || qMinZ > node.Max.z.RawValue ||
                    qMaxY < node.Min.y.RawValue || qMinY > node.Max.y.RawValue)
                {
                    continue;
                }

                if (node.Left == NullNode)
                {
                    var item = colliders[nodeId];
                    if (item == null || !item.enabled)
                    {
                        continue;
                    }

                    if (item.isTrigger && !includeTrigger)
                    {
                        continue;
                    }

                    if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, 1 << item.layer))
                    {
                        continue;
                    }

                    if (qMaxX < item.min.x.RawValue || qMinX > item.max.x.RawValue ||
                        qMaxZ < item.min.z.RawValue || qMinZ > item.max.z.RawValue ||
                        qMaxY < item.min.y.RawValue || qMinY > item.max.y.RawValue)
                    {
                        continue;
                    }

                    if (!visitor.Visit(item))
                    {
                        return;
                    }

                    continue;
                }

                if (sp + 2 > stack.Length)
                {
                    Array.Resize(ref m_queryStack, stack.Length * 2);
                    stack = m_queryStack;
                }

                stack[sp++] = node.Right;
                stack[sp++] = node.Left;
            }
        }

        /// <summary>
        /// 按近到远顺序遍历射线/扫掠球命中的 BVH 子树，并在命中后动态收紧 <paramref name="maxDistance"/> 实时剪枝远端整棵子树。
        /// </summary>
        public FixedPoint64 QueryRay<TVisitor>(
            in FixedPointVector3 origin,
            in FixedPointVector3 direction,
            FixedPoint64 maxDistance,
            FixedPoint64 inflateRadius,
            int layerMask,
            bool includeTrigger,
            ref TVisitor visitor) where TVisitor : struct, IFPRayVisitor
        {
            if (m_root == NullNode)
            {
                return maxDistance;
            }

            var ctx = BuildRaySlabContext(in origin, in direction, inflateRadius);
            var nodes = m_nodes;
            var colliders = m_leafColliders;
            var checkLayer = layerMask != -1;

            var rootT = RayAabbEntryT(in ctx, in nodes[m_root].Min, in nodes[m_root].Max, maxDistance);
            if (rootT > maxDistance)
            {
                return maxDistance;
            }

            var stack = m_rayStack;
            var sp = 0;
            stack[sp++] = new RayStackEntry { NodeId = m_root, EntryT = rootT };

            while (sp > 0)
            {
                var entry = stack[--sp];
                if (entry.EntryT > maxDistance)
                {
                    continue;
                }

                ref var node = ref nodes[entry.NodeId];
                if (node.Left == NullNode)
                {
                    var item = colliders[entry.NodeId];
                    if (item == null || !item.enabled)
                    {
                        continue;
                    }

                    if (item.isTrigger && !includeTrigger)
                    {
                        continue;
                    }

                    if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, 1 << item.layer))
                    {
                        continue;
                    }

                    // 跳过 Fat AABB 外扩区域中并未被射线触及的叶子。
                    if (RayAabbEntryT(in ctx, in item.m_min, in item.m_max, maxDistance) > maxDistance)
                    {
                        continue;
                    }

                    var newMax = visitor.Visit(item, maxDistance);
                    if (newMax < maxDistance)
                    {
                        maxDistance = newMax;
                    }

                    continue;
                }

                var left = node.Left;
                var right = node.Right;
                var tLeft = RayAabbEntryT(in ctx, in nodes[left].Min, in nodes[left].Max, maxDistance);
                var tRight = RayAabbEntryT(in ctx, in nodes[right].Min, in nodes[right].Max, maxDistance);
                var hitLeft = tLeft <= maxDistance;
                var hitRight = tRight <= maxDistance;

                if (hitLeft && hitRight)
                {
                    if (sp + 2 > stack.Length)
                    {
                        Array.Resize(ref m_rayStack, stack.Length * 2);
                        stack = m_rayStack;
                    }

                    // 远的子树先入栈，近的子树后入栈以优先弹出并尽早收紧 maxDistance。
                    if (tLeft <= tRight)
                    {
                        stack[sp++] = new RayStackEntry { NodeId = right, EntryT = tRight };
                        stack[sp++] = new RayStackEntry { NodeId = left, EntryT = tLeft };
                    }
                    else
                    {
                        stack[sp++] = new RayStackEntry { NodeId = left, EntryT = tLeft };
                        stack[sp++] = new RayStackEntry { NodeId = right, EntryT = tRight };
                    }
                }
                else if (hitLeft)
                {
                    if (sp + 1 > stack.Length)
                    {
                        Array.Resize(ref m_rayStack, stack.Length * 2);
                        stack = m_rayStack;
                    }

                    stack[sp++] = new RayStackEntry { NodeId = left, EntryT = tLeft };
                }
                else if (hitRight)
                {
                    if (sp + 1 > stack.Length)
                    {
                        Array.Resize(ref m_rayStack, stack.Length * 2);
                        stack = m_rayStack;
                    }

                    stack[sp++] = new RayStackEntry { NodeId = right, EntryT = tRight };
                }
            }

            return maxDistance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static RaySlabContext BuildRaySlabContext(
            in FixedPointVector3 origin,
            in FixedPointVector3 direction,
            FixedPoint64 inflateRadius)
        {
            var absX = direction.x.RawValue >= 0 ? direction.x.RawValue : -direction.x.RawValue;
            var absY = direction.y.RawValue >= 0 ? direction.y.RawValue : -direction.y.RawValue;
            var absZ = direction.z.RawValue >= 0 ? direction.z.RawValue : -direction.z.RawValue;

            var ctx = new RaySlabContext
            {
                Origin = origin,
                Direction = direction,
                InflateRadius = inflateRadius,
                HasInvX = absX >= MinSafeInvDirRaw,
                HasInvY = absY >= MinSafeInvDirRaw,
                HasInvZ = absZ >= MinSafeInvDirRaw
            };

            if (ctx.HasInvX)
            {
                ctx.InvDirX = FixedPoint64.One / direction.x;
            }

            if (ctx.HasInvY)
            {
                ctx.InvDirY = FixedPoint64.One / direction.y;
            }

            if (ctx.HasInvZ)
            {
                ctx.InvDirZ = FixedPoint64.One / direction.z;
            }

            return ctx;
        }

        /// <summary>
        /// 高速纯定点数 Slab 射线-AABB 入口距离计算（带安全防溢出与微小保守容差，保证 0 漏检）。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FixedPoint64 RayAabbEntryT(
            in RaySlabContext ctx,
            in FixedPointVector3 rawMin,
            in FixedPointVector3 rawMax,
            FixedPoint64 maxT)
        {
            var pad = ctx.InflateRadius;
            var minX = pad.RawValue > 0 ? rawMin.x - pad : rawMin.x;
            var maxX = pad.RawValue > 0 ? rawMax.x + pad : rawMax.x;
            var minY = pad.RawValue > 0 ? rawMin.y - pad : rawMin.y;
            var maxY = pad.RawValue > 0 ? rawMax.y + pad : rawMax.y;
            var minZ = pad.RawValue > 0 ? rawMin.z - pad : rawMin.z;
            var maxZ = pad.RawValue > 0 ? rawMax.z + pad : rawMax.z;

            var ox = ctx.Origin.x;
            var oy = ctx.Origin.y;
            var oz = ctx.Origin.z;

            if (ox.RawValue >= minX.RawValue && ox.RawValue <= maxX.RawValue &&
                oy.RawValue >= minY.RawValue && oy.RawValue <= maxY.RawValue &&
                oz.RawValue >= minZ.RawValue && oz.RawValue <= maxZ.RawValue)
            {
                return FixedPoint64.Zero;
            }

            var tMin = FixedPoint64.Zero;
            var tMax = maxT;

            // X 轴 Slab
            if (ctx.HasInvX)
            {
                var t1 = (minX - ox) * ctx.InvDirX;
                var t2 = (maxX - ox) * ctx.InvDirX;
                if (t1.RawValue > t2.RawValue)
                {
                    (t1, t2) = (t2, t1);
                }

                if (t1.RawValue > tMin.RawValue)
                {
                    tMin = t1;
                }

                if (t2.RawValue < tMax.RawValue)
                {
                    tMax = t2;
                }

                if (tMin.RawValue - FixedPoint64.EN3.RawValue > tMax.RawValue)
                {
                    return FixedPoint64.MaxValue;
                }
            }
            else
            {
                var endX = ox + ctx.Direction.x * maxT;
                if ((ox.RawValue < minX.RawValue && endX.RawValue < minX.RawValue) ||
                    (ox.RawValue > maxX.RawValue && endX.RawValue > maxX.RawValue))
                {
                    return FixedPoint64.MaxValue;
                }
            }

            // Z 轴 Slab（2.5D 战斗中 Z 轴区分度高于 Y 轴，提前检查剪枝更快）
            if (ctx.HasInvZ)
            {
                var t1 = (minZ - oz) * ctx.InvDirZ;
                var t2 = (maxZ - oz) * ctx.InvDirZ;
                if (t1.RawValue > t2.RawValue)
                {
                    (t1, t2) = (t2, t1);
                }

                if (t1.RawValue > tMin.RawValue)
                {
                    tMin = t1;
                }

                if (t2.RawValue < tMax.RawValue)
                {
                    tMax = t2;
                }

                if (tMin.RawValue - FixedPoint64.EN3.RawValue > tMax.RawValue)
                {
                    return FixedPoint64.MaxValue;
                }
            }
            else
            {
                var endZ = oz + ctx.Direction.z * maxT;
                if ((oz.RawValue < minZ.RawValue && endZ.RawValue < minZ.RawValue) ||
                    (oz.RawValue > maxZ.RawValue && endZ.RawValue > maxZ.RawValue))
                {
                    return FixedPoint64.MaxValue;
                }
            }

            // Y 轴 Slab
            if (ctx.HasInvY)
            {
                var t1 = (minY - oy) * ctx.InvDirY;
                var t2 = (maxY - oy) * ctx.InvDirY;
                if (t1.RawValue > t2.RawValue)
                {
                    (t1, t2) = (t2, t1);
                }

                if (t1.RawValue > tMin.RawValue)
                {
                    tMin = t1;
                }

                if (t2.RawValue < tMax.RawValue)
                {
                    tMax = t2;
                }

                if (tMin.RawValue - FixedPoint64.EN3.RawValue > tMax.RawValue)
                {
                    return FixedPoint64.MaxValue;
                }
            }
            else
            {
                var endY = oy + ctx.Direction.y * maxT;
                if ((oy.RawValue < minY.RawValue && endY.RawValue < minY.RawValue) ||
                    (oy.RawValue > maxY.RawValue && endY.RawValue > maxY.RawValue))
                {
                    return FixedPoint64.MaxValue;
                }
            }

            var safeEntry = tMin - FixedPoint64.EN3;
            return safeEntry.RawValue > 0 ? safeEntry : FixedPoint64.Zero;
        }

        /// <summary>
        /// 导出所有活跃 BVH 节点的包围盒（供编辑器调试绘制）。
        /// </summary>
        public void CollectNodeBounds(List<FixedPointAABB> bounds)
        {
            if (m_root == NullNode)
            {
                return;
            }

            var stack = m_queryStack;
            var sp = 0;
            stack[sp++] = m_root;
            var nodes = m_nodes;

            while (sp > 0)
            {
                var nodeId = stack[--sp];
                ref var node = ref nodes[nodeId];
                bounds.Add(new FixedPointAABB(node.Min, node.Max));

                if (node.Left != NullNode)
                {
                    if (sp + 2 > stack.Length)
                    {
                        Array.Resize(ref m_queryStack, stack.Length * 2);
                        stack = m_queryStack;
                    }

                    stack[sp++] = node.Right;
                    stack[sp++] = node.Left;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsInside(
            in FixedPointVector3 innerMin,
            in FixedPointVector3 innerMax,
            in FixedPointVector3 outerMin,
            in FixedPointVector3 outerMax)
        {
            return innerMin.x.RawValue >= outerMin.x.RawValue &&
                   innerMin.y.RawValue >= outerMin.y.RawValue &&
                   innerMin.z.RawValue >= outerMin.z.RawValue &&
                   innerMax.x.RawValue <= outerMax.x.RawValue &&
                   innerMax.y.RawValue <= outerMax.y.RawValue &&
                   innerMax.z.RawValue <= outerMax.z.RawValue;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CombineAabb(
            in FixedPointVector3 minA,
            in FixedPointVector3 maxA,
            in FixedPointVector3 minB,
            in FixedPointVector3 maxB,
            out FixedPointVector3 outMin,
            out FixedPointVector3 outMax)
        {
            outMin = new FixedPointVector3(
                minA.x.RawValue < minB.x.RawValue ? minA.x : minB.x,
                minA.y.RawValue < minB.y.RawValue ? minA.y : minB.y,
                minA.z.RawValue < minB.z.RawValue ? minA.z : minB.z);
            outMax = new FixedPointVector3(
                maxA.x.RawValue > maxB.x.RawValue ? maxA.x : maxB.x,
                maxA.y.RawValue > maxB.y.RawValue ? maxA.y : maxB.y,
                maxA.z.RawValue > maxB.z.RawValue ? maxA.z : maxB.z);
        }

        /// <summary>
        /// 计算无溢出、100% 确定性的量化半表面积代价（单位约为 1/256 米）。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long HalfSurfaceArea(in FixedPointVector3 min, in FixedPointVector3 max)
        {
            var dx = ((max.x.RawValue - min.x.RawValue) >> 24) + 1;
            var dy = ((max.y.RawValue - min.y.RawValue) >> 24) + 1;
            var dz = ((max.z.RawValue - min.z.RawValue) >> 24) + 1;
            if (dx < 1)
            {
                dx = 1;
            }

            if (dy < 1)
            {
                dy = 1;
            }

            if (dz < 1)
            {
                dz = 1;
            }

            return dx * dy + dy * dz + dz * dx;
        }
    }
}
