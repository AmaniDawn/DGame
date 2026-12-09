namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 定义定点物理系统使用的物理层索引。
    /// </summary>
    public static class LayerConstant
    {
        /// <summary>默认层。</summary>
        public const int DefaultLayer = 0;

        /// <summary>水面层。</summary>
        public const int WaterSurfaceLayer = 4;

        /// <summary>地面层。</summary>
        public const int GroundLayer = 10;

        /// <summary>阵营一层。</summary>
        public const int AllianceOneLayer = 11;

        /// <summary>阵营二层。</summary>
        public const int AllianceTwoLayer = 12;

        /// <summary>调试层。</summary>
        public const int DebugLayer = 13;

        /// <summary>阵营三层。</summary>
        public const int AllianceThreeLayer = 14;

        /// <summary>障碍物层。</summary>
        public const int BarrierLayer = 15;

        /// <summary>墙体层。</summary>
        public const int WallLayer = 16;

        /// <summary>中型道具层。</summary>
        public const int MiddlePropsLayer = 17;

        /// <summary>巨石层。</summary>
        public const int Boulder = 18;

        /// <summary>区域点层。</summary>
        public const int AreaPoint = 19;

        /// <summary>宝箱层。</summary>
        public const int TreasureBoxLayer = 20;

        /// <summary>目标区域层。</summary>
        public const int GoalAreaLayer = 21;

        /// <summary>检查点区域层。</summary>
        public const int CheckPointAreaLayer = 22;

        /// <summary>目标玩家层。</summary>
        public const int GoalPlayerLayer = 23;
    }
}
