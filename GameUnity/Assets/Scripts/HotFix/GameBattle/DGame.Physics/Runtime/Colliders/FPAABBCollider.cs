namespace GameBattle.FixedPoint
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

        /// <summary>
        /// 获取应用变换缩放后的世界尺寸，或设置未缩放的本地尺寸。
        /// </summary>
        public FixedPointVector3 size
        {
            get => FixedPointVector3.Scale(m_size, absoluteScale);
            set
            {
                m_size = ValidateNonNegative(value, nameof(value));
                UpdateCollider();
            }
        }

        /// <summary>
        /// 获取应用变换缩放后的世界半尺寸，或设置未缩放的本地半尺寸。
        /// </summary>
        public FixedPointVector3 halfSize
        {
            get => size * 0.5;
            set
            {
                m_size = ValidateNonNegative(value, nameof(value)) * 2;
                UpdateCollider();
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
            m_min = pos - halfSize;
            m_max = pos + halfSize;
        }

        /// <summary>
        /// 将碰撞器从当前八叉树节点的轴对齐包围盒集合中移除。
        /// </summary>
        protected override void RemoveFromImpactNotes()
        {
            targetNode?.FpAABBColliders.Remove(this);
            targetNode = null;
        }

        /// <summary>
        /// 将碰撞器加入指定八叉树节点的轴对齐包围盒集合。
        /// </summary>
        protected override void AddToImpactNote(FPOctreeNode node)
        {
            node.FpAABBColliders ??= new FPOctreeColliderSet<FPAABBCollider>(node);
            node.FpAABBColliders.Add(this);
            targetNode = node;
        }
    }
}
