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
        /// 将碰撞器从当前八叉树节点的有向包围盒集合中移除。
        /// </summary>
        protected override void RemoveFromImpactNotes()
        {
            targetNode?.FpObbColliders.Remove(this);
            targetNode = null;
        }

        /// <summary>
        /// 将碰撞器加入指定八叉树节点的有向包围盒集合。
        /// </summary>
        protected override void AddToImpactNote(FPOctreeNode node)
        {
            node.FpObbColliders ??= new FPOctreeColliderSet<FPBoxCollider>(node);
            node.FpObbColliders.Add(this);
            targetNode = node;
        }

        /// <summary>
        /// 保存有向包围盒的八个世界坐标角点。
        /// </summary>
        private FixedPointVector3[] points { get; } = new FixedPointVector3[8];

        /// <summary>
        /// 重新计算碰撞器的轴对齐包围盒（AABB），以包含其当前方向和尺寸。
        /// </summary>
        public override void UpdateAABB()
        {
            var orientation = fpTransform.rotation;
            // 计算有向包围盒的八个世界坐标角点。
            var pos = position;
            points[0] = pos + orientation * new FixedPointVector3(halfSize.x, halfSize.y, halfSize.z);
            points[1] = pos + orientation * new FixedPointVector3(halfSize.x, halfSize.y, -halfSize.z);
            points[2] = pos + orientation * new FixedPointVector3(halfSize.x, -halfSize.y, -halfSize.z);
            points[3] = pos + orientation * new FixedPointVector3(halfSize.x, -halfSize.y, halfSize.z);
            points[4] = pos + orientation * new FixedPointVector3(-halfSize.x, halfSize.y, halfSize.z);
            points[5] = pos + orientation * new FixedPointVector3(-halfSize.x, halfSize.y, -halfSize.z);
            points[6] = pos + orientation * new FixedPointVector3(-halfSize.x, -halfSize.y, -halfSize.z);
            points[7] = pos + orientation * new FixedPointVector3(-halfSize.x, -halfSize.y, halfSize.z);
            // 使用第一个角点初始化轴对齐边界。
            m_min = points[0];
            m_max = points[0];

            // 合并其余角点得到包围有向盒的轴对齐边界。
            for (var i = 1; i < 8; i++)
            {
                m_min = FixedPointVector3.Min(m_min, points[i]);
                m_max = FixedPointVector3.Max(m_max, points[i]);
            }
        }
    }
}
