using System;
using System.Collections.Generic;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// <see cref="FPPhysicsWorld"/> 的 2D / 2.5D 便捷查询与移动接口。
    /// 2D 坐标按 (x, y) 映射到 XZ 平面，与扁平网格和分离求解保持一致。
    /// </summary>
    public partial class FPPhysicsWorld
    {
        private readonly List<FPCollider> m_planarQueryBuffer = new(32);

        private readonly List<FPCollision> m_planarCollisionBuffer = new(32);

        /// <summary>查找与指定圆形区域重叠的碰撞器，并复用调用方提供的结果列表。</summary>
        /// <param name="center">XZ 平面上的圆心。</param>
        /// <param name="radius">查询半径。</param>
        /// <param name="results">命中的碰撞器会追加到此列表。</param>
        /// <param name="layerMask">层掩码，-1 表示全部层。</param>
        /// <param name="includeTrigger">是否包含触发器碰撞器。</param>
        /// <param name="scope">查询范围：全部、仅静态或仅动态。</param>
        public int OverlapCircle(
            FixedPointVector2 center,
            FixedPoint64 radius,
            List<FPCollider> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            if (scope == FPSpatialQueryScope.All)
            {
                return OverlapSphere(center.ToXZ(), radius, results, layerMask, includeTrigger);
            }

            m_planarQueryBuffer.Clear();
            OverlapSphere(center.ToXZ(), radius, m_planarQueryBuffer, layerMask, includeTrigger);
            var added = 0;
            for (var i = 0; i < m_planarQueryBuffer.Count; i++)
            {
                var collider = m_planarQueryBuffer[i];
                if (!TryMatchScope(collider, scope))
                {
                    continue;
                }

                results.Add(collider);
                added++;
            }

            return added;
        }

        /// <summary>使用调用方提供的数组查找与指定圆形区域重叠的碰撞器（零分配，不含触发器）。</summary>
        public int OverlapCircleNonAlloc(
            FPCollider[] results,
            FixedPointVector2 center,
            FixedPoint64 radius,
            int layerMask = -1,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            var count = OverlapSphereNonAlloc(results, center.ToXZ(), radius, layerMask);
            if (scope == FPSpatialQueryScope.All)
            {
                return count;
            }

            var write = 0;
            for (var i = 0; i < count; i++)
            {
                if (!TryMatchScope(results[i], scope))
                {
                    continue;
                }

                results[write] = results[i];
                write++;
            }

            return write;
        }

        /// <summary>查找与指定 2D 有向矩形重叠的碰撞器，并复用调用方提供的结果列表。</summary>
        /// <param name="center">XZ 平面上的矩形中心。</param>
        /// <param name="halfSize">XZ 平面上的半宽与半高。</param>
        /// <param name="angleDegrees">绕 Y 轴的旋转角度（度）。</param>
        /// <param name="results">命中的碰撞器会追加到此列表。</param>
        /// <param name="halfHeight">垂直方向半高，默认 1 米，用于覆盖站立单位。</param>
        /// <param name="layerMask">层掩码，-1 表示全部层。</param>
        /// <param name="includeTrigger">是否包含触发器碰撞器。</param>
        /// <param name="scope">查询范围：全部、仅静态或仅动态。</param>
        public int OverlapRect(
            FixedPointVector2 center,
            FixedPointVector2 halfSize,
            FixedPoint64 angleDegrees,
            List<FPCollider> results,
            FixedPoint64 halfHeight = default,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            var height = halfHeight == default ? FixedPoint64.One : halfHeight;
            var orientation = FixedPointMatrix.CreateRotationY(angleDegrees * FixedPointMath.Deg2Rad);
            var extents = new FixedPointVector3(halfSize.x, height, halfSize.y);
            m_planarCollisionBuffer.Clear();
            OverlapBoxCollision(center.ToXZ(), extents, orientation, m_planarCollisionBuffer, layerMask, includeTrigger);

            var added = 0;
            for (var i = 0; i < m_planarCollisionBuffer.Count; i++)
            {
                var collider = m_planarCollisionBuffer[i].collider;
                if (collider == null || !collider.enabled || !TryMatchScope(collider, scope))
                {
                    continue;
                }

                results.Add(collider);
                added++;
            }

            return added;
        }

        /// <summary>在 XZ 平面上发射射线，返回距离起点最近的命中结果（零堆分配）。</summary>
        public bool Raycast2D(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out FPRaycastHit hit,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            return Raycast(origin.ToXZ(), direction.ToXZ(), length, out hit, layerMask, includeTrigger);
        }

        /// <summary>在 XZ 平面上扫描圆形，返回距离起点最近的命中结果（零堆分配）。</summary>
        public bool SphereCast2D(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out FPRaycastHit hit,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider ignoreCollider = null)
        {
            return SphereCast(origin.ToXZ(), radius, direction.ToXZ(), length, out hit, layerMask, includeTrigger, ignoreCollider);
        }

        /// <summary>在 XZ 平面上扫描线段（半径为零的球体扫掠），用于高速弹道。</summary>
        public bool SegmentCast2D(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out FPRaycastHit hit,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider ignoreCollider = null)
        {
            return SphereCast(origin.ToXZ(), FixedPoint64.Zero, direction.ToXZ(), length, out hit, layerMask, includeTrigger, ignoreCollider);
        }

        /// <summary>查找扇形区域内的碰撞器（结合碰撞器体积做精确 2D 扇形判定，避免大体型漏检），并复用调用方提供的结果列表。</summary>
        /// <param name="center">扇形圆心。</param>
        /// <param name="radius">扇形半径。</param>
        /// <param name="forward">扇形朝向，零向量表示不做方向过滤。</param>
        /// <param name="halfAngleDegrees">扇形半角（度），大于等于 180 度表示整圆。</param>
        /// <param name="results">命中的碰撞器会追加到此列表。</param>
        /// <param name="layerMask">层掩码，-1 表示全部层。</param>
        /// <param name="includeTrigger">是否包含触发器碰撞器。</param>
        /// <param name="scope">查询范围：全部、仅静态或仅动态。</param>
        public int OverlapSector(
            FixedPointVector2 center,
            FixedPoint64 radius,
            FixedPointVector2 forward,
            FixedPoint64 halfAngleDegrees,
            List<FPCollider> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            m_planarQueryBuffer.Clear();
            OverlapCircle(center, radius, m_planarQueryBuffer, layerMask, includeTrigger, scope);

            var sector = FixedPointSector2D.FromDegrees(center, forward, radius, halfAngleDegrees);
            var added = 0;
            for (var i = 0; i < m_planarQueryBuffer.Count; i++)
            {
                var collider = m_planarQueryBuffer[i];
                if (!sector.isFullCircle)
                {
                    var planarRadius = GetPlanarRadius(collider);
                    var hit = planarRadius.RawValue > 0
                        ? FixedPointIntersection2D.OverlapsSectorAndCircle(
                            sector,
                            new FixedPointCircle2D(collider.position.To2D(), planarRadius))
                        : FixedPointIntersection2D.OverlapsSectorAndAABB(
                            sector,
                            new FixedPointAABB2D(collider.min.To2D(), collider.max.To2D()));
                    if (!hit)
                    {
                        continue;
                    }
                }

                results.Add(collider);
                added++;
            }

            return added;
        }

        /// <summary>批量注册碰撞器，返回本次新增数量。</summary>
        public int AddColliders(ReadOnlySpan<FPCollider> colliders)
        {
            var added = 0;
            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null || collider.worldListIndex >= 0)
                {
                    continue;
                }

                AddCollider(collider);
                added++;
            }

            return added;
        }

        /// <summary>批量注销碰撞器，返回本次移除数量。</summary>
        public int RemoveColliders(ReadOnlySpan<FPCollider> colliders)
        {
            var removed = 0;
            for (var i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null && RemoveCollider(colliders[i]))
                {
                    removed++;
                }
            }

            return removed;
        }

        /// <summary>收集当前世界中所有动态碰撞器之间的接触对，动态与静态的接触也会各记录一次。</summary>
        public int GetPairsNonAlloc(List<FPColliderPair> results, int layerMask = -1)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            results.Clear();
            var all = spatialIndex.Colliders;
            for (var i = 0; i < all.Count; i++)
            {
                var self = all[i];
                if (!self.isDynamic || !self.enabled || self.isTrigger)
                {
                    continue;
                }

                m_planarCollisionBuffer.Clear();
                OverlapColliderCollision(self, m_planarCollisionBuffer, layerMask, false);
                for (var k = 0; k < m_planarCollisionBuffer.Count; k++)
                {
                    var other = m_planarCollisionBuffer[k].collider;
                    if (other == null || ReferenceEquals(other, self) || !other.enabled || other.isTrigger)
                    {
                        continue;
                    }

                    if (other.isDynamic && other.colliderId <= self.colliderId)
                    {
                        continue;
                    }

                    results.Add(new FPColliderPair(self, other));
                }
            }

            return results.Count;
        }

        /// <summary>获取当前物理世界的只读统计快照。</summary>
        public FPPhysicsStats GetStats()
        {
            return new FPPhysicsStats(ColliderCount, StaticColliderCount, DynamicColliderCount, WorldSize, BroadphaseMode);
        }

        /// <summary>
        /// 沿位移方向扫掠碰撞器，命中时停在接触点前并返回 true。
        /// 无命中时直接应用完整位移。
        /// </summary>
        public bool SweepMove(FPCollider collider, FixedPointVector3 delta, out FPRaycastHit hit, int layerMask = -1)
        {
            hit = default;
            if (collider == null)
            {
                return false;
            }

            var length = delta.magnitude;
            if (length <= FixedPoint64.Epsilon)
            {
                return false;
            }

            var direction = delta / length;
            var radius = GetPlanarRadius(collider);
            if (!SphereCast(collider.position, radius, direction, length, out hit, layerMask, false, collider))
            {
                collider.fpTransform.position += delta;
                return false;
            }

            var travel = hit.distance - FixedPoint64.EN4;
            if (travel > FixedPoint64.Zero)
            {
                collider.fpTransform.position += direction * travel;
            }

            return true;
        }

        /// <summary>
        /// 沿位移方向移动碰撞器，撞到障碍后把剩余位移投影到接触面切线上继续滑动。
        /// 最多迭代两次，适合 2D 单位的轻量贴墙移动。
        /// </summary>
        public bool MoveWithSlide(FPCollider collider, FixedPointVector3 delta, int layerMask = -1)
        {
            if (collider == null)
            {
                return false;
            }

            var radius = GetPlanarRadius(collider);
            var remaining = delta;
            var moved = false;
            for (var iteration = 0; iteration < 2; iteration++)
            {
                var length = remaining.magnitude;
                if (length <= FixedPoint64.Epsilon)
                {
                    break;
                }

                var direction = remaining / length;
                if (!SphereCast(collider.position, radius, direction, length, out var hit, layerMask, false, collider))
                {
                    collider.fpTransform.position += remaining;
                    moved = true;
                    break;
                }

                var travel = hit.distance - FixedPoint64.EN4;
                if (travel > FixedPoint64.Zero)
                {
                    collider.fpTransform.position += direction * travel;
                    remaining -= direction * travel;
                }

                remaining -= hit.normal * FixedPointVector3.Dot(remaining, hit.normal);
                collider.fpTransform.position += hit.normal * FixedPoint64.EN4;
                moved = true;
            }

            return moved;
        }

        private static bool TryMatchScope(FPCollider collider, FPSpatialQueryScope scope)
        {
            if (scope == FPSpatialQueryScope.DynamicOnly)
            {
                return collider.isDynamic;
            }

            if (scope == FPSpatialQueryScope.StaticOnly)
            {
                return !collider.isDynamic;
            }

            return true;
        }

        private static FixedPoint64 GetPlanarRadius(FPCollider collider)
        {
            if (collider is FPSphereCollider sphere)
            {
                return sphere.scaledRadius;
            }

            if (collider is FPAACapsuleCollider capsule)
            {
                return capsule.scaledRadius;
            }

            return FixedPoint64.Zero;
        }
    }
}
