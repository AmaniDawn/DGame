using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 空间查询的静/动态层过滤范围。
    /// </summary>
    internal enum FPSpatialQueryScope : byte
    {
        All = 0,
        StaticOnly = 1,
        DynamicOnly = 2
    }

    /// <summary>
    /// 动静分离的统一空间索引管理器：静态层使用扁平 <see cref="FPBvhTree"/>，
    /// 动态层按配置使用 <see cref="FPBvhTree"/> 或 <see cref="FPFlatGrid2D"/>。
    /// </summary>
    internal sealed class FPSpatialIndex
    {
        private static readonly FixedPoint64 DefaultDynamicFatMargin = FixedPoint64.Half * FixedPoint64.Half; // 0.25m

        private readonly int m_worldSize;
        private readonly FPBroadphaseMode m_mode;

        private readonly List<FPCollider> m_allColliders = new(64);
        private readonly List<FPCollider> m_staticColliders = new(64);
        private readonly List<FPCollider> m_dynamicColliders = new(64);
        private readonly List<FPCollider> m_dirtyColliders = new(64);

        private readonly FPBvhTree m_staticBvh;
        private readonly FPBvhTree m_dynamicBvh;
        private readonly FPFlatGrid2D m_dynamicGrid;

        private bool m_staticNeedsBulkBuild;
        private int m_nextColliderId;

        internal readonly List<int> meshTriangleCandidates = new(32);

        public int WorldSize => m_worldSize;
        public FPBroadphaseMode Mode => m_mode;
        public IReadOnlyList<FPCollider> Colliders => m_allColliders;
        public int Count => m_allColliders.Count;
        public int StaticCount => m_staticColliders.Count;
        public int DynamicCount => m_dynamicColliders.Count;

        public FPSpatialIndex(int worldSize, FPBroadphaseMode mode, int gridCellSize)
        {
            m_worldSize = worldSize;
            m_mode = mode;
            m_staticBvh = new FPBvhTree(64, DefaultDynamicFatMargin);
            if (mode == FPBroadphaseMode.FlatGrid2D)
            {
                m_dynamicGrid = new FPFlatGrid2D(gridCellSize);
            }
            else
            {
                m_dynamicBvh = new FPBvhTree(64, DefaultDynamicFatMargin);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsOutOfBound(FixedPointVector3 position)
        {
            return position.x > m_worldSize || position.x < -m_worldSize ||
                   position.y > m_worldSize || position.y < -m_worldSize ||
                   position.z > m_worldSize || position.z < -m_worldSize;
        }

        public void Reset()
        {
            for (var i = 0; i < m_allColliders.Count; i++)
            {
                var c = m_allColliders[i];
                c.boundTransform?.DetachCollider(c);
                c.worldListIndex = -1;
                c.layerListIndex = -1;
                c.spatialHandle = FPBvhTree.NullNode;
                c.spatialInStatic = false;
                c.isQueuedDirty = false;
                c.attachedRigidbody = null;
                c.SetPhysicsWorld(null);
            }

            m_allColliders.Clear();
            m_staticColliders.Clear();
            m_dynamicColliders.Clear();
            m_dirtyColliders.Clear();
            m_staticBvh.Clear();
            m_dynamicBvh?.Clear();
            m_dynamicGrid?.Clear();
            m_staticNeedsBulkBuild = false;
            m_nextColliderId = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void EnqueueDirty(FPCollider collider)
        {
            m_dirtyColliders.Add(collider);
        }

        public void AddCollider(FPCollider collider)
        {
            if (collider == null || collider.worldListIndex >= 0)
            {
                return;
            }

            collider.colliderId = ++m_nextColliderId;
            collider.worldListIndex = m_allColliders.Count;
            m_allColliders.Add(collider);
            collider.isQueuedDirty = false;
            collider.fpTransform?.AttachCollider(collider);

            collider.UpdateAABB();
            collider.lastIndexedPosition = collider.position;

            if (collider.isDynamic)
            {
                AttachToDynamic(collider);
            }
            else
            {
                AttachToStatic(collider);
            }
        }

        public bool RemoveCollider(FPCollider collider)
        {
            if (collider == null || collider.worldListIndex < 0)
            {
                return false;
            }

            var idx = collider.worldListIndex;
            if (idx >= m_allColliders.Count || !ReferenceEquals(m_allColliders[idx], collider))
            {
                return false;
            }

            collider.boundTransform?.DetachCollider(collider);
            collider.isQueuedDirty = false;

            if (collider.spatialInStatic)
            {
                DetachFromStatic(collider);
            }
            else
            {
                DetachFromDynamic(collider);
            }

            var lastIdx = m_allColliders.Count - 1;
            if (idx != lastIdx)
            {
                var swapped = m_allColliders[lastIdx];
                m_allColliders[idx] = swapped;
                swapped.worldListIndex = idx;
            }

            m_allColliders.RemoveAt(lastIdx);
            collider.worldListIndex = -1;
            collider.SetPhysicsWorld(null);
            return true;
        }

        private void AttachToStatic(FPCollider collider)
        {
            collider.spatialInStatic = true;
            collider.layerListIndex = m_staticColliders.Count;
            m_staticColliders.Add(collider);
            if (m_staticNeedsBulkBuild || m_staticBvh.LeafCount == 0)
            {
                m_staticNeedsBulkBuild = true;
                collider.spatialHandle = FPBvhTree.NullNode;
            }
            else
            {
                collider.spatialHandle = m_staticBvh.Insert(collider, in collider.m_min, in collider.m_max);
            }
        }

        private void DetachFromStatic(FPCollider collider)
        {
            if (!m_staticNeedsBulkBuild && collider.spatialHandle != FPBvhTree.NullNode)
            {
                m_staticBvh.Remove(collider.spatialHandle);
            }

            collider.spatialHandle = FPBvhTree.NullNode;
            var idx = collider.layerListIndex;
            if (idx >= 0 && idx < m_staticColliders.Count && ReferenceEquals(m_staticColliders[idx], collider))
            {
                var lastIdx = m_staticColliders.Count - 1;
                if (idx != lastIdx)
                {
                    var swapped = m_staticColliders[lastIdx];
                    m_staticColliders[idx] = swapped;
                    swapped.layerListIndex = idx;
                }

                m_staticColliders.RemoveAt(lastIdx);
            }

            collider.layerListIndex = -1;
        }

        private void AttachToDynamic(FPCollider collider)
        {
            collider.spatialInStatic = false;
            collider.layerListIndex = m_dynamicColliders.Count;
            m_dynamicColliders.Add(collider);
            if (m_mode == FPBroadphaseMode.FlatGrid2D)
            {
                collider.spatialHandle = FPBvhTree.NullNode;
                m_dynamicGrid.MarkDirty();
            }
            else
            {
                collider.spatialHandle = m_dynamicBvh.Insert(collider, in collider.m_min, in collider.m_max);
            }
        }

        private void DetachFromDynamic(FPCollider collider)
        {
            if (m_mode == FPBroadphaseMode.FlatGrid2D)
            {
                m_dynamicGrid.MarkDirty();
            }
            else if (collider.spatialHandle != FPBvhTree.NullNode)
            {
                m_dynamicBvh.Remove(collider.spatialHandle);
            }

            collider.spatialHandle = FPBvhTree.NullNode;
            var idx = collider.layerListIndex;
            if (idx >= 0 && idx < m_dynamicColliders.Count && ReferenceEquals(m_dynamicColliders[idx], collider))
            {
                var lastIdx = m_dynamicColliders.Count - 1;
                if (idx != lastIdx)
                {
                    var swapped = m_dynamicColliders[lastIdx];
                    m_dynamicColliders[idx] = swapped;
                    swapped.layerListIndex = idx;
                }

                m_dynamicColliders.RemoveAt(lastIdx);
            }

            collider.layerListIndex = -1;
        }

        /// <summary>
        /// 仅刷新脏队列中变换或属性发生变化的碰撞器（无变动时 O(1) 零遍历）。
        /// </summary>
        public void UpdateColliders()
        {
            FlushDirtyColliders();
            EnsureStaticBuilt();
            if (m_mode == FPBroadphaseMode.FlatGrid2D)
            {
                m_dynamicGrid.RebuildIfDirty(m_dynamicColliders);
            }
        }

        /// <summary>
        /// 在查询前自动消化脏队列，确保修改位置/旋转/缩放/层/启用状态后无需手动调用也能查询到最新结果。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void FlushDirtyColliders()
        {
            var dirtyCount = m_dirtyColliders.Count;
            if (dirtyCount == 0)
            {
                return;
            }

            FlushDirtyCollidersSlow(dirtyCount);
        }

        private void FlushDirtyCollidersSlow(int dirtyCount)
        {
            var anyGridDirty = false;

            for (var i = 0; i < dirtyCount; i++)
            {
                var item = m_dirtyColliders[i];
                item.isQueuedDirty = false;

                // 若在入队后已被注销，跳过。
                if (item.worldListIndex < 0)
                {
                    continue;
                }

                // 若运行期更换了 fpTransform 引用，同步重新挂载监听。
                if (!ReferenceEquals(item.boundTransform, item.fpTransform))
                {
                    item.boundTransform?.DetachCollider(item);
                    item.fpTransform?.AttachCollider(item);
                }

                var oldPos = item.lastIndexedPosition;
                item.UpdateAABB();
                var newPos = item.position;
                var displacement = newPos - oldPos;
                item.lastIndexedPosition = newPos;

                var layerMismatch = item.spatialInStatic == item.isDynamic;
                if (layerMismatch)
                {
                    if (item.spatialInStatic)
                    {
                        DetachFromStatic(item);
                        AttachToDynamic(item);
                    }
                    else
                    {
                        DetachFromDynamic(item);
                        AttachToStatic(item);
                    }

                    continue;
                }

                if (item.spatialInStatic)
                {
                    if (!m_staticNeedsBulkBuild && item.spatialHandle != FPBvhTree.NullNode)
                    {
                        m_staticBvh.Update(item.spatialHandle, in item.m_min, in item.m_max, in displacement);
                    }
                }
                else if (m_mode == FPBroadphaseMode.FlatGrid2D)
                {
                    anyGridDirty = true;
                }
                else if (item.spatialHandle != FPBvhTree.NullNode)
                {
                    m_dynamicBvh.Update(item.spatialHandle, in item.m_min, in item.m_max, in displacement);
                }
            }

            m_dirtyColliders.Clear();

            if (anyGridDirty)
            {
                m_dynamicGrid.MarkDirty();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureStaticBuilt()
        {
            if (m_staticNeedsBulkBuild)
            {
                m_staticNeedsBulkBuild = false;
                m_staticBvh.BuildBulk(m_staticColliders);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureDynamicReady()
        {
            if (m_mode == FPBroadphaseMode.FlatGrid2D)
            {
                m_dynamicGrid.RebuildIfDirty(m_dynamicColliders);
            }
        }

        /// <summary>
        /// 通过值类型访客执行零中间列表 AABB 广相查询。
        /// </summary>
        public void QueryAabb<TVisitor>(
            in FixedPointVector3 queryMin,
            in FixedPointVector3 queryMax,
            int layerMask,
            bool includeTrigger,
            ref TVisitor visitor,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All,
            bool flushDirty = true) where TVisitor : struct, IFPColliderVisitor
        {
            if (flushDirty)
            {
                FlushDirtyColliders();
            }

            if (scope != FPSpatialQueryScope.DynamicOnly && m_staticColliders.Count > 0)
            {
                EnsureStaticBuilt();
                m_staticBvh.QueryAabb(in queryMin, in queryMax, layerMask, includeTrigger, ref visitor);
            }

            if (scope != FPSpatialQueryScope.StaticOnly && m_dynamicColliders.Count > 0)
            {
                if (m_mode == FPBroadphaseMode.FlatGrid2D)
                {
                    EnsureDynamicReady();
                    m_dynamicGrid.QueryAabb(in queryMin, in queryMax, layerMask, includeTrigger, ref visitor);
                }
                else
                {
                    m_dynamicBvh.QueryAabb(in queryMin, in queryMax, layerMask, includeTrigger, ref visitor);
                }
            }
        }

        /// <summary>
        /// 通过值类型访客执行带近到远动态收紧 <paramref name="maxDistance"/> 的射线/扫掠查询。
        /// </summary>
        public FixedPoint64 QueryRay<TVisitor>(
            in FixedPointVector3 origin,
            in FixedPointVector3 direction,
            FixedPoint64 maxDistance,
            FixedPoint64 inflateRadius,
            int layerMask,
            bool includeTrigger,
            ref TVisitor visitor,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All) where TVisitor : struct, IFPRayVisitor
        {
            FlushDirtyColliders();

            if (scope != FPSpatialQueryScope.DynamicOnly && m_staticColliders.Count > 0)
            {
                EnsureStaticBuilt();
                maxDistance = m_staticBvh.QueryRay(in origin, in direction, maxDistance, inflateRadius,
                    layerMask, includeTrigger, ref visitor);
            }

            if (scope != FPSpatialQueryScope.StaticOnly && m_dynamicColliders.Count > 0)
            {
                if (m_mode == FPBroadphaseMode.FlatGrid2D)
                {
                    EnsureDynamicReady();
                    maxDistance = m_dynamicGrid.QueryRay(in origin, in direction, maxDistance, inflateRadius,
                        layerMask, includeTrigger, ref visitor);
                }
                else
                {
                    maxDistance = m_dynamicBvh.QueryRay(in origin, in direction, maxDistance, inflateRadius,
                        layerMask, includeTrigger, ref visitor);
                }
            }

            return maxDistance;
        }

        public void CollectDebugBounds(List<FixedPointAABB> staticBounds, List<FixedPointAABB> dynamicBounds)
        {
            FlushDirtyColliders();
            if (staticBounds != null && m_staticColliders.Count > 0)
            {
                EnsureStaticBuilt();
                m_staticBvh.CollectNodeBounds(staticBounds);
            }

            if (dynamicBounds != null && m_dynamicColliders.Count > 0)
            {
                if (m_mode == FPBroadphaseMode.FlatGrid2D)
                {
                    EnsureDynamicReady();
                    m_dynamicGrid.CollectOccupiedCellBounds(dynamicBounds);
                }
                else
                {
                    m_dynamicBvh.CollectNodeBounds(dynamicBounds);
                }
            }
        }

        #region 高层形状查询实现（值类型访客零中间列表内联）

        private struct OverlapSphereVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FixedPointVector3 Center;
            public FixedPoint64 Radius;
            public List<FPCollider> Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider item)
            {
                if (!Owner.IntersectsSphereOverlap(Center, Radius, item))
                {
                    return true;
                }

                if (Results.Count == Count)
                {
                    Results.Add(item);
                }
                else
                {
                    Results[Count] = item;
                }

                Count++;
                return true;
            }
        }

        private struct OverlapSphereNonAllocVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FixedPointVector3 Center;
            public FixedPoint64 Radius;
            public FPCollider[] Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider item)
            {
                if (!Owner.IntersectsSphereOverlap(Center, Radius, item))
                {
                    return true;
                }

                Results[Count++] = item;
                return Count < Results.Length;
            }
        }

        private struct OverlaySphereCollisionVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FixedPointVector3 Center;
            public FixedPoint64 Radius;
            public List<FPCollision> Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider target)
            {
                if (!Owner.TryIntersectSphereWithTarget(Center, Radius, target, out var collision) || !collision.hit)
                {
                    return true;
                }

                collision.collider = target;
                if (Results.Count == Count)
                {
                    Results.Add(collision);
                }
                else
                {
                    Results[Count] = collision;
                }

                Count++;
                return true;
            }
        }

        private struct OverlayAACapsuleVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FixedPointVector3 StartPos;
            public FixedPointVector3 EndPos;
            public FixedPoint64 Radius;
            public List<FPCollision> Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider target)
            {
                if (!Owner.TryIntersectAACapsuleWithTarget(StartPos, EndPos, Radius, target, out var collision) || !collision.hit)
                {
                    return true;
                }

                collision.collider = target;
                if (Results.Count == Count)
                {
                    Results.Add(collision);
                }
                else
                {
                    Results[Count] = collision;
                }

                Count++;
                return true;
            }
        }

        private struct OverlayBoxVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FixedPointVector3 Position;
            public FixedPointVector3 HalfSize;
            public FixedPointMatrix Orientation;
            public FixedPointVector3 QueryMin;
            public FixedPointVector3 QueryMax;
            public List<FPCollision> Results;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider item)
            {
                if (!Owner.TryIntersectObbWithTarget(Position, HalfSize, Orientation, QueryMin, QueryMax, item, out var collision) ||
                    !collision.hit)
                {
                    return true;
                }

                collision.collider = item;
                Results.Add(collision);
                return true;
            }
        }

        private struct OverlayColliderVisitor : IFPColliderVisitor
        {
            public FPSpatialIndex Owner;
            public FPCollider QueryCollider;
            public List<FPCollision> Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider target)
            {
                if (ReferenceEquals(target, QueryCollider) ||
                    !Owner.TryIntersectColliders(QueryCollider, target, out var collision) || !collision.hit)
                {
                    return true;
                }

                collision.collider = target;
                if (Results.Count == Count)
                {
                    Results.Add(collision);
                }
                else
                {
                    Results[Count] = collision;
                }

                Count++;
                return true;
            }
        }

        private struct OverlayCharacterCapsuleVisitor : IFPColliderVisitor
        {
            public FixedPointVector3 StartPos;
            public FixedPointVector3 EndPos;
            public FixedPoint64 Radius;
            public List<FPCollision> Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider candidate)
            {
                if (candidate is not FPCharacterController item)
                {
                    return true;
                }

                var collision = FixedPointIntersection.IntersectWithSphereAndCapsule(
                    item.position, item.scaledRadius, StartPos, EndPos, Radius);
                if (!collision.hit)
                {
                    return true;
                }

                collision.collider = item;
                if (Results.Count == Count)
                {
                    Results.Add(collision);
                }
                else
                {
                    Results[Count] = collision;
                }

                Count++;
                return true;
            }
        }

        public int OverlapSphere(
            FixedPointVector3 position,
            FixedPoint64 radius,
            ref List<FPCollider> colliders,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            var radiusVec = new FixedPointVector3(radius, radius, radius);
            var qMin = position - radiusVec;
            var qMax = position + radiusVec;
            var visitor = new OverlapSphereVisitor
            {
                Owner = this,
                Center = position,
                Radius = radius,
                Results = colliders,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, layerMask, includeTrigger, ref visitor);
            return visitor.Count;
        }

        public int OverlapSphereNonAlloc(
            FPCollider[] colliders,
            FixedPointVector3 center,
            FixedPoint64 radius,
            int layerMask)
        {
            if (colliders == null || colliders.Length == 0)
            {
                return 0;
            }

            var radiusVec = new FixedPointVector3(radius, radius, radius);
            var qMin = center - radiusVec;
            var qMax = center + radiusVec;
            var visitor = new OverlapSphereNonAllocVisitor
            {
                Owner = this,
                Center = center,
                Radius = radius,
                Results = colliders,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, layerMask, false, ref visitor);
            return visitor.Count;
        }

        public int OverlaySphereCollision(
            FixedPointVector3 position,
            FixedPoint64 radius,
            ref List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            var radiusVec = new FixedPointVector3(radius, radius, radius);
            var qMin = position - radiusVec;
            var qMax = position + radiusVec;
            var visitor = new OverlaySphereCollisionVisitor
            {
                Owner = this,
                Center = position,
                Radius = radius,
                Results = collisions,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, layerMask, includeTrigger, ref visitor, scope);
            return visitor.Count;
        }

        public int OverlayAACapsuleCollision(
            FixedPointVector3 startPos,
            FixedPointVector3 endPos,
            FixedPoint64 radius,
            ref List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            var radiusVec = new FixedPointVector3(radius, radius, radius);
            var qMin = FixedPointVector3.Min(startPos, endPos) - radiusVec;
            var qMax = FixedPointVector3.Max(startPos, endPos) + radiusVec;
            var visitor = new OverlayAACapsuleVisitor
            {
                Owner = this,
                StartPos = startPos,
                EndPos = endPos,
                Radius = radius,
                Results = collisions,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, layerMask, includeTrigger, ref visitor, scope);
            return visitor.Count;
        }

        public int OverlayBoxCollision(
            FixedPointVector3 position,
            FixedPointVector3 halfSize,
            FixedPointMatrix orientation,
            ref List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            collisions.Clear();
            ComputeObbWorldBounds(position, halfSize, orientation, out var qMin, out var qMax);
            var visitor = new OverlayBoxVisitor
            {
                Owner = this,
                Position = position,
                HalfSize = halfSize,
                Orientation = orientation,
                QueryMin = qMin,
                QueryMax = qMax,
                Results = collisions
            };
            QueryAabb(in qMin, in qMax, layerMask, includeTrigger, ref visitor);
            return collisions.Count;
        }

        public int OverlayColliderCollision(
            FPCollider queryCollider,
            ref List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            collisions.Clear();
            if (queryCollider == null || !queryCollider.enabled)
            {
                return 0;
            }

            FlushDirtyColliders();
            if (queryCollider.worldListIndex < 0 && queryCollider.fpTransform != null)
            {
                queryCollider.UpdateAABB();
            }

            var qMin = queryCollider.min;
            var qMax = queryCollider.max;
            var visitor = new OverlayColliderVisitor
            {
                Owner = this,
                QueryCollider = queryCollider,
                Results = collisions,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All, flushDirty: false);
            return visitor.Count;
        }

        public int OverlayCharacterWithCapsule(
            FixedPointVector3 position,
            FixedPoint64 height,
            FixedPointVector3 startPos,
            FixedPointVector3 endPos,
            FixedPoint64 radius,
            ref List<FPCollision> collisions)
        {
            var bound = height * FixedPoint64.Half + radius;
            var boundVec = new FixedPointVector3(bound, bound, bound);
            var qMin = position - boundVec;
            var qMax = position + boundVec;
            var visitor = new OverlayCharacterCapsuleVisitor
            {
                StartPos = startPos,
                EndPos = endPos,
                Radius = radius,
                Results = collisions,
                Count = 0
            };
            QueryAabb(in qMin, in qMax, -1, true, ref visitor);
            return visitor.Count;
        }

        #endregion

        #region 窄相分发辅助

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void ComputeObbWorldBounds(
            FixedPointVector3 position,
            FixedPointVector3 halfSize,
            FixedPointMatrix orientation,
            out FixedPointVector3 min,
            out FixedPointVector3 max)
        {
            var ex = FixedPointMath.Abs(orientation.M11) * halfSize.x +
                     FixedPointMath.Abs(orientation.M21) * halfSize.y +
                     FixedPointMath.Abs(orientation.M31) * halfSize.z;
            var ey = FixedPointMath.Abs(orientation.M12) * halfSize.x +
                     FixedPointMath.Abs(orientation.M22) * halfSize.y +
                     FixedPointMath.Abs(orientation.M32) * halfSize.z;
            var ez = FixedPointMath.Abs(orientation.M13) * halfSize.x +
                     FixedPointMath.Abs(orientation.M23) * halfSize.y +
                     FixedPointMath.Abs(orientation.M33) * halfSize.z;
            var extent = new FixedPointVector3(ex, ey, ez);
            min = position - extent;
            max = position + extent;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IntersectsSphereOverlap(
            FixedPointVector3 center,
            FixedPoint64 radius,
            FPCollider target)
        {
            switch (target.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var s = (FPSphereCollider)target;
                    var rSum = radius + s.scaledRadius;
                    return (s.position - center).sqrMagnitude <= rSum * rSum;
                }
                case ColliderType.AABB:
                {
                    return FixedPointIntersection.IntersectWithAABBAndSphere(target.min, target.max, center, radius);
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)target;
                    return FixedPointIntersection.IntersectWithSphereAndOBB(
                        center, radius, obb.position, obb.halfSize, obb.fpTransform.fixedPointMatrix).hit;
                }
                case ColliderType.Capsule:
                {
                    var cap = (FPCapsuleCollider)target;
                    return FixedPointIntersection.IntersectWithSphereAndCapsule(
                        center, radius, cap.startPos, cap.endPos, cap.scaledRadius).hit;
                }
                case ColliderType.Cylinder:
                {
                    var cyl = (FPCylinderCollider)target;
                    return FixedPointIntersection.IntersectWithSphereAndCylinder(
                        center, radius, cyl.startPos, cyl.endPos, cyl.scaledRadius).hit;
                }
                case ColliderType.AACapsule:
                {
                    var aaCap = (FPAACapsuleCollider)target;
                    return FixedPointIntersection.IntersectWithSphereAndAACapsule(
                        center, radius, aaCap.startPos, aaCap.endPos, aaCap.scaledRadius).hit;
                }
                case ColliderType.CharacterController:
                {
                    var cc = (FPCharacterController)target;
                    if (cc.characterColliderType == CharacterCollider.Sphere)
                    {
                        var rSum = radius + cc.scaledRadius;
                        return (cc.position - center).sqrMagnitude <= rSum * rSum;
                    }

                    return FixedPointIntersection.IntersectWithSphereAndAACapsule(
                        center, radius, cc.startPos, cc.endPos, cc.scaledRadius).hit;
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)target;
                    return FixedPointIntersection.IntersectWithSphereAndMesh(
                        center, radius, mesh, meshTriangleCandidates).hit;
                }
                default:
                    return false;
            }
        }

        private bool TryIntersectSphereWithTarget(
            FixedPointVector3 center,
            FixedPoint64 radius,
            FPCollider target,
            out FPCollision collision)
        {
            switch (target.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var s = (FPSphereCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndSphere(center, radius, s.position, s.scaledRadius);
                    return true;
                }
                case ColliderType.AABB:
                {
                    collision = FixedPointIntersection.IntersectWithSphereAndAABB(center, radius, target.min, target.max);
                    return true;
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndOBB(
                        center, radius, obb.position, obb.halfSize, obb.fpTransform.fixedPointMatrix);
                    return true;
                }
                case ColliderType.Capsule:
                {
                    var cap = (FPCapsuleCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndCapsule(
                        center, radius, cap.startPos, cap.endPos, cap.scaledRadius);
                    return true;
                }
                case ColliderType.Cylinder:
                {
                    var cyl = (FPCylinderCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndCylinder(
                        center, radius, cyl.startPos, cyl.endPos, cyl.scaledRadius);
                    return true;
                }
                case ColliderType.AACapsule:
                {
                    var aaCap = (FPAACapsuleCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndAACapsule(
                        center, radius, aaCap.startPos, aaCap.endPos, aaCap.scaledRadius);
                    return true;
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndMesh(
                        center, radius, mesh, meshTriangleCandidates);
                    return true;
                }
                case ColliderType.CharacterController:
                {
                    var cc = (FPCharacterController)target;
                    collision = cc.characterColliderType == CharacterCollider.Sphere
                        ? FixedPointIntersection.IntersectWithSphereAndSphere(center, radius, cc.position, cc.scaledRadius)
                        : FixedPointIntersection.IntersectWithSphereAndAACapsule(center, radius, cc.startPos, cc.endPos, cc.scaledRadius);
                    return true;
                }
                default:
                    collision = default;
                    return false;
            }
        }

        private bool TryIntersectAACapsuleWithTarget(
            FixedPointVector3 startPos,
            FixedPointVector3 endPos,
            FixedPoint64 radius,
            FPCollider target,
            out FPCollision collision)
        {
            switch (target.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var s = (FPSphereCollider)target;
                    collision = FixedPointIntersection.IntersectWithAACapsuleAndSphere(
                        startPos, endPos, radius, s.position, s.scaledRadius);
                    return true;
                }
                case ColliderType.AABB:
                {
                    collision = FixedPointIntersection.IntersectWithAACapsuleAndAABB(
                        startPos, endPos, radius, target.min, target.max);
                    return true;
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)target;
                    collision = FixedPointIntersection.IntersectWithAACapsuleAndOBB(
                        startPos, endPos, radius, obb.position, obb.halfSize,
                        obb.fpTransform.fixedPointMatrix, obb.min, obb.max);
                    return true;
                }
                case ColliderType.Capsule:
                {
                    var cap = (FPCapsuleCollider)target;
                    collision = FixedPointIntersection.IntersectWithCapsuleAndCapsule(
                        startPos, endPos, radius, cap.startPos, cap.endPos, cap.scaledRadius);
                    return true;
                }
                case ColliderType.Cylinder:
                {
                    var cyl = (FPCylinderCollider)target;
                    collision = FixedPointIntersection.IntersectWithCapsuleAndCylinder(
                        startPos, endPos, radius, cyl.startPos, cyl.endPos, cyl.scaledRadius);
                    return true;
                }
                case ColliderType.AACapsule:
                {
                    var aaCap = (FPAACapsuleCollider)target;
                    collision = FixedPointIntersection.IntersectWithAACapsuleAndAACapsule(
                        startPos, endPos, radius, aaCap.startPos, aaCap.endPos, aaCap.scaledRadius);
                    return true;
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)target;
                    collision = FixedPointIntersection.IntersectWithCapsuleAndMesh(
                        startPos, endPos, radius, mesh, meshTriangleCandidates);
                    return true;
                }
                case ColliderType.CharacterController:
                {
                    var cc = (FPCharacterController)target;
                    collision = cc.characterColliderType == CharacterCollider.Sphere
                        ? FixedPointIntersection.IntersectWithAACapsuleAndSphere(
                            startPos, endPos, radius, cc.position, cc.scaledRadius)
                        : FixedPointIntersection.IntersectWithAACapsuleAndAACapsule(
                            startPos, endPos, radius, cc.startPos, cc.endPos, cc.scaledRadius);
                    return true;
                }
                default:
                    collision = default;
                    return false;
            }
        }

        private bool TryIntersectObbWithTarget(
            FixedPointVector3 position,
            FixedPointVector3 halfSize,
            FixedPointMatrix orientation,
            FixedPointVector3 queryMin,
            FixedPointVector3 queryMax,
            FPCollider target,
            out FPCollision collision)
        {
            switch (target.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var s = (FPSphereCollider)target;
                    collision = FixedPointIntersection.IntersectWithSphereAndOBB(
                        s.position, s.scaledRadius, position, halfSize, orientation);
                    if (collision.hit)
                    {
                        collision.normal = -collision.normal;
                    }

                    return true;
                }
                case ColliderType.AABB:
                {
                    collision = FixedPointIntersection.IntersectWithAABBAndOBBCollision(
                        target.min, target.max, position, halfSize, orientation);
                    FlipCollision(ref collision);
                    return true;
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)target;
                    collision = FixedPointIntersection.IntersectWithOBBAndOBBCollision(
                        obb.position, obb.halfSize, obb.fpTransform.fixedPointMatrix,
                        position, halfSize, orientation);
                    FlipCollision(ref collision);
                    return true;
                }
                case ColliderType.Capsule:
                case ColliderType.AACapsule:
                {
                    var cap = (FPAACapsuleCollider)target;
                    collision = FixedPointIntersection.IntersectWithAACapsuleAndOBB(
                        cap.startPos, cap.endPos, cap.scaledRadius,
                        position, halfSize, orientation, cap.min, cap.max);
                    FlipCollision(ref collision);
                    return true;
                }
                case ColliderType.CharacterController:
                {
                    var cc = (FPCharacterController)target;
                    collision = cc.characterColliderType == CharacterCollider.Sphere
                        ? FixedPointIntersection.IntersectWithSphereAndOBB(
                            cc.position, cc.scaledRadius, position, halfSize, orientation)
                        : FixedPointIntersection.IntersectWithAACapsuleAndOBB(
                            cc.startPos, cc.endPos, cc.scaledRadius,
                            position, halfSize, orientation, cc.min, cc.max);
                    FlipCollision(ref collision);
                    return true;
                }
                case ColliderType.Cylinder:
                {
                    var cyl = (FPCylinderCollider)target;
                    collision = FixedPointIntersection.IntersectWithOBBAndCylinder(
                        position, halfSize, orientation, cyl.startPos, cyl.endPos, cyl.scaledRadius);
                    return true;
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)target;
                    collision = FixedPointIntersection.IntersectWithOBBAndMesh(
                        position, halfSize, orientation, queryMin, queryMax, mesh, meshTriangleCandidates);
                    return true;
                }
                default:
                    collision = default;
                    return false;
            }
        }

        private bool TryIntersectColliders(FPCollider active, FPCollider target, out FPCollision collision)
        {
            if (TryGetSphere(active, out var sphereCenter, out var sphereRadius))
            {
                return TryIntersectSphereWithTarget(sphereCenter, sphereRadius, target, out collision);
            }

            if (TryGetSphere(target, out sphereCenter, out sphereRadius))
            {
                var supported = TryIntersectSphereWithTarget(sphereCenter, sphereRadius, active, out collision);
                FlipCollision(ref collision);
                return supported;
            }

            var activeIsCapsule = TryGetCapsule(active, out var activeStart, out var activeEnd, out var activeRadius);
            var targetIsCapsule = TryGetCapsule(target, out var targetStart, out var targetEnd, out var targetRadius);

            if (activeIsCapsule && targetIsCapsule)
            {
                collision = FixedPointIntersection.IntersectWithCapsuleAndCapsule(
                    activeStart, activeEnd, activeRadius, targetStart, targetEnd, targetRadius);
                return true;
            }

            if (activeIsCapsule && target is FPCylinderCollider targetCylinder)
            {
                collision = FixedPointIntersection.IntersectWithCapsuleAndCylinder(
                    activeStart, activeEnd, activeRadius,
                    targetCylinder.startPos, targetCylinder.endPos, targetCylinder.scaledRadius);
                return true;
            }

            if (active is FPCylinderCollider activeCylinder && targetIsCapsule)
            {
                collision = FixedPointIntersection.IntersectWithCapsuleAndCylinder(
                    targetStart, targetEnd, targetRadius,
                    activeCylinder.startPos, activeCylinder.endPos, activeCylinder.scaledRadius);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPCylinderCollider firstCylinder && target is FPCylinderCollider secondCylinder)
            {
                collision = FixedPointIntersection.IntersectWithCylinderAndCylinder(
                    firstCylinder.startPos, firstCylinder.endPos, firstCylinder.scaledRadius,
                    secondCylinder.startPos, secondCylinder.endPos, secondCylinder.scaledRadius);
                return true;
            }

            if (active is FPCylinderCollider cylinderProbe && target is FPMeshCollider cylinderMesh)
            {
                collision = FixedPointIntersection.IntersectWithCylinderAndMesh(
                    cylinderProbe.startPos, cylinderProbe.endPos, cylinderProbe.scaledRadius,
                    cylinderMesh, meshTriangleCandidates);
                return true;
            }

            if (active is FPMeshCollider meshCylinder && target is FPCylinderCollider cylinderTarget)
            {
                collision = FixedPointIntersection.IntersectWithCylinderAndMesh(
                    cylinderTarget.startPos, cylinderTarget.endPos, cylinderTarget.scaledRadius,
                    meshCylinder, meshTriangleCandidates);
                FlipCollision(ref collision);
                return true;
            }

            if (activeIsCapsule && target is FPMeshCollider targetMesh)
            {
                collision = FixedPointIntersection.IntersectWithCapsuleAndMesh(
                    activeStart, activeEnd, activeRadius, targetMesh, meshTriangleCandidates);
                return true;
            }

            if (active is FPMeshCollider activeMesh && targetIsCapsule)
            {
                collision = FixedPointIntersection.IntersectWithCapsuleAndMesh(
                    targetStart, targetEnd, targetRadius, activeMesh, meshTriangleCandidates);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPBoxCollider activeObbMesh && target is FPMeshCollider targetObbMesh)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndMesh(
                    activeObbMesh.position, activeObbMesh.halfSize,
                    activeObbMesh.fpTransform.fixedPointMatrix,
                    activeObbMesh.min, activeObbMesh.max,
                    targetObbMesh, meshTriangleCandidates);
                return true;
            }

            if (active is FPMeshCollider activeObbMeshTarget && target is FPBoxCollider targetObbMeshBox)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndMesh(
                    targetObbMeshBox.position, targetObbMeshBox.halfSize,
                    targetObbMeshBox.fpTransform.fixedPointMatrix,
                    targetObbMeshBox.min, targetObbMeshBox.max,
                    activeObbMeshTarget, meshTriangleCandidates);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPAABBCollider activeAabbMesh && active is not FPBoxCollider &&
                target is FPMeshCollider targetAabbMesh)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndMesh(
                    activeAabbMesh.position, activeAabbMesh.halfSize, FixedPointMatrix.Identity,
                    activeAabbMesh.min, activeAabbMesh.max,
                    targetAabbMesh, meshTriangleCandidates);
                return true;
            }

            if (active is FPMeshCollider activeAabbMeshTarget &&
                target is FPAABBCollider targetAabbMeshBox && target is not FPBoxCollider)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndMesh(
                    targetAabbMeshBox.position, targetAabbMeshBox.halfSize, FixedPointMatrix.Identity,
                    targetAabbMeshBox.min, targetAabbMeshBox.max,
                    activeAabbMeshTarget, meshTriangleCandidates);
                FlipCollision(ref collision);
                return true;
            }

            if (activeIsCapsule && target is FPBoxCollider targetObb)
            {
                collision = FixedPointIntersection.IntersectWithAACapsuleAndOBB(
                    activeStart, activeEnd, activeRadius,
                    targetObb.position, targetObb.halfSize, targetObb.fpTransform.fixedPointMatrix,
                    targetObb.min, targetObb.max);
                return true;
            }

            if (active is FPBoxCollider activeObb && targetIsCapsule)
            {
                collision = FixedPointIntersection.IntersectWithAACapsuleAndOBB(
                    targetStart, targetEnd, targetRadius,
                    activeObb.position, activeObb.halfSize, activeObb.fpTransform.fixedPointMatrix,
                    activeObb.min, activeObb.max);
                FlipCollision(ref collision);
                return true;
            }

            if (activeIsCapsule && target is FPAABBCollider targetAabb && target is not FPBoxCollider)
            {
                collision = FixedPointIntersection.IntersectWithAACapsuleAndAABB(
                    activeStart, activeEnd, activeRadius, targetAabb.min, targetAabb.max);
                return true;
            }

            if (active is FPAABBCollider activeAabb && active is not FPBoxCollider && targetIsCapsule)
            {
                collision = FixedPointIntersection.IntersectWithAACapsuleAndAABB(
                    targetStart, targetEnd, targetRadius, activeAabb.min, activeAabb.max);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPAABBCollider activeBox && active is not FPBoxCollider &&
                target is FPAABBCollider targetBox && target is not FPBoxCollider)
            {
                collision = FixedPointIntersection.IntersectWithAABBAndAABBCollision(
                    activeBox.min, activeBox.max, targetBox.min, targetBox.max);
                return true;
            }

            if (active is FPAABBCollider cylinderAabb && active is not FPBoxCollider &&
                target is FPCylinderCollider aabbCylinder)
            {
                collision = FixedPointIntersection.IntersectWithAABBAndCylinder(
                    cylinderAabb.min, cylinderAabb.max,
                    aabbCylinder.startPos, aabbCylinder.endPos, aabbCylinder.scaledRadius);
                return true;
            }

            if (active is FPCylinderCollider cylinderAabbTarget &&
                target is FPAABBCollider aabbCylinderTarget && target is not FPBoxCollider)
            {
                collision = FixedPointIntersection.IntersectWithAABBAndCylinder(
                    aabbCylinderTarget.min, aabbCylinderTarget.max,
                    cylinderAabbTarget.startPos, cylinderAabbTarget.endPos,
                    cylinderAabbTarget.scaledRadius);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPBoxCollider cylinderObb && target is FPCylinderCollider obbCylinder)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndCylinder(
                    cylinderObb.position, cylinderObb.halfSize,
                    cylinderObb.fpTransform.fixedPointMatrix,
                    obbCylinder.startPos, obbCylinder.endPos, obbCylinder.scaledRadius);
                return true;
            }

            if (active is FPCylinderCollider cylinderObbTarget && target is FPBoxCollider obbCylinderTarget)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndCylinder(
                    obbCylinderTarget.position, obbCylinderTarget.halfSize,
                    obbCylinderTarget.fpTransform.fixedPointMatrix,
                    cylinderObbTarget.startPos, cylinderObbTarget.endPos,
                    cylinderObbTarget.scaledRadius);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPAABBCollider axisAlignedBox && active is not FPBoxCollider &&
                target is FPBoxCollider orientedBox)
            {
                collision = FixedPointIntersection.IntersectWithAABBAndOBBCollision(
                    axisAlignedBox.min, axisAlignedBox.max,
                    orientedBox.position, orientedBox.halfSize,
                    orientedBox.fpTransform.fixedPointMatrix);
                return true;
            }

            if (active is FPBoxCollider orientedActive &&
                target is FPAABBCollider axisAlignedTarget && target is not FPBoxCollider)
            {
                collision = FixedPointIntersection.IntersectWithAABBAndOBBCollision(
                    axisAlignedTarget.min, axisAlignedTarget.max,
                    orientedActive.position, orientedActive.halfSize,
                    orientedActive.fpTransform.fixedPointMatrix);
                FlipCollision(ref collision);
                return true;
            }

            if (active is FPBoxCollider firstObb && target is FPBoxCollider secondObb)
            {
                collision = FixedPointIntersection.IntersectWithOBBAndOBBCollision(
                    firstObb.position, firstObb.halfSize, firstObb.fpTransform.fixedPointMatrix,
                    secondObb.position, secondObb.halfSize, secondObb.fpTransform.fixedPointMatrix);
                return true;
            }

            collision = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryGetSphere(FPCollider collider, out FixedPointVector3 center, out FixedPoint64 radius)
        {
            if (collider is FPSphereCollider sphere)
            {
                center = sphere.position;
                radius = sphere.scaledRadius;
                return true;
            }

            if (collider is FPCharacterController character &&
                character.characterColliderType == CharacterCollider.Sphere)
            {
                center = character.position;
                radius = character.scaledRadius;
                return true;
            }

            center = default;
            radius = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryGetCapsule(
            FPCollider collider,
            out FixedPointVector3 start,
            out FixedPointVector3 end,
            out FixedPoint64 radius)
        {
            if (collider is FPCharacterController character &&
                character.characterColliderType == CharacterCollider.Sphere)
            {
                start = default;
                end = default;
                radius = default;
                return false;
            }

            if (collider is FPAACapsuleCollider capsule)
            {
                start = capsule.startPos;
                end = capsule.endPos;
                radius = capsule.scaledRadius;
                return true;
            }

            start = default;
            end = default;
            radius = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void FlipCollision(ref FPCollision collision)
        {
            collision.normal = -collision.normal;
            (collision.closestPoint, collision.outsidePoint) =
                (collision.outsidePoint, collision.closestPoint);
        }

        #endregion
    }
}
