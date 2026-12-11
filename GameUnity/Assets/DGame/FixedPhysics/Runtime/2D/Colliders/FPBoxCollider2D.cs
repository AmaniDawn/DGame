using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 有向矩形（OBB）定点碰撞器，支持任意角度旋转，适合斜坡、倾斜平台与旋转机关。
    /// </summary>
    public sealed class FPBoxCollider2D : FPCollider2D
    {
        private FixedPointVector2 m_halfSize = new FixedPointVector2(FixedPoint64.Half, FixedPoint64.Half);

        /// <inheritdoc />
        public override ColliderType2D colliderType => ColliderType2D.OBB;

        /// <summary>获取或设置本地半宽与半高（非负）。</summary>
        public FixedPointVector2 halfSize
        {
            get => m_halfSize;
            set
            {
                if (value.x.RawValue < 0 || value.y.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "OBB 半尺寸不能小于零。");
                }

                if (m_halfSize.x.RawValue == value.x.RawValue && m_halfSize.y.RawValue == value.y.RawValue)
                {
                    return;
                }

                m_halfSize = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置本地完整宽高。</summary>
        public FixedPointVector2 size
        {
            get => m_halfSize * (FixedPoint64)2;
            set => halfSize = value * FixedPoint64.Half;
        }

        /// <summary>获取应用缩放后的世界半尺寸。</summary>
        public FixedPointVector2 scaledHalfSize
        {
            get
            {
                if (fpTransform == null)
                {
                    return m_halfSize;
                }

                return new FixedPointVector2(
                    m_halfSize.x * FixedPointMath.Abs(fpTransform.scale.x),
                    m_halfSize.y * FixedPointMath.Abs(fpTransform.scale.y));
            }
        }

        /// <summary>获取当前世界空间 2D OBB 图元。</summary>
        public FixedPointOBB2D ToOBB()
        {
            if (fpTransform == null)
            {
                return new FixedPointOBB2D(
                    position,
                    scaledHalfSize,
                    new FixedPointVector2(FixedPoint64.One, FixedPoint64.Zero),
                    FixedPoint64.Zero);
            }

            return new FixedPointOBB2D(position, scaledHalfSize, fpTransform.axisX, fpTransform.rotation);
        }

        /// <summary>创建一个位于指定中心、给定完整尺寸与旋转角度（度）的 2D OBB 碰撞器。</summary>
        public static FPBoxCollider2D Create(
            FixedPointVector2 center,
            FixedPointVector2 size,
            FixedPoint64 angleDegrees = default,
            bool isDynamic = false,
            int layer = 0)
        {
            var transform = new FPTransform2D { position = center };
            if (angleDegrees.RawValue != 0)
            {
                transform.rotationDegrees = angleDegrees;
            }

            var collider = new FPBoxCollider2D
            {
                fpTransform = transform,
                isDynamic = isDynamic,
                layer = layer
            };
            collider.size = size;
            return collider;
        }

        /// <inheritdoc />
        public override void UpdateBounds()
        {
            m_bounds = ToOBB().ToAABB();
        }
    }
}
