using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 圆形自碰撞配对回调接口（使用 struct 实现可被 JIT/IL2CPP 完全内联，零 GC、零虚调用）。
    /// </summary>
    public interface ICirclePairVisitor2D
    {
        /// <summary>
        /// 当两个圆形单位重叠时触发。
        /// </summary>
        /// <param name="entityA">单位 A 的外部实体 ID。</param>
        /// <param name="entityB">单位 B 的外部实体 ID。</param>
        /// <param name="delta">从 A 圆心指向 B 圆心的位移向量（B - A）。</param>
        /// <param name="distanceSqr">两圆心距离平方。</param>
        /// <param name="radiusSum">两圆半径之和。</param>
        void OnPair(
            int entityA,
            int entityB,
            FixedPointVector2 delta,
            FixedPoint64 distanceSqr,
            FixedPoint64 radiusSum);
    }

    /// <summary>
    /// 2D 空间查询实体过滤接口（使用 struct 实现以消除委托分配，例如按阵营/掩码过滤）。
    /// </summary>
    public interface IEntityFilter2D
    {
        /// <summary>返回 true 表示该实体允许参与当前查询。</summary>
        bool Match(int entityId);
    }

    /// <summary>
    /// 面向 10k+ 纯 2D 割草、弹幕、RTS 兵团的纯值类型 ID 扁平空间网格。
    /// <para>
    /// 特性：零托管对象引用、零字典查找、零运行时 GC、100% 确定性遍历顺序；
    /// 支持无界空间哈希（带 cellKey 冲突校验）与有界密铺网格（零哈希冲突）两种寻址模式；
    /// 提供半邻域自碰撞配对（ForEachSelfCirclePair）、弹幕首命中早退（QueryFirst*）、
    /// RTS 螺旋扩格最近邻（QueryNearestCircle）与 Span&lt;int&gt; 零分配区域查询。
    /// </para>
    /// </summary>
    public sealed class FPSpatialGrid2D
    {
        private const int MaxCellsPerItem = 16;

        private readonly FixedPoint64 m_cellSize;
        private readonly int m_cellShift;
        private readonly int m_rawShift;

        // 有界密铺模式参数（零哈希冲突）
        private readonly bool m_isBounded;
        private readonly int m_originCx;
        private readonly int m_originCy;
        private readonly int m_gridWidth;
        private readonly int m_gridHeight;
        private readonly int m_boundedBucketCount;

        // 紧凑槽位数组（零托管对象引用）
        private int[] m_handles;
        private FixedPointAABB2D[] m_bounds;
        private FixedPointVector2[] m_centers;
        private FixedPoint64[] m_radii;
        private bool[] m_hasCircle;
        private bool[] m_active;
        private int[] m_itemMinCx;
        private int[] m_itemMaxCx;
        private int[] m_itemMinCy;
        private int[] m_itemMaxCy;
        private int[] m_visitedStamp;
        private int[] m_pairCounts;

        private readonly Stack<int> m_freeSlots = new Stack<int>(64);
        private readonly List<int> m_overflowSlots = new List<int>(16);

        // 扁平桶数组（两趟计数排序构建）
        private int[] m_bucketStart;
        private int[] m_bucketCursor;
        private int[] m_bucketEntries;
        private long[] m_entryCellKeys;
        private int[] m_pairBuckets;
        private int m_pairBucketCount;

        private int m_slotCount;
        private int m_activeCount;
        private int m_bucketCount;
        private int m_bucketMask;
        private int m_queryStamp;
        private bool m_dirty = true;
        private FixedPoint64 m_maxCircleRadius;

        /// <summary>
        /// 创建无界 2D 扁平空间哈希网格；单元格边长向上取到 2 的幂。
        /// </summary>
        public FPSpatialGrid2D(FixedPoint64 cellSize, int initialCapacity = 256)
        {
            ResolveCellSize(cellSize, out m_cellSize, out m_cellShift, out m_rawShift);
            m_isBounded = false;
            m_bucketCount = 1024;
            m_bucketMask = 1023;
            AllocateInitial(Math.Max(16, initialCapacity), m_bucketCount);
        }

        /// <summary>
        /// 创建有界 2D 密铺网格（零哈希冲突，适合固定战场尺寸的 RTS / 割草地图）。
        /// 超出地图边界的对象会自动回退到溢出列表，不会漏检。
        /// </summary>
        public FPSpatialGrid2D(
            FixedPoint64 cellSize,
            FixedPointVector2 worldMin,
            FixedPointVector2 worldMax,
            int initialCapacity = 256)
        {
            ResolveCellSize(cellSize, out m_cellSize, out m_cellShift, out m_rawShift);

            var minCx = (int)(worldMin.x.RawValue >> m_rawShift);
            var minCy = (int)(worldMin.y.RawValue >> m_rawShift);
            var maxCx = (int)(worldMax.x.RawValue >> m_rawShift);
            var maxCy = (int)(worldMax.y.RawValue >> m_rawShift);
            if (maxCx < minCx)
            {
                var tmp = minCx;
                minCx = maxCx;
                maxCx = tmp;
            }

            if (maxCy < minCy)
            {
                var tmp = minCy;
                minCy = maxCy;
                maxCy = tmp;
            }

            var width = maxCx - minCx + 1;
            var height = maxCy - minCy + 1;
            var totalCells = (long)width * height;
            if (totalCells > 0 && totalCells <= (1 << 20))
            {
                m_isBounded = true;
                m_originCx = minCx;
                m_originCy = minCy;
                m_gridWidth = width;
                m_gridHeight = height;
                m_boundedBucketCount = (int)totalCells;
                m_bucketCount = m_boundedBucketCount;
                m_bucketMask = 0;
            }
            else
            {
                // 超大有界范围自动回退到无界空间哈希，防止桶数组过大。
                m_isBounded = false;
                m_bucketCount = 1024;
                m_bucketMask = 1023;
            }

            AllocateInitial(Math.Max(16, initialCapacity), m_bucketCount);
        }

        /// <summary>当前活跃实体数量。</summary>
        public int Count => m_activeCount;

        /// <summary>当前生效的单元格边长（2 的幂）。</summary>
        public FixedPoint64 CellSize => m_cellSize;

        /// <summary>是否处于有界密铺（零哈希冲突）模式。</summary>
        public bool IsBounded => m_isBounded;

        #region 注册 / 更新 / 批量灌入

        /// <summary>清空全部槽位，准备本帧从 SoA 实体数组直接批量写入。</summary>
        public void BeginBatch()
        {
            m_slotCount = 0;
            m_activeCount = 0;
            m_freeSlots.Clear();
            m_overflowSlots.Clear();
            m_dirty = true;
        }

        /// <summary>在 <see cref="BeginBatch"/> 后顺序追加圆形实体，返回内部槽位索引。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int AddCircle(int entityId, FixedPointVector2 center, FixedPoint64 radius)
        {
            var slot = m_slotCount++;
            if (slot >= m_handles.Length)
            {
                EnsureSlotCapacity(m_slotCount);
            }

            m_handles[slot] = entityId;
            m_centers[slot] = center;
            m_radii[slot] = radius;
            m_bounds[slot] = new FixedPointAABB2D(
                new FixedPointVector2(center.x - radius, center.y - radius),
                new FixedPointVector2(center.x + radius, center.y + radius));
            m_hasCircle[slot] = true;
            m_active[slot] = true;
            m_activeCount++;
            return slot;
        }

        /// <summary>在 <see cref="BeginBatch"/> 后顺序追加包围盒实体，返回内部槽位索引。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int AddBounds(int entityId, FixedPointAABB2D bounds)
        {
            var slot = m_slotCount++;
            if (slot >= m_handles.Length)
            {
                EnsureSlotCapacity(m_slotCount);
            }

            m_handles[slot] = entityId;
            m_bounds[slot] = bounds;
            m_hasCircle[slot] = false;
            m_active[slot] = true;
            m_activeCount++;
            return slot;
        }

        /// <summary>结束批量写入并立即重建索引。</summary>
        public void EndBatch()
        {
            m_dirty = true;
            EnsureRebuilt();
        }

        /// <summary>持久化注册一个圆形实体，返回可复用的整数槽位句柄（用于 O(1) 原地更新）。</summary>
        public int RegisterCircle(int entityId, FixedPointVector2 center, FixedPoint64 radius)
        {
            var slot = AllocateSlot();
            m_handles[slot] = entityId;
            m_centers[slot] = center;
            m_radii[slot] = radius;
            m_bounds[slot] = new FixedPointAABB2D(
                new FixedPointVector2(center.x - radius, center.y - radius),
                new FixedPointVector2(center.x + radius, center.y + radius));
            m_hasCircle[slot] = true;
            m_active[slot] = true;
            m_activeCount++;
            m_dirty = true;
            return slot;
        }

        /// <summary>持久化注册一个包围盒实体，返回可复用的整数槽位句柄。</summary>
        public int RegisterBounds(int entityId, FixedPointAABB2D bounds)
        {
            var slot = AllocateSlot();
            m_handles[slot] = entityId;
            m_bounds[slot] = bounds;
            m_hasCircle[slot] = false;
            m_active[slot] = true;
            m_activeCount++;
            m_dirty = true;
            return slot;
        }

        /// <summary>按槽位 O(1) 原地更新圆形实体位置与半径。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void UpdateCircle(int slot, FixedPointVector2 center, FixedPoint64 radius)
        {
            if ((uint)slot >= (uint)m_slotCount || !m_active[slot])
            {
                return;
            }

            m_centers[slot] = center;
            m_radii[slot] = radius;
            m_bounds[slot] = new FixedPointAABB2D(
                new FixedPointVector2(center.x - radius, center.y - radius),
                new FixedPointVector2(center.x + radius, center.y + radius));
            m_hasCircle[slot] = true;
            m_dirty = true;
        }

        /// <summary>按槽位 O(1) 原地更新包围盒。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void UpdateBounds(int slot, FixedPointAABB2D bounds)
        {
            if ((uint)slot >= (uint)m_slotCount || !m_active[slot])
            {
                return;
            }

            m_bounds[slot] = bounds;
            m_hasCircle[slot] = false;
            m_dirty = true;
        }

        /// <summary>按槽位注销实体并回收槽位。</summary>
        public bool Unregister(int slot)
        {
            if ((uint)slot >= (uint)m_slotCount || !m_active[slot])
            {
                return false;
            }

            m_active[slot] = false;
            m_hasCircle[slot] = false;
            m_freeSlots.Push(slot);
            m_activeCount--;
            m_dirty = true;
            return true;
        }

        /// <summary>清空全部实体与索引。</summary>
        public void Clear()
        {
            BeginBatch();
        }

        /// <summary>立即重建内部桶数组（若自上次重建后无变更则直接返回）。</summary>
        public void Rebuild()
        {
            EnsureRebuilt();
        }

        #endregion

        #region 割草 / RTS 自碰撞配对（半邻域唯一交集最小角去重）

        /// <summary>
        /// 遍历全部互相重叠的圆形实体对（每对只触发一次，零重复、零漏对、零堆分配、100% 确定性顺序）。
        /// </summary>
        /// <typeparam name="TVisitor">值类型回调结构，避免委托分配与虚调用。</typeparam>
        /// <param name="visitor">回调接收器。</param>
        /// <param name="maxPairsPerEntity">
        /// 单个实体允许触发的最大配对次数上限（0 表示不限制）。
        /// 在割草/RTS 高度扎堆场景设为 6~8 可将最坏复杂度锁定在线性 O(N)。
        /// </param>
        /// <returns>实际触发的碰撞对总数。</returns>
        public int ForEachSelfCirclePair<TVisitor>(ref TVisitor visitor, int maxPairsPerEntity = 0)
            where TVisitor : struct, ICirclePairVisitor2D
        {
            EnsureRebuilt();
            if (m_activeCount < 2)
            {
                return 0;
            }

            var limitPairs = maxPairsPerEntity > 0;
            if (limitPairs)
            {
                Array.Clear(m_pairCounts, 0, m_slotCount);
            }

            var totalPairs = 0;

            if (m_isBounded)
            {
                for (var bi = 0; bi < m_pairBucketCount; bi++)
                {
                    var bucket = m_pairBuckets[bi];
                    var start = m_bucketStart[bucket];
                    var end = m_bucketStart[bucket + 1];
                    var cy = m_originCy + bucket / m_gridWidth;
                    var cx = m_originCx + bucket % m_gridWidth;

                    for (var i = start; i < end - 1; i++)
                    {
                        var slotA = m_bucketEntries[i];
                        if (!m_hasCircle[slotA])
                        {
                            continue;
                        }

                        if (limitPairs && m_pairCounts[slotA] >= maxPairsPerEntity)
                        {
                            continue;
                        }

                        var minXa = m_itemMinCx[slotA];
                        var minYa = m_itemMinCy[slotA];
                        var centerA = m_centers[slotA];
                        var radiusA = m_radii[slotA];
                        var handleA = m_handles[slotA];

                        for (var j = i + 1; j < end; j++)
                        {
                            var slotB = m_bucketEntries[j];
                            if (!m_hasCircle[slotB])
                            {
                                continue;
                            }

                            // 仅在两物体占据格子的唯一最小交集角 (max(minX), max(minY)) 触发一次，零重复、零漏对。
                            var ox = minXa > m_itemMinCx[slotB] ? minXa : m_itemMinCx[slotB];
                            var oy = minYa > m_itemMinCy[slotB] ? minYa : m_itemMinCy[slotB];
                            if (ox != cx || oy != cy)
                            {
                                continue;
                            }

                            if (limitPairs && m_pairCounts[slotB] >= maxPairsPerEntity)
                            {
                                continue;
                            }

                            var radiusSum = radiusA + m_radii[slotB];
                            var dx = m_centers[slotB].x - centerA.x;
                            var dy = m_centers[slotB].y - centerA.y;
                            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                            {
                                continue;
                            }

                            var distSqr = dx * dx + dy * dy;
                            if (distSqr <= radiusSum * radiusSum)
                            {
                                visitor.OnPair(
                                    handleA,
                                    m_handles[slotB],
                                    new FixedPointVector2(dx, dy),
                                    distSqr,
                                    radiusSum);
                                totalPairs++;
                                if (limitPairs)
                                {
                                    m_pairCounts[slotA]++;
                                    m_pairCounts[slotB]++;
                                    if (m_pairCounts[slotA] >= maxPairsPerEntity)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var bi = 0; bi < m_pairBucketCount; bi++)
                {
                    var bucket = m_pairBuckets[bi];
                    var start = m_bucketStart[bucket];
                    var end = m_bucketStart[bucket + 1];

                    for (var i = start; i < end - 1; i++)
                    {
                        var slotA = m_bucketEntries[i];
                        if (!m_hasCircle[slotA])
                        {
                            continue;
                        }

                        if (limitPairs && m_pairCounts[slotA] >= maxPairsPerEntity)
                        {
                            continue;
                        }

                        var keyA = m_entryCellKeys[i];
                        UnpackCellKey(keyA, out var cx, out var cy);
                        var minXa = m_itemMinCx[slotA];
                        var minYa = m_itemMinCy[slotA];
                        var centerA = m_centers[slotA];
                        var radiusA = m_radii[slotA];
                        var handleA = m_handles[slotA];

                        for (var j = i + 1; j < end; j++)
                        {
                            // 先校验 cellKey，直接滤除哈希冲突到同一桶的其他格子条目。
                            if (m_entryCellKeys[j] != keyA)
                            {
                                continue;
                            }

                            var slotB = m_bucketEntries[j];
                            if (!m_hasCircle[slotB])
                            {
                                continue;
                            }

                            var ox = minXa > m_itemMinCx[slotB] ? minXa : m_itemMinCx[slotB];
                            var oy = minYa > m_itemMinCy[slotB] ? minYa : m_itemMinCy[slotB];
                            if (ox != cx || oy != cy)
                            {
                                continue;
                            }

                            if (limitPairs && m_pairCounts[slotB] >= maxPairsPerEntity)
                            {
                                continue;
                            }

                            var radiusSum = radiusA + m_radii[slotB];
                            var dx = m_centers[slotB].x - centerA.x;
                            var dy = m_centers[slotB].y - centerA.y;
                            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                            {
                                continue;
                            }

                            var distSqr = dx * dx + dy * dy;
                            if (distSqr <= radiusSum * radiusSum)
                            {
                                visitor.OnPair(
                                    handleA,
                                    m_handles[slotB],
                                    new FixedPointVector2(dx, dy),
                                    distSqr,
                                    radiusSum);
                                totalPairs++;
                                if (limitPairs)
                                {
                                    m_pairCounts[slotA]++;
                                    m_pairCounts[slotB]++;
                                    if (m_pairCounts[slotA] >= maxPairsPerEntity)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // 超大溢出实体与普通实体及彼此之间补测
            if (m_overflowSlots.Count > 0)
            {
                for (var oi = 0; oi < m_overflowSlots.Count; oi++)
                {
                    var slotA = m_overflowSlots[oi];
                    if (!m_hasCircle[slotA])
                    {
                        continue;
                    }

                    var centerA = m_centers[slotA];
                    var radiusA = m_radii[slotA];
                    var handleA = m_handles[slotA];

                    for (var slotB = 0; slotB < m_slotCount; slotB++)
                    {
                        if (!m_active[slotB] || !m_hasCircle[slotB] || slotB == slotA)
                        {
                            continue;
                        }

                        // 若 slotB 也是溢出实体，仅在 slotA < slotB 时检测一次，避免重复。
                        if (IsOverflowSlot(slotB) && slotB < slotA)
                        {
                            continue;
                        }

                        if (limitPairs &&
                            (m_pairCounts[slotA] >= maxPairsPerEntity || m_pairCounts[slotB] >= maxPairsPerEntity))
                        {
                            continue;
                        }

                        var radiusSum = radiusA + m_radii[slotB];
                        var dx = m_centers[slotB].x - centerA.x;
                        var dy = m_centers[slotB].y - centerA.y;
                        if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                        {
                            continue;
                        }

                        var distSqr = dx * dx + dy * dy;
                        if (distSqr <= radiusSum * radiusSum)
                        {
                            visitor.OnPair(
                                handleA,
                                m_handles[slotB],
                                new FixedPointVector2(dx, dy),
                                distSqr,
                                radiusSum);
                            totalPairs++;
                            if (limitPairs)
                            {
                                m_pairCounts[slotA]++;
                                m_pairCounts[slotB]++;
                            }
                        }
                    }
                }
            }

            return totalPairs;
        }

        #endregion

        #region 非穿透弹幕早退查询（QueryFirst*）

        /// <summary>查询与指定圆重叠的首个实体，命中后立即早退。</summary>
        public bool QueryFirstCircle(
            FixedPointVector2 center,
            FixedPoint64 radius,
            out int entityId,
            int ignoreEntityId = -1)
        {
            var filter = new IgnoreEntityFilter(ignoreEntityId);
            return QueryFirstCircle(center, radius, ref filter, out entityId);
        }

        /// <summary>查询与指定圆重叠且满足过滤条件的首个实体，命中后立即早退。</summary>
        public bool QueryFirstCircle<TFilter>(
            FixedPointVector2 center,
            FixedPoint64 radius,
            ref TFilter filter,
            out int entityId)
            where TFilter : struct, IEntityFilter2D
        {
            entityId = -1;
            if (radius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();

            var query = new FixedPointAABB2D(
                new FixedPointVector2(center.x - radius, center.y - radius),
                new FixedPointVector2(center.x + radius, center.y + radius));
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                var handle = m_handles[slot];
                                if (filter.Match(handle) && OverlapsCircleSlot(slot, center, radius))
                                {
                                    entityId = handle;
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            var handle = m_handles[slot];
                            if (filter.Match(handle) && OverlapsCircleSlot(slot, center, radius))
                            {
                                entityId = handle;
                                return true;
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                var handle = m_handles[slot];
                if (filter.Match(handle) && OverlapsCircleSlot(slot, center, radius))
                {
                    entityId = handle;
                    return true;
                }
            }

            return false;
        }

        /// <summary>查询与指定 2D 胶囊体（高速弹道/冲刺）重叠的首个实体，命中后立即早退。</summary>
        public bool QueryFirstCapsule(
            FixedPointCapsule2D capsule,
            out int entityId,
            int ignoreEntityId = -1)
        {
            var filter = new IgnoreEntityFilter(ignoreEntityId);
            return QueryFirstCapsule(capsule, ref filter, out entityId);
        }

        /// <summary>查询与指定 2D 胶囊体重叠且满足过滤条件的首个实体，命中后立即早退。</summary>
        public bool QueryFirstCapsule<TFilter>(
            FixedPointCapsule2D capsule,
            ref TFilter filter,
            out int entityId)
            where TFilter : struct, IEntityFilter2D
        {
            entityId = -1;
            if (capsule.radius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();

            GetCellRange(capsule.bounds, out var minX, out var minY, out var maxX, out var maxY);
            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                var handle = m_handles[slot];
                                if (filter.Match(handle) && OverlapsCapsuleSlot(slot, capsule))
                                {
                                    entityId = handle;
                                    return true;
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            var handle = m_handles[slot];
                            if (filter.Match(handle) && OverlapsCapsuleSlot(slot, capsule))
                            {
                                entityId = handle;
                                return true;
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                var handle = m_handles[slot];
                if (filter.Match(handle) && OverlapsCapsuleSlot(slot, capsule))
                {
                    entityId = handle;
                    return true;
                }
            }

            return false;
        }

        #endregion

        #region RTS 螺旋扩格最近邻索敌（QueryNearestCircle）

        /// <summary>
        /// 在最大搜索半径内查找距离 <paramref name="center"/> 最近的实体（按圆心/最近点距离平方排序；
        /// 等距时按 <paramref name="entityId"/> 较小者胜出，100% 确定性）。
        /// 内部采用从中心格向外逐环扩格并动态收缩搜索环数，大视野索敌时可跳过 90%+ 远格。
        /// </summary>
        public bool QueryNearestCircle(
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            out int entityId,
            out FixedPoint64 distanceSqr,
            int ignoreEntityId = -1)
        {
            var filter = new IgnoreEntityFilter(ignoreEntityId);
            return QueryNearestCircle(center, maxRadius, ref filter, out entityId, out distanceSqr);
        }

        /// <summary>带过滤器的螺旋扩格最近邻查询（适合 RTS 按阵营/类型索敌）。</summary>
        public bool QueryNearestCircle<TFilter>(
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            out int entityId,
            out FixedPoint64 distanceSqr)
            where TFilter : struct, IEntityFilter2D
        {
            entityId = -1;
            distanceSqr = FixedPoint64.MaxValue;
            if (maxRadius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();

            var found = false;
            var bestHandle = int.MaxValue;
            var bestDistSqr = FixedPoint64.MaxValue;

            // 先检查超大溢出条目，可能直接给出一个较小的初始半径上界。
            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                TryRelaxNearest(slot, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
            }

            var cx0 = (int)(center.x.RawValue >> m_rawShift);
            var cy0 = (int)(center.y.RawValue >> m_rawShift);

            // 计算初始最大环数（包含最大圆形半径以防目标中心在搜索半径外但边缘相交）。
            var effectiveSearch = maxRadius + m_maxCircleRadius;
            var maxRing = ComputeRingLimit(center, cx0, cy0, effectiveSearch);
            if (found)
            {
                var bestDist = FixedPointMath.Sqrt(bestDistSqr);
                var shrunk = ComputeRingLimit(center, cx0, cy0, bestDist);
                if (shrunk < maxRing)
                {
                    maxRing = shrunk;
                }
            }

            for (var ring = 0; ring <= maxRing; ring++)
            {
                var prevBestSqr = bestDistSqr;
                if (ring == 0)
                {
                    ScanCellNearest(cx0, cy0, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                }
                else
                {
                    var left = cx0 - ring;
                    var right = cx0 + ring;
                    var bottom = cy0 - ring;
                    var top = cy0 + ring;

                    // 底边与顶边
                    for (var x = left; x <= right; x++)
                    {
                        ScanCellNearest(x, bottom, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                        ScanCellNearest(x, top, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                    }

                    // 左边与右边（不含四角）
                    for (var y = bottom + 1; y <= top - 1; y++)
                    {
                        ScanCellNearest(left, y, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                        ScanCellNearest(right, y, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                    }
                }

                if (found && bestDistSqr.RawValue < prevBestSqr.RawValue)
                {
                    // 任何圆心更近的目标其包围盒必包含自身圆心，因此只需扫描覆盖 bestDist 的环即可保证零漏检。
                    var bestDist = FixedPointMath.Sqrt(bestDistSqr);
                    var shrunk = ComputeRingLimit(center, cx0, cy0, bestDist);
                    if (shrunk < maxRing)
                    {
                        maxRing = shrunk;
                    }
                }
            }

            if (found)
            {
                entityId = bestHandle;
                distanceSqr = bestDistSqr;
            }

            return found;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ComputeRingLimit(FixedPointVector2 center, int cx0, int cy0, FixedPoint64 extent)
        {
            var minX = (int)((center.x - extent).RawValue >> m_rawShift);
            var maxX = (int)((center.x + extent).RawValue >> m_rawShift);
            var minY = (int)((center.y - extent).RawValue >> m_rawShift);
            var maxY = (int)((center.y + extent).RawValue >> m_rawShift);

            var dxLeft = cx0 - minX;
            var dxRight = maxX - cx0;
            var dyBottom = cy0 - minY;
            var dyTop = maxY - cy0;
            var rx = dxLeft > dxRight ? dxLeft : dxRight;
            var ry = dyBottom > dyTop ? dyBottom : dyTop;
            return rx > ry ? rx : ry;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ScanCellNearest<TFilter>(
            int cx,
            int cy,
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            ref bool found,
            ref int bestHandle,
            ref FixedPoint64 bestDistSqr)
            where TFilter : struct, IEntityFilter2D
        {
            if (m_isBounded)
            {
                var lx = cx - m_originCx;
                var ly = cy - m_originCy;
                if ((uint)lx >= (uint)m_gridWidth || (uint)ly >= (uint)m_gridHeight)
                {
                    return;
                }

                var bucket = ly * m_gridWidth + lx;
                var start = m_bucketStart[bucket];
                var end = m_bucketStart[bucket + 1];
                for (var i = start; i < end; i++)
                {
                    var slot = m_bucketEntries[i];
                    if (m_visitedStamp[slot] == m_queryStamp)
                    {
                        continue;
                    }

                    m_visitedStamp[slot] = m_queryStamp;
                    TryRelaxNearest(slot, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                }
            }
            else
            {
                var cellKey = PackCellKey(cx, cy);
                var bucket = HashCell(cx, cy);
                var start = m_bucketStart[bucket];
                var end = m_bucketStart[bucket + 1];
                for (var i = start; i < end; i++)
                {
                    if (m_entryCellKeys[i] != cellKey)
                    {
                        continue;
                    }

                    var slot = m_bucketEntries[i];
                    if (m_visitedStamp[slot] == m_queryStamp)
                    {
                        continue;
                    }

                    m_visitedStamp[slot] = m_queryStamp;
                    TryRelaxNearest(slot, center, maxRadius, ref filter, ref found, ref bestHandle, ref bestDistSqr);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void TryRelaxNearest<TFilter>(
            int slot,
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            ref bool found,
            ref int bestHandle,
            ref FixedPoint64 bestDistSqr)
            where TFilter : struct, IEntityFilter2D
        {
            var handle = m_handles[slot];
            if (!filter.Match(handle))
            {
                return;
            }

            FixedPoint64 distSqr;
            if (m_hasCircle[slot])
            {
                var radiusSum = maxRadius + m_radii[slot];
                var dx = m_centers[slot].x - center.x;
                var dy = m_centers[slot].y - center.y;
                if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                {
                    return;
                }

                distSqr = dx * dx + dy * dy;
                if (distSqr > radiusSum * radiusSum)
                {
                    return;
                }
            }
            else
            {
                var box = m_bounds[slot];
                var closestX = FixedPointMath.Clamp(center.x, box.min.x, box.max.x);
                var closestY = FixedPointMath.Clamp(center.y, box.min.y, box.max.y);
                var dx = center.x - closestX;
                var dy = center.y - closestY;
                if (FixedPointMath.Abs(dx) > maxRadius || FixedPointMath.Abs(dy) > maxRadius)
                {
                    return;
                }

                distSqr = dx * dx + dy * dy;
                if (distSqr > maxRadius * maxRadius)
                {
                    return;
                }
            }

            if (!found ||
                distSqr.RawValue < bestDistSqr.RawValue ||
                (distSqr.RawValue == bestDistSqr.RawValue && handle < bestHandle))
            {
                found = true;
                bestDistSqr = distSqr;
                bestHandle = handle;
            }
        }

        #endregion

        #region 零分配 Span<int> 区域查询与 2D DDA 射线

        /// <summary>查询与指定圆重叠的实体 ID 并写入 <paramref name="results"/>，返回实际写入数量。</summary>
        public int QueryCircle(FixedPointVector2 center, FixedPoint64 radius, Span<int> results)
        {
            if (results.Length == 0 || radius.RawValue < 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();

            var written = 0;
            var capacity = results.Length;
            var query = new FixedPointAABB2D(
                new FixedPointVector2(center.x - radius, center.y - radius),
                new FixedPointVector2(center.x + radius, center.y + radius));
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                if (OverlapsCircleSlot(slot, center, radius))
                                {
                                    results[written++] = m_handles[slot];
                                    if (written >= capacity)
                                    {
                                        return written;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (OverlapsCircleSlot(slot, center, radius))
                            {
                                results[written++] = m_handles[slot];
                                if (written >= capacity)
                                {
                                    return written;
                                }
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (OverlapsCircleSlot(slot, center, radius))
                {
                    results[written++] = m_handles[slot];
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>查询与指定 AABB（如 RTS 框选）重叠的实体 ID 并写入 <paramref name="results"/>。</summary>
        public int QueryAABB(FixedPointAABB2D query, Span<int> results)
        {
            if (results.Length == 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();

            var written = 0;
            var capacity = results.Length;
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                if (m_bounds[slot].Overlaps(query))
                                {
                                    results[written++] = m_handles[slot];
                                    if (written >= capacity)
                                    {
                                        return written;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (m_bounds[slot].Overlaps(query))
                            {
                                results[written++] = m_handles[slot];
                                if (written >= capacity)
                                {
                                    return written;
                                }
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (m_bounds[slot].Overlaps(query))
                {
                    results[written++] = m_handles[slot];
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>查询与指定 OBB 重叠的实体 ID 并写入 <paramref name="results"/>。</summary>
        public int QueryOBB(FixedPointOBB2D obb, Span<int> results)
        {
            if (results.Length == 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();

            var written = 0;
            var capacity = results.Length;
            var aabb = obb.ToAABB();
            GetCellRange(aabb, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                if (m_bounds[slot].Overlaps(aabb) && OverlapsObbSlot(slot, obb))
                                {
                                    results[written++] = m_handles[slot];
                                    if (written >= capacity)
                                    {
                                        return written;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (m_bounds[slot].Overlaps(aabb) && OverlapsObbSlot(slot, obb))
                            {
                                results[written++] = m_handles[slot];
                                if (written >= capacity)
                                {
                                    return written;
                                }
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (m_bounds[slot].Overlaps(aabb) && OverlapsObbSlot(slot, obb))
                {
                    results[written++] = m_handles[slot];
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>查询与指定 2D 胶囊体重叠的实体 ID 并写入 <paramref name="results"/>。</summary>
        public int QueryCapsule(FixedPointCapsule2D capsule, Span<int> results)
        {
            if (results.Length == 0 || capsule.radius.RawValue < 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();

            var written = 0;
            var capacity = results.Length;
            var aabb = capsule.bounds;
            GetCellRange(aabb, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                if (m_bounds[slot].Overlaps(aabb) && OverlapsCapsuleSlot(slot, capsule))
                                {
                                    results[written++] = m_handles[slot];
                                    if (written >= capacity)
                                    {
                                        return written;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (m_bounds[slot].Overlaps(aabb) && OverlapsCapsuleSlot(slot, capsule))
                            {
                                results[written++] = m_handles[slot];
                                if (written >= capacity)
                                {
                                    return written;
                                }
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (m_bounds[slot].Overlaps(aabb) && OverlapsCapsuleSlot(slot, capsule))
                {
                    results[written++] = m_handles[slot];
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>查询与指定 2D 扇形精确重叠的实体 ID 并写入 <paramref name="results"/>。</summary>
        public int QuerySector(FixedPointSector2D sector, Span<int> results)
        {
            if (results.Length == 0 || sector.radius.RawValue < 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();

            var written = 0;
            var capacity = results.Length;
            var aabb = sector.bounds;
            GetCellRange(aabb, out var minX, out var minY, out var maxX, out var maxY);

            if (m_isBounded)
            {
                ClampCellRangeToBounds(ref minX, ref minY, ref maxX, ref maxY, out var hasOverlap);
                if (hasOverlap)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            var start = m_bucketStart[bucket];
                            var end = m_bucketStart[bucket + 1];
                            for (var i = start; i < end; i++)
                            {
                                var slot = m_bucketEntries[i];
                                if (m_visitedStamp[slot] == m_queryStamp)
                                {
                                    continue;
                                }

                                m_visitedStamp[slot] = m_queryStamp;
                                if (m_bounds[slot].Overlaps(aabb) && OverlapsSectorSlot(slot, sector))
                                {
                                    results[written++] = m_handles[slot];
                                    if (written >= capacity)
                                    {
                                        return written;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                for (var x = minX; x <= maxX; x++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        var cellKey = PackCellKey(x, y);
                        var bucket = HashCell(x, y);
                        var start = m_bucketStart[bucket];
                        var end = m_bucketStart[bucket + 1];
                        for (var i = start; i < end; i++)
                        {
                            if (m_entryCellKeys[i] != cellKey)
                            {
                                continue;
                            }

                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (m_bounds[slot].Overlaps(aabb) && OverlapsSectorSlot(slot, sector))
                            {
                                results[written++] = m_handles[slot];
                                if (written >= capacity)
                                {
                                    return written;
                                }
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (m_bounds[slot].Overlaps(aabb) && OverlapsSectorSlot(slot, sector))
                {
                    results[written++] = m_handles[slot];
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>沿 2D 射线执行 DDA 网格步进查找最近命中实体。</summary>
        public bool Raycast(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out int entityId,
            out FixedPointCollision2D collision)
        {
            entityId = -1;
            collision = default;
            if (length.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            var normalized = FixedPointIntersection2D.SafeNormalize(direction, out var dirLen);
            if (dirLen.RawValue == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();

            var bestDistance = length;
            var hasHit = false;

            for (var i = 0; i < m_overflowSlots.Count; i++)
            {
                var slot = m_overflowSlots[i];
                if (m_visitedStamp[slot] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[slot] = m_queryStamp;
                if (TestRaySlot(slot, origin, normalized, bestDistance, out var hit) &&
                    (!hasHit || hit.t < bestDistance))
                {
                    hasHit = true;
                    bestDistance = hit.t;
                    entityId = m_handles[slot];
                    collision = hit;
                }
            }

            var end = new FixedPointVector2(
                origin.x + normalized.x * length,
                origin.y + normalized.y * length);
            var cx = (int)(origin.x.RawValue >> m_rawShift);
            var cy = (int)(origin.y.RawValue >> m_rawShift);
            var endX = (int)(end.x.RawValue >> m_rawShift);
            var endY = (int)(end.y.RawValue >> m_rawShift);

            var stepX = normalized.x.RawValue > 0 ? 1 : (normalized.x.RawValue < 0 ? -1 : 0);
            var stepY = normalized.y.RawValue > 0 ? 1 : (normalized.y.RawValue < 0 ? -1 : 0);

            FixedPoint64 tMaxX;
            FixedPoint64 tDeltaX;
            if (stepX != 0)
            {
                var nextBoundaryX = FixedPoint64.FromRaw((long)(stepX > 0 ? cx + 1 : cx) << m_rawShift);
                tMaxX = (nextBoundaryX - origin.x) / normalized.x;
                tDeltaX = FixedPointMath.Abs(m_cellSize / normalized.x);
            }
            else
            {
                tMaxX = FixedPoint64.MaxValue;
                tDeltaX = FixedPoint64.MaxValue;
            }

            FixedPoint64 tMaxY;
            FixedPoint64 tDeltaY;
            if (stepY != 0)
            {
                var nextBoundaryY = FixedPoint64.FromRaw((long)(stepY > 0 ? cy + 1 : cy) << m_rawShift);
                tMaxY = (nextBoundaryY - origin.y) / normalized.y;
                tDeltaY = FixedPointMath.Abs(m_cellSize / normalized.y);
            }
            else
            {
                tMaxY = FixedPoint64.MaxValue;
                tDeltaY = FixedPoint64.MaxValue;
            }

            var maxSteps = Math.Abs(endX - cx) + Math.Abs(endY - cy) + 2;
            for (var step = 0; step < maxSteps; step++)
            {
                if (m_isBounded)
                {
                    var lx = cx - m_originCx;
                    var ly = cy - m_originCy;
                    if ((uint)lx < (uint)m_gridWidth && (uint)ly < (uint)m_gridHeight)
                    {
                        var bucket = ly * m_gridWidth + lx;
                        var startIdx = m_bucketStart[bucket];
                        var endIdx = m_bucketStart[bucket + 1];
                        for (var i = startIdx; i < endIdx; i++)
                        {
                            var slot = m_bucketEntries[i];
                            if (m_visitedStamp[slot] == m_queryStamp)
                            {
                                continue;
                            }

                            m_visitedStamp[slot] = m_queryStamp;
                            if (TestRaySlot(slot, origin, normalized, bestDistance, out var hit) &&
                                (!hasHit || hit.t < bestDistance))
                            {
                                hasHit = true;
                                bestDistance = hit.t;
                                entityId = m_handles[slot];
                                collision = hit;
                            }
                        }
                    }
                }
                else
                {
                    var cellKey = PackCellKey(cx, cy);
                    var bucket = HashCell(cx, cy);
                    var startIdx = m_bucketStart[bucket];
                    var endIdx = m_bucketStart[bucket + 1];
                    for (var i = startIdx; i < endIdx; i++)
                    {
                        if (m_entryCellKeys[i] != cellKey)
                        {
                            continue;
                        }

                        var slot = m_bucketEntries[i];
                        if (m_visitedStamp[slot] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[slot] = m_queryStamp;
                        if (TestRaySlot(slot, origin, normalized, bestDistance, out var hit) &&
                            (!hasHit || hit.t < bestDistance))
                        {
                            hasHit = true;
                            bestDistance = hit.t;
                            entityId = m_handles[slot];
                            collision = hit;
                        }
                    }
                }

                if (cx == endX && cy == endY)
                {
                    break;
                }

                if (tMaxX < tMaxY)
                {
                    if ((hasHit && tMaxX > bestDistance) || tMaxX > length)
                    {
                        break;
                    }

                    cx += stepX;
                    tMaxX = FixedPoint64.OverflowAdd(tMaxX, tDeltaX);
                }
                else
                {
                    if ((hasHit && tMaxY > bestDistance) || tMaxY > length)
                    {
                        break;
                    }

                    cy += stepY;
                    tMaxY = FixedPoint64.OverflowAdd(tMaxY, tDeltaY);
                }
            }

            return hasHit;
        }

        #endregion

        #region 内部构建与窄相辅助

        private void EnsureRebuilt()
        {
            if (!m_dirty)
            {
                return;
            }

            m_dirty = false;
            m_overflowSlots.Clear();
            m_pairBucketCount = 0;
            m_maxCircleRadius = FixedPoint64.Zero;

            if (!m_isBounded)
            {
                var desiredBuckets = 1024;
                var targetBuckets = m_activeCount * 2;
                while (desiredBuckets < targetBuckets && desiredBuckets < (1 << 20))
                {
                    desiredBuckets <<= 1;
                }

                m_bucketCount = desiredBuckets;
                m_bucketMask = m_bucketCount - 1;
                EnsureBucketCapacity(m_bucketCount);
            }

            Array.Clear(m_bucketStart, 0, m_bucketCount + 1);
            var entryCount = 0;

            if (m_isBounded)
            {
                var maxGridX = m_originCx + m_gridWidth - 1;
                var maxGridY = m_originCy + m_gridHeight - 1;

                for (var slot = 0; slot < m_slotCount; slot++)
                {
                    if (!m_active[slot])
                    {
                        continue;
                    }

                    if (m_hasCircle[slot] && m_radii[slot].RawValue > m_maxCircleRadius.RawValue)
                    {
                        m_maxCircleRadius = m_radii[slot];
                    }

                    GetCellRange(m_bounds[slot], out var minX, out var minY, out var maxX, out var maxY);
                    m_itemMinCx[slot] = minX;
                    m_itemMaxCx[slot] = maxX;
                    m_itemMinCy[slot] = minY;
                    m_itemMaxCy[slot] = maxY;

                    var cellsX = maxX - minX + 1;
                    var cellsY = maxY - minY + 1;
                    if (cellsX * cellsY > MaxCellsPerItem ||
                        minX < m_originCx || maxX > maxGridX ||
                        minY < m_originCy || maxY > maxGridY)
                    {
                        m_overflowSlots.Add(slot);
                        continue;
                    }

                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            m_bucketStart[rowOffset + x + 1]++;
                            entryCount++;
                        }
                    }
                }
            }
            else
            {
                for (var slot = 0; slot < m_slotCount; slot++)
                {
                    if (!m_active[slot])
                    {
                        continue;
                    }

                    if (m_hasCircle[slot] && m_radii[slot].RawValue > m_maxCircleRadius.RawValue)
                    {
                        m_maxCircleRadius = m_radii[slot];
                    }

                    GetCellRange(m_bounds[slot], out var minX, out var minY, out var maxX, out var maxY);
                    m_itemMinCx[slot] = minX;
                    m_itemMaxCx[slot] = maxX;
                    m_itemMinCy[slot] = minY;
                    m_itemMaxCy[slot] = maxY;

                    var cellsX = maxX - minX + 1;
                    var cellsY = maxY - minY + 1;
                    if (cellsX * cellsY > MaxCellsPerItem)
                    {
                        m_overflowSlots.Add(slot);
                        continue;
                    }

                    for (var x = minX; x <= maxX; x++)
                    {
                        for (var y = minY; y <= maxY; y++)
                        {
                            var bucket = HashCell(x, y);
                            m_bucketStart[bucket + 1]++;
                            entryCount++;
                        }
                    }
                }
            }

            // 前缀和同时收集含 >= 2 条目的桶，供自碰撞直接跳过空桶与单人桶。
            for (var i = 0; i < m_bucketCount; i++)
            {
                var countInBucket = m_bucketStart[i + 1];
                if (countInBucket >= 2)
                {
                    m_pairBuckets[m_pairBucketCount++] = i;
                }

                m_bucketStart[i + 1] = m_bucketStart[i] + countInBucket;
                m_bucketCursor[i] = m_bucketStart[i];
            }

            EnsureEntryCapacity(entryCount);

            if (m_isBounded)
            {
                var maxGridX = m_originCx + m_gridWidth - 1;
                var maxGridY = m_originCy + m_gridHeight - 1;

                for (var slot = 0; slot < m_slotCount; slot++)
                {
                    if (!m_active[slot])
                    {
                        continue;
                    }

                    var minX = m_itemMinCx[slot];
                    var maxX = m_itemMaxCx[slot];
                    var minY = m_itemMinCy[slot];
                    var maxY = m_itemMaxCy[slot];
                    if ((maxX - minX + 1) * (maxY - minY + 1) > MaxCellsPerItem ||
                        minX < m_originCx || maxX > maxGridX ||
                        minY < m_originCy || maxY > maxGridY)
                    {
                        continue;
                    }

                    for (var y = minY; y <= maxY; y++)
                    {
                        var rowOffset = (y - m_originCy) * m_gridWidth - m_originCx;
                        for (var x = minX; x <= maxX; x++)
                        {
                            var bucket = rowOffset + x;
                            m_bucketEntries[m_bucketCursor[bucket]++] = slot;
                        }
                    }
                }
            }
            else
            {
                for (var slot = 0; slot < m_slotCount; slot++)
                {
                    if (!m_active[slot])
                    {
                        continue;
                    }

                    var minX = m_itemMinCx[slot];
                    var maxX = m_itemMaxCx[slot];
                    var minY = m_itemMinCy[slot];
                    var maxY = m_itemMaxCy[slot];
                    if ((maxX - minX + 1) * (maxY - minY + 1) > MaxCellsPerItem)
                    {
                        continue;
                    }

                    for (var x = minX; x <= maxX; x++)
                    {
                        for (var y = minY; y <= maxY; y++)
                        {
                            var bucket = HashCell(x, y);
                            var idx = m_bucketCursor[bucket]++;
                            m_bucketEntries[idx] = slot;
                            m_entryCellKeys[idx] = PackCellKey(x, y);
                        }
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsOverflowSlot(int slot)
        {
            var minX = m_itemMinCx[slot];
            var maxX = m_itemMaxCx[slot];
            var minY = m_itemMinCy[slot];
            var maxY = m_itemMaxCy[slot];
            if ((maxX - minX + 1) * (maxY - minY + 1) > MaxCellsPerItem)
            {
                return true;
            }

            if (m_isBounded)
            {
                return minX < m_originCx || maxX >= m_originCx + m_gridWidth ||
                       minY < m_originCy || maxY >= m_originCy + m_gridHeight;
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool OverlapsCircleSlot(int slot, FixedPointVector2 center, FixedPoint64 radius)
        {
            if (m_hasCircle[slot])
            {
                var radiusSum = radius + m_radii[slot];
                var dx = m_centers[slot].x - center.x;
                var dy = m_centers[slot].y - center.y;
                if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                {
                    return false;
                }

                return dx * dx + dy * dy <= radiusSum * radiusSum;
            }

            return FixedPointIntersection2D.OverlapsCircleAndAABB(new FixedPointCircle2D(center, radius), m_bounds[slot]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool OverlapsObbSlot(int slot, FixedPointOBB2D obb)
        {
            if (m_hasCircle[slot])
            {
                return FixedPointIntersection2D.OverlapsCircleAndOBB(
                    new FixedPointCircle2D(m_centers[slot], m_radii[slot]), obb);
            }

            return FixedPointIntersection2D.OverlapsAABBAndOBB(m_bounds[slot], obb);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool OverlapsCapsuleSlot(int slot, FixedPointCapsule2D capsule)
        {
            if (m_hasCircle[slot])
            {
                return FixedPointIntersection2D.OverlapsCapsuleAndCircle(
                    capsule, new FixedPointCircle2D(m_centers[slot], m_radii[slot]));
            }

            return FixedPointIntersection2D.OverlapsCapsuleAndAABB(capsule, m_bounds[slot]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool OverlapsSectorSlot(int slot, FixedPointSector2D sector)
        {
            if (m_hasCircle[slot])
            {
                return FixedPointIntersection2D.OverlapsSectorAndCircle(
                    sector, new FixedPointCircle2D(m_centers[slot], m_radii[slot]));
            }

            return FixedPointIntersection2D.OverlapsSectorAndAABB(sector, m_bounds[slot]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TestRaySlot(
            int slot,
            FixedPointVector2 origin,
            FixedPointVector2 normalizedDirection,
            FixedPoint64 maxDistance,
            out FixedPointCollision2D hit)
        {
            if (m_hasCircle[slot])
            {
                return FixedPointIntersection2D.RayAndCircle(
                    origin,
                    normalizedDirection,
                    maxDistance,
                    new FixedPointCircle2D(m_centers[slot], m_radii[slot]),
                    out hit);
            }

            return FixedPointIntersection2D.RayAndAABB(origin, normalizedDirection, maxDistance, m_bounds[slot], out hit);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ClampCellRangeToBounds(
            ref int minX,
            ref int minY,
            ref int maxX,
            ref int maxY,
            out bool hasOverlap)
        {
            var maxGridX = m_originCx + m_gridWidth - 1;
            var maxGridY = m_originCy + m_gridHeight - 1;
            if (maxX < m_originCx || minX > maxGridX || maxY < m_originCy || minY > maxGridY)
            {
                hasOverlap = false;
                return;
            }

            if (minX < m_originCx)
            {
                minX = m_originCx;
            }

            if (maxX > maxGridX)
            {
                maxX = maxGridX;
            }

            if (minY < m_originCy)
            {
                minY = m_originCy;
            }

            if (maxY > maxGridY)
            {
                maxY = maxGridY;
            }

            hasOverlap = true;
        }

        private int AllocateSlot()
        {
            if (m_freeSlots.Count > 0)
            {
                return m_freeSlots.Pop();
            }

            var slot = m_slotCount++;
            if (slot >= m_handles.Length)
            {
                EnsureSlotCapacity(m_slotCount);
            }

            return slot;
        }

        private void BeginQuery()
        {
            m_queryStamp++;
            if (m_queryStamp == int.MaxValue)
            {
                Array.Clear(m_visitedStamp, 0, m_visitedStamp.Length);
                m_queryStamp = 1;
            }
        }

        private void AllocateInitial(int slotCapacity, int bucketCapacity)
        {
            m_handles = new int[slotCapacity];
            m_bounds = new FixedPointAABB2D[slotCapacity];
            m_centers = new FixedPointVector2[slotCapacity];
            m_radii = new FixedPoint64[slotCapacity];
            m_hasCircle = new bool[slotCapacity];
            m_active = new bool[slotCapacity];
            m_itemMinCx = new int[slotCapacity];
            m_itemMaxCx = new int[slotCapacity];
            m_itemMinCy = new int[slotCapacity];
            m_itemMaxCy = new int[slotCapacity];
            m_visitedStamp = new int[slotCapacity];
            m_pairCounts = new int[slotCapacity];

            m_bucketStart = new int[bucketCapacity + 1];
            m_bucketCursor = new int[bucketCapacity];
            m_pairBuckets = new int[bucketCapacity];
            m_bucketEntries = new int[slotCapacity * 2];
            m_entryCellKeys = m_isBounded ? Array.Empty<long>() : new long[slotCapacity * 2];
        }

        private void EnsureSlotCapacity(int required)
        {
            if (m_handles.Length >= required)
            {
                return;
            }

            var capacity = Math.Max(required, m_handles.Length * 2);
            Array.Resize(ref m_handles, capacity);
            Array.Resize(ref m_bounds, capacity);
            Array.Resize(ref m_centers, capacity);
            Array.Resize(ref m_radii, capacity);
            Array.Resize(ref m_hasCircle, capacity);
            Array.Resize(ref m_active, capacity);
            Array.Resize(ref m_itemMinCx, capacity);
            Array.Resize(ref m_itemMaxCx, capacity);
            Array.Resize(ref m_itemMinCy, capacity);
            Array.Resize(ref m_itemMaxCy, capacity);
            Array.Resize(ref m_visitedStamp, capacity);
            Array.Resize(ref m_pairCounts, capacity);
        }

        private void EnsureBucketCapacity(int bucketCount)
        {
            if (m_bucketStart.Length < bucketCount + 1)
            {
                m_bucketStart = new int[bucketCount + 1];
                m_bucketCursor = new int[bucketCount];
                m_pairBuckets = new int[bucketCount];
            }
        }

        private void EnsureEntryCapacity(int entryCount)
        {
            if (m_bucketEntries.Length < entryCount)
            {
                var capacity = Math.Max(entryCount, m_bucketEntries.Length * 2);
                m_bucketEntries = new int[capacity];
                if (!m_isBounded)
                {
                    m_entryCellKeys = new long[capacity];
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void GetCellRange(FixedPointAABB2D bounds, out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = (int)(bounds.min.x.RawValue >> m_rawShift);
            minY = (int)(bounds.min.y.RawValue >> m_rawShift);
            maxX = (int)(bounds.max.x.RawValue >> m_rawShift);
            maxY = (int)(bounds.max.y.RawValue >> m_rawShift);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int HashCell(int x, int y)
        {
            unchecked
            {
                return ((x * 73856093) ^ (y * 19349663)) & m_bucketMask;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long PackCellKey(int cx, int cy)
        {
            return ((long)cx << 32) | (uint)cy;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void UnpackCellKey(long key, out int cx, out int cy)
        {
            cx = (int)(key >> 32);
            cy = (int)key;
        }

        private static void ResolveCellSize(
            FixedPoint64 cellSize,
            out FixedPoint64 resolvedSize,
            out int cellShift,
            out int rawShift)
        {
            if (cellSize <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(cellSize), "单元格尺寸必须大于 0。");
            }

            var shift = 0;
            var resolved = 1;
            var target = (int)(long)FixedPointMath.Ceiling(cellSize);
            if (target < 1)
            {
                target = 1;
            }

            while (resolved < target && shift < 12)
            {
                resolved <<= 1;
                shift++;
            }

            resolvedSize = resolved;
            cellShift = shift;
            rawShift = FixedPoint64.FRACTIONAL_PLACES + shift;
        }

        private readonly struct IgnoreEntityFilter : IEntityFilter2D
        {
            private readonly int m_ignoreEntityId;

            public IgnoreEntityFilter(int ignoreEntityId)
            {
                m_ignoreEntityId = ignoreEntityId;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Match(int entityId)
            {
                return entityId != m_ignoreEntityId;
            }
        }

        #endregion
    }
}
