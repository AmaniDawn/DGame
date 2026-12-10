namespace GameBattle.FixedPoint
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
            UpdateCollider();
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
                UpdateCollider();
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
                UpdateCollider();
            }
        }

        /// <summary>
        /// 获取应用纵轴绝对缩放后的世界半高。
        /// </summary>
        internal FixedPoint64 scaledHalfHeight => height * 0.5 * absoluteScale.y;

        /// <summary>
        /// 获取应用横向最大绝对缩放后的世界半径。
        /// </summary>
        public FixedPoint64 scaledRadius => m_radius * FixedPointMath.Max(absoluteScale.x, absoluteScale.z);

        /// <summary>
        /// 获取圆柱底面中心的世界坐标。
        /// </summary>
        public FixedPointVector3 startPos => position -
                                               fpTransform.rotation * new FixedPointVector3(0, scaledHalfHeight, 0);

        /// <summary>
        /// 获取圆柱顶面中心的世界坐标。
        /// </summary>
        public FixedPointVector3 endPos => position +
                                             fpTransform.rotation * new FixedPointVector3(0, scaledHalfHeight, 0);

        /// <summary>获取圆柱碰撞器类型。</summary>
        public override ColliderType colliderType => ColliderType.Cylinder;

        /// <summary>
        /// 保存圆柱局部包围盒的八个世界坐标角点。
        /// </summary>
        private FixedPointVector3[] points { get; } = new FixedPointVector3[8];

        /// <summary>根据圆柱当前的世界尺寸和旋转更新轴对齐包围盒。</summary>
        public override void UpdateAABB()
        {
            var halfSize = new FixedPointVector3(scaledRadius, scaledHalfHeight, scaledRadius);
            var orientation = fpTransform.rotation;
            // 计算包围圆柱的局部盒体八个世界坐标角点。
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

            // 合并其余角点得到轴对齐边界。
            for (var i = 1; i < 8; i++)
            {
                m_min = FixedPointVector3.Min(m_min, points[i]);
                m_max = FixedPointVector3.Max(m_max, points[i]);
            }
        }

        /// <summary>
        /// 将碰撞器从当前八叉树节点的圆柱集合中移除。
        /// </summary>
        protected override void RemoveFromImpactNotes()
        {
            targetNode?.FpCylinderColliders.Remove(this);
            targetNode = null;
        }

        /// <summary>
        /// 将碰撞器加入指定八叉树节点的圆柱集合。
        /// </summary>
        protected override void AddToImpactNote(FPOctreeNode node)
        {
            node.FpCylinderColliders ??= new FPOctreeColliderSet<FPCylinderCollider>(node);
            node.FpCylinderColliders.Add(this);
            targetNode = node;
        }
    }
}
