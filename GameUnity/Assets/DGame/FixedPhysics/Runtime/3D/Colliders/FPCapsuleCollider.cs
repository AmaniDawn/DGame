using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 中心轴可随定点数变换旋转的胶囊碰撞器。
    /// </summary>
    public class FPCapsuleCollider : FPAACapsuleCollider
    {
        private FixedPointVector3 m_cachedAxisOffset;
        private FixedPoint64 m_cachedScaledRadius;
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
            m_cachedScaledRadius = scaledRadius;
            var axisLen = FixedPointMath.Max(FixedPoint64.Zero, scaledHalfHeight - m_cachedScaledRadius);
            if (axisLen.RawValue > 0 && fpTransform != null)
            {
                var m = fpTransform.fixedPointMatrix;
                // 矩阵第二行 (M21, M22, M23) 即局部 Y 轴的世界单位方向向量，省去四元数向量乘法。
                m_cachedAxisOffset = new FixedPointVector3(m.M21 * axisLen, m.M22 * axisLen, m.M23 * axisLen);
            }
            else
            {
                m_cachedAxisOffset = FixedPointVector3.zero;
            }

            m_cachedRotScaleVersion = ver;
        }

        /// <summary>
        /// 获取胶囊中心轴的世界坐标起点。
        /// </summary>
        public override FixedPointVector3 startPos
        {
            get
            {
                EnsureAxisCache();
                return position - m_cachedAxisOffset;
            }
        }

        /// <summary>
        /// 获取胶囊中心轴的世界坐标终点。
        /// </summary>
        public override FixedPointVector3 endPos
        {
            get
            {
                EnsureAxisCache();
                return position + m_cachedAxisOffset;
            }
        }

        /// <summary>
        /// 获取可旋转胶囊碰撞器类型。
        /// </summary>
        public override ColliderType colliderType => ColliderType.Capsule;

        /// <summary>
        /// 根据胶囊中心轴端点和世界半径更新轴对齐包围盒。
        /// </summary>
        public override void UpdateAABB()
        {
            EnsureAxisCache();
            var pos = position;
            var r = m_cachedScaledRadius;
            var ex = FixedPointMath.Abs(m_cachedAxisOffset.x) + r;
            var ey = FixedPointMath.Abs(m_cachedAxisOffset.y) + r;
            var ez = FixedPointMath.Abs(m_cachedAxisOffset.z) + r;
            var extent = new FixedPointVector3(ex, ey, ez);
            m_min = pos - extent;
            m_max = pos + extent;
        }
    }
}
