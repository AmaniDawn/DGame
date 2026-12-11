using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 圆形定点碰撞器。
    /// </summary>
    public sealed class FPCircleCollider2D : FPCollider2D
    {
        private FixedPoint64 m_radius = FixedPoint64.Half;

        /// <inheritdoc />
        public override ColliderType2D colliderType => ColliderType2D.Circle;

        /// <summary>获取或设置本地半径（非负）。</summary>
        public FixedPoint64 radius
        {
            get => m_radius;
            set
            {
                if (value.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "圆形半径不能小于零。");
                }

                if (m_radius.RawValue == value.RawValue)
                {
                    return;
                }

                m_radius = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取应用变换缩放后的世界半径。</summary>
        public FixedPoint64 scaledRadius
        {
            get
            {
                if (fpTransform == null)
                {
                    return m_radius;
                }

                var sx = FixedPointMath.Abs(fpTransform.scale.x);
                var sy = FixedPointMath.Abs(fpTransform.scale.y);
                var maxScale = sx >= sy ? sx : sy;
                return m_radius * maxScale;
            }
        }

        /// <summary>获取当前世界空间 2D 圆形图元。</summary>
        public FixedPointCircle2D ToCircle()
        {
            return new FixedPointCircle2D(position, scaledRadius);
        }

        /// <summary>创建一个位于指定位置的 2D 圆形碰撞器。</summary>
        public static FPCircleCollider2D Create(
            FixedPointVector2 position,
            FixedPoint64 radius,
            bool isDynamic = true,
            int layer = 0)
        {
            var collider = new FPCircleCollider2D
            {
                fpTransform = new FPTransform2D { position = position },
                isDynamic = isDynamic,
                layer = layer
            };
            collider.radius = radius;
            return collider;
        }

        /// <inheritdoc />
        public override void UpdateBounds()
        {
            var center = position;
            var r = scaledRadius;
            var extent = new FixedPointVector2(r, r);
            m_bounds = new FixedPointAABB2D(center - extent, center + extent);
        }
    }
}
