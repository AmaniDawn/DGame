namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 使用定点数表示的球形碰撞器。
    /// </summary>
    public class FPSphereCollider : FPCollider
    {
        private FixedPoint64 m_radius;

        /// <summary>根据外部提供的本地包围盒尺寸初始化形状。</summary>
        public void InitColliderSize(FixedPointVector3 boundsSize)
        {
            radius = FixedPointMath.Max(boundsSize.x, FixedPointMath.Max(boundsSize.y, boundsSize.z)) * FixedPoint64.Half;
        }

        /// <summary>
        /// 获取或设置未应用变换缩放的本地半径。
        /// </summary>
        public FixedPoint64 radius
        {
            get => m_radius;
            set
            {
                m_radius = ValidateNonNegative(value, nameof(value));
                invRadius = m_radius > FixedPoint64.Zero ? 1 / m_radius : FixedPoint64.Zero;
                UpdateCollider();
            }
        }

        /// <summary>
        /// 获取本地半径的倒数；半径为零时返回零。
        /// </summary>
        public FixedPoint64 invRadius { get; set; }

        /// <summary>
        /// 获取应用三个坐标轴中最大绝对缩放后的世界半径。
        /// </summary>
        public FixedPoint64 scaledRadius => m_radius * FixedPointMath.Max(
            FixedPointMath.Max(absoluteScale.x, absoluteScale.z), absoluteScale.y);

        /// <summary>获取球形碰撞器类型。</summary>
        public override ColliderType colliderType => ColliderType.Sphere;

        /// <summary>根据世界半径更新轴对齐包围盒。</summary>
        public override void UpdateAABB()
        {
            var width = scaledRadius;
            var halfSize = new FixedPointVector3(width, width, width);
            m_min = position - halfSize;
            m_max = position + halfSize;
        }

        /// <summary>
        /// 将碰撞器从当前八叉树节点的球形碰撞器集合中移除。
        /// </summary>
        protected override void RemoveFromImpactNotes()
        {
            targetNode?.FpSphereColliders.Remove(this);
            targetNode = null;
        }

        /// <summary>
        /// 将碰撞器加入指定八叉树节点的球形碰撞器集合。
        /// </summary>
        protected override void AddToImpactNote(FPOctreeNode node)
        {
            node.FpSphereColliders ??= new FPOctreeColliderSet<FPSphereCollider>(node);
            node.FpSphereColliders.Add(this);
            targetNode = node;
        }
    }
}
