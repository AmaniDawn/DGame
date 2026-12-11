namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 碰撞器形状类型枚举。
    /// </summary>
    public enum ColliderType2D : byte
    {
        /// <summary>圆形。</summary>
        Circle = 0,

        /// <summary>轴对齐矩形（AABB）。</summary>
        AABB = 1,

        /// <summary>有向矩形（OBB，支持旋转与斜坡）。</summary>
        OBB = 2,

        /// <summary>胶囊形。</summary>
        Capsule = 3,

        /// <summary>2D 角色控制器。</summary>
        CharacterController = 4
    }
}
