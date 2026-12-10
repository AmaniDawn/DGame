namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 可随定点数变换旋转的有向包围盒碰撞器。
    /// </summary>
    public class FPBoxCollider : FPAABBCollider
    {
        /// <summary>获取有向包围盒碰撞器类型。</summary>
        public override ColliderType colliderType => ColliderType.OBB;

        /// <summary>
        /// 重新计算碰撞器的轴对齐包围盒（AABB），以包含其当前方向和尺寸。
        /// </summary>
        public override void UpdateAABB()
        {
            FPSpatialIndex.ComputeObbWorldBounds(
                position, halfSize, fpTransform.fixedPointMatrix, out m_min, out m_max);
        }
    }
}
