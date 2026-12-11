using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>2D 圆形（映射到 XZ 平面时为 (x, z)）。</summary>
    public struct FixedPointCircle2D
    {
        /// <summary>圆心。</summary>
        public FixedPointVector2 center;

        /// <summary>半径，需为非负值。</summary>
        public FixedPoint64 radius;

        /// <summary>创建一个 2D 圆形。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointCircle2D(FixedPointVector2 center, FixedPoint64 radius)
        {
            this.center = center;
            this.radius = radius;
        }

        /// <summary>获取外接轴对齐包围盒。</summary>
        public FixedPointAABB2D bounds
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                var extent = new FixedPointVector2(radius, radius);
                return new FixedPointAABB2D(center - extent, center + extent);
            }
        }

        /// <summary>判断点是否位于圆内或圆周上（防 Q31.32 平方溢出）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(FixedPointVector2 point)
        {
            if (radius.RawValue < 0)
            {
                return false;
            }

            var dx = point.x - center.x;
            var dy = point.y - center.y;
            if (FixedPointMath.Abs(dx) > radius || FixedPointMath.Abs(dy) > radius)
            {
                return false;
            }

            return dx * dx + dy * dy <= radius * radius;
        }
    }

    /// <summary>2D 轴对齐包围盒。</summary>
    public struct FixedPointAABB2D
    {
        /// <summary>最小点。</summary>
        public FixedPointVector2 min;

        /// <summary>最大点。</summary>
        public FixedPointVector2 max;

        /// <summary>使用最小点和最大点创建包围盒。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointAABB2D(FixedPointVector2 min, FixedPointVector2 max)
        {
            this.min = min;
            this.max = max;
        }

        /// <summary>使用中心和半尺寸创建包围盒。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FixedPointAABB2D FromCenter(FixedPointVector2 center, FixedPointVector2 halfSize)
        {
            return new FixedPointAABB2D(center - halfSize, center + halfSize);
        }

        /// <summary>获取包围盒中心。</summary>
        public FixedPointVector2 center
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (min + max) * FixedPoint64.Half;
        }

        /// <summary>获取包围盒半尺寸。</summary>
        public FixedPointVector2 halfSize
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (max - min) * FixedPoint64.Half;
        }

        /// <summary>获取包围盒尺寸。</summary>
        public FixedPointVector2 size
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => max - min;
        }

        /// <summary>判断是否与另一个包围盒相交（接触视为相交）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Overlaps(FixedPointAABB2D other)
        {
            return min.x <= other.max.x && max.x >= other.min.x &&
                   min.y <= other.max.y && max.y >= other.min.y;
        }

        /// <summary>判断点是否位于包围盒内（含边界）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(FixedPointVector2 point)
        {
            return point.x >= min.x && point.x <= max.x && point.y >= min.y && point.y <= max.y;
        }

        /// <summary>获取包围盒上距离指定点最近的点。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 ClosestPoint(FixedPointVector2 point)
        {
            return new FixedPointVector2(
                FixedPointMath.Clamp(point.x, min.x, max.x),
                FixedPointMath.Clamp(point.y, min.y, max.y));
        }

        /// <summary>按指定距离向外扩张包围盒。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Expand(FixedPoint64 amount)
        {
            var extent = new FixedPointVector2(amount, amount);
            min -= extent;
            max += extent;
        }

        /// <summary>计算点到包围盒的平方距离；点在内部时为 0。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPoint64 SqrDistance(FixedPointVector2 point)
        {
            var closest = ClosestPoint(point);
            var dx = point.x - closest.x;
            var dy = point.y - closest.y;
            return dx * dx + dy * dy;
        }
    }

    /// <summary>
    /// 2D 有向矩形（OBB）。构造时缓存单位旋转轴，窄相检测零三角函数开销。
    /// 标准 2D 坐标系下正弧度为逆时针旋转：axisX = (cos, sin)，axisY = (-sin, cos)。
    /// 注意：映射到 Unity 左手系 XZ 平面 (x, z) 时，绕 +Y 轴顺时针为正，与 2D 数学逆时针角符号相反，转换时需统一手性。
    /// </summary>
    public struct FixedPointOBB2D
    {
        /// <summary>中心点。</summary>
        public FixedPointVector2 center;

        /// <summary>沿本地 X/Y 轴的半尺寸。</summary>
        public FixedPointVector2 halfSize;

        private FixedPoint64 m_angle;
        private FixedPointVector2 m_axisX;

        /// <summary>使用中心、半尺寸和旋转弧度创建 2D 有向矩形（仅计算一次 Sin/Cos）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointOBB2D(FixedPointVector2 center, FixedPointVector2 halfSize, FixedPoint64 angle)
        {
            this.center = center;
            this.halfSize = halfSize;
            m_angle = angle;
            if (angle.RawValue == 0)
            {
                m_axisX = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
            }
            else
            {
                m_axisX = new FixedPointVector2(FixedPointMath.Cos(angle), FixedPointMath.Sin(angle));
            }
        }

        /// <summary>使用预计算的单位本地 X 轴创建 2D 有向矩形（零三角函数开销）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointOBB2D(
            FixedPointVector2 center,
            FixedPointVector2 halfSize,
            FixedPointVector2 unitAxisX,
            FixedPoint64 angle = default)
        {
            this.center = center;
            this.halfSize = halfSize;
            m_angle = angle;
            m_axisX = unitAxisX;
        }

        /// <summary>从轴对齐包围盒构造零旋转 OBB（零三角函数开销）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FixedPointOBB2D FromAABB(FixedPointAABB2D aabb)
        {
            return new FixedPointOBB2D(
                aabb.center,
                aabb.halfSize,
                new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero),
                FixedPoint64.Zero);
        }

        /// <summary>旋转弧度（只读；如需修改请调用 <see cref="SetAngle"/> 以同步更新缓存轴）。</summary>
        public FixedPoint64 angle => m_angle;

        /// <summary>本地 X 轴（缓存的单位向量）。</summary>
        public FixedPointVector2 axisX => m_axisX;

        /// <summary>本地 Y 轴（由缓存的 <see cref="axisX"/> 正交推导，零三角函数开销）。</summary>
        public FixedPointVector2 axisY
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => new FixedPointVector2(-m_axisX.y, m_axisX.x);
        }

        /// <summary>更新旋转弧度并刷新缓存轴向量。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetAngle(FixedPoint64 radians)
        {
            m_angle = radians;
            if (radians.RawValue == 0)
            {
                m_axisX = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
            }
            else
            {
                m_axisX = new FixedPointVector2(FixedPointMath.Cos(radians), FixedPointMath.Sin(radians));
            }
        }

        /// <summary>把本地坐标转换为世界坐标。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 LocalToWorld(FixedPointVector2 local)
        {
            return new FixedPointVector2(
                center.x + m_axisX.x * local.x - m_axisX.y * local.y,
                center.y + m_axisX.y * local.x + m_axisX.x * local.y);
        }

        /// <summary>把世界坐标转换为本地坐标。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 WorldToLocal(FixedPointVector2 world)
        {
            var dx = world.x - center.x;
            var dy = world.y - center.y;
            return new FixedPointVector2(
                dx * m_axisX.x + dy * m_axisX.y,
                -dx * m_axisX.y + dy * m_axisX.x);
        }

        /// <summary>判断点是否位于 OBB 内（含边界）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(FixedPointVector2 point)
        {
            var local = WorldToLocal(point);
            return FixedPointMath.Abs(local.x) <= halfSize.x && FixedPointMath.Abs(local.y) <= halfSize.y;
        }

        /// <summary>获取 OBB 上距离指定点最近的点。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 ClosestPoint(FixedPointVector2 point)
        {
            var local = WorldToLocal(point);
            var clamped = new FixedPointVector2(
                FixedPointMath.Clamp(local.x, -halfSize.x, halfSize.x),
                FixedPointMath.Clamp(local.y, -halfSize.y, halfSize.y));
            return LocalToWorld(clamped);
        }

        /// <summary>获取外接轴对齐包围盒（零三角函数开销）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointAABB2D ToAABB()
        {
            var absCos = FixedPointMath.Abs(m_axisX.x);
            var absSin = FixedPointMath.Abs(m_axisX.y);
            var extent = new FixedPointVector2(
                absCos * halfSize.x + absSin * halfSize.y,
                absSin * halfSize.x + absCos * halfSize.y);
            return FixedPointAABB2D.FromCenter(center, extent);
        }
    }

    /// <summary>2D 线段。</summary>
    public struct FixedPointSegment2D
    {
        /// <summary>起点。</summary>
        public FixedPointVector2 start;

        /// <summary>终点。</summary>
        public FixedPointVector2 end;

        /// <summary>创建一条线段。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointSegment2D(FixedPointVector2 start, FixedPointVector2 end)
        {
            this.start = start;
            this.end = end;
        }

        /// <summary>线段长度（防 Q31.32 平方溢出）。</summary>
        public FixedPoint64 length => FixedPointIntersection2D.SafeMagnitude(end - start);

        /// <summary>线段方向（单位向量）；零长度时返回零向量。</summary>
        public FixedPointVector2 direction
        {
            get
            {
                var delta = end - start;
                return FixedPointIntersection2D.SafeNormalize(delta, out _);
            }
        }

        /// <summary>获取线段上距离指定点最近的点。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 ClosestPoint(FixedPointVector2 point)
        {
            return FixedPointIntersection2D.ClosestPointOnSegment(start, end, point);
        }

        /// <summary>获取线段的外接轴对齐包围盒。</summary>
        public FixedPointAABB2D bounds
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return new FixedPointAABB2D(
                    new FixedPointVector2(FixedPointMath.Min(start.x, end.x), FixedPointMath.Min(start.y, end.y)),
                    new FixedPointVector2(FixedPointMath.Max(start.x, end.x), FixedPointMath.Max(start.y, end.y)));
            }
        }
    }

    /// <summary>2D 胶囊体（胖线段），适用于激光、冲刺、高速弹道与扫掠判定。</summary>
    public struct FixedPointCapsule2D
    {
        /// <summary>中心线段起点。</summary>
        public FixedPointVector2 start;

        /// <summary>中心线段终点。</summary>
        public FixedPointVector2 end;

        /// <summary>胶囊半径，需为非负值。</summary>
        public FixedPoint64 radius;

        /// <summary>创建一个 2D 胶囊体。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointCapsule2D(FixedPointVector2 start, FixedPointVector2 end, FixedPoint64 radius)
        {
            this.start = start;
            this.end = end;
            this.radius = radius;
        }

        /// <summary>获取外接轴对齐包围盒。</summary>
        public FixedPointAABB2D bounds
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return new FixedPointAABB2D(
                    new FixedPointVector2(
                        FixedPointMath.Min(start.x, end.x) - radius,
                        FixedPointMath.Min(start.y, end.y) - radius),
                    new FixedPointVector2(
                        FixedPointMath.Max(start.x, end.x) + radius,
                        FixedPointMath.Max(start.y, end.y) + radius));
            }
        }

        /// <summary>判断点是否位于胶囊体内（含边界）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Contains(FixedPointVector2 point)
        {
            if (radius.RawValue < 0)
            {
                return false;
            }

            var closest = FixedPointIntersection2D.ClosestPointOnSegment(start, end, point);
            var dx = point.x - closest.x;
            var dy = point.y - closest.y;
            if (FixedPointMath.Abs(dx) > radius || FixedPointMath.Abs(dy) > radius)
            {
                return false;
            }

            return dx * dx + dy * dy <= radius * radius;
        }
    }

    /// <summary>2D 扇形区域，构造时缓存方向与半角余弦/正弦，支持对圆与 AABB 的精确相交检测。</summary>
    public struct FixedPointSector2D
    {
        /// <summary>扇形圆心。</summary>
        public FixedPointVector2 center;

        /// <summary>扇形中心朝向（单位向量；零向量表示整圆）。</summary>
        public FixedPointVector2 direction;

        /// <summary>扇形半径。</summary>
        public FixedPoint64 radius;

        /// <summary>半角（弧度），大于等于 π 表示整圆。</summary>
        public FixedPoint64 halfAngleRadians;

        /// <summary>缓存的 cos(halfAngleRadians)。</summary>
        public FixedPoint64 cosHalfAngle;

        /// <summary>缓存的 sin(halfAngleRadians)。</summary>
        public FixedPoint64 sinHalfAngle;

        /// <summary>使用弧度半角创建 2D 扇形。</summary>
        public FixedPointSector2D(
            FixedPointVector2 center,
            FixedPointVector2 direction,
            FixedPoint64 radius,
            FixedPoint64 halfAngleRadians)
        {
            this.center = center;
            this.radius = radius;
            this.halfAngleRadians = halfAngleRadians;
            this.direction = FixedPointIntersection2D.SafeNormalize(direction, out var len);
            if (len.RawValue == 0 || halfAngleRadians >= FixedPoint64.Pi)
            {
                this.direction = FixedPointVector2.zero;
                cosHalfAngle = -FixedPoint64.One;
                sinHalfAngle = FixedPoint64.Zero;
            }
            else if (halfAngleRadians.RawValue <= 0)
            {
                cosHalfAngle = FixedPoint64.One;
                sinHalfAngle = FixedPoint64.Zero;
            }
            else
            {
                cosHalfAngle = FixedPointMath.Cos(halfAngleRadians);
                sinHalfAngle = FixedPointMath.Sin(halfAngleRadians);
            }
        }

        /// <summary>使用角度半角创建 2D 扇形。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FixedPointSector2D FromDegrees(
            FixedPointVector2 center,
            FixedPointVector2 direction,
            FixedPoint64 radius,
            FixedPoint64 halfAngleDegrees)
        {
            return new FixedPointSector2D(center, direction, radius, halfAngleDegrees * FixedPointMath.Deg2Rad);
        }

        /// <summary>是否为完整圆（无方向裁剪）。</summary>
        public bool isFullCircle => direction.x.RawValue == 0 && direction.y.RawValue == 0;

        /// <summary>获取保守外接包围盒（整圆包围盒）。</summary>
        public FixedPointAABB2D bounds => new FixedPointCircle2D(center, radius).bounds;

        /// <summary>获取左边界单位方向向量（逆时针旋转 +halfAngle）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 GetLeftEdgeDirection()
        {
            return new FixedPointVector2(
                direction.x * cosHalfAngle - direction.y * sinHalfAngle,
                direction.x * sinHalfAngle + direction.y * cosHalfAngle);
        }

        /// <summary>获取右边界单位方向向量（顺时针旋转 -halfAngle）。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FixedPointVector2 GetRightEdgeDirection()
        {
            return new FixedPointVector2(
                direction.x * cosHalfAngle + direction.y * sinHalfAngle,
                -direction.x * sinHalfAngle + direction.y * cosHalfAngle);
        }

        /// <summary>判断点是否位于扇形内（含边界）。</summary>
        public bool Contains(FixedPointVector2 point)
        {
            if (radius.RawValue < 0)
            {
                return false;
            }

            var dx = point.x - center.x;
            var dy = point.y - center.y;
            if (FixedPointMath.Abs(dx) > radius || FixedPointMath.Abs(dy) > radius)
            {
                return false;
            }

            var sqrDist = dx * dx + dy * dy;
            if (sqrDist > radius * radius)
            {
                return false;
            }

            if (isFullCircle || sqrDist.RawValue == 0)
            {
                return true;
            }

            var dot = dx * direction.x + dy * direction.y;
            if (cosHalfAngle.RawValue >= 0)
            {
                return dot.RawValue >= 0 && dot * dot >= cosHalfAngle * cosHalfAngle * sqrDist;
            }

            // 钝角扇形（halfAngle > 90°）：dot >= 0 必在内，dot < 0 时 |dot|^2 <= cos^2 * sqrDist 在内。
            return dot.RawValue >= 0 || dot * dot <= cosHalfAngle * cosHalfAngle * sqrDist;
        }
    }

    /// <summary>
    /// 2D 相交查询结果。
    /// <para>
    /// 法线方向约定：
    /// <list type="bullet">
    /// <item>重叠检测（Circle/AABB/OBB/Capsule 之间）：<see cref="normal"/> 为分离方向，由查询形状 A 指向目标形状 B（将 A 沿 <c>-normal * depth</c> 推离可解除穿透）。</item>
    /// <item>射线 / 线段 / 扫掠查询（Ray/Segment/Sweep）：<see cref="normal"/> 为命中表面外法线（指向来向，即 B 指向 A），<see cref="t"/> 为沿单位查询方向的行进距离，<see cref="point"/> 为表面接触点。</item>
    /// </list>
    /// </para>
    /// </summary>
    public struct FixedPointCollision2D
    {
        /// <summary>是否命中。</summary>
        public bool hit;

        /// <summary>单位法线（重叠检测为 A→B 分离方向；射线/线段/扫掠为命中表面外法线）。</summary>
        public FixedPointVector2 normal;

        /// <summary>穿透深度；射线/线段/扫掠查询中为 0。</summary>
        public FixedPoint64 depth;

        /// <summary>表面接触点。</summary>
        public FixedPointVector2 point;

        /// <summary>射线/线段/扫掠参数，表示沿单位查询方向行走的距离。</summary>
        public FixedPoint64 t;
    }
}
