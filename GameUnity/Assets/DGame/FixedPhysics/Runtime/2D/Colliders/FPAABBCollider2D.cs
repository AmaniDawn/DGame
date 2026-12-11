using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 轴对齐矩形（AABB）定点碰撞器，适合地面、墙体、砖块与单向平台。
    /// </summary>
    public sealed class FPAABBCollider2D : FPCollider2D
    {
        private FixedPointVector2 m_halfSize = new FixedPointVector2(FixedPoint64.Half, FixedPoint64.Half);

        /// <inheritdoc />
        public override ColliderType2D colliderType => ColliderType2D.AABB;

        /// <summary>获取或设置本地半宽与半高（非负）。</summary>
        public FixedPointVector2 halfSize
        {
            get => m_halfSize;
            set
            {
                if (value.x.RawValue < 0 || value.y.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "AABB 半尺寸不能小于零。");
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

        /// <summary>获取当前世界空间 2D AABB 图元。</summary>
        public FixedPointAABB2D ToAABB()
        {
            return FixedPointAABB2D.FromCenter(position, scaledHalfSize);
        }

        /// <summary>创建一个位于指定中心、给定完整尺寸的 2D AABB 碰撞器。</summary>
        public static FPAABBCollider2D Create(
            FixedPointVector2 center,
            FixedPointVector2 size,
            bool isDynamic = false,
            int layer = 0)
        {
            var collider = new FPAABBCollider2D
            {
                fpTransform = new FPTransform2D { position = center },
                isDynamic = isDynamic,
                layer = layer
            };
            collider.size = size;
            return collider;
        }

        /// <summary>创建一个静态单向平台（仅阻挡自上而下的落点）。</summary>
        public static FPAABBCollider2D CreateOneWayPlatform(
            FixedPointVector2 center,
            FixedPointVector2 size,
            int layer = 0)
        {
            var platform = Create(center, size, isDynamic: false, layer: layer);
            platform.isOneWayPlatform = true;
            return platform;
        }

        /// <inheritdoc />
        public override void UpdateBounds()
        {
            m_bounds = ToAABB();
        }
    }
}
