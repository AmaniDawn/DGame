using DGame.FixedPhysics;
using DGame.FixedPoint;
using UnityEngine;

namespace GameLogic
{
    /// <summary>在表现边界转换定点数与引擎类型；逻辑帧内不使用这些浮点转换。</summary>
    public static class FixedPointUnityExtensions
    {
        /// <summary>将定点三维向量转为表现坐标。</summary>
        public static Vector3 ToVector3(this FixedPointVector3 v) =>
            new(v.x.AsFloat(), v.y.AsFloat(), v.z.AsFloat());

        /// <summary>将三维表现坐标转为定点向量。</summary>
        public static FixedPointVector3 FromVector3(this Vector3 v) => new(v.x, v.y, v.z);

        /// <summary>将整数三维坐标转为定点向量。</summary>
        public static FixedPointVector3 FromVector3Int(this Vector3Int v) => new(v.x, v.y, v.z);

        /// <summary>逐分量取整，转为整数三维坐标。</summary>
        public static Vector3Int ToVector3Int(this FixedPointVector3 v) =>
            new(v.x.AsInt(), v.y.AsInt(), v.z.AsInt());

        /// <summary>在定点域中缩放整数三维坐标。</summary>
        public static FixedPointVector3 Multiply(this Vector3Int v, FixedPoint64 scale) =>
            v.FromVector3Int() * scale;

        /// <summary>将定点二维向量转为表现坐标。</summary>
        public static Vector2 ToVector2(this FixedPointVector2 v) => new(v.x.AsFloat(), v.y.AsFloat());

        /// <summary>将二维表现坐标转为定点向量。</summary>
        public static FixedPointVector2 FromVector2(this Vector2 v) => new(v.x, v.y);

        /// <summary>将整数二维坐标转为定点向量。</summary>
        public static FixedPointVector2 FromVector2Int(this Vector2Int v) => new(v.x, v.y);

        /// <summary>逐分量取整，转为整数二维坐标。</summary>
        public static Vector2Int ToVector2Int(this FixedPointVector2 v) => new(v.x.AsInt(), v.y.AsInt());

        /// <summary>在定点域中缩放整数二维坐标。</summary>
        public static FixedPointVector2 Multiply(this Vector2Int v, FixedPoint64 scale) =>
            v.FromVector2Int() * scale;

        /// <summary>将定点旋转转为表现旋转。</summary>
        public static Quaternion ToQuaternion(this FixedPointQuaternion q) =>
            new(q.x.AsFloat(), q.y.AsFloat(), q.z.AsFloat(), q.w.AsFloat());

        /// <summary>将表现旋转转为定点四元数。</summary>
        public static FixedPointQuaternion FromQuaternion(this Quaternion q) => new(q.x, q.y, q.z, q.w);

        /// <summary>使用场景坐标格式显示轴对齐边界。</summary>
        public static string ToDebugString(this FixedPointAABB box) =>
            $"最小点：{box.Min.ToVector3()}，最大点：{box.Max.ToVector3()}";
    }
}
