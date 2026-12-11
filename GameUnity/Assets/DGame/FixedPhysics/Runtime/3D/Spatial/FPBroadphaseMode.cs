using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 物理世界动态碰撞体使用的广相空间索引策略。
    /// </summary>
    public enum FPBroadphaseMode
    {
        /// <summary>
        /// 动态层次包围盒树（Dynamic BVH + Fat AABB）。
        /// 通用默认模式，适合 MOBA、3D 动作及尺寸差异较大的混合战斗场景。
        /// </summary>
        DynamicBvh = 0,

        /// <summary>
        /// XZ 平面扁平计数排序空间哈希网格（带大物体溢出表）。
        /// 适合 1k~10k+ 割草、RTS 等同尺寸单位在地面高频移动和密集互推的场景。
        /// </summary>
        FlatGrid2D = 1
    }

    /// <summary>
    /// 零装箱、零中间列表的 AABB 候选碰撞体值类型访客接口（仅在 GameBattle 内部使用）。
    /// </summary>
    internal interface IFPColliderVisitor
    {
        /// <summary>
        /// 访问一个通过广相筛选的碰撞体；返回 <see langword="false"/> 可立即提前终止遍历。
        /// </summary>
        bool Visit(FPCollider collider);
    }

    /// <summary>
    /// 零装箱的射线/扫掠值类型访客接口，支持命中后实时收紧最大检测距离 <c>maxDistance</c>。
    /// </summary>
    internal interface IFPRayVisitor
    {
        /// <summary>
        /// 访问候选碰撞体并返回更新后的最大有效距离（单调不增）。
        /// </summary>
        FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance);
    }
}
