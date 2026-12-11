using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 定点物理世界的只读统计快照，供性能监控与调试使用。
    /// </summary>
    public struct FPPhysicsStats2D
    {
        /// <summary>已注册的 2D 碰撞器总数。</summary>
        public int TotalCount { get; private set; }

        /// <summary>静态 2D 碰撞器数量。</summary>
        public int StaticCount { get; private set; }

        /// <summary>动态 2D 碰撞器数量。</summary>
        public int DynamicCount { get; private set; }

        /// <summary>已注册的 2D 刚体数量。</summary>
        public int RigidbodyCount { get; private set; }

        /// <summary>已注册的 2D 角色控制器数量。</summary>
        public int CharacterCount { get; private set; }

        /// <summary>空间哈希网格生效的单元格边长。</summary>
        public FixedPoint64 CellSize { get; private set; }

        /// <summary>创建一个 2D 物理世界统计快照。</summary>
        public FPPhysicsStats2D(
            int totalCount,
            int staticCount,
            int dynamicCount,
            int rigidbodyCount,
            int characterCount,
            FixedPoint64 cellSize)
        {
            TotalCount = totalCount;
            StaticCount = staticCount;
            DynamicCount = dynamicCount;
            RigidbodyCount = rigidbodyCount;
            CharacterCount = characterCount;
            CellSize = cellSize;
        }
    }
}
