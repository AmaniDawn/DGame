using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 定点碰撞检测：圆、AABB、OBB、线段、胶囊体、扇形以及精确圆形扫掠（CCD）。
    /// 所有方法均零托管内存分配，防 Q31.32 平方溢出，结果通过 <see cref="FixedPointCollision2D"/> 返回。
    /// </summary>
    public static class FixedPointIntersection2D
    {
        private static readonly FixedPointVector2 s_zero = new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.Zero);

        /// <summary>
        /// Q31.32 单分量平方和的安全上限（32767，满足 2 * 32767^2 &lt; 2^31）。
        /// 超过此阈值时，<see cref="SafeMagnitude"/> 会先右移缩放以避免静默溢出。
        /// </summary>
        private const long SafeSqrComponentRawLimit = 32767L << FixedPoint64.FRACTIONAL_PLACES;

        #region 数值安全辅助

        /// <summary>防 Q31.32 溢出的 2D 向量长度计算。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FixedPoint64 SafeMagnitude(FixedPointVector2 v)
        {
            var absX = FixedPointMath.Abs(v.x).RawValue;
            var absY = FixedPointMath.Abs(v.y).RawValue;
            var maxAbs = absX > absY ? absX : absY;
            if (maxAbs == 0)
            {
                return FixedPoint64.Zero;
            }

            if (maxAbs <= SafeSqrComponentRawLimit)
            {
                return FixedPointMath.Sqrt(v.x * v.x + v.y * v.y);
            }

            var shift = 0;
            var scaledMax = maxAbs;
            while (scaledMax > SafeSqrComponentRawLimit)
            {
                scaledMax >>= 1;
                shift++;
            }

            var sx = FixedPoint64.FromRaw(v.x.RawValue >> shift);
            var sy = FixedPoint64.FromRaw(v.y.RawValue >> shift);
            var scaledLen = FixedPointMath.Sqrt(sx * sx + sy * sy).RawValue;
            if (scaledLen > (FixedPoint64.MAX_VALUE - 1) >> shift)
            {
                return FixedPoint64.MaxValue;
            }

            return FixedPoint64.FromRaw(scaledLen << shift);
        }

        /// <summary>防 Q31.32 溢出的 2D 向量归一化，同时输出原长度；零向量返回零向量。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FixedPointVector2 SafeNormalize(FixedPointVector2 v, out FixedPoint64 length)
        {
            length = SafeMagnitude(v);
            if (length.RawValue <= 0)
            {
                return s_zero;
            }

            return new FixedPointVector2(v.x / length, v.y / length);
        }

        /// <summary>计算点到线段 AB 的最近点（防长线段平方溢出）。</summary>
        public static FixedPointVector2 ClosestPointOnSegment(
            FixedPointVector2 a,
            FixedPointVector2 b,
            FixedPointVector2 point)
        {
            var ab = b - a;
            var absX = FixedPointMath.Abs(ab.x).RawValue;
            var absY = FixedPointMath.Abs(ab.y).RawValue;
            var maxAbs = absX > absY ? absX : absY;
            if (maxAbs == 0)
            {
                return a;
            }

            var ap = point - a;
            if (maxAbs <= SafeSqrComponentRawLimit &&
                FixedPointMath.Abs(ap.x).RawValue <= SafeSqrComponentRawLimit &&
                FixedPointMath.Abs(ap.y).RawValue <= SafeSqrComponentRawLimit)
            {
                var abSqr = ab.x * ab.x + ab.y * ab.y;
                if (abSqr.RawValue <= 0)
                {
                    return a;
                }

                var t = (ap.x * ab.x + ap.y * ab.y) / abSqr;
                t = FixedPointMath.Clamp01(t);
                return new FixedPointVector2(a.x + ab.x * t, a.y + ab.y * t);
            }

            var dir = SafeNormalize(ab, out var len);
            if (len.RawValue <= 0)
            {
                return a;
            }

            var proj = ap.x * dir.x + ap.y * dir.y;
            proj = FixedPointMath.Clamp(proj, FixedPoint64.Zero, len);
            return new FixedPointVector2(a.x + dir.x * proj, a.y + dir.y * proj);
        }

        /// <summary>计算两条 2D 线段之间的最近点对（防长线段四次方溢出）。</summary>
        public static void ClosestPointsBetweenSegments(
            FixedPointVector2 a0,
            FixedPointVector2 a1,
            FixedPointVector2 b0,
            FixedPointVector2 b1,
            out FixedPointVector2 closestA,
            out FixedPointVector2 closestB)
        {
            var dirA = SafeNormalize(a1 - a0, out var lenA);
            var dirB = SafeNormalize(b1 - b0, out var lenB);

            if (lenA.RawValue == 0 && lenB.RawValue == 0)
            {
                closestA = a0;
                closestB = b0;
                return;
            }

            if (lenA.RawValue == 0)
            {
                closestA = a0;
                closestB = ClosestPointOnSegment(b0, b1, a0);
                return;
            }

            if (lenB.RawValue == 0)
            {
                closestA = ClosestPointOnSegment(a0, a1, b0);
                closestB = b0;
                return;
            }

            // 1. 先检查两条线段是否直接相交（使用单位方向向量，叉积落在 [-1, 1] 内不会溢出）。
            var denom = dirA.x * dirB.y - dirA.y * dirB.x;
            if (denom.RawValue != 0)
            {
                var diff = b0 - a0;
                var crossB = diff.x * dirB.y - diff.y * dirB.x;
                var crossA = diff.x * dirA.y - diff.y * dirA.x;
                var s = crossB / denom;
                var t = crossA / denom;
                if (s.RawValue >= 0 && s <= lenA && t.RawValue >= 0 && t <= lenB)
                {
                    var hitPoint = new FixedPointVector2(a0.x + dirA.x * s, a0.y + dirA.y * s);
                    closestA = hitPoint;
                    closestB = hitPoint;
                    return;
                }
            }

            // 2. 不相交时，2D 线段间最近点对必然包含至少一个端点。
            var bestA = a0;
            var bestB = ClosestPointOnSegment(b0, b1, a0);
            var bestDist = SafeMagnitude(bestB - bestA);

            var candB = ClosestPointOnSegment(b0, b1, a1);
            var dist = SafeMagnitude(candB - a1);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestA = a1;
                bestB = candB;
            }

            var candA = ClosestPointOnSegment(a0, a1, b0);
            dist = SafeMagnitude(b0 - candA);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestA = candA;
                bestB = b0;
            }

            candA = ClosestPointOnSegment(a0, a1, b1);
            dist = SafeMagnitude(b1 - candA);
            if (dist < bestDist)
            {
                bestA = candA;
                bestB = b1;
            }

            closestA = bestA;
            closestB = bestB;
        }

        #endregion

        #region 轻量重叠判断（无开方 / 无除法）

        /// <summary>快速判断两个圆是否重叠（相切视为重叠，无开方/无除法）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsCircleAndCircle(FixedPointCircle2D a, FixedPointCircle2D b)
        {
            var radiusSum = a.radius + b.radius;
            if (radiusSum.RawValue < 0)
            {
                return false;
            }

            var dx = b.center.x - a.center.x;
            var dy = b.center.y - a.center.y;
            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
            {
                return false;
            }

            return dx * dx + dy * dy <= radiusSum * radiusSum;
        }

        /// <summary>快速判断圆与轴对齐包围盒是否重叠（相切视为重叠，无开方/无除法）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsCircleAndAABB(FixedPointCircle2D circle, FixedPointAABB2D box)
        {
            if (circle.radius.RawValue < 0)
            {
                return false;
            }

            var closestX = FixedPointMath.Clamp(circle.center.x, box.min.x, box.max.x);
            var closestY = FixedPointMath.Clamp(circle.center.y, box.min.y, box.max.y);
            var dx = circle.center.x - closestX;
            var dy = circle.center.y - closestY;
            if (FixedPointMath.Abs(dx) > circle.radius || FixedPointMath.Abs(dy) > circle.radius)
            {
                return false;
            }

            return dx * dx + dy * dy <= circle.radius * circle.radius;
        }

        /// <summary>快速判断圆与有向矩形是否重叠（相切视为重叠，零三角函数、无开方/无除法）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsCircleAndOBB(FixedPointCircle2D circle, FixedPointOBB2D obb)
        {
            if (circle.radius.RawValue < 0)
            {
                return false;
            }

            var local = obb.WorldToLocal(circle.center);
            var clampedX = FixedPointMath.Clamp(local.x, -obb.halfSize.x, obb.halfSize.x);
            var clampedY = FixedPointMath.Clamp(local.y, -obb.halfSize.y, obb.halfSize.y);
            var dx = local.x - clampedX;
            var dy = local.y - clampedY;
            if (FixedPointMath.Abs(dx) > circle.radius || FixedPointMath.Abs(dy) > circle.radius)
            {
                return false;
            }

            return dx * dx + dy * dy <= circle.radius * circle.radius;
        }

        /// <summary>快速判断两个轴对齐包围盒是否重叠（相切视为重叠）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsAABBAndAABB(FixedPointAABB2D a, FixedPointAABB2D b)
        {
            return a.Overlaps(b);
        }

        /// <summary>快速判断轴对齐包围盒与有向矩形是否重叠（相切视为重叠，零分配、零三角函数）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsAABBAndOBB(FixedPointAABB2D box, FixedPointOBB2D obb)
        {
            var boxCenterX = (box.min.x + box.max.x) * FixedPoint64.Half;
            var boxCenterY = (box.min.y + box.max.y) * FixedPoint64.Half;
            var boxHalfX = (box.max.x - box.min.x) * FixedPoint64.Half;
            var boxHalfY = (box.max.y - box.min.y) * FixedPoint64.Half;

            var dx = obb.center.x - boxCenterX;
            var dy = obb.center.y - boxCenterY;

            var ax = obb.axisX;
            var absC = FixedPointMath.Abs(ax.x);
            var absS = FixedPointMath.Abs(ax.y);

            // 轴 1：世界 X 轴
            if (FixedPointMath.Abs(dx) > boxHalfX + obb.halfSize.x * absC + obb.halfSize.y * absS)
            {
                return false;
            }

            // 轴 2：世界 Y 轴
            if (FixedPointMath.Abs(dy) > boxHalfY + obb.halfSize.x * absS + obb.halfSize.y * absC)
            {
                return false;
            }

            // 轴 3：OBB 本地 X 轴
            var distX = dx * ax.x + dy * ax.y;
            if (FixedPointMath.Abs(distX) > obb.halfSize.x + boxHalfX * absC + boxHalfY * absS)
            {
                return false;
            }

            // 轴 4：OBB 本地 Y 轴 = (-ax.y, ax.x)
            var distY = -dx * ax.y + dy * ax.x;
            if (FixedPointMath.Abs(distY) > obb.halfSize.y + boxHalfX * absS + boxHalfY * absC)
            {
                return false;
            }

            return true;
        }

        /// <summary>快速判断两个有向矩形是否重叠（相切视为重叠，零分配、零三角函数）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsOBBAndOBB(FixedPointOBB2D a, FixedPointOBB2D b)
        {
            var dx = b.center.x - a.center.x;
            var dy = b.center.y - a.center.y;

            var aX = a.axisX;
            var bX = b.axisX;

            // 相对旋转矩阵分量：|aX·bX| == |aY·bY| == absC，|aX·bY| == |aY·bX| == absS
            var absC = FixedPointMath.Abs(aX.x * bX.x + aX.y * bX.y);
            var absS = FixedPointMath.Abs(-aX.x * bX.y + aX.y * bX.x);

            // 轴 1：a.axisX
            var d0 = dx * aX.x + dy * aX.y;
            if (FixedPointMath.Abs(d0) > a.halfSize.x + b.halfSize.x * absC + b.halfSize.y * absS)
            {
                return false;
            }

            // 轴 2：a.axisY = (-aX.y, aX.x)
            var d1 = -dx * aX.y + dy * aX.x;
            if (FixedPointMath.Abs(d1) > a.halfSize.y + b.halfSize.x * absS + b.halfSize.y * absC)
            {
                return false;
            }

            // 轴 3：b.axisX
            var d2 = dx * bX.x + dy * bX.y;
            if (FixedPointMath.Abs(d2) > b.halfSize.x + a.halfSize.x * absC + a.halfSize.y * absS)
            {
                return false;
            }

            // 轴 4：b.axisY = (-bX.y, bX.x)
            var d3 = -dx * bX.y + dy * bX.x;
            if (FixedPointMath.Abs(d3) > b.halfSize.y + a.halfSize.x * absS + a.halfSize.y * absC)
            {
                return false;
            }

            return true;
        }

        /// <summary>快速判断胶囊体与圆是否重叠（相切视为重叠）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsCapsuleAndCircle(FixedPointCapsule2D capsule, FixedPointCircle2D circle)
        {
            var radiusSum = capsule.radius + circle.radius;
            if (radiusSum.RawValue < 0)
            {
                return false;
            }

            var closest = ClosestPointOnSegment(capsule.start, capsule.end, circle.center);
            var dx = circle.center.x - closest.x;
            var dy = circle.center.y - closest.y;
            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
            {
                return false;
            }

            return dx * dx + dy * dy <= radiusSum * radiusSum;
        }

        /// <summary>快速判断两个胶囊体是否重叠（相切视为重叠）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool OverlapsCapsuleAndCapsule(FixedPointCapsule2D a, FixedPointCapsule2D b)
        {
            var radiusSum = a.radius + b.radius;
            if (radiusSum.RawValue < 0)
            {
                return false;
            }

            ClosestPointsBetweenSegments(a.start, a.end, b.start, b.end, out var pA, out var pB);
            var dx = pB.x - pA.x;
            var dy = pB.y - pA.y;
            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
            {
                return false;
            }

            return dx * dx + dy * dy <= radiusSum * radiusSum;
        }

        /// <summary>快速判断胶囊体与轴对齐包围盒是否重叠。</summary>
        public static bool OverlapsCapsuleAndAABB(FixedPointCapsule2D capsule, FixedPointAABB2D box)
        {
            if (capsule.radius.RawValue < 0)
            {
                return false;
            }

            if (OverlapsCircleAndAABB(new FixedPointCircle2D(capsule.start, capsule.radius), box))
            {
                return true;
            }

            var delta = capsule.end - capsule.start;
            var dir = SafeNormalize(delta, out var length);
            if (length.RawValue == 0)
            {
                return false;
            }

            return SweepCircleAndAABB(capsule.start, capsule.radius, dir, length, box, out _);
        }

        /// <summary>快速判断胶囊体与有向矩形是否重叠。</summary>
        public static bool OverlapsCapsuleAndOBB(FixedPointCapsule2D capsule, FixedPointOBB2D obb)
        {
            var localCapsule = new FixedPointCapsule2D(
                obb.WorldToLocal(capsule.start),
                obb.WorldToLocal(capsule.end),
                capsule.radius);
            var localBox = FixedPointAABB2D.FromCenter(s_zero, obb.halfSize);
            return OverlapsCapsuleAndAABB(localCapsule, localBox);
        }

        /// <summary>精确判断 2D 扇形与圆是否重叠（避免大半径目标按中心点漏检）。</summary>
        public static bool OverlapsSectorAndCircle(FixedPointSector2D sector, FixedPointCircle2D circle)
        {
            if (sector.radius.RawValue < 0 || circle.radius.RawValue < 0)
            {
                return false;
            }

            // 1. 先做外接圆检测
            if (!OverlapsCircleAndCircle(new FixedPointCircle2D(sector.center, sector.radius), circle))
            {
                return false;
            }

            if (sector.isFullCircle)
            {
                return true;
            }

            // 2. 圆包含扇形顶点
            if (circle.Contains(sector.center))
            {
                return true;
            }

            // 3. 圆心落在扇形角度楔形内（且已满足 dist <= sector.radius + circle.radius，因此必与扇形/圆弧重叠）
            var dx = circle.center.x - sector.center.x;
            var dy = circle.center.y - sector.center.y;
            if (IsVectorInSectorCone(dx, dy, sector.direction, sector.cosHalfAngle))
            {
                return true;
            }

            // 4. 圆心在角度楔形外：当且仅当圆与左右两条半径边线段之一相交
            var leftEnd = sector.center + sector.GetLeftEdgeDirection() * sector.radius;
            if (PointToSegmentWithinRadius(sector.center, leftEnd, circle.center, circle.radius))
            {
                return true;
            }

            var rightEnd = sector.center + sector.GetRightEdgeDirection() * sector.radius;
            return PointToSegmentWithinRadius(sector.center, rightEnd, circle.center, circle.radius);
        }

        /// <summary>精确判断 2D 扇形与轴对齐包围盒是否重叠。</summary>
        public static bool OverlapsSectorAndAABB(FixedPointSector2D sector, FixedPointAABB2D box)
        {
            if (sector.radius.RawValue < 0)
            {
                return false;
            }

            // 1. 先做外接圆与 AABB 检测
            if (!OverlapsCircleAndAABB(new FixedPointCircle2D(sector.center, sector.radius), box))
            {
                return false;
            }

            if (sector.isFullCircle)
            {
                return true;
            }

            // 2. 包围盒包含扇形顶点，或包围盒上离扇形顶点最近的点在扇形内
            if (box.Contains(sector.center) || sector.Contains(box.ClosestPoint(sector.center)))
            {
                return true;
            }

            // 3. 包围盒任一顶点在扇形内
            if (sector.Contains(box.min) ||
                sector.Contains(new FixedPointVector2(box.max.x, box.min.y)) ||
                sector.Contains(new FixedPointVector2(box.min.x, box.max.y)) ||
                sector.Contains(box.max))
            {
                return true;
            }

            // 4. 扇形左右两条半径边与包围盒相交
            var leftDir = sector.GetLeftEdgeDirection();
            if (RayAndAABB(sector.center, leftDir, sector.radius, box, out _))
            {
                return true;
            }

            var rightDir = sector.GetRightEdgeDirection();
            return RayAndAABB(sector.center, rightDir, sector.radius, box, out _);
        }

        #endregion

        #region 重叠检测与接触求解（normal 由 A 指向 B）

        /// <summary>检测两个圆是否重叠（相切视为重叠，normal 由 a 指向 b）。</summary>
        public static bool CircleAndCircle(
            FixedPointCircle2D a,
            FixedPointCircle2D b,
            out FixedPointCollision2D collision)
        {
            collision = default;
            var radiusSum = a.radius + b.radius;
            if (radiusSum.RawValue < 0)
            {
                return false;
            }

            var dx = b.center.x - a.center.x;
            var dy = b.center.y - a.center.y;
            if (FixedPointMath.Abs(dx) > radiusSum || FixedPointMath.Abs(dy) > radiusSum)
            {
                return false;
            }

            var sqrDistance = dx * dx + dy * dy;
            if (sqrDistance > radiusSum * radiusSum)
            {
                return false;
            }

            FixedPointVector2 normal;
            FixedPoint64 depth;
            if (sqrDistance.RawValue <= 0)
            {
                normal = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
                depth = radiusSum;
            }
            else
            {
                var distance = FixedPointMath.Sqrt(sqrDistance);
                normal = new FixedPointVector2(dx / distance, dy / distance);
                depth = radiusSum - distance;
            }

            collision.hit = true;
            collision.normal = normal;
            collision.depth = depth;
            collision.point = a.center + normal * (a.radius - depth * FixedPoint64.Half);
            return true;
        }

        /// <summary>检测圆与轴对齐包围盒是否重叠（相切视为重叠，normal 统一由 circle 指向 box）。</summary>
        public static bool CircleAndAABB(
            FixedPointCircle2D circle,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (circle.radius.RawValue < 0)
            {
                return false;
            }

            var closest = box.ClosestPoint(circle.center);
            var dx = closest.x - circle.center.x;
            var dy = closest.y - circle.center.y;
            if (FixedPointMath.Abs(dx) > circle.radius || FixedPointMath.Abs(dy) > circle.radius)
            {
                return false;
            }

            var sqrDistance = dx * dx + dy * dy;
            if (sqrDistance > circle.radius * circle.radius)
            {
                return false;
            }

            if (sqrDistance.RawValue > 0)
            {
                var distance = FixedPointMath.Sqrt(sqrDistance);
                collision.hit = true;
                collision.normal = new FixedPointVector2(dx / distance, dy / distance);
                collision.depth = circle.radius - distance;
                collision.point = closest;
                return true;
            }

            // 圆心位于盒内或盒边界上：沿最近边推出，同时保持 normal 方向与盒外连续（由 circle 指向 box）。
            var left = circle.center.x - box.min.x;
            var right = box.max.x - circle.center.x;
            var bottom = circle.center.y - box.min.y;
            var top = box.max.y - circle.center.y;

            var minDistance = left;
            var normal = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
            var contactPoint = new FixedPointVector2(box.min.x, circle.center.y);

            if (right < minDistance)
            {
                minDistance = right;
                normal = new FixedPointVector2(-FixedPoint64.One, FixedPoint64.Zero);
                contactPoint = new FixedPointVector2(box.max.x, circle.center.y);
            }

            if (bottom < minDistance)
            {
                minDistance = bottom;
                normal = new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One);
                contactPoint = new FixedPointVector2(circle.center.x, box.min.y);
            }

            if (top < minDistance)
            {
                minDistance = top;
                normal = new FixedPointVector2(FixedPoint64.Zero, -FixedPoint64.One);
                contactPoint = new FixedPointVector2(circle.center.x, box.max.y);
            }

            collision.hit = true;
            collision.normal = normal;
            collision.depth = circle.radius + minDistance;
            collision.point = contactPoint;
            return true;
        }

        /// <summary>检测圆与有向矩形是否重叠（相切视为重叠，零三角函数，normal 由 circle 指向 obb）。</summary>
        public static bool CircleAndOBB(
            FixedPointCircle2D circle,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            var localCenter = obb.WorldToLocal(circle.center);
            var localBox = FixedPointAABB2D.FromCenter(s_zero, obb.halfSize);
            if (!CircleAndAABB(new FixedPointCircle2D(localCenter, circle.radius), localBox, out var localCollision))
            {
                collision = default;
                return false;
            }

            var ax = obb.axisX;
            collision = localCollision;
            collision.normal = new FixedPointVector2(
                ax.x * localCollision.normal.x - ax.y * localCollision.normal.y,
                ax.y * localCollision.normal.x + ax.x * localCollision.normal.y);
            collision.point = obb.LocalToWorld(localCollision.point);
            return true;
        }

        /// <summary>检测两个轴对齐包围盒是否重叠并输出最小分离向量（相切视为重叠，normal 由 a 指向 b）。</summary>
        public static bool AABBAndAABB(
            FixedPointAABB2D a,
            FixedPointAABB2D b,
            out FixedPointCollision2D collision)
        {
            collision = default;
            var overlapMinX = FixedPointMath.Max(a.min.x, b.min.x);
            var overlapMaxX = FixedPointMath.Min(a.max.x, b.max.x);
            var overlapX = overlapMaxX - overlapMinX;
            if (overlapX.RawValue < 0)
            {
                return false;
            }

            var overlapMinY = FixedPointMath.Max(a.min.y, b.min.y);
            var overlapMaxY = FixedPointMath.Min(a.max.y, b.max.y);
            var overlapY = overlapMaxY - overlapMinY;
            if (overlapY.RawValue < 0)
            {
                return false;
            }

            var aCenterX = (a.min.x + a.max.x) * FixedPoint64.Half;
            var bCenterX = (b.min.x + b.max.x) * FixedPoint64.Half;
            var aCenterY = (a.min.y + a.max.y) * FixedPoint64.Half;
            var bCenterY = (b.min.y + b.max.y) * FixedPoint64.Half;

            collision.hit = true;
            if (overlapX <= overlapY)
            {
                collision.depth = overlapX;
                collision.normal = bCenterX < aCenterX
                    ? new FixedPointVector2(-FixedPoint64.One, FixedPoint64.Zero)
                    : new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
            }
            else
            {
                collision.depth = overlapY;
                collision.normal = bCenterY < aCenterY
                    ? new FixedPointVector2(FixedPoint64.Zero, -FixedPoint64.One)
                    : new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One);
            }

            collision.point = new FixedPointVector2(
                (overlapMinX + overlapMaxX) * FixedPoint64.Half,
                (overlapMinY + overlapMaxY) * FixedPoint64.Half);
            return true;
        }

        /// <summary>检测轴对齐包围盒与有向矩形是否重叠（相切视为重叠，零分配、零三角函数，normal 由 box 指向 obb）。</summary>
        public static bool AABBAndOBB(
            FixedPointAABB2D box,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            return OBBAndOBB(FixedPointOBB2D.FromAABB(box), obb, out collision);
        }

        /// <summary>
        /// 使用优化 2D 分离轴定理检测两个有向矩形是否重叠（相切视为重叠，零堆分配、零三角函数）。
        /// 接触点通过 2D 参考边/入射边裁剪精确求得，normal 由 a 指向 b。
        /// </summary>
        public static bool OBBAndOBB(
            FixedPointOBB2D a,
            FixedPointOBB2D b,
            out FixedPointCollision2D collision)
        {
            collision = default;
            var dx = b.center.x - a.center.x;
            var dy = b.center.y - a.center.y;

            var aX = a.axisX;
            var aY = new FixedPointVector2(-aX.y, aX.x);
            var bX = b.axisX;
            var bY = new FixedPointVector2(-bX.y, bX.x);

            var absC = FixedPointMath.Abs(aX.x * bX.x + aX.y * bX.y);
            var absS = FixedPointMath.Abs(-aX.x * bX.y + aX.y * bX.x);

            // 轴 0：a.axisX
            var dist0 = dx * aX.x + dy * aX.y;
            var overlap0 = a.halfSize.x + b.halfSize.x * absC + b.halfSize.y * absS - FixedPointMath.Abs(dist0);
            if (overlap0.RawValue < 0)
            {
                return false;
            }

            var minOverlap = overlap0;
            var bestAxisIndex = 0;
            var bestDist = dist0;

            // 轴 1：a.axisY
            var dist1 = dx * aY.x + dy * aY.y;
            var overlap1 = a.halfSize.y + b.halfSize.x * absS + b.halfSize.y * absC - FixedPointMath.Abs(dist1);
            if (overlap1.RawValue < 0)
            {
                return false;
            }

            if (overlap1 < minOverlap)
            {
                minOverlap = overlap1;
                bestAxisIndex = 1;
                bestDist = dist1;
            }

            // 轴 2：b.axisX
            var dist2 = dx * bX.x + dy * bX.y;
            var overlap2 = b.halfSize.x + a.halfSize.x * absC + a.halfSize.y * absS - FixedPointMath.Abs(dist2);
            if (overlap2.RawValue < 0)
            {
                return false;
            }

            if (overlap2 < minOverlap)
            {
                minOverlap = overlap2;
                bestAxisIndex = 2;
                bestDist = dist2;
            }

            // 轴 3：b.axisY
            var dist3 = dx * bY.x + dy * bY.y;
            var overlap3 = b.halfSize.y + a.halfSize.x * absS + a.halfSize.y * absC - FixedPointMath.Abs(dist3);
            if (overlap3.RawValue < 0)
            {
                return false;
            }

            if (overlap3 < minOverlap)
            {
                minOverlap = overlap3;
                bestAxisIndex = 3;
                bestDist = dist3;
            }

            FixedPointVector2 bestAxis;
            if (bestAxisIndex == 0)
            {
                bestAxis = aX;
            }
            else if (bestAxisIndex == 1)
            {
                bestAxis = aY;
            }
            else if (bestAxisIndex == 2)
            {
                bestAxis = bX;
            }
            else
            {
                bestAxis = bY;
            }

            var normal = bestDist.RawValue < 0 ? -bestAxis : bestAxis;

            // 使用 2D 边裁剪计算精确接触点
            FixedPointVector2 contactPoint;
            if (bestAxisIndex <= 1)
            {
                contactPoint = ComputeOBBContactPoint(
                    a.center, aX, aY, a.halfSize,
                    b.center, bX, bY, b.halfSize,
                    normal, bestAxisIndex == 0);
            }
            else
            {
                contactPoint = ComputeOBBContactPoint(
                    b.center, bX, bY, b.halfSize,
                    a.center, aX, aY, a.halfSize,
                    -normal, bestAxisIndex == 2);
            }

            collision.hit = true;
            collision.normal = normal;
            collision.depth = minOverlap;
            collision.point = contactPoint;
            return true;
        }

        /// <summary>检测胶囊体与圆是否重叠（相切视为重叠，normal 由 capsule 指向 circle）。</summary>
        public static bool CapsuleAndCircle(
            FixedPointCapsule2D capsule,
            FixedPointCircle2D circle,
            out FixedPointCollision2D collision)
        {
            var closest = ClosestPointOnSegment(capsule.start, capsule.end, circle.center);
            return CircleAndCircle(new FixedPointCircle2D(closest, capsule.radius), circle, out collision);
        }

        /// <summary>检测两个胶囊体是否重叠（相切视为重叠，normal 由 a 指向 b）。</summary>
        public static bool CapsuleAndCapsule(
            FixedPointCapsule2D a,
            FixedPointCapsule2D b,
            out FixedPointCollision2D collision)
        {
            ClosestPointsBetweenSegments(a.start, a.end, b.start, b.end, out var pA, out var pB);
            return CircleAndCircle(
                new FixedPointCircle2D(pA, a.radius),
                new FixedPointCircle2D(pB, b.radius),
                out collision);
        }

        /// <summary>检测胶囊体与轴对齐包围盒是否重叠并求解接触信息（normal 由 capsule 指向 box）。</summary>
        public static bool CapsuleAndAABB(
            FixedPointCapsule2D capsule,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (capsule.radius.RawValue < 0 || !capsule.bounds.Overlaps(box))
            {
                return false;
            }

            // 退化为圆：直接走圆-AABB 求解
            if (capsule.start.x.RawValue == capsule.end.x.RawValue &&
                capsule.start.y.RawValue == capsule.end.y.RawValue)
            {
                return CircleAndAABB(new FixedPointCircle2D(capsule.start, capsule.radius), box, out collision);
            }

            // 竖直轴对齐胶囊 O(1) 快速路径（横版 2D 角色最常见形态，零线段遍历）
            if (capsule.start.x.RawValue == capsule.end.x.RawValue)
            {
                var sx = capsule.start.x;
                var minY = capsule.start.y <= capsule.end.y ? capsule.start.y : capsule.end.y;
                var maxY = capsule.start.y <= capsule.end.y ? capsule.end.y : capsule.start.y;

                if (maxY < box.min.y)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(sx, maxY), capsule.radius), box, out collision);
                }

                if (minY > box.max.y)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(sx, minY), capsule.radius), box, out collision);
                }

                var ovMin = minY >= box.min.y ? minY : box.min.y;
                var ovMax = maxY <= box.max.y ? maxY : box.max.y;
                var midY = (ovMin + ovMax) * FixedPoint64.Half;

                if (sx < box.min.x || sx > box.max.x)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(sx, midY), capsule.radius), box, out collision);
                }

                // 脊线已穿入盒内：取两端与重叠中点中穿透最深的接触
                return PickDeepestCapsuleContact(
                    new FixedPointVector2(sx, minY),
                    new FixedPointVector2(sx, maxY),
                    new FixedPointVector2(sx, midY),
                    capsule.radius,
                    box,
                    out collision);
            }

            // 水平轴对齐胶囊 O(1) 快速路径
            if (capsule.start.y.RawValue == capsule.end.y.RawValue)
            {
                var sy = capsule.start.y;
                var minX = capsule.start.x <= capsule.end.x ? capsule.start.x : capsule.end.x;
                var maxX = capsule.start.x <= capsule.end.x ? capsule.end.x : capsule.start.x;

                if (maxX < box.min.x)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(maxX, sy), capsule.radius), box, out collision);
                }

                if (minX > box.max.x)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(minX, sy), capsule.radius), box, out collision);
                }

                var ovMin = minX >= box.min.x ? minX : box.min.x;
                var ovMax = maxX <= box.max.x ? maxX : box.max.x;
                var midX = (ovMin + ovMax) * FixedPoint64.Half;

                if (sy < box.min.y || sy > box.max.y)
                {
                    return CircleAndAABB(new FixedPointCircle2D(new FixedPointVector2(midX, sy), capsule.radius), box, out collision);
                }

                return PickDeepestCapsuleContact(
                    new FixedPointVector2(minX, sy),
                    new FixedPointVector2(maxX, sy),
                    new FixedPointVector2(midX, sy),
                    capsule.radius,
                    box,
                    out collision);
            }

            // 斜向胶囊：若脊线段与 AABB 直接相交，取端点与最接近盒心点中穿透最深的接触
            if (SegmentAndAABB(new FixedPointSegment2D(capsule.start, capsule.end), box, out _))
            {
                var midPoint = ClosestPointOnSegment(capsule.start, capsule.end, box.center);
                if (PickDeepestCapsuleContact(capsule.start, capsule.end, midPoint, capsule.radius, box, out collision))
                {
                    return true;
                }
            }

            // 脊线段位于 AABB 外部：最近点必落在四条盒边之一
            var v00 = box.min;
            var v10 = new FixedPointVector2(box.max.x, box.min.y);
            var v11 = box.max;
            var v01 = new FixedPointVector2(box.min.x, box.max.y);

            var bestSegPoint = capsule.start;
            var bestDistSqr = FixedPoint64.MaxValue;

            EvaluateSegmentToEdge(capsule.start, capsule.end, v00, v10, ref bestSegPoint, ref bestDistSqr);
            EvaluateSegmentToEdge(capsule.start, capsule.end, v10, v11, ref bestSegPoint, ref bestDistSqr);
            EvaluateSegmentToEdge(capsule.start, capsule.end, v11, v01, ref bestSegPoint, ref bestDistSqr);
            EvaluateSegmentToEdge(capsule.start, capsule.end, v01, v00, ref bestSegPoint, ref bestDistSqr);

            return CircleAndAABB(new FixedPointCircle2D(bestSegPoint, capsule.radius), box, out collision);
        }

        private static bool PickDeepestCapsuleContact(
            FixedPointVector2 p0,
            FixedPointVector2 p1,
            FixedPointVector2 pMid,
            FixedPoint64 radius,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            var found = false;
            var best = default(FixedPointCollision2D);

            if (CircleAndAABB(new FixedPointCircle2D(p0, radius), box, out var c0))
            {
                best = c0;
                found = true;
            }

            if (CircleAndAABB(new FixedPointCircle2D(p1, radius), box, out var c1) &&
                (!found || c1.depth > best.depth))
            {
                best = c1;
                found = true;
            }

            if (CircleAndAABB(new FixedPointCircle2D(pMid, radius), box, out var cMid) &&
                (!found || cMid.depth > best.depth))
            {
                best = cMid;
                found = true;
            }

            collision = best;
            return found;
        }

        /// <summary>检测胶囊体与有向矩形是否重叠并求解接触信息（normal 由 capsule 指向 obb）。</summary>
        public static bool CapsuleAndOBB(
            FixedPointCapsule2D capsule,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            if (capsule.radius.RawValue < 0 || !capsule.bounds.Overlaps(obb.ToAABB()))
            {
                collision = default;
                return false;
            }

            var localStart = obb.WorldToLocal(capsule.start);
            var localEnd = obb.WorldToLocal(capsule.end);
            var localBox = FixedPointAABB2D.FromCenter(s_zero, obb.halfSize);
            if (!CapsuleAndAABB(new FixedPointCapsule2D(localStart, localEnd, capsule.radius), localBox, out var localCollision))
            {
                collision = default;
                return false;
            }

            var ax = obb.axisX;
            collision = localCollision;
            collision.normal = new FixedPointVector2(
                ax.x * localCollision.normal.x - ax.y * localCollision.normal.y,
                ax.y * localCollision.normal.x + ax.x * localCollision.normal.y);
            collision.point = obb.LocalToWorld(localCollision.point);
            return true;
        }

        #endregion

        #region 射线与线段相交检测（direction 须为单位向量，normal 为表面外法线）

        /// <summary>
        /// 射线与圆相交检测。
        /// 约定：<paramref name="direction"/> 须为单位向量且 <paramref name="length"/> &gt;= 0；
        /// 命中时 <see cref="FixedPointCollision2D.normal"/> 为圆表面外法线（起点在圆内时为 <c>-direction</c>）。
        /// </summary>
        public static bool RayAndCircle(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointCircle2D circle,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (length.RawValue < 0 || circle.radius.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            // AABB 快速剔除：同时防止远距离射线产生 m.sqrMagnitude 平方溢出。
            var endX = origin.x + direction.x * length;
            var endY = origin.y + direction.y * length;
            var rayMinX = FixedPointMath.Min(origin.x, endX);
            var rayMaxX = FixedPointMath.Max(origin.x, endX);
            var rayMinY = FixedPointMath.Min(origin.y, endY);
            var rayMaxY = FixedPointMath.Max(origin.y, endY);
            if (rayMaxX < circle.center.x - circle.radius || rayMinX > circle.center.x + circle.radius ||
                rayMaxY < circle.center.y - circle.radius || rayMinY > circle.center.y + circle.radius)
            {
                return false;
            }

            // 使用几何投影法（而非 b^2 - c 二次展开），只对半径量级的垂距做平方，
            // 彻底消除远距离射线（>32768 单位）时的 Q31.32 平方溢出与大数相消误差。
            var ux = circle.center.x - origin.x;
            var uy = circle.center.y - origin.y;

            // 先检查起点是否已在圆内（轴向预剔除，无溢出）
            if (FixedPointMath.Abs(ux) <= circle.radius && FixedPointMath.Abs(uy) <= circle.radius &&
                ux * ux + uy * uy <= circle.radius * circle.radius)
            {
                collision.hit = true;
                collision.t = FixedPoint64.Zero;
                collision.point = origin;
                collision.normal = -direction;
                return true;
            }

            // 起点在圆外：投影到射线方向
            var tClosest = ux * direction.x + uy * direction.y;
            if (tClosest.RawValue < 0 || tClosest > length + circle.radius)
            {
                return false;
            }

            var qx = origin.x + direction.x * tClosest - circle.center.x;
            var qy = origin.y + direction.y * tClosest - circle.center.y;
            if (FixedPointMath.Abs(qx) > circle.radius || FixedPointMath.Abs(qy) > circle.radius)
            {
                return false;
            }

            var perpSqr = qx * qx + qy * qy;
            var radiusSqr = circle.radius * circle.radius;
            if (perpSqr > radiusSqr)
            {
                return false;
            }

            var halfChord = FixedPointMath.Sqrt(radiusSqr - perpSqr);
            var t = tClosest - halfChord;
            if (t.RawValue < 0)
            {
                t = FixedPoint64.Zero;
            }

            if (t > length)
            {
                return false;
            }

            var point = new FixedPointVector2(origin.x + direction.x * t, origin.y + direction.y * t);
            var nx = point.x - circle.center.x;
            var ny = point.y - circle.center.y;
            collision.hit = true;
            collision.t = t;
            collision.point = point;
            if (circle.radius.RawValue > 0)
            {
                collision.normal = new FixedPointVector2(nx / circle.radius, ny / circle.radius);
            }
            else
            {
                collision.normal = -direction;
            }

            return true;
        }

        /// <summary>
        /// 射线与轴对齐包围盒相交检测（slab 算法）。
        /// 约定：<paramref name="direction"/> 须为单位向量且 <paramref name="length"/> &gt;= 0；
        /// 命中时 <see cref="FixedPointCollision2D.normal"/> 为盒表面外法线（起点在盒内时为 <c>-direction</c>）。
        /// </summary>
        public static bool RayAndAABB(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (length.RawValue < 0 || (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            var tMin = FixedPoint64.Zero;
            var tMax = length;
            var normal = s_zero;
            var hasNormal = false;

            if (!Slab(origin.x, direction.x, box.min.x, box.max.x,
                    new FixedPointVector2(-FixedPoint64.One, FixedPoint64.Zero),
                    new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero),
                    ref tMin, ref tMax, ref normal, ref hasNormal))
            {
                return false;
            }

            if (!Slab(origin.y, direction.y, box.min.y, box.max.y,
                    new FixedPointVector2(FixedPoint64.Zero, -FixedPoint64.One),
                    new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One),
                    ref tMin, ref tMax, ref normal, ref hasNormal))
            {
                return false;
            }

            if (tMin.RawValue < 0 || tMin > length)
            {
                return false;
            }

            collision.hit = true;
            collision.t = tMin;
            collision.point = new FixedPointVector2(origin.x + direction.x * tMin, origin.y + direction.y * tMin);
            collision.normal = hasNormal ? normal : -direction;
            return true;
        }

        /// <summary>
        /// 射线与有向矩形相交检测（零三角函数）。
        /// 约定：<paramref name="direction"/> 须为单位向量且 <paramref name="length"/> &gt;= 0。
        /// </summary>
        public static bool RayAndOBB(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            if (length.RawValue < 0 || (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                collision = default;
                return false;
            }

            var ax = obb.axisX;
            var localOrigin = obb.WorldToLocal(origin);
            var localDirection = new FixedPointVector2(
                direction.x * ax.x + direction.y * ax.y,
                -direction.x * ax.y + direction.y * ax.x);
            var localBox = FixedPointAABB2D.FromCenter(s_zero, obb.halfSize);
            if (!RayAndAABB(localOrigin, localDirection, length, localBox, out var localCollision))
            {
                collision = default;
                return false;
            }

            collision = localCollision;
            collision.normal = new FixedPointVector2(
                ax.x * localCollision.normal.x - ax.y * localCollision.normal.y,
                ax.y * localCollision.normal.x + ax.x * localCollision.normal.y);
            collision.point = obb.LocalToWorld(localCollision.point);
            return true;
        }

        /// <summary>线段与圆相交检测（零长度线段自动退化为点包含检测）。</summary>
        public static bool SegmentAndCircle(
            FixedPointSegment2D segment,
            FixedPointCircle2D circle,
            out FixedPointCollision2D collision)
        {
            var direction = SafeNormalize(segment.end - segment.start, out var length);
            if (length.RawValue == 0)
            {
                collision = default;
                if (!circle.Contains(segment.start))
                {
                    return false;
                }

                collision.hit = true;
                collision.point = segment.start;
                var n = SafeNormalize(segment.start - circle.center, out var nLen);
                collision.normal = nLen.RawValue > 0 ? n : new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
                return true;
            }

            return RayAndCircle(segment.start, direction, length, circle, out collision);
        }

        /// <summary>线段与轴对齐包围盒相交检测（零长度线段自动退化为点包含检测）。</summary>
        public static bool SegmentAndAABB(
            FixedPointSegment2D segment,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            var direction = SafeNormalize(segment.end - segment.start, out var length);
            if (length.RawValue == 0)
            {
                collision = default;
                if (!box.Contains(segment.start))
                {
                    return false;
                }

                collision.hit = true;
                collision.point = segment.start;
                collision.normal = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
                return true;
            }

            return RayAndAABB(segment.start, direction, length, box, out collision);
        }

        /// <summary>线段与有向矩形相交检测（零长度线段自动退化为点包含检测）。</summary>
        public static bool SegmentAndOBB(
            FixedPointSegment2D segment,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            var direction = SafeNormalize(segment.end - segment.start, out var length);
            if (length.RawValue == 0)
            {
                collision = default;
                if (!obb.Contains(segment.start))
                {
                    return false;
                }

                collision.hit = true;
                collision.point = segment.start;
                collision.normal = obb.axisX;
                return true;
            }

            return RayAndOBB(segment.start, direction, length, obb, out collision);
        }

        #endregion

        #region 精确圆形扫掠（CCD，Minkowski 和解析求解）

        /// <summary>
        /// 圆形扫掠与圆相交检测（精确解析解）。
        /// 命中时 <see cref="FixedPointCollision2D.t"/> 为圆心行进距离，
        /// <see cref="FixedPointCollision2D.normal"/> 为目标表面外法线，
        /// <see cref="FixedPointCollision2D.point"/> 为两圆表面接触点。
        /// </summary>
        public static bool SweepCircleAndCircle(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointCircle2D target,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (radius.RawValue < 0 || target.radius.RawValue < 0 || length.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            // 若起始位置已重叠，返回 t = 0 与真实分离表面法线/接触点
            if (CircleAndCircle(new FixedPointCircle2D(origin, radius), target, out var initialOverlap))
            {
                collision.hit = true;
                collision.t = FixedPoint64.Zero;
                collision.normal = -initialOverlap.normal;
                collision.point = initialOverlap.point;
                return true;
            }

            var expanded = new FixedPointCircle2D(target.center, target.radius + radius);
            if (!RayAndCircle(origin, direction, length, expanded, out collision))
            {
                return false;
            }

            // 将圆心停驻点换算为两圆真实表面接触点
            collision.point = target.center + collision.normal * target.radius;
            return true;
        }

        /// <summary>
        /// 圆形扫掠与轴对齐包围盒相交检测（精确圆角矩形 Minkowski 和，无角部空气墙）。
        /// 命中时 <see cref="FixedPointCollision2D.t"/> 为圆心行进距离，
        /// <see cref="FixedPointCollision2D.normal"/> 为表面外法线（角部为平滑径向法线），
        /// <see cref="FixedPointCollision2D.point"/> 为盒表面接触点。
        /// </summary>
        public static bool SweepCircleAndAABB(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointAABB2D box,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (radius.RawValue < 0 || length.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            // 1. 起始位置已与包围盒重叠
            if (CircleAndAABB(new FixedPointCircle2D(origin, radius), box, out var initialOverlap))
            {
                collision.hit = true;
                collision.t = FixedPoint64.Zero;
                collision.normal = -initialOverlap.normal;
                collision.point = initialOverlap.point;
                return true;
            }

            // 2. 用膨胀包围盒做快速剔除与平直边命中检测
            var expanded = box;
            expanded.Expand(radius);
            if (!RayAndAABB(origin, direction, length, expanded, out var boxHit))
            {
                return false;
            }

            var hitCenter = boxHit.point;

            // 3. 判断圆心落点是否位于四个角部 Voronoi 区
            var outLeft = hitCenter.x < box.min.x;
            var outRight = hitCenter.x > box.max.x;
            var outBottom = hitCenter.y < box.min.y;
            var outTop = hitCenter.y > box.max.y;

            if ((outLeft || outRight) && (outBottom || outTop))
            {
                // 角部 Voronoi 区的内边界完全位于该角点圆内，因此只需对该单个角点圆执行精确射线检测。
                var corner = new FixedPointVector2(
                    outLeft ? box.min.x : box.max.x,
                    outBottom ? box.min.y : box.max.y);
                if (!RayAndCircle(origin, direction, length, new FixedPointCircle2D(corner, radius), out var cornerHit))
                {
                    return false;
                }

                collision.hit = true;
                collision.t = cornerHit.t;
                collision.normal = cornerHit.normal;
                collision.point = corner;
                return true;
            }

            // 命中平直边：圆心停驻点减去法线*半径即为真实表面接触点
            collision.hit = true;
            collision.t = boxHit.t;
            collision.normal = boxHit.normal;
            collision.point = new FixedPointVector2(
                hitCenter.x - boxHit.normal.x * radius,
                hitCenter.y - boxHit.normal.y * radius);
            return true;
        }

        /// <summary>
        /// 圆形扫掠与有向矩形相交检测（精确圆角 OBB Minkowski 和，零三角函数）。
        /// </summary>
        public static bool SweepCircleAndOBB(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointOBB2D obb,
            out FixedPointCollision2D collision)
        {
            if (radius.RawValue < 0 || length.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                collision = default;
                return false;
            }

            var ax = obb.axisX;
            var localOrigin = obb.WorldToLocal(origin);
            var localDirection = new FixedPointVector2(
                direction.x * ax.x + direction.y * ax.y,
                -direction.x * ax.y + direction.y * ax.x);
            var localBox = FixedPointAABB2D.FromCenter(s_zero, obb.halfSize);
            if (!SweepCircleAndAABB(localOrigin, radius, localDirection, length, localBox, out var localCollision))
            {
                collision = default;
                return false;
            }

            collision = localCollision;
            collision.normal = new FixedPointVector2(
                ax.x * localCollision.normal.x - ax.y * localCollision.normal.y,
                ax.y * localCollision.normal.x + ax.x * localCollision.normal.y);
            collision.point = obb.LocalToWorld(localCollision.point);
            return true;
        }

        /// <summary>
        /// 射线与 2D 胶囊体相交检测。
        /// 约定：<paramref name="direction"/> 须为单位向量且 <paramref name="length"/> &gt;= 0；
        /// 命中时 <see cref="FixedPointCollision2D.normal"/> 为胶囊表面外法线（起点在胶囊内时为 <c>-direction</c>）。
        /// </summary>
        public static bool RayAndCapsule(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointCapsule2D capsule,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (length.RawValue < 0 || capsule.radius.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            var spine = capsule.end - capsule.start;
            var axisX = SafeNormalize(spine, out var segLen);
            if (segLen.RawValue <= 0)
            {
                return RayAndCircle(origin, direction, length, new FixedPointCircle2D(capsule.start, capsule.radius), out collision);
            }

            // 起点在胶囊内部直接命中
            var closestToOrigin = ClosestPointOnSegment(capsule.start, capsule.end, origin);
            var odx = origin.x - closestToOrigin.x;
            var ody = origin.y - closestToOrigin.y;
            if (FixedPointMath.Abs(odx) <= capsule.radius && FixedPointMath.Abs(ody) <= capsule.radius &&
                odx * odx + ody * ody <= capsule.radius * capsule.radius)
            {
                collision.hit = true;
                collision.t = FixedPoint64.Zero;
                collision.point = origin;
                collision.normal = -direction;
                return true;
            }

            var center = (capsule.start + capsule.end) * FixedPoint64.Half;
            var halfLen = segLen * FixedPoint64.Half;

            // 转换到以胶囊中点为原点、脊线为 +X 轴的局部空间
            var relX = origin.x - center.x;
            var relY = origin.y - center.y;
            var localOrigin = new FixedPointVector2(
                relX * axisX.x + relY * axisX.y,
                -relX * axisX.y + relY * axisX.x);
            var localDir = new FixedPointVector2(
                direction.x * axisX.x + direction.y * axisX.y,
                -direction.x * axisX.y + direction.y * axisX.x);

            var hasHit = false;
            var bestT = length;
            var bestLocalPoint = s_zero;
            var bestLocalNormal = s_zero;

            // 1. 两条平行直边（y = ±radius, x ∈ [-halfLen, +halfLen]）
            if (localDir.y.RawValue != 0)
            {
                var sideY = localDir.y.RawValue < 0 ? capsule.radius : -capsule.radius;
                var tSide = (sideY - localOrigin.y) / localDir.y;
                if (tSide.RawValue >= 0 && tSide <= bestT)
                {
                    var hitX = localOrigin.x + localDir.x * tSide;
                    if (hitX >= -halfLen && hitX <= halfLen)
                    {
                        hasHit = true;
                        bestT = tSide;
                        bestLocalPoint = new FixedPointVector2(hitX, sideY);
                        bestLocalNormal = new FixedPointVector2(
                            FixedPoint64.Zero,
                            sideY.RawValue >= 0 ? FixedPoint64.One : -FixedPoint64.One);
                    }
                }
            }

            // 2. 左右两个端帽圆
            var leftCenter = new FixedPointVector2(-halfLen, FixedPoint64.Zero);
            if (RayAndCircle(localOrigin, localDir, bestT, new FixedPointCircle2D(leftCenter, capsule.radius), out var leftHit) &&
                (!hasHit || leftHit.t < bestT))
            {
                hasHit = true;
                bestT = leftHit.t;
                bestLocalPoint = leftHit.point;
                bestLocalNormal = leftHit.normal;
            }

            var rightCenter = new FixedPointVector2(halfLen, FixedPoint64.Zero);
            if (RayAndCircle(localOrigin, localDir, bestT, new FixedPointCircle2D(rightCenter, capsule.radius), out var rightHit) &&
                (!hasHit || rightHit.t < bestT))
            {
                hasHit = true;
                bestT = rightHit.t;
                bestLocalPoint = rightHit.point;
                bestLocalNormal = rightHit.normal;
            }

            if (!hasHit)
            {
                return false;
            }

            collision.hit = true;
            collision.t = bestT;
            collision.normal = new FixedPointVector2(
                axisX.x * bestLocalNormal.x - axisX.y * bestLocalNormal.y,
                axisX.y * bestLocalNormal.x + axisX.x * bestLocalNormal.y);
            collision.point = new FixedPointVector2(
                center.x + axisX.x * bestLocalPoint.x - axisX.y * bestLocalPoint.y,
                center.y + axisX.y * bestLocalPoint.x + axisX.x * bestLocalPoint.y);
            return true;
        }

        /// <summary>线段与 2D 胶囊体相交检测。</summary>
        public static bool SegmentAndCapsule(
            FixedPointSegment2D segment,
            FixedPointCapsule2D capsule,
            out FixedPointCollision2D collision)
        {
            var dir = SafeNormalize(segment.end - segment.start, out var length);
            if (length.RawValue == 0)
            {
                var closest = ClosestPointOnSegment(capsule.start, capsule.end, segment.start);
                var dx = segment.start.x - closest.x;
                var dy = segment.start.y - closest.y;
                if (FixedPointMath.Abs(dx) <= capsule.radius && FixedPointMath.Abs(dy) <= capsule.radius &&
                    dx * dx + dy * dy <= capsule.radius * capsule.radius)
                {
                    collision = new FixedPointCollision2D
                    {
                        hit = true,
                        point = segment.start,
                        normal = SafeNormalize(segment.start - closest, out _),
                        t = FixedPoint64.Zero
                    };
                    return true;
                }

                collision = default;
                return false;
            }

            return RayAndCapsule(segment.start, dir, length, capsule, out collision);
        }

        /// <summary>
        /// 圆形扫掠与 2D 胶囊体相交检测（精确 Minkowski 和，等价于射线命中膨胀半径后的胶囊）。
        /// </summary>
        public static bool SweepCircleAndCapsule(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            FixedPointCapsule2D capsule,
            out FixedPointCollision2D collision)
        {
            collision = default;
            if (radius.RawValue < 0 || capsule.radius.RawValue < 0 || length.RawValue < 0 ||
                (direction.x.RawValue == 0 && direction.y.RawValue == 0))
            {
                return false;
            }

            var expanded = new FixedPointCapsule2D(capsule.start, capsule.end, capsule.radius + radius);
            if (!RayAndCapsule(origin, direction, length, expanded, out var hit))
            {
                return false;
            }

            collision.hit = true;
            collision.t = hit.t;
            collision.normal = hit.normal;
            collision.point = hit.point - hit.normal * radius;
            return true;
        }

        #endregion

        #region 内部几何辅助

        private static void EvaluateSegmentToEdge(
            FixedPointVector2 segStart,
            FixedPointVector2 segEnd,
            FixedPointVector2 edgeStart,
            FixedPointVector2 edgeEnd,
            ref FixedPointVector2 bestSegPoint,
            ref FixedPoint64 bestDistSqr)
        {
            ClosestPointsBetweenSegments(segStart, segEnd, edgeStart, edgeEnd, out var pSeg, out var pEdge);
            var dx = pEdge.x - pSeg.x;
            var dy = pEdge.y - pSeg.y;
            var distSqr = dx * dx + dy * dy;
            if (distSqr < bestDistSqr)
            {
                bestDistSqr = distSqr;
                bestSegPoint = pSeg;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsVectorInSectorCone(
            FixedPoint64 dx,
            FixedPoint64 dy,
            FixedPointVector2 direction,
            FixedPoint64 cosHalfAngle)
        {
            var sqrDist = dx * dx + dy * dy;
            if (sqrDist.RawValue <= 0)
            {
                return true;
            }

            var dot = dx * direction.x + dy * direction.y;
            if (cosHalfAngle.RawValue >= 0)
            {
                return dot.RawValue >= 0 && dot * dot >= cosHalfAngle * cosHalfAngle * sqrDist;
            }

            return dot.RawValue >= 0 || dot * dot <= cosHalfAngle * cosHalfAngle * sqrDist;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool PointToSegmentWithinRadius(
            FixedPointVector2 segStart,
            FixedPointVector2 segEnd,
            FixedPointVector2 point,
            FixedPoint64 radius)
        {
            var closest = ClosestPointOnSegment(segStart, segEnd, point);
            var dx = point.x - closest.x;
            var dy = point.y - closest.y;
            if (FixedPointMath.Abs(dx) > radius || FixedPointMath.Abs(dy) > radius)
            {
                return false;
            }

            return dx * dx + dy * dy <= radius * radius;
        }

        private static FixedPointVector2 ComputeOBBContactPoint(
            FixedPointVector2 refCenter,
            FixedPointVector2 refAxisX,
            FixedPointVector2 refAxisY,
            FixedPointVector2 refHalfSize,
            FixedPointVector2 incCenter,
            FixedPointVector2 incAxisX,
            FixedPointVector2 incAxisY,
            FixedPointVector2 incHalfSize,
            FixedPointVector2 refNormal,
            bool refIsXAxis)
        {
            var refExtent = refIsXAxis ? refHalfSize.x : refHalfSize.y;
            var refSideExtent = refIsXAxis ? refHalfSize.y : refHalfSize.x;
            var refSide = new FixedPointVector2(-refNormal.y, refNormal.x);
            var refFaceCenter = refCenter + refNormal * refExtent;

            // 选择入射矩形中法线与 refNormal 最反向的一条边作为入射边
            var dotX = incAxisX.x * refNormal.x + incAxisX.y * refNormal.y;
            var dotY = incAxisY.x * refNormal.x + incAxisY.y * refNormal.y;

            FixedPointVector2 incFaceCenter;
            FixedPointVector2 incEdgeHalf;
            if (FixedPointMath.Abs(dotX) >= FixedPointMath.Abs(dotY))
            {
                var incFaceNormal = dotX.RawValue > 0 ? -incAxisX : incAxisX;
                incFaceCenter = incCenter + incFaceNormal * incHalfSize.x;
                incEdgeHalf = incAxisY * incHalfSize.y;
            }
            else
            {
                var incFaceNormal = dotY.RawValue > 0 ? -incAxisY : incAxisY;
                incFaceCenter = incCenter + incFaceNormal * incHalfSize.y;
                incEdgeHalf = incAxisX * incHalfSize.x;
            }

            var v0 = incFaceCenter - incEdgeHalf;
            var v1 = incFaceCenter + incEdgeHalf;

            var sideCenter = refCenter.x * refSide.x + refCenter.y * refSide.y;
            if (!ClipSegmentAgainstPlane(ref v0, ref v1, refSide, sideCenter + refSideExtent))
            {
                return incFaceCenter;
            }

            if (!ClipSegmentAgainstPlane(ref v0, ref v1, -refSide, -sideCenter + refSideExtent))
            {
                return incFaceCenter;
            }

            var refFaceOffset = refFaceCenter.x * refNormal.x + refFaceCenter.y * refNormal.y;
            var pen0 = refFaceOffset - (v0.x * refNormal.x + v0.y * refNormal.y);
            var pen1 = refFaceOffset - (v1.x * refNormal.x + v1.y * refNormal.y);

            if (pen0.RawValue >= 0 && pen1.RawValue >= 0)
            {
                return (v0 + v1) * FixedPoint64.Half;
            }

            if (pen0.RawValue >= 0)
            {
                return v0;
            }

            if (pen1.RawValue >= 0)
            {
                return v1;
            }

            return pen0 >= pen1 ? v0 : v1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ClipSegmentAgainstPlane(
            ref FixedPointVector2 v0,
            ref FixedPointVector2 v1,
            FixedPointVector2 planeNormal,
            FixedPoint64 planeOffset)
        {
            var d0 = (v0.x * planeNormal.x + v0.y * planeNormal.y) - planeOffset;
            var d1 = (v1.x * planeNormal.x + v1.y * planeNormal.y) - planeOffset;

            if (d0.RawValue > 0 && d1.RawValue > 0)
            {
                return false;
            }

            if (d0.RawValue > 0)
            {
                var denom = d0 - d1;
                if (denom.RawValue > 0)
                {
                    var alpha = d0 / denom;
                    v0 = new FixedPointVector2(v0.x + (v1.x - v0.x) * alpha, v0.y + (v1.y - v0.y) * alpha);
                }
            }
            else if (d1.RawValue > 0)
            {
                var denom = d1 - d0;
                if (denom.RawValue > 0)
                {
                    var alpha = d1 / denom;
                    v1 = new FixedPointVector2(v1.x + (v0.x - v1.x) * alpha, v1.y + (v0.y - v1.y) * alpha);
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Slab(
            FixedPoint64 origin,
            FixedPoint64 direction,
            FixedPoint64 min,
            FixedPoint64 max,
            FixedPointVector2 nearNormal,
            FixedPointVector2 farNormal,
            ref FixedPoint64 tMin,
            ref FixedPoint64 tMax,
            ref FixedPointVector2 normal,
            ref bool hasNormal)
        {
            // 仅严格零分量才视为与轴平行；FixedPoint64 除法内置符号饱和，极小非零方向不会产生 0.001 级偏移误差。
            if (direction.RawValue == 0)
            {
                return origin >= min && origin <= max;
            }

            var tNear = (min - origin) / direction;
            var tFar = (max - origin) / direction;
            var near = nearNormal;
            if (tNear > tFar)
            {
                var temp = tNear;
                tNear = tFar;
                tFar = temp;
                near = farNormal;
            }

            if (tNear > tMin)
            {
                tMin = tNear;
                normal = near;
                hasNormal = true;
            }

            if (tFar < tMax)
            {
                tMax = tFar;
            }

            return tMin <= tMax;
        }

        #endregion
    }
}
