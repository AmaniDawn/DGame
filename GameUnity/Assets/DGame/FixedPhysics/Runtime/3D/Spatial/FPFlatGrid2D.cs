using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 面向大规模 2.5D 战斗（1k~10k+ 割草 / RTS）的扁平计数排序空间哈希网格。
    /// </summary>
    /// <remarks>
    /// 使用 2 的幂格子尺寸通过算术右移完成零除法坐标定位，每帧按需以两趟计数排序构建连续桶数组；
    /// 跨越多格的超大碰撞器自动落入独立溢出列表，避免污染常规格子查询效率。
    /// </remarks>
    internal sealed class FPFlatGrid2D
    {
        private const int MaxCellsPerItem = 16;

        internal struct ItemData
        {
            public long MinX;
            public long MinY;
            public long MinZ;
            public long MaxX;
            public long MaxY;
            public long MaxZ;
            public int LayerBit;
            public byte IsTrigger;
            public FPCollider Collider;
        }

        private readonly int m_cellSize;
        private readonly int m_cellShift;
        private readonly int m_rawShift;

        private bool m_dirty = true;
        private int m_itemCount;
        private int m_bucketCount = 1024;
        private int m_bucketMask = 1023;
        private int m_queryStamp;

        private ItemData[] m_items = new ItemData[256];
        private int[] m_itemMinCx = new int[256];
        private int[] m_itemMaxCx = new int[256];
        private int[] m_itemMinCz = new int[256];
        private int[] m_itemMaxCz = new int[256];
        private int[] m_visitedStamp = new int[256];

        private int[] m_bucketStart = new int[1025];
        private int[] m_bucketCursor = new int[1024];
        private int[] m_bucketEntries = new int[512];

        private readonly List<int> m_overflowItems = new(16);

        public int CellSize => m_cellSize;
        public int ItemCount => m_itemCount;

        public FPFlatGrid2D(int cellSize = 4)
        {
            var shift = 0;
            var resolved = 1;
            var target = Math.Max(1, cellSize);
            while (resolved < target && shift < 12)
            {
                resolved <<= 1;
                shift++;
            }

            m_cellSize = resolved;
            m_cellShift = shift;
            m_rawShift = FixedPoint64.FRACTIONAL_PLACES + shift;
        }

        public void MarkDirty()
        {
            m_dirty = true;
        }

        public void Clear()
        {
            if (m_itemCount > 0)
            {
                Array.Clear(m_items, 0, m_itemCount);
            }

            m_itemCount = 0;
            m_overflowItems.Clear();
            m_dirty = true;
        }

        /// <summary>
        /// 若动态碰撞器集合自上次查询后发生变化，则以两趟计数排序重建扁平空间哈希表。
        /// </summary>
        public void RebuildIfDirty(List<FPCollider> dynamicColliders)
        {
            if (!m_dirty)
            {
                return;
            }

            m_dirty = false;
            m_overflowItems.Clear();

            var sourceCount = dynamicColliders.Count;
            if (sourceCount == 0)
            {
                m_itemCount = 0;
                return;
            }

            EnsureItemCapacity(sourceCount);

            // 动态调整哈希桶数量为 >= 2 * sourceCount 的 2 的幂，保持低冲突率。
            var desiredBuckets = 1024;
            var targetBuckets = sourceCount * 2;
            while (desiredBuckets < targetBuckets && desiredBuckets < (1 << 20))
            {
                desiredBuckets <<= 1;
            }

            if (m_bucketCount != desiredBuckets)
            {
                m_bucketCount = desiredBuckets;
                m_bucketMask = desiredBuckets - 1;
                m_bucketStart = new int[desiredBuckets + 1];
                m_bucketCursor = new int[desiredBuckets];
            }

            Array.Clear(m_bucketStart, 0, m_bucketCount + 1);

            var activeCount = 0;
            var totalCellRefs = 0;
            var rawShift = m_rawShift;
            var mask = m_bucketMask;

            // Pass 1：打包活跃碰撞体热数据并统计每个哈希桶的条目数量。
            for (var i = 0; i < sourceCount; i++)
            {
                var col = dynamicColliders[i];
                if (col == null || !col.enabled)
                {
                    continue;
                }

                var minX = col.min.x.RawValue;
                var minY = col.min.y.RawValue;
                var minZ = col.min.z.RawValue;
                var maxX = col.max.x.RawValue;
                var maxY = col.max.y.RawValue;
                var maxZ = col.max.z.RawValue;

                var idx = activeCount++;
                ref var item = ref m_items[idx];
                item.MinX = minX;
                item.MinY = minY;
                item.MinZ = minZ;
                item.MaxX = maxX;
                item.MaxY = maxY;
                item.MaxZ = maxZ;
                item.LayerBit = 1 << col.layer;
                item.IsTrigger = col.isTrigger ? (byte)1 : (byte)0;
                item.Collider = col;

                var minCx = (int)(minX >> rawShift);
                var maxCx = (int)(maxX >> rawShift);
                var minCz = (int)(minZ >> rawShift);
                var maxCz = (int)(maxZ >> rawShift);

                var spanX = (long)maxCx - minCx + 1;
                var spanZ = (long)maxCz - minCz + 1;
                if (spanX * spanZ > MaxCellsPerItem)
                {
                    m_itemMinCx[idx] = int.MaxValue;
                    m_overflowItems.Add(idx);
                    continue;
                }

                m_itemMinCx[idx] = minCx;
                m_itemMaxCx[idx] = maxCx;
                m_itemMinCz[idx] = minCz;
                m_itemMaxCz[idx] = maxCz;

                for (var cz = minCz; cz <= maxCz; cz++)
                {
                    var zHash = cz * 19349663;
                    for (var cx = minCx; cx <= maxCx; cx++)
                    {
                        var bucket = ((cx * 73856093) ^ zHash) & mask;
                        m_bucketStart[bucket]++;
                        totalCellRefs++;
                    }
                }
            }

            if (activeCount < m_itemCount)
            {
                Array.Clear(m_items, activeCount, m_itemCount - activeCount);
            }

            m_itemCount = activeCount;
            if (activeCount == 0 || totalCellRefs == 0)
            {
                return;
            }

            if (m_bucketEntries.Length < totalCellRefs)
            {
                var newLen = m_bucketEntries.Length;
                while (newLen < totalCellRefs)
                {
                    newLen *= 2;
                }

                m_bucketEntries = new int[newLen];
            }

            // 前缀和算出每个哈希桶在 m_bucketEntries 中的起止切片。
            var running = 0;
            for (var b = 0; b < m_bucketCount; b++)
            {
                var c = m_bucketStart[b];
                m_bucketStart[b] = running;
                m_bucketCursor[b] = running;
                running += c;
            }

            m_bucketStart[m_bucketCount] = running;

            // Pass 2：按稳定顺序写入扁平条目数组。
            for (var idx = 0; idx < activeCount; idx++)
            {
                var minCx = m_itemMinCx[idx];
                if (minCx == int.MaxValue)
                {
                    continue;
                }

                var maxCx = m_itemMaxCx[idx];
                var minCz = m_itemMinCz[idx];
                var maxCz = m_itemMaxCz[idx];

                for (var cz = minCz; cz <= maxCz; cz++)
                {
                    var zHash = cz * 19349663;
                    for (var cx = minCx; cx <= maxCx; cx++)
                    {
                        var bucket = ((cx * 73856093) ^ zHash) & mask;
                        m_bucketEntries[m_bucketCursor[bucket]++] = idx;
                    }
                }
            }
        }

        private void EnsureItemCapacity(int required)
        {
            if (m_items.Length >= required)
            {
                return;
            }

            var newCap = m_items.Length;
            while (newCap < required)
            {
                newCap *= 2;
            }

            Array.Resize(ref m_items, newCap);
            Array.Resize(ref m_itemMinCx, newCap);
            Array.Resize(ref m_itemMaxCx, newCap);
            Array.Resize(ref m_itemMinCz, newCap);
            Array.Resize(ref m_itemMaxCz, newCap);
            Array.Resize(ref m_visitedStamp, newCap);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int NextQueryStamp()
        {
            m_queryStamp++;
            if (m_queryStamp == int.MaxValue)
            {
                Array.Clear(m_visitedStamp, 0, m_itemCount);
                m_queryStamp = 1;
            }

            return m_queryStamp;
        }

        /// <summary>
        /// 查询与指定世界 AABB 重叠的动态碰撞器，通过值类型访客零分配内联回调。
        /// </summary>
        public void QueryAabb<TVisitor>(
            in FixedPointVector3 queryMin,
            in FixedPointVector3 queryMax,
            int layerMask,
            bool includeTrigger,
            ref TVisitor visitor) where TVisitor : struct, IFPColliderVisitor
        {
            if (m_itemCount == 0)
            {
                return;
            }

            var qMinX = queryMin.x.RawValue;
            var qMinY = queryMin.y.RawValue;
            var qMinZ = queryMin.z.RawValue;
            var qMaxX = queryMax.x.RawValue;
            var qMaxY = queryMax.y.RawValue;
            var qMaxZ = queryMax.z.RawValue;

            var minCx = (int)(qMinX >> m_rawShift);
            var maxCx = (int)(qMaxX >> m_rawShift);
            var minCz = (int)(qMinZ >> m_rawShift);
            var maxCz = (int)(qMaxZ >> m_rawShift);

            var cellSpan = ((long)maxCx - minCx + 1) * ((long)maxCz - minCz + 1);
            var checkLayer = layerMask != -1;
            var items = m_items;

            if (cellSpan > m_itemCount)
            {
                for (var idx = 0; idx < m_itemCount; idx++)
                {
                    ref var item = ref items[idx];
                    if (qMaxX < item.MinX || qMinX > item.MaxX ||
                        qMaxZ < item.MinZ || qMinZ > item.MaxZ ||
                        qMaxY < item.MinY || qMinY > item.MaxY)
                    {
                        continue;
                    }

                    if (item.IsTrigger != 0 && !includeTrigger)
                    {
                        continue;
                    }

                    if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, item.LayerBit))
                    {
                        continue;
                    }

                    if (!visitor.Visit(item.Collider))
                    {
                        return;
                    }
                }

                return;
            }

            var stamp = NextQueryStamp();
            var visited = m_visitedStamp;
            var starts = m_bucketStart;
            var entries = m_bucketEntries;
            var mask = m_bucketMask;

            for (var cz = minCz; cz <= maxCz; cz++)
            {
                var zHash = cz * 19349663;
                for (var cx = minCx; cx <= maxCx; cx++)
                {
                    var bucket = ((cx * 73856093) ^ zHash) & mask;
                    var start = starts[bucket];
                    var end = starts[bucket + 1];
                    for (var e = start; e < end; e++)
                    {
                        var idx = entries[e];
                        if (visited[idx] == stamp)
                        {
                            continue;
                        }

                        visited[idx] = stamp;
                        ref var item = ref items[idx];
                        if (qMaxX < item.MinX || qMinX > item.MaxX ||
                            qMaxZ < item.MinZ || qMinZ > item.MaxZ ||
                            qMaxY < item.MinY || qMinY > item.MaxY)
                        {
                            continue;
                        }

                        if (item.IsTrigger != 0 && !includeTrigger)
                        {
                            continue;
                        }

                        if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, item.LayerBit))
                        {
                            continue;
                        }

                        if (!visitor.Visit(item.Collider))
                        {
                            return;
                        }
                    }
                }
            }

            var overflowCount = m_overflowItems.Count;
            for (var i = 0; i < overflowCount; i++)
            {
                var idx = m_overflowItems[i];
                ref var item = ref items[idx];
                if (qMaxX < item.MinX || qMinX > item.MaxX ||
                    qMaxZ < item.MinZ || qMinZ > item.MaxZ ||
                    qMaxY < item.MinY || qMinY > item.MaxY)
                {
                    continue;
                }

                if (item.IsTrigger != 0 && !includeTrigger)
                {
                    continue;
                }

                if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, item.LayerBit))
                {
                    continue;
                }

                if (!visitor.Visit(item.Collider))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// 使用精确 128 位整数 2D Amanatides-Woo DDA 步进遍历射线或扫掠球路径，命中后动态收紧 <paramref name="maxDistance"/> 提前终止。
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
            if (m_itemCount == 0)
            {
                return maxDistance;
            }

            var end = origin + direction * maxDistance;
            var rayMin = FixedPointVector3.Min(origin, end);
            var rayMax = FixedPointVector3.Max(origin, end);
            if (inflateRadius.RawValue > 0)
            {
                var pad = new FixedPointVector3(inflateRadius, inflateRadius, inflateRadius);
                rayMin -= pad;
                rayMax += pad;
            }

            var minCx = (int)(rayMin.x.RawValue >> m_rawShift);
            var maxCx = (int)(rayMax.x.RawValue >> m_rawShift);
            var minCz = (int)(rayMin.z.RawValue >> m_rawShift);
            var maxCz = (int)(rayMax.z.RawValue >> m_rawShift);

            // 先检查少量大物体溢出表，尽早收紧 maxDistance。
            var stamp = NextQueryStamp();
            var visited = m_visitedStamp;
            var items = m_items;
            var checkLayer = layerMask != -1;
            var qMinX = rayMin.x.RawValue;
            var qMinY = rayMin.y.RawValue;
            var qMinZ = rayMin.z.RawValue;
            var qMaxX = rayMax.x.RawValue;
            var qMaxY = rayMax.y.RawValue;
            var qMaxZ = rayMax.z.RawValue;

            var overflowShrunk = false;
            var overflowCount = m_overflowItems.Count;
            for (var i = 0; i < overflowCount; i++)
            {
                var idx = m_overflowItems[i];
                visited[idx] = stamp;
                ref var item = ref items[idx];
                if (qMaxX < item.MinX || qMinX > item.MaxX ||
                    qMaxZ < item.MinZ || qMinZ > item.MaxZ ||
                    qMaxY < item.MinY || qMinY > item.MaxY)
                {
                    continue;
                }

                if (item.IsTrigger != 0 && !includeTrigger)
                {
                    continue;
                }

                if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, item.LayerBit))
                {
                    continue;
                }

                var newMax = visitor.Visit(item.Collider, maxDistance);
                if (newMax < maxDistance)
                {
                    maxDistance = newMax;
                    overflowShrunk = true;
                }
            }

            if (overflowShrunk)
            {
                end = origin + direction * maxDistance;
                rayMin = FixedPointVector3.Min(origin, end);
                rayMax = FixedPointVector3.Max(origin, end);
                if (inflateRadius.RawValue > 0)
                {
                    var pad = new FixedPointVector3(inflateRadius, inflateRadius, inflateRadius);
                    rayMin -= pad;
                    rayMax += pad;
                }

                minCx = (int)(rayMin.x.RawValue >> m_rawShift);
                maxCx = (int)(rayMax.x.RawValue >> m_rawShift);
                minCz = (int)(rayMin.z.RawValue >> m_rawShift);
                maxCz = (int)(rayMax.z.RawValue >> m_rawShift);
                qMinX = rayMin.x.RawValue;
                qMinY = rayMin.y.RawValue;
                qMinZ = rayMin.z.RawValue;
                qMaxX = rayMax.x.RawValue;
                qMaxY = rayMax.y.RawValue;
                qMaxZ = rayMax.z.RawValue;
            }

            var spanX = maxCx - minCx;
            var spanZ = maxCz - minCz;
            if ((long)(spanX + 1) * (spanZ + 1) <= 16)
            {
                for (var cz = minCz; cz <= maxCz; cz++)
                {
                    for (var cx = minCx; cx <= maxCx; cx++)
                    {
                        VisitSingleCellRay(cx, cz, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                            checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                    }
                }

                return maxDistance;
            }

            var cellRaw = 1UL << m_rawShift;
            var padCells = (int)((inflateRadius.RawValue + (long)cellRaw - 1) >> m_rawShift);
            if (padCells < 0)
            {
                padCells = 0;
            }

            var x0 = origin.x.RawValue;
            var z0 = origin.z.RawValue;
            var x1 = end.x.RawValue;
            var z1 = end.z.RawValue;

            var cxCur = (int)(x0 >> m_rawShift);
            var czCur = (int)(z0 >> m_rawShift);
            var endCx = (int)(x1 >> m_rawShift);
            var endCz = (int)(z1 >> m_rawShift);

            var dx = x1 - x0;
            var dz = z1 - z0;
            var stepX = dx > 0 ? 1 : (dx < 0 ? -1 : 0);
            var stepZ = dz > 0 ? 1 : (dz < 0 ? -1 : 0);
            var absDx = dx >= 0 ? (ulong)dx : (ulong)(-dx);
            var absDz = dz >= 0 ? (ulong)dz : (ulong)(-dz);

            var cellMask = cellRaw - 1;
            var fracX = (ulong)x0 & cellMask;
            var fracZ = (ulong)z0 & cellMask;
            var remX = stepX > 0 ? (cellRaw - fracX) : fracX;
            var remZ = stepZ > 0 ? (cellRaw - fracZ) : fracZ;

            var prevMax = maxDistance;
            VisitCellRayWithPad(cxCur, czCur, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
            if (maxDistance < prevMax)
            {
                UpdateRayBounds(in origin, in direction, maxDistance, inflateRadius,
                    out endCx, out endCz, out qMinX, out qMinY, out qMinZ, out qMaxX, out qMaxY, out qMaxZ);
            }

            var maxSteps = Math.Abs(endCx - cxCur) + Math.Abs(endCz - czCur) + 2;
            for (var s = 0; s < maxSteps; s++)
            {
                if ((stepX > 0 && cxCur >= endCx && (stepZ > 0 ? czCur >= endCz : czCur <= endCz)) ||
                    (stepX < 0 && cxCur <= endCx && (stepZ > 0 ? czCur >= endCz : czCur <= endCz)) ||
                    (stepX == 0 && (stepZ > 0 ? czCur >= endCz : czCur <= endCz)))
                {
                    break;
                }

                int cmp;
                if (cxCur == endCx || stepX == 0)
                {
                    cmp = 1;
                }
                else if (czCur == endCz || stepZ == 0)
                {
                    cmp = -1;
                }
                else
                {
                    cmp = CompareMul128(remX, absDz, remZ, absDx);
                }

                prevMax = maxDistance;
                if (cmp < 0)
                {
                    cxCur += stepX;
                    remX += cellRaw;
                    VisitCellRayWithPad(cxCur, czCur, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                }
                else if (cmp > 0)
                {
                    czCur += stepZ;
                    remZ += cellRaw;
                    VisitCellRayWithPad(cxCur, czCur, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                }
                else
                {
                    VisitCellRayWithPad(cxCur + stepX, czCur, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                    VisitCellRayWithPad(cxCur, czCur + stepZ, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                    cxCur += stepX;
                    czCur += stepZ;
                    remX += cellRaw;
                    remZ += cellRaw;
                    VisitCellRayWithPad(cxCur, czCur, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                }

                if (maxDistance < prevMax)
                {
                    UpdateRayBounds(in origin, in direction, maxDistance, inflateRadius,
                        out endCx, out endCz, out qMinX, out qMinY, out qMinZ, out qMaxX, out qMaxY, out qMaxZ);
                }
            }

            if (cxCur != endCx || czCur != endCz)
            {
                // 若未因提前截断越过新终点，补充访问最终格。
                var passedEnd = (stepX > 0 && cxCur > endCx) || (stepX < 0 && cxCur < endCx) ||
                                (stepZ > 0 && czCur > endCz) || (stepZ < 0 && czCur < endCz);
                if (!passedEnd)
                {
                    VisitCellRayWithPad(endCx, endCz, padCells, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                }
            }

            return maxDistance;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void UpdateRayBounds(
            in FixedPointVector3 origin,
            in FixedPointVector3 direction,
            FixedPoint64 maxDistance,
            FixedPoint64 inflateRadius,
            out int endCx,
            out int endCz,
            out long qMinX,
            out long qMinY,
            out long qMinZ,
            out long qMaxX,
            out long qMaxY,
            out long qMaxZ)
        {
            var effectiveLen = inflateRadius.RawValue > 0 ? maxDistance + inflateRadius : maxDistance;
            var newEnd = origin + direction * effectiveLen;
            endCx = (int)(newEnd.x.RawValue >> m_rawShift);
            endCz = (int)(newEnd.z.RawValue >> m_rawShift);

            var rayMin = FixedPointVector3.Min(origin, newEnd);
            var rayMax = FixedPointVector3.Max(origin, newEnd);
            if (inflateRadius.RawValue > 0)
            {
                var pad = new FixedPointVector3(inflateRadius, inflateRadius, inflateRadius);
                rayMin -= pad;
                rayMax += pad;
            }

            qMinX = rayMin.x.RawValue;
            qMinY = rayMin.y.RawValue;
            qMinZ = rayMin.z.RawValue;
            qMaxX = rayMax.x.RawValue;
            qMaxY = rayMax.y.RawValue;
            qMaxZ = rayMax.z.RawValue;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void VisitSingleCellRay<TVisitor>(
            int cx,
            int cz,
            int stamp,
            long qMinX,
            long qMinY,
            long qMinZ,
            long qMaxX,
            long qMaxY,
            long qMaxZ,
            bool checkLayer,
            int layerMask,
            bool includeTrigger,
            ref FixedPoint64 maxDistance,
            ref TVisitor visitor) where TVisitor : struct, IFPRayVisitor
        {
            var bucket = ((cx * 73856093) ^ (cz * 19349663)) & m_bucketMask;
            var start = m_bucketStart[bucket];
            var endIdx = m_bucketStart[bucket + 1];
            var visited = m_visitedStamp;
            var entries = m_bucketEntries;
            var items = m_items;

            for (var e = start; e < endIdx; e++)
            {
                var idx = entries[e];
                if (visited[idx] == stamp)
                {
                    continue;
                }

                visited[idx] = stamp;
                ref var item = ref items[idx];
                if (qMaxX < item.MinX || qMinX > item.MaxX ||
                    qMaxZ < item.MinZ || qMinZ > item.MaxZ ||
                    qMaxY < item.MinY || qMinY > item.MaxY)
                {
                    continue;
                }

                if (item.IsTrigger != 0 && !includeTrigger)
                {
                    continue;
                }

                if (checkLayer && !GridLayerMask.ValidateLayerMask(layerMask, item.LayerBit))
                {
                    continue;
                }

                var newMax = visitor.Visit(item.Collider, maxDistance);
                if (newMax < maxDistance)
                {
                    maxDistance = newMax;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void VisitCellRayWithPad<TVisitor>(
            int cx,
            int cz,
            int padCells,
            int stamp,
            long qMinX,
            long qMinY,
            long qMinZ,
            long qMaxX,
            long qMaxY,
            long qMaxZ,
            bool checkLayer,
            int layerMask,
            bool includeTrigger,
            ref FixedPoint64 maxDistance,
            ref TVisitor visitor) where TVisitor : struct, IFPRayVisitor
        {
            if (padCells == 0)
            {
                VisitSingleCellRay(cx, cz, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                    checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                return;
            }

            for (var oz = -padCells; oz <= padCells; oz++)
            {
                var nz = cz + oz;
                for (var ox = -padCells; ox <= padCells; ox++)
                {
                    VisitSingleCellRay(cx + ox, nz, stamp, qMinX, qMinY, qMinZ, qMaxX, qMaxY, qMaxZ,
                        checkLayer, layerMask, includeTrigger, ref maxDistance, ref visitor);
                }
            }
        }

        /// <summary>
        /// 无溢出精确比较两个 64 位无符号整数的 128 位乘积：<c>a * b</c> 与 <c>c * d</c>。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int CompareMul128(ulong a, ulong b, ulong c, ulong d)
        {
            Mul128(a, b, out var hi1, out var lo1);
            Mul128(c, d, out var hi2, out var lo2);
            if (hi1 != hi2)
            {
                return hi1 < hi2 ? -1 : 1;
            }

            if (lo1 != lo2)
            {
                return lo1 < lo2 ? -1 : 1;
            }

            return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Mul128(ulong a, ulong b, out ulong hi, out ulong lo)
        {
            var aLo = (uint)a;
            var aHi = (uint)(a >> 32);
            var bLo = (uint)b;
            var bHi = (uint)(b >> 32);

            var p00 = (ulong)aLo * bLo;
            var p01 = (ulong)aLo * bHi;
            var p10 = (ulong)aHi * bLo;
            var p11 = (ulong)aHi * bHi;

            var mid = (p00 >> 32) + (uint)p01 + (uint)p10;
            lo = (mid << 32) | (uint)p00;
            hi = p11 + (p01 >> 32) + (p10 >> 32) + (mid >> 32);
        }

        /// <summary>
        /// 导出当前活跃动态碰撞体的最小外包网格单元（用于调试绘制，数量上限防止极端绘制卡顿）。
        /// </summary>
        public void CollectOccupiedCellBounds(List<FixedPointAABB> bounds, int maxBounds = 512)
        {
            if (m_itemCount == 0 || maxBounds <= 0)
            {
                return;
            }

            var drawn = new HashSet<long>();
            var cellSize = new FixedPoint64(m_cellSize);
            var limit = Math.Min(m_itemCount, maxBounds);
            for (var i = 0; i < limit && bounds.Count < maxBounds; i++)
            {
                var minCx = m_itemMinCx[i];
                if (minCx == int.MaxValue)
                {
                    continue;
                }

                var minCz = m_itemMinCz[i];
                var key = ((long)minCx << 32) ^ (uint)minCz;
                if (!drawn.Add(key))
                {
                    continue;
                }

                var x0 = new FixedPoint64(minCx * m_cellSize);
                var z0 = new FixedPoint64(minCz * m_cellSize);
                bounds.Add(new FixedPointAABB(
                    new FixedPointVector3(x0, FixedPoint64.Zero, z0),
                    new FixedPointVector3(x0 + cellSize, cellSize, z0 + cellSize)));
            }
        }
    }
}
