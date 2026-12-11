using System;
using System.Collections.Generic;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 空间网格物品过滤器（值类型实现，零装箱、零委托分配）。
    /// </summary>
    public interface IItemFilter2D<T> where T : class
    {
        /// <summary>返回 true 表示该物品允许参与当前查询。</summary>
        bool Match(T item);
    }

    /// <summary>
    /// 2D DDA 射线步进访客接口（值类型实现，零装箱、支持命中后实时收紧最大步进距离）。
    /// </summary>
    public interface IRayVisitor2D<T> where T : class
    {
        /// <summary>访问候选物品，并返回更新后的最大有效距离（单调不增）。</summary>
        FixedPoint64 Visit(T item, FixedPoint64 currentMaxDistance);
    }

    /// <summary>
    /// XY 平面上的 2D 空间哈希，使用“两趟计数排序 + 连续数组桶”构建，
    /// 每帧只在数据变化后重建一次，查询阶段零字典、零额外分配。
    /// 适用于纯 2D 游戏的大规模群体移动与邻域查询；不支持并发。
    /// </summary>
    /// <typeparam name="T">登记的物品类型。</typeparam>
    public sealed class FPFlatHashGrid2D<T> where T : class
    {
        private const int MaxCellsPerItem = 16;

        private readonly FixedPoint64 m_cellSize;
        private readonly int m_cellShift;
        private readonly int m_rawShift;
        private readonly List<T> m_items = new(256);
        private readonly List<FixedPointAABB2D> m_bounds = new(256);
        private readonly Dictionary<T, int> m_lookup = new();
        private readonly Stack<int> m_freeIds = new();
        private readonly List<int> m_overflowItems = new(16);
        private readonly List<int> m_candidates = new(64);

        private int[] m_itemMinCx = new int[256];
        private int[] m_itemMaxCx = new int[256];
        private int[] m_itemMinCy = new int[256];
        private int[] m_itemMaxCy = new int[256];
        private FixedPointVector2[] m_centers = new FixedPointVector2[256];
        private FixedPoint64[] m_radii = new FixedPoint64[256];
        private bool[] m_hasCircle = new bool[256];
        private int[] m_visitedStamp = new int[256];
        private int[] m_pairCounts = new int[256];
        private int[] m_bucketStart = new int[1025];
        private int[] m_bucketCursor = new int[1024];
        private int[] m_pairBuckets = new int[1024];
        private int[] m_bucketEntries = new int[512];
        private long[] m_entryCellKeys = new long[512];

        private int m_bucketCount = 1024;
        private int m_bucketMask = 1023;
        private int m_pairBucketCount;
        private int m_queryStamp;
        private int m_activeCount;
        private bool m_dirty = true;
        private FixedPoint64 m_maxCircleRadius;

        /// <summary>使用指定单元格边长创建 2D 空间哈希；边长会向上取到 2 的幂。</summary>
        public FPFlatHashGrid2D(FixedPoint64 cellSize)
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

            m_cellSize = resolved;
            m_cellShift = shift;
            m_rawShift = FixedPoint64.FRACTIONAL_PLACES + shift;
        }

        /// <summary>当前登记的物品数量。</summary>
        public int Count => m_activeCount;

        /// <summary>单元格边长。</summary>
        public FixedPoint64 CellSize => m_cellSize;

        /// <summary>登记物品；返回可复用的整数 id。</summary>
        public int Register(T item, FixedPointAABB2D bounds)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }

            if (m_lookup.TryGetValue(item, out var existing))
            {
                m_bounds[existing] = bounds;
                m_hasCircle[existing] = false;
                m_dirty = true;
                return existing;
            }

            int id;
            if (m_freeIds.Count > 0)
            {
                id = m_freeIds.Pop();
                m_items[id] = item;
                m_bounds[id] = bounds;
            }
            else
            {
                id = m_items.Count;
                m_items.Add(item);
                m_bounds.Add(bounds);
            }

            m_lookup[item] = id;
            m_activeCount++;
            m_dirty = true;
            EnsureItemCapacity(m_items.Count);
            m_hasCircle[id] = false;
            return id;
        }

        /// <summary>以圆形登记物品，之后 <see cref="QueryCircle"/> 将使用精确圆测试。</summary>
        public int Register(T item, FixedPointVector2 center, FixedPoint64 radius)
        {
            var id = Register(item, new FixedPointCircle2D(center, radius).bounds);
            SetCircle(id, center, radius);
            return id;
        }

        /// <summary>按 id 更新物品的圆心与半径（精确圆查询路径）。</summary>
        public void UpdateCircle(int id, FixedPointVector2 center, FixedPoint64 radius)
        {
            if (id < 0 || id >= m_items.Count || m_items[id] == null)
            {
                return;
            }

            m_bounds[id] = new FixedPointCircle2D(center, radius).bounds;
            SetCircle(id, center, radius);
            m_dirty = true;
        }

        private void SetCircle(int id, FixedPointVector2 center, FixedPoint64 radius)
        {
            EnsureItemCapacity(m_items.Count);
            m_centers[id] = center;
            m_radii[id] = radius;
            m_hasCircle[id] = true;
        }

        /// <summary>按 id 更新物品包围盒，避免每帧字典查找。</summary>
        public void UpdateBounds(int id, FixedPointAABB2D bounds)
        {
            if (id < 0 || id >= m_items.Count || m_items[id] == null)
            {
                return;
            }

            m_bounds[id] = bounds;
            m_hasCircle[id] = false;
            m_dirty = true;
        }

        /// <summary>按 id 获取物品。</summary>
        public T GetItem(int id)
        {
            return id >= 0 && id < m_items.Count ? m_items[id] : null;
        }

        /// <summary>登记物品；同一物品重复登记时会更新包围盒。</summary>
        public bool Insert(FixedPointAABB2D bounds, T item)
        {
            if (item == null)
            {
                return false;
            }

            Register(item, bounds);
            return true;
        }

        /// <summary>更新物品包围盒；未登记时等价于插入。</summary>
        public bool Update(FixedPointAABB2D bounds, T item)
        {
            if (item == null)
            {
                return false;
            }

            Register(item, bounds);
            return true;
        }

        /// <summary>移除物品。</summary>
        public bool Remove(T item)
        {
            if (item == null || !m_lookup.TryGetValue(item, out var id))
            {
                return false;
            }

            m_lookup.Remove(item);
            m_items[id] = null;
            m_bounds[id] = default;
            m_hasCircle[id] = false;
            m_freeIds.Push(id);
            m_activeCount--;
            m_dirty = true;
            return true;
        }

        /// <summary>清空所有登记。</summary>
        public void Clear()
        {
            m_items.Clear();
            m_bounds.Clear();
            m_lookup.Clear();
            m_freeIds.Clear();
            m_overflowItems.Clear();
            m_activeCount = 0;
            m_dirty = true;
        }

        /// <summary>查询与指定包围盒重叠的物品，并追加到结果列表。</summary>
        public int QueryAABB(FixedPointAABB2D query, List<T> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            m_candidates.Clear();
            QueryAABBIds(query, m_candidates);
            for (var i = 0; i < m_candidates.Count; i++)
            {
                results.Add(m_items[m_candidates[i]]);
            }

            return m_candidates.Count;
        }

        /// <summary>查询与指定圆重叠的物品，并追加到结果列表。</summary>
        public int QueryCircle(FixedPointVector2 center, FixedPoint64 radius, List<T> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            EnsureRebuilt();
            BeginQuery();
            var added = 0;
            var radiusSqr = radius * radius;
            var query = new FixedPointCircle2D(center, radius).bounds;
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        if (OverlapsCircle(id, center, radius, radiusSqr))
                        {
                            results.Add(m_items[id]);
                            added++;
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                if (OverlapsCircle(id, center, radius, radiusSqr))
                {
                    results.Add(m_items[id]);
                    added++;
                }
            }

            return added;
        }

        /// <summary>查询与指定圆重叠的物品内部 id 并写入 <paramref name="results"/>（零托管分配）。</summary>
        public int QueryCircleIds(FixedPointVector2 center, FixedPoint64 radius, Span<int> results)
        {
            if (results.Length == 0 || radius.RawValue < 0 || m_activeCount == 0)
            {
                return 0;
            }

            EnsureRebuilt();
            BeginQuery();
            var written = 0;
            var capacity = results.Length;
            var radiusSqr = radius * radius;
            var query = new FixedPointCircle2D(center, radius).bounds;
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        if (OverlapsCircle(id, center, radius, radiusSqr))
                        {
                            results[written++] = id;
                            if (written >= capacity)
                            {
                                return written;
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                if (OverlapsCircle(id, center, radius, radiusSqr))
                {
                    results[written++] = id;
                    if (written >= capacity)
                    {
                        return written;
                    }
                }
            }

            return written;
        }

        /// <summary>查询与指定圆重叠的首个物品，命中后立即早退（适合非穿透弹幕）。</summary>
        public bool QueryFirstCircle(FixedPointVector2 center, FixedPoint64 radius, out T result, T ignoreItem = null)
        {
            result = null;
            if (radius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();
            var radiusSqr = radius * radius;
            var query = new FixedPointCircle2D(center, radius).bounds;
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        var candidate = m_items[id];
                        if (ReferenceEquals(candidate, ignoreItem))
                        {
                            continue;
                        }

                        if (OverlapsCircle(id, center, radius, radiusSqr))
                        {
                            result = candidate;
                            return true;
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                var candidate = m_items[id];
                if (ReferenceEquals(candidate, ignoreItem))
                {
                    continue;
                }

                if (OverlapsCircle(id, center, radius, radiusSqr))
                {
                    result = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>查询与指定 2D 胶囊体重叠的首个物品，命中后立即早退。</summary>
        public bool QueryFirstCapsule(FixedPointCapsule2D capsule, out T result, T ignoreItem = null)
        {
            var filter = new IgnoreItemFilter2D<T>(ignoreItem);
            return QueryFirstCapsule(capsule, ref filter, out result);
        }

        /// <summary>查询与指定 2D 胶囊体重叠且满足过滤器的首个物品，命中后立即早退。</summary>
        public bool QueryFirstCapsule<TFilter>(FixedPointCapsule2D capsule, ref TFilter filter, out T result)
            where TFilter : struct, IItemFilter2D<T>
        {
            result = null;
            if (capsule.radius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();
            GetCellRange(capsule.bounds, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        var candidate = m_items[id];
                        if (!filter.Match(candidate))
                        {
                            continue;
                        }

                        var hit = m_hasCircle[id]
                            ? FixedPointIntersection2D.OverlapsCapsuleAndCircle(
                                capsule, new FixedPointCircle2D(m_centers[id], m_radii[id]))
                            : FixedPointIntersection2D.OverlapsCapsuleAndAABB(capsule, m_bounds[id]);
                        if (hit)
                        {
                            result = candidate;
                            return true;
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                var candidate = m_items[id];
                if (!filter.Match(candidate))
                {
                    continue;
                }

                var hit = m_hasCircle[id]
                    ? FixedPointIntersection2D.OverlapsCapsuleAndCircle(
                        capsule, new FixedPointCircle2D(m_centers[id], m_radii[id]))
                    : FixedPointIntersection2D.OverlapsCapsuleAndAABB(capsule, m_bounds[id]);
                if (hit)
                {
                    result = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>查询与指定圆形区域重叠且满足过滤器的首个物品，命中后立即早退。</summary>
        public bool QueryFirstCircle<TFilter>(
            FixedPointVector2 center,
            FixedPoint64 radius,
            ref TFilter filter,
            out T result)
            where TFilter : struct, IItemFilter2D<T>
        {
            result = null;
            if (radius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();
            var radiusSqr = radius * radius;
            var queryBounds = new FixedPointCircle2D(center, radius).bounds;
            GetCellRange(queryBounds, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        var candidate = m_items[id];
                        if (!filter.Match(candidate))
                        {
                            continue;
                        }

                        if (OverlapsCircle(id, center, radius, radiusSqr))
                        {
                            result = candidate;
                            return true;
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                var candidate = m_items[id];
                if (!filter.Match(candidate))
                {
                    continue;
                }

                if (OverlapsCircle(id, center, radius, radiusSqr))
                {
                    result = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>在最大半径内使用螺旋扩格查找距离最近的物品（等距按 id 较小者胜出）。</summary>
        public bool QueryNearestCircle(
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            out T result,
            out FixedPoint64 distanceSqr,
            T ignoreItem = null)
        {
            var filter = new IgnoreItemFilter2D<T>(ignoreItem);
            return QueryNearestCircle(center, maxRadius, ref filter, out result, out distanceSqr);
        }

        /// <summary>在最大半径内使用螺旋扩格查找满足过滤器的最近物品（等距按 id 较小者胜出）。</summary>
        public bool QueryNearestCircle<TFilter>(
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            out T result,
            out FixedPoint64 distanceSqr)
            where TFilter : struct, IItemFilter2D<T>
        {
            result = null;
            distanceSqr = FixedPoint64.MaxValue;
            if (maxRadius.RawValue < 0 || m_activeCount == 0)
            {
                return false;
            }

            EnsureRebuilt();
            BeginQuery();

            var found = false;
            var bestId = int.MaxValue;
            var bestDistSqr = FixedPoint64.MaxValue;

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                TryRelaxNearestFiltered(id, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
            }

            var cx0 = (int)(center.x.RawValue >> m_rawShift);
            var cy0 = (int)(center.y.RawValue >> m_rawShift);
            var maxRing = ComputeRingLimit(center, cx0, cy0, maxRadius + m_maxCircleRadius);
            if (found)
            {
                var shrunk = ComputeRingLimit(center, cx0, cy0, FixedPointMath.Sqrt(bestDistSqr));
                if (shrunk < maxRing)
                {
                    maxRing = shrunk;
                }
            }

            for (var ring = 0; ring <= maxRing; ring++)
            {
                var prevBest = bestDistSqr;
                if (ring == 0)
                {
                    ScanCellNearestFiltered(cx0, cy0, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
                }
                else
                {
                    var left = cx0 - ring;
                    var right = cx0 + ring;
                    var bottom = cy0 - ring;
                    var top = cy0 + ring;
                    for (var x = left; x <= right; x++)
                    {
                        ScanCellNearestFiltered(x, bottom, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
                        ScanCellNearestFiltered(x, top, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
                    }

                    for (var y = bottom + 1; y <= top - 1; y++)
                    {
                        ScanCellNearestFiltered(left, y, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
                        ScanCellNearestFiltered(right, y, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
                    }
                }

                if (found && bestDistSqr.RawValue < prevBest.RawValue)
                {
                    var shrunk = ComputeRingLimit(center, cx0, cy0, FixedPointMath.Sqrt(bestDistSqr));
                    if (shrunk < maxRing)
                    {
                        maxRing = shrunk;
                    }
                }
            }

            if (found)
            {
                result = m_items[bestId];
                distanceSqr = bestDistSqr;
            }

            return found;
        }

        /// <summary>遍历全部互相重叠的圆形物品对（以内部整数 id 回调，零重复、零漏对、零堆分配）。</summary>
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
                Array.Clear(m_pairCounts, 0, m_items.Count);
            }

            var totalPairs = 0;
            for (var bi = 0; bi < m_pairBucketCount; bi++)
            {
                var bucket = m_pairBuckets[bi];
                var start = m_bucketStart[bucket];
                var end = m_bucketStart[bucket + 1];
                for (var i = start; i < end - 1; i++)
                {
                    var idA = m_bucketEntries[i];
                    if (!m_hasCircle[idA])
                    {
                        continue;
                    }

                    if (limitPairs && m_pairCounts[idA] >= maxPairsPerEntity)
                    {
                        continue;
                    }

                    var keyA = m_entryCellKeys[i];
                    var cx = (int)(keyA >> 32);
                    var cy = (int)keyA;
                    var minXa = m_itemMinCx[idA];
                    var minYa = m_itemMinCy[idA];
                    var centerA = m_centers[idA];
                    var radiusA = m_radii[idA];

                    for (var j = i + 1; j < end; j++)
                    {
                        if (m_entryCellKeys[j] != keyA)
                        {
                            continue;
                        }

                        var idB = m_bucketEntries[j];
                        if (!m_hasCircle[idB])
                        {
                            continue;
                        }

                        var ox = minXa > m_itemMinCx[idB] ? minXa : m_itemMinCx[idB];
                        var oy = minYa > m_itemMinCy[idB] ? minYa : m_itemMinCy[idB];
                        if (ox != cx || oy != cy)
                        {
                            continue;
                        }

                        if (limitPairs && m_pairCounts[idB] >= maxPairsPerEntity)
                        {
                            continue;
                        }

                        var radiusSum = radiusA + m_radii[idB];
                        var dx = m_centers[idB].x - centerA.x;
                        var dy = m_centers[idB].y - centerA.y;
                        if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                        {
                            continue;
                        }

                        var distSqr = dx * dx + dy * dy;
                        if (distSqr <= radiusSum * radiusSum)
                        {
                            visitor.OnPair(idA, idB, new FixedPointVector2(dx, dy), distSqr, radiusSum);
                            totalPairs++;
                            if (limitPairs)
                            {
                                m_pairCounts[idA]++;
                                m_pairCounts[idB]++;
                                if (m_pairCounts[idA] >= maxPairsPerEntity)
                                {
                                    break;
                                }
                            }
                        }
                    }
                }
            }

            if (m_overflowItems.Count > 0)
            {
                for (var oi = 0; oi < m_overflowItems.Count; oi++)
                {
                    var idA = m_overflowItems[oi];
                    if (!m_hasCircle[idA])
                    {
                        continue;
                    }

                    var centerA = m_centers[idA];
                    var radiusA = m_radii[idA];
                    for (var idB = 0; idB < m_items.Count; idB++)
                    {
                        if (m_items[idB] == null || !m_hasCircle[idB] || idB == idA)
                        {
                            continue;
                        }

                        var isOverflowB = (m_itemMaxCx[idB] - m_itemMinCx[idB] + 1) *
                                          (m_itemMaxCy[idB] - m_itemMinCy[idB] + 1) > MaxCellsPerItem;
                        if (isOverflowB && idB < idA)
                        {
                            continue;
                        }

                        if (limitPairs &&
                            (m_pairCounts[idA] >= maxPairsPerEntity || m_pairCounts[idB] >= maxPairsPerEntity))
                        {
                            continue;
                        }

                        var radiusSum = radiusA + m_radii[idB];
                        var dx = m_centers[idB].x - centerA.x;
                        var dy = m_centers[idB].y - centerA.y;
                        if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                        {
                            continue;
                        }

                        var distSqr = dx * dx + dy * dy;
                        if (distSqr <= radiusSum * radiusSum)
                        {
                            visitor.OnPair(idA, idB, new FixedPointVector2(dx, dy), distSqr, radiusSum);
                            totalPairs++;
                            if (limitPairs)
                            {
                                m_pairCounts[idA]++;
                                m_pairCounts[idB]++;
                            }
                        }
                    }
                }
            }

            return totalPairs;
        }

        /// <summary>查询与指定有向矩形重叠的物品，并追加到结果列表（圆形条目自动走精确圆-OBB 检测）。</summary>
        public int QueryOBB(FixedPointOBB2D obb, List<T> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            m_candidates.Clear();
            QueryAABBIds(obb.ToAABB(), m_candidates);
            var added = 0;
            for (var i = 0; i < m_candidates.Count; i++)
            {
                var id = m_candidates[i];
                var hit = m_hasCircle[id]
                    ? FixedPointIntersection2D.OverlapsCircleAndOBB(
                        new FixedPointCircle2D(m_centers[id], m_radii[id]), obb)
                    : FixedPointIntersection2D.OverlapsAABBAndOBB(m_bounds[id], obb);
                if (hit)
                {
                    results.Add(m_items[id]);
                    added++;
                }
            }

            return added;
        }

        /// <summary>查询与指定 2D 胶囊体重叠的物品，并追加到结果列表。</summary>
        public int QueryCapsule(FixedPointCapsule2D capsule, List<T> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            m_candidates.Clear();
            QueryAABBIds(capsule.bounds, m_candidates);
            var added = 0;
            for (var i = 0; i < m_candidates.Count; i++)
            {
                var id = m_candidates[i];
                var hit = m_hasCircle[id]
                    ? FixedPointIntersection2D.OverlapsCapsuleAndCircle(
                        capsule, new FixedPointCircle2D(m_centers[id], m_radii[id]))
                    : FixedPointIntersection2D.OverlapsCapsuleAndAABB(capsule, m_bounds[id]);
                if (hit)
                {
                    results.Add(m_items[id]);
                    added++;
                }
            }

            return added;
        }

        /// <summary>查询与指定 2D 扇形精确重叠的物品，并追加到结果列表。</summary>
        public int QuerySector(FixedPointSector2D sector, List<T> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            m_candidates.Clear();
            QueryAABBIds(sector.bounds, m_candidates);
            var added = 0;
            for (var i = 0; i < m_candidates.Count; i++)
            {
                var id = m_candidates[i];
                var hit = m_hasCircle[id]
                    ? FixedPointIntersection2D.OverlapsSectorAndCircle(
                        sector, new FixedPointCircle2D(m_centers[id], m_radii[id]))
                    : FixedPointIntersection2D.OverlapsSectorAndAABB(sector, m_bounds[id]);
                if (hit)
                {
                    results.Add(m_items[id]);
                    added++;
                }
            }

            return added;
        }

        /// <summary>沿射线查找最近的物品（2D DDA 网格步进 + 圆形条目精确圆检测，命中后提前终止）。</summary>
        public bool Raycast(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out T item,
            out FixedPointCollision2D collision)
        {
            item = null;
            collision = default;
            if (length.RawValue < 0)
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

            // 先检查超大溢出条目
            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                if (TestRayItem(id, origin, normalized, bestDistance, out var hit) &&
                    (!hasHit || hit.t < bestDistance))
                {
                    hasHit = true;
                    bestDistance = hit.t;
                    item = m_items[id];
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

                    var id = m_bucketEntries[i];
                    if (m_visitedStamp[id] == m_queryStamp)
                    {
                        continue;
                    }

                    m_visitedStamp[id] = m_queryStamp;
                    if (TestRayItem(id, origin, normalized, bestDistance, out var hit) &&
                        (!hasHit || hit.t < bestDistance))
                    {
                        hasHit = true;
                        bestDistance = hit.t;
                        item = m_items[id];
                        collision = hit;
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

        /// <summary>
        /// 沿单位射线方向执行 2D DDA 网格步进，将沿途每个未访问候选交给值类型访客检测，并在访客收紧最大距离后提前终止。
        /// </summary>
        public void TraverseRay<TVisitor>(
            FixedPointVector2 origin,
            FixedPointVector2 normalizedDirection,
            FixedPoint64 maxDistance,
            ref TVisitor visitor)
            where TVisitor : struct, IRayVisitor2D<T>
        {
            if (maxDistance.RawValue < 0 || m_activeCount == 0 ||
                (normalizedDirection.x.RawValue == 0 && normalizedDirection.y.RawValue == 0))
            {
                return;
            }

            EnsureRebuilt();
            BeginQuery();

            var bestDistance = maxDistance;

            // 先检查超大溢出条目，提前收紧最大步进距离
            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                var nextDist = visitor.Visit(m_items[id], bestDistance);
                if (nextDist < bestDistance)
                {
                    bestDistance = nextDist;
                }
            }

            var end = new FixedPointVector2(
                origin.x + normalizedDirection.x * bestDistance,
                origin.y + normalizedDirection.y * bestDistance);
            var cx = (int)(origin.x.RawValue >> m_rawShift);
            var cy = (int)(origin.y.RawValue >> m_rawShift);
            var endX = (int)(end.x.RawValue >> m_rawShift);
            var endY = (int)(end.y.RawValue >> m_rawShift);

            var stepX = normalizedDirection.x.RawValue > 0 ? 1 : (normalizedDirection.x.RawValue < 0 ? -1 : 0);
            var stepY = normalizedDirection.y.RawValue > 0 ? 1 : (normalizedDirection.y.RawValue < 0 ? -1 : 0);

            FixedPoint64 tMaxX;
            FixedPoint64 tDeltaX;
            if (stepX != 0)
            {
                var nextBoundaryX = FixedPoint64.FromRaw((long)(stepX > 0 ? cx + 1 : cx) << m_rawShift);
                tMaxX = (nextBoundaryX - origin.x) / normalizedDirection.x;
                tDeltaX = FixedPointMath.Abs(m_cellSize / normalizedDirection.x);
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
                tMaxY = (nextBoundaryY - origin.y) / normalizedDirection.y;
                tDeltaY = FixedPointMath.Abs(m_cellSize / normalizedDirection.y);
            }
            else
            {
                tMaxY = FixedPoint64.MaxValue;
                tDeltaY = FixedPoint64.MaxValue;
            }

            var maxSteps = Math.Abs(endX - cx) + Math.Abs(endY - cy) + 2;
            for (var step = 0; step < maxSteps; step++)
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

                    var id = m_bucketEntries[i];
                    if (m_visitedStamp[id] == m_queryStamp)
                    {
                        continue;
                    }

                    m_visitedStamp[id] = m_queryStamp;
                    var nextDist = visitor.Visit(m_items[id], bestDistance);
                    if (nextDist < bestDistance)
                    {
                        bestDistance = nextDist;
                    }
                }

                if (cx == endX && cy == endY)
                {
                    break;
                }

                if (tMaxX < tMaxY)
                {
                    if (tMaxX > bestDistance)
                    {
                        break;
                    }

                    cx += stepX;
                    tMaxX = FixedPoint64.OverflowAdd(tMaxX, tDeltaX);
                }
                else
                {
                    if (tMaxY > bestDistance)
                    {
                        break;
                    }

                    cy += stepY;
                    tMaxY = FixedPoint64.OverflowAdd(tMaxY, tDeltaY);
                }
            }
        }

        private bool TestRayItem(
            int id,
            FixedPointVector2 origin,
            FixedPointVector2 normalizedDirection,
            FixedPoint64 maxDistance,
            out FixedPointCollision2D hit)
        {
            if (m_hasCircle[id])
            {
                return FixedPointIntersection2D.RayAndCircle(
                    origin,
                    normalizedDirection,
                    maxDistance,
                    new FixedPointCircle2D(m_centers[id], m_radii[id]),
                    out hit);
            }

            return FixedPointIntersection2D.RayAndAABB(origin, normalizedDirection, maxDistance, m_bounds[id], out hit);
        }

        private int QueryAABBIds(FixedPointAABB2D query, List<int> results)
        {
            EnsureRebuilt();
            var added = 0;
            BeginQuery();
            GetCellRange(query, out var minX, out var minY, out var maxX, out var maxY);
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

                        var id = m_bucketEntries[i];
                        if (m_visitedStamp[id] == m_queryStamp)
                        {
                            continue;
                        }

                        m_visitedStamp[id] = m_queryStamp;
                        if (m_bounds[id].Overlaps(query))
                        {
                            results.Add(id);
                            added++;
                        }
                    }
                }
            }

            for (var i = 0; i < m_overflowItems.Count; i++)
            {
                var id = m_overflowItems[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                if (m_bounds[id].Overlaps(query))
                {
                    results.Add(id);
                    added++;
                }
            }

            return added;
        }

        /// <summary>立即重建内部桶数组；通常由查询自动触发，也可在帧末显式调用以便计时。</summary>
        public void Rebuild()
        {
            EnsureRebuilt();
        }

        private bool OverlapsCircle(int id, FixedPointVector2 center, FixedPoint64 radius, FixedPoint64 radiusSqr)
        {
            if (m_hasCircle[id])
            {
                var radiusSum = radius + m_radii[id];
                var dx = m_centers[id].x - center.x;
                var dy = m_centers[id].y - center.y;
                if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
                {
                    return false;
                }

                return dx * dx + dy * dy <= radiusSum * radiusSum;
            }

            return FixedPointIntersection2D.OverlapsCircleAndAABB(new FixedPointCircle2D(center, radius), m_bounds[id]);
        }

        private void EnsureRebuilt()
        {
            if (!m_dirty)
            {
                return;
            }

            m_dirty = false;
            m_overflowItems.Clear();
            m_pairBucketCount = 0;
            m_maxCircleRadius = FixedPoint64.Zero;

            var desiredBuckets = 1024;
            var targetBuckets = m_activeCount * 2;
            while (desiredBuckets < targetBuckets && desiredBuckets < (1 << 20))
            {
                desiredBuckets <<= 1;
            }
            m_bucketCount = desiredBuckets;
            m_bucketMask = m_bucketCount - 1;
            EnsureBucketCapacity();

            Array.Clear(m_bucketStart, 0, m_bucketCount + 1);
            EnsureItemCapacity(m_items.Count);
            var entryCount = 0;

            for (var id = 0; id < m_items.Count; id++)
            {
                if (m_items[id] == null)
                {
                    continue;
                }

                if (m_hasCircle[id] && m_radii[id].RawValue > m_maxCircleRadius.RawValue)
                {
                    m_maxCircleRadius = m_radii[id];
                }

                GetCellRange(m_bounds[id], out var minX, out var minY, out var maxX, out var maxY);
                m_itemMinCx[id] = minX;
                m_itemMaxCx[id] = maxX;
                m_itemMinCy[id] = minY;
                m_itemMaxCy[id] = maxY;
                var cellsX = maxX - minX + 1;
                var cellsY = maxY - minY + 1;
                if (cellsX * cellsY > MaxCellsPerItem)
                {
                    m_overflowItems.Add(id);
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
            for (var id = 0; id < m_items.Count; id++)
            {
                if (m_items[id] == null)
                {
                    continue;
                }

                var minX = m_itemMinCx[id];
                var maxX = m_itemMaxCx[id];
                var minY = m_itemMinCy[id];
                var maxY = m_itemMaxCy[id];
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
                        m_bucketEntries[idx] = id;
                        m_entryCellKeys[idx] = PackCellKey(x, y);
                    }
                }
            }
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

        private void EnsureItemCapacity(int count)
        {
            if (m_itemMinCx.Length >= count && m_visitedStamp.Length >= count)
            {
                return;
            }

            var capacity = Math.Max(count, m_itemMinCx.Length * 2);
            Array.Resize(ref m_itemMinCx, capacity);
            Array.Resize(ref m_itemMaxCx, capacity);
            Array.Resize(ref m_itemMinCy, capacity);
            Array.Resize(ref m_itemMaxCy, capacity);
            Array.Resize(ref m_centers, capacity);
            Array.Resize(ref m_radii, capacity);
            Array.Resize(ref m_hasCircle, capacity);
            Array.Resize(ref m_visitedStamp, capacity);
            Array.Resize(ref m_pairCounts, capacity);
        }

        private void EnsureBucketCapacity()
        {
            if (m_bucketStart.Length < m_bucketCount + 1)
            {
                m_bucketStart = new int[m_bucketCount + 1];
                m_bucketCursor = new int[m_bucketCount];
                m_pairBuckets = new int[m_bucketCount];
            }
        }

        private void EnsureEntryCapacity(int count)
        {
            if (m_bucketEntries.Length < count)
            {
                var capacity = Math.Max(count, m_bucketEntries.Length * 2);
                m_bucketEntries = new int[capacity];
                m_entryCellKeys = new long[capacity];
            }
        }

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

        private void ScanCellNearestFiltered<TFilter>(
            int cx,
            int cy,
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            ref bool found,
            ref int bestId,
            ref FixedPoint64 bestDistSqr)
            where TFilter : struct, IItemFilter2D<T>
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

                var id = m_bucketEntries[i];
                if (m_visitedStamp[id] == m_queryStamp)
                {
                    continue;
                }

                m_visitedStamp[id] = m_queryStamp;
                TryRelaxNearestFiltered(id, center, maxRadius, ref filter, ref found, ref bestId, ref bestDistSqr);
            }
        }

        private void TryRelaxNearestFiltered<TFilter>(
            int id,
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            ref TFilter filter,
            ref bool found,
            ref int bestId,
            ref FixedPoint64 bestDistSqr)
            where TFilter : struct, IItemFilter2D<T>
        {
            if (!filter.Match(m_items[id]))
            {
                return;
            }

            FixedPoint64 distSqr;
            if (m_hasCircle[id])
            {
                var radiusSum = maxRadius + m_radii[id];
                var dx = m_centers[id].x - center.x;
                var dy = m_centers[id].y - center.y;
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
                var box = m_bounds[id];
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
                (distSqr.RawValue == bestDistSqr.RawValue && id < bestId))
            {
                found = true;
                bestDistSqr = distSqr;
                bestId = id;
            }
        }

        private readonly struct IgnoreItemFilter2D<TItem> : IItemFilter2D<TItem> where TItem : class
        {
            private readonly TItem m_ignore;

            public IgnoreItemFilter2D(TItem ignore)
            {
                m_ignore = ignore;
            }

            public bool Match(TItem item)
            {
                return !ReferenceEquals(item, m_ignore);
            }
        }

        private static long PackCellKey(int cx, int cy)
        {
            return ((long)cx << 32) | (uint)cy;
        }

        private void GetCellRange(FixedPointAABB2D bounds, out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = (int)(bounds.min.x.RawValue >> m_rawShift);
            minY = (int)(bounds.min.y.RawValue >> m_rawShift);
            maxX = (int)(bounds.max.x.RawValue >> m_rawShift);
            maxY = (int)(bounds.max.y.RawValue >> m_rawShift);
        }

        private int HashCell(int x, int y)
        {
            unchecked
            {
                return ((x * 73856093) ^ (y * 19349663)) & m_bucketMask;
            }
        }
    }
}
