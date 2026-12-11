using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 定点物理变换，存储 XY 平面位置、旋转角与缩放，并在变化时自动通知挂载的 2D 碰撞器标脏。
    /// </summary>
    public sealed class FPTransform2D
    {
        private FixedPointVector2 m_position;
        private FixedPoint64 m_rotation;
        private FixedPointVector2 m_scale = FixedPointVector2.one;

        private FixedPointVector2 m_axisX = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
        private FixedPointVector2 m_axisY = new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One);
        private bool m_axesDirty;

        internal FPCollider2D m_firstCollider;

        /// <summary>获取或设置世界坐标位置。</summary>
        public FixedPointVector2 position
        {
            get => m_position;
            set
            {
                if (m_position.x.RawValue == value.x.RawValue && m_position.y.RawValue == value.y.RawValue)
                {
                    return;
                }

                m_position = value;
                NotifyCollidersDirty();
            }
        }

        /// <summary>获取或设置逆时针旋转角（弧度）。</summary>
        public FixedPoint64 rotation
        {
            get => m_rotation;
            set
            {
                if (m_rotation.RawValue == value.RawValue)
                {
                    return;
                }

                m_rotation = value;
                m_axesDirty = true;
                NotifyCollidersDirty();
            }
        }

        /// <summary>获取或设置逆时针旋转角（角度）。</summary>
        public FixedPoint64 rotationDegrees
        {
            get => m_rotation * FixedPointMath.Rad2Deg;
            set => rotation = value * FixedPointMath.Deg2Rad;
        }

        /// <summary>获取或设置缩放比例（默认 (1, 1)）。</summary>
        public FixedPointVector2 scale
        {
            get => m_scale;
            set
            {
                if (m_scale.x.RawValue == value.x.RawValue && m_scale.y.RawValue == value.y.RawValue)
                {
                    return;
                }

                m_scale = value;
                NotifyCollidersDirty();
            }
        }

        /// <summary>获取当前旋转对应的局部 +X 单位轴。</summary>
        public FixedPointVector2 axisX
        {
            get
            {
                EnsureAxes();
                return m_axisX;
            }
        }

        /// <summary>获取当前旋转对应的局部 +Y 单位轴。</summary>
        public FixedPointVector2 axisY
        {
            get
            {
                EnsureAxes();
                return m_axisY;
            }
        }

        /// <summary>将局部点变换到世界坐标（依次应用缩放、旋转和平移）。</summary>
        public FixedPointVector2 TransformPoint(FixedPointVector2 localPoint)
        {
            EnsureAxes();
            var sx = localPoint.x * m_scale.x;
            var sy = localPoint.y * m_scale.y;
            return new FixedPointVector2(
                m_position.x + m_axisX.x * sx + m_axisY.x * sy,
                m_position.y + m_axisX.y * sx + m_axisY.y * sy);
        }

        /// <summary>将局部偏移向量旋转后变换到世界坐标（不应用缩放与平移）。</summary>
        public FixedPointVector2 TransformDirection(FixedPointVector2 localDir)
        {
            EnsureAxes();
            return new FixedPointVector2(
                m_axisX.x * localDir.x + m_axisY.x * localDir.y,
                m_axisX.y * localDir.x + m_axisY.y * localDir.y);
        }

        private void EnsureAxes()
        {
            if (!m_axesDirty)
            {
                return;
            }

            m_axesDirty = false;
            if (m_rotation.RawValue == 0)
            {
                m_axisX = new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero);
                m_axisY = new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One);
                return;
            }

            var cos = FixedPoint64.Cos(m_rotation);
            var sin = FixedPoint64.Sin(m_rotation);
            m_axisX = new FixedPointVector2(cos, sin);
            m_axisY = new FixedPointVector2(-sin, cos);
        }

        internal void AttachCollider(FPCollider2D collider)
        {
            if (collider == null || ReferenceEquals(collider.boundTransform, this))
            {
                return;
            }

            collider.boundTransform?.DetachCollider(collider);
            collider.nextOnTransform = m_firstCollider;
            m_firstCollider = collider;
            collider.boundTransform = this;
            collider.MarkSpatialDirty();
        }

        internal void DetachCollider(FPCollider2D collider)
        {
            if (collider == null || !ReferenceEquals(collider.boundTransform, this))
            {
                return;
            }

            FPCollider2D prev = null;
            var cur = m_firstCollider;
            while (cur != null)
            {
                if (ReferenceEquals(cur, collider))
                {
                    if (prev == null)
                    {
                        m_firstCollider = cur.nextOnTransform;
                    }
                    else
                    {
                        prev.nextOnTransform = cur.nextOnTransform;
                    }

                    cur.nextOnTransform = null;
                    cur.boundTransform = null;
                    return;
                }

                prev = cur;
                cur = cur.nextOnTransform;
            }
        }

        private void NotifyCollidersDirty()
        {
            var cur = m_firstCollider;
            while (cur != null)
            {
                cur.MarkSpatialDirty();
                cur = cur.nextOnTransform;
            }
        }
    }
}
