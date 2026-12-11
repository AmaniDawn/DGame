using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 中心轴可随定点数变换旋转的圆柱碰撞器。
    /// </summary>
    public class FPCylinderCollider : FPCollider
    {
        /// <summary>根据外部提供的本地包围盒尺寸初始化形状。</summary>
        public void InitColliderSize(FixedPointVector3 boundsSize)
        {
            var size = ValidateNonNegative(boundsSize, nameof(boundsSize));
            m_radius = FixedPointMath.Max(size.x, size.z) * FixedPoint64.Half;
            m_height = size.y;
            MarkSpatialDirty();
        }

        /// <summary>未应用变换缩放的本地半径。</summary>
        protected FixedPoint64 m_radius;

        /// <summary>未应用变换缩放的本地总高度。</summary>
        protected FixedPoint64 m_height;

        /// <summary>
        /// 获取或设置圆柱的本地半径。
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
        /// 获取或设置圆柱的本地总高度。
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

        private FixedPointVector3 m_cachedAxisOffset;
        private FixedPoint64 m_cachedLocalRadius;
        private FixedPoint64 m_cachedLocalHeight;
        private int m_cachedRotScaleVersion = -1;

        private void EnsureAxisCache()
        {
            var ver = fpTransform != null ? fpTransform.rotationScaleVersion : 0;
            if (m_cachedRotScaleVersion == ver &&
                m_cachedLocalRadius.RawValue == m_radius.RawValue &&
                m_cachedLocalHeight.RawValue == m_height.RawValue)
            {
                return;
            }

            m_cachedLocalRadius = m_radius;
            m_cachedLocalHeight = m_height;
            var hh = scaledHalfHeight;
            if (hh.RawValue > 0 && fpTransform != null)
            {
                var m = fpTransform.fixedPointMatrix;
                m_cachedAxisOffset = new FixedPointVector3(m.M21 * hh, m.M22 * hh, m.M23 * hh);
            }
            else
            {
                m_cachedAxisOffset = FixedPointVector3.zero;
            }

            m_cachedRotScaleVersion = ver;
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
        /// 获取圆柱底面中心的世界坐标。
        /// </summary>
        public FixedPointVector3 startPos
        {
            get
            {
                EnsureAxisCache();
                return position - m_cachedAxisOffset;
            }
        }

        /// <summary>
        /// 获取圆柱顶面中心的世界坐标。
        /// </summary>
        public FixedPointVector3 endPos
        {
            get
            {
                EnsureAxisCache();
                return position + m_cachedAxisOffset;
            }
        }

        /// <summary>获取圆柱碰撞器类型。</summary>
        public override ColliderType colliderType => ColliderType.Cylinder;

        /// <summary>根据圆柱当前的世界尺寸和旋转更新轴对齐包围盒。</summary>
        public override void UpdateAABB()
        {
            var halfSize = new FixedPointVector3(scaledRadius, scaledHalfHeight, scaledRadius);
            FPSpatialIndex.ComputeObbWorldBounds(
                position, halfSize, fpTransform.fixedPointMatrix, out m_min, out m_max);
        }
    }
}
