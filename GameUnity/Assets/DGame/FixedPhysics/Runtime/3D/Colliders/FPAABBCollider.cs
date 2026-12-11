using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 使用定点数表示的轴对齐包围盒碰撞器。
    /// </summary>
    public class FPAABBCollider : FPCollider
    {
        /// <summary>根据外部提供的本地包围盒尺寸初始化形状。</summary>
        public void InitColliderSize(FixedPointVector3 boundsSize)
        {
            size = boundsSize;
        }

        /// <summary>未应用变换缩放的本地尺寸。</summary>
        protected FixedPointVector3 m_size;

        /// <summary>未应用变换缩放的本地半尺寸缓存。</summary>
        protected FixedPointVector3 m_localHalfSize;

        /// <summary>
        /// 获取应用变换缩放后的世界尺寸，或设置未缩放的本地尺寸。
        /// </summary>
        public FixedPointVector3 size
        {
            get => HasUnitScale ? m_size : FixedPointVector3.Scale(m_size, absoluteScale);
            set
            {
                m_size = ValidateNonNegative(value, nameof(value));
                m_localHalfSize = m_size * FixedPoint64.Half;
                MarkSpatialDirty();
            }
        }

        /// <summary>
        /// 获取应用变换缩放后的世界半尺寸，或设置未缩放的本地半尺寸。
        /// </summary>
        public FixedPointVector3 halfSize
        {
            get => HasUnitScale ? m_localHalfSize : FixedPointVector3.Scale(m_localHalfSize, absoluteScale);
            set
            {
                m_localHalfSize = ValidateNonNegative(value, nameof(value));
                m_size = m_localHalfSize * 2;
                MarkSpatialDirty();
            }
        }

        /// <summary>
        /// 获取轴对齐包围盒碰撞器类型。
        /// </summary>
        public override ColliderType colliderType => ColliderType.AABB;

        /// <summary>
        /// 根据当前位置和世界半尺寸更新轴对齐包围盒。
        /// </summary>
        public override void UpdateAABB()
        {
            var pos = position;
            var half = halfSize;
            m_min = pos - half;
            m_max = pos + half;
        }
    }
}
