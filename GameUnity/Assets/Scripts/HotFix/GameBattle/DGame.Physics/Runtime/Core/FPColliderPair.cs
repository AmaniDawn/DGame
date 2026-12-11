namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 一对发生接触的碰撞器，顺序按碰撞器 Id 保证稳定。
    /// </summary>
    public struct FPColliderPair
    {
        /// <summary>碰撞对中的第一个碰撞器。</summary>
        public FPCollider a { get; private set; }

        /// <summary>碰撞对中的第二个碰撞器。</summary>
        public FPCollider b { get; private set; }

        /// <summary>创建一个碰撞对。</summary>
        public FPColliderPair(FPCollider a, FPCollider b)
        {
            this.a = a;
            this.b = b;
        }
    }
}
