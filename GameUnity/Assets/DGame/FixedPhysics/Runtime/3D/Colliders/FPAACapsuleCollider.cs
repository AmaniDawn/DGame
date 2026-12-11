using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 中心轴始终与世界纵轴平行的定点数胶囊碰撞器。
    /// </summary>
    public class FPAACapsuleCollider : FPCollider
    {
        /// <summary>根据外部提供的本地包围盒尺寸初始化形状。</summary>
        public void InitColliderSize(FixedPointVector3 boundsSize)
        {
            var size = ValidateNonNegative(boundsSize, nameof(boundsSize));
            m_radius = FixedPointMath.Max(size.x, size.z) * FixedPoint64.Half;
            m_height = FixedPointMath.Max(2 * m_radius, size.y);
            MarkSpatialDirty();
        }

        /// <summary>未应用变换缩放的本地半径。</summary>
        protected FixedPoint64 m_radius;
        /// <summary>未应用变换缩放的本地总高度。</summary>
        protected FixedPoint64 m_height;

        /// <summary>
        /// 获取或设置胶囊的本地半径。
        /// </summary>
        public FixedPoint64 radius
        {
            get => m_radius;
            set
            {
                m_radius = ValidateNonNegative(value, nameof(value));
                MarkSpatialDirty();
            }
        }

        /// <summary>
        /// 获取或设置胶囊包含两个半球端盖的本地总高度。
        /// </summary>
        public FixedPoint64 height
        {
            get => m_height;
            set
            {
                m_height = ValidateNonNegative(value, nameof(value));
                MarkSpatialDirty();
            }
        }

        /// <summary>
        /// 获取应用纵轴绝对缩放后的世界半高。
        /// </summary>
        internal FixedPoint64 scaledHalfHeight => HasUnitScale
            ? m_height * FixedPoint64.Half
            : m_height * FixedPoint64.Half * absoluteScale.y;

        /// <summary>
        /// 获取应用横向最大绝对缩放后的世界半径。
        /// </summary>
        public FixedPoint64 scaledRadius
        {
            get
            {
                if (HasUnitScale)
                {
                    return m_radius;
                }

                var absScale = absoluteScale;
                return m_radius * FixedPointMath.Max(absScale.x, absScale.z);
            }
        }

        /// <summary>
        /// 获取胶囊中心轴的起点。
        /// </summary>
        public virtual FixedPointVector3 startPos => position - new FixedPointVector3(
            0, FixedPointMath.Max(0, scaledHalfHeight - scaledRadius), 0);

        /// <summary>
        /// 获取胶囊中心轴的终点。
        /// </summary>
        public virtual FixedPointVector3 endPos => position + new FixedPointVector3(
            0, FixedPointMath.Max(0, scaledHalfHeight - scaledRadius), 0);

        /// <summary>
        /// 获取轴对齐胶囊碰撞器类型。
        /// </summary>
        public override ColliderType colliderType => ColliderType.AACapsule;

        /// <summary>
        /// 根据胶囊当前世界尺寸和位置更新轴对齐包围盒。
        /// </summary>
        public override void UpdateAABB()
        {
            var width = scaledRadius;
            var halfSize = new FixedPointVector3(width, FixedPointMath.Max(scaledHalfHeight, width), width);
            var pos = position;
            m_min = pos - halfSize;
            m_max = pos + halfSize;
        }
    }
}
