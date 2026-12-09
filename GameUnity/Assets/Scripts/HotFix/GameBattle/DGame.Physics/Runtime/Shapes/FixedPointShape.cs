/*
 * 创建日期：2022/11/1
 * 作者：応彧剛（yingyugang@gmail.com）
 * 用途：定义定点数物理系统使用的几何图元基类。
 */
namespace GameBattle.FixedPoint
{
    /// <summary>
    /// 定点数几何图元类型。
    /// </summary>
    public enum ShapeType
    {
        /// <summary>线段。</summary>
        Line,

        /// <summary>射线。</summary>
        Ray,

        /// <summary>平面。</summary>
        Plane,

        /// <summary>球体。</summary>
        Sphere,

        /// <summary>轴对齐包围盒。</summary>
        AABB,

        /// <summary>有向包围盒。</summary>
        OBB
    }

    /// <summary>
    /// 定点数几何图元的抽象基类。
    /// </summary>
    public abstract class FixedPointShape
    {
        /// <summary>
        /// 获取当前图元的类型。
        /// </summary>
        public ShapeType shape { get; protected set; }
    }
}
