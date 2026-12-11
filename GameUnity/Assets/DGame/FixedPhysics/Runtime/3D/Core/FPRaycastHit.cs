using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 表示定点物理射线或球体扫掠查询命中碰撞器后返回的值类型结果（零堆分配）。
    /// </summary>
    public struct FPRaycastHit
    {
        /// <summary>获取射线命中的碰撞器。</summary>
        public FPCollider fpCollider { get; private set; }

        /// <summary>获取射线沿查询方向首先命中的边界点。</summary>
        public FixedPointVector3 point { get; private set; }

        /// <summary>获取射线与命中形状边界的另一侧交点（未提供时为零向量）。</summary>
        public FixedPointVector3 outPoint { get; private set; }

        /// <summary>获取命中点处指向碰撞器外部的表面法线。</summary>
        public FixedPointVector3 normal { get; private set; }

        /// <summary>获取从查询起点到命中点的世界距离。</summary>
        public FixedPoint64 distance { get; private set; }

        /// <summary>创建一个定点物理射线命中结果。</summary>
        public FPRaycastHit(
            FPCollider fpCollider,
            FixedPointVector3 point,
            FixedPointVector3 normal,
            FixedPointVector3 outPoint,
            FixedPoint64 distance)
        {
            this.fpCollider = fpCollider;
            this.point = point;
            this.normal = normal;
            this.outPoint = outPoint;
            this.distance = distance;
        }
    }
}
