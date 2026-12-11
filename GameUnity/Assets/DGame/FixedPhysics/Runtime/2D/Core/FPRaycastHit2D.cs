using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 表示 2D 物理世界射线或圆形扫掠查询命中的值类型结果（零堆分配）。
    /// </summary>
    public struct FPRaycastHit2D
    {
        /// <summary>命中的 2D 碰撞器。</summary>
        public FPCollider2D collider { get; private set; }

        /// <summary>命中表面上的接触点。</summary>
        public FixedPointVector2 point { get; private set; }

        /// <summary>命中表面的单位外法线。</summary>
        public FixedPointVector2 normal { get; private set; }

        /// <summary>从查询起点到命中点的距离。</summary>
        public FixedPoint64 distance { get; private set; }

        /// <summary>创建一个 2D 射线命中结果。</summary>
        public FPRaycastHit2D(
            FPCollider2D collider,
            FixedPointVector2 point,
            FixedPointVector2 normal,
            FixedPoint64 distance)
        {
            this.collider = collider;
            this.point = point;
            this.normal = normal;
            this.distance = distance;
        }
    }
}
