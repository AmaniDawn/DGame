namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 物理世界中一对发生接触的碰撞器，按碰撞器 ID 保证顺序稳定。
    /// </summary>
    public struct FPColliderPair2D
    {
        /// <summary>碰撞对中的第一个 2D 碰撞器。</summary>
        public FPCollider2D a { get; private set; }

        /// <summary>碰撞对中的第二个 2D 碰撞器。</summary>
        public FPCollider2D b { get; private set; }

        /// <summary>创建一个 2D 碰撞对。</summary>
        public FPColliderPair2D(FPCollider2D a, FPCollider2D b)
        {
            this.a = a;
            this.b = b;
        }
    }
}
