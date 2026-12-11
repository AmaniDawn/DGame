using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 胶囊定点碰撞器（沿局部 Y 轴延伸，并随变换旋转）。
    /// </summary>
    public sealed class FPCapsuleCollider2D : FPCollider2D
    {
        private FixedPoint64 m_radius = FixedPoint64.Half;
        private FixedPoint64 m_halfHeight = FixedPoint64.One;

        /// <inheritdoc />
        public override ColliderType2D colliderType => ColliderType2D.Capsule;

        /// <summary>获取或设置胶囊本地半径（非负）。</summary>
        public FixedPoint64 radius
        {
            get => m_radius;
            set
            {
                if (value.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "胶囊半径不能小于零。");
                }

                if (m_radius.RawValue == value.RawValue)
                {
                    return;
                }

                m_radius = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置胶囊总半高（包含两端半圆；小于半径时退化为圆）。</summary>
        public FixedPoint64 halfHeight
        {
            get => m_halfHeight;
            set
            {
                if (value.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "胶囊半高不能小于零。");
                }

                if (m_halfHeight.RawValue == value.RawValue)
                {
                    return;
                }

                m_halfHeight = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置胶囊完整高度。</summary>
        public FixedPoint64 height
        {
            get => m_halfHeight * (FixedPoint64)2;
            set => halfHeight = value * FixedPoint64.Half;
        }

        /// <summary>获取应用缩放后的世界半径。</summary>
        public FixedPoint64 scaledRadius
        {
            get
            {
                if (fpTransform == null)
                {
                    return m_radius;
                }

                return m_radius * FixedPointMath.Abs(fpTransform.scale.x);
            }
        }

        /// <summary>获取应用缩放后的世界总半高。</summary>
        public FixedPoint64 scaledHalfHeight
        {
            get
            {
                if (fpTransform == null)
                {
                    return m_halfHeight;
                }

                return m_halfHeight * FixedPointMath.Abs(fpTransform.scale.y);
            }
        }

        /// <summary>获取当前世界空间 2D 胶囊图元。</summary>
        public FixedPointCapsule2D ToCapsule()
        {
            var center = position;
            var r = scaledRadius;
            var hh = scaledHalfHeight;
            var segHalf = hh > r ? hh - r : FixedPoint64.Zero;
            if (segHalf.RawValue == 0)
            {
                return new FixedPointCapsule2D(center, center, r);
            }

            var up = fpTransform != null
                ? fpTransform.axisY
                : new FixedPointVector2(FixedPoint64.Zero, FixedPoint64.One);
            var delta = up * segHalf;
            return new FixedPointCapsule2D(center - delta, center + delta, r);
        }

        /// <summary>创建一个位于指定位置的 2D 胶囊碰撞器。</summary>
        public static FPCapsuleCollider2D Create(
            FixedPointVector2 position,
            FixedPoint64 radius,
            FixedPoint64 height,
            FixedPoint64 angleDegrees = default,
            bool isDynamic = true,
            int layer = 0)
        {
            var transform = new FPTransform2D { position = position };
            if (angleDegrees.RawValue != 0)
            {
                transform.rotationDegrees = angleDegrees;
            }

            var collider = new FPCapsuleCollider2D
            {
                fpTransform = transform,
                isDynamic = isDynamic,
                layer = layer
            };
            collider.radius = radius;
            collider.height = height;
            return collider;
        }

        /// <inheritdoc />
        public override void UpdateBounds()
        {
            m_bounds = ToCapsule().bounds;
        }
    }
}
