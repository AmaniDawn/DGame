using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 物理查询使用的坐标转换扩展。
    /// 约定 2D 坐标 (x, y) 映射到物理世界的 XZ 平面 (x, 0, y)，与 <see cref="FPFlatGrid2D"/> 的平面一致。
    /// </summary>
    public static class FixedPointPhysics2DExtensions
    {
        /// <summary>把 XZ 平面上的 2D 坐标转换为 3D 定点向量。</summary>
        public static FixedPointVector3 ToXZ(this FixedPointVector2 value)
        {
            return new FixedPointVector3(value.x, FixedPoint64.Zero, value.y);
        }

        /// <summary>把 3D 定点向量的 XZ 分量转换为 2D 坐标。</summary>
        public static FixedPointVector2 To2D(this FixedPointVector3 value)
        {
            return new FixedPointVector2(value.x, value.z);
        }
    }
}
