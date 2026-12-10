namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 中心轴可随定点数变换旋转的胶囊碰撞器。
    /// </summary>
    public class FPCapsuleCollider : FPAACapsuleCollider
    {
        /// <summary>
        /// 获取胶囊中心轴的世界坐标起点。
        /// </summary>
        public override FixedPointVector3 startPos => position - fpTransform.rotation * new FixedPointVector3(
            0, FixedPointMath.Max(0, scaledHalfHeight - scaledRadius), 0);

        /// <summary>
        /// 获取胶囊中心轴的世界坐标终点。
        /// </summary>
        public override FixedPointVector3 endPos => position + fpTransform.rotation * new FixedPointVector3(
            0, FixedPointMath.Max(0, scaledHalfHeight - scaledRadius), 0);

        /// <summary>
        /// 获取可旋转胶囊碰撞器类型。
        /// </summary>
        public override ColliderType colliderType => ColliderType.Capsule;

        /// <summary>
        /// 将碰撞器从当前八叉树节点的胶囊集合中移除。
        /// </summary>
        protected override void RemoveFromImpactNotes()
        {
            targetNode?.FpCapsuleColliders.Remove(this);
            targetNode = null;
        }

        /// <summary>
        /// 将碰撞器加入指定八叉树节点的胶囊集合。
        /// </summary>
        protected override void AddToImpactNote(FPOctreeNode node)
        {
            node.FpCapsuleColliders ??= new FPOctreeColliderSet<FPCapsuleCollider>(node);
            node.FpCapsuleColliders.Add(this);
            targetNode = node;
        }

        /// <summary>
        /// 根据胶囊中心轴端点和世界半径更新轴对齐包围盒。
        /// </summary>
        public override void UpdateAABB()
        {
            var radiusVector = new FixedPointVector3(scaledRadius, scaledRadius, scaledRadius);
            m_min = FixedPointVector3.Min(startPos, endPos) - radiusVector;
            m_max = FixedPointVector3.Max(startPos, endPos) + radiusVector;
        }
    }
}
