namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 定点物理世界的只读统计信息，供性能面板与调试工具使用。
    /// </summary>
    public struct FPPhysicsStats
    {
        /// <summary>当前注册的碰撞器总数。</summary>
        public int TotalCount { get; private set; }

        /// <summary>当前注册的静态碰撞器数量。</summary>
        public int StaticCount { get; private set; }

        /// <summary>当前注册的动态碰撞器数量。</summary>
        public int DynamicCount { get; private set; }

        /// <summary>物理世界逻辑边界尺寸。</summary>
        public int WorldSize { get; private set; }

        /// <summary>当前动态广相模式。</summary>
        public FPBroadphaseMode BroadphaseMode { get; private set; }

        /// <summary>创建一个物理世界统计快照。</summary>
        public FPPhysicsStats(int totalCount, int staticCount, int dynamicCount, int worldSize, FPBroadphaseMode broadphaseMode)
        {
            TotalCount = totalCount;
            StaticCount = staticCount;
            DynamicCount = dynamicCount;
            WorldSize = worldSize;
            BroadphaseMode = broadphaseMode;
        }
    }
}
