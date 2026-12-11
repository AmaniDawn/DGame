using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 表示 2D 物理世界碰撞器之间的接触信息。
    /// </summary>
    /// <remarks>
    /// 法线方向与 3D <see cref="FPCollision"/> 保持一致：
    /// 重叠检测中 <see cref="normal"/> 由对方碰撞器指向当前查询/自身碰撞器（将自身沿 <c>normal * depth</c> 推离即可完全解除穿透）。
    /// </remarks>
    public struct FPCollision2D
    {
        /// <summary>是否发生碰撞或重叠。</summary>
        public bool hit;

        /// <summary>命中的对方 2D 碰撞器。</summary>
        public FPCollider2D collider;

        /// <summary>单位分离法线（由对方指向自身）。</summary>
        public FixedPointVector2 normal;

        /// <summary>非负完整穿透深度（自身沿 <c>normal * depth</c> 移动可解除穿透）。</summary>
        public FixedPoint64 depth;

        /// <summary>接触表面点。</summary>
        public FixedPointVector2 point;

        /// <summary>射线或扫掠参数（非扫掠查询为 0）。</summary>
        public FixedPoint64 t;
    }
}
