using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 角色控制器使用的底层碰撞形状。
    /// </summary>
    public enum CharacterShape2D : byte
    {
        /// <summary>轴对齐矩形（适合经典横版平台跳跃，边缘落点精确）。</summary>
        Box = 0,

        /// <summary>竖直胶囊体（适合带斜坡的横版动作游戏）。</summary>
        Capsule = 1,

        /// <summary>圆形（适合俯视角 2D 角色）。</summary>
        Circle = 2
    }

    /// <summary>
    /// 2D 定点角色控制器，内置横版平台跳跃（重力、接地、斜坡、贴墙、顶头、单向平台穿越）与俯视角 2D 无重力移动支持。
    /// </summary>
    public sealed class FPCharacterController2D : FPCollider2D
    {
        private FixedPointVector2 m_halfSize = new FixedPointVector2((FixedPoint64)0.4, (FixedPoint64)0.9);
        private CharacterShape2D m_shapeType = CharacterShape2D.Box;
        private FixedPoint64 m_mass = FixedPoint64.One;
        private FixedPoint64 m_maxSlopeAngle = (FixedPoint64)45;
        private FixedPoint64 m_minGroundNormalY = FixedPoint64.Cos((FixedPoint64)45 * FixedPointMath.Deg2Rad);

        internal int characterListIndex = -1;
        internal int dropThroughFrames;
        internal bool wasGrounded;

        /// <inheritdoc />
        public override ColliderType2D colliderType => ColliderType2D.CharacterController;

        /// <summary>获取或设置底层碰撞形状（默认矩形）。</summary>
        public CharacterShape2D shapeType
        {
            get => m_shapeType;
            set
            {
                if (m_shapeType == value)
                {
                    return;
                }

                m_shapeType = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置角色碰撞体半宽与半高（圆形模式以 x 为半径）。</summary>
        public FixedPointVector2 halfSize
        {
            get => m_halfSize;
            set
            {
                if (value.x.RawValue < 0 || value.y.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "角色尺寸不能小于零。");
                }

                if (m_halfSize.x.RawValue == value.x.RawValue && m_halfSize.y.RawValue == value.y.RawValue)
                {
                    return;
                }

                m_halfSize = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置角色碰撞体完整宽高。</summary>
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

        /// <summary>角色当前速度。</summary>
        public FixedPointVector2 velocity;

        /// <summary>当前物理步累计的附加力，步进后清零。</summary>
        public FixedPointVector2 force;

        /// <summary>是否应用世界重力（横版平台默认 true；俯视角 2D 可设为 false）。</summary>
        public bool useGravity { get; set; } = true;

        /// <summary>重力倍率（默认 1，横版跳跃手感可在下落阶段调大）。</summary>
        public FixedPoint64 gravityScale { get; set; } = FixedPoint64.One;

        /// <summary>最大下落速度限制（大于 0 时生效，默认 30）。</summary>
        public FixedPoint64 maxFallSpeed { get; set; } = (FixedPoint64)30;

        /// <summary>参与碰撞检测的目标层掩码（默认 -1 表示全部层）。</summary>
        public int targetLayerMask { get; set; } = -1;

        /// <summary>是否允许与单向平台发生顶部站立碰撞（默认 true）。</summary>
        public bool collideWithOneWayPlatforms { get; set; } = true;

        /// <summary>单向平台顶部判定容差，避免微小数值误差导致漏踩。</summary>
        public FixedPoint64 oneWayPlatformTolerance { get; set; } = (FixedPoint64)0.08;

        /// <summary>下坡贴地探测距离（默认 0.15，避免走下斜坡时离地抖动）。</summary>
        public FixedPoint64 groundSnapDistance { get; set; } = (FixedPoint64)0.15;

        /// <summary>获取或设置最大可行走斜坡倾角（度，范围 0~89，默认 45）。</summary>
        public FixedPoint64 maxSlopeAngle
        {
            get => m_maxSlopeAngle;
            set
            {
                var clamped = FixedPointMath.Clamp(value, FixedPoint64.Zero, (FixedPoint64)89);
                if (m_maxSlopeAngle.RawValue == clamped.RawValue)
                {
                    return;
                }

                m_maxSlopeAngle = clamped;
                m_minGroundNormalY = FixedPoint64.Cos(clamped * FixedPointMath.Deg2Rad);
            }
        }

        /// <summary>可行走地面法线 Y 分量的最小阈值。</summary>
        internal FixedPoint64 minGroundNormalY => m_minGroundNormalY;

        /// <summary>获取或设置角色质量（必须大于零）。</summary>
        public FixedPoint64 mass
        {
            get => m_mass;
            set
            {
                if (value <= FixedPoint64.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "角色质量必须大于零。");
                }

                m_mass = value;
                invMass = FixedPoint64.One / m_mass;
            }
        }

        /// <summary>获取质量倒数。</summary>
        public FixedPoint64 invMass { get; private set; } = FixedPoint64.One;

        /// <summary>本步是否处于接地状态。</summary>
        public bool isGrounded { get; internal set; }

        /// <summary>本步是否顶到天花板。</summary>
        public bool isTouchingCeiling { get; internal set; }

        /// <summary>本步是否接触左侧墙面。</summary>
        public bool isTouchingLeftWall { get; internal set; }

        /// <summary>本步是否接触右侧墙面。</summary>
        public bool isTouchingRightWall { get; internal set; }

        /// <summary>当前所站地面的单位法线（离地时为 (0, 1)）。</summary>
        public FixedPointVector2 groundNormal { get; internal set; } = FixedPointVector2.up;

        /// <summary>角色从空中落到地面时触发。</summary>
        public Action<FPCollision2D> onLanded { get; set; }

        /// <summary>角色水平撞墙时触发。</summary>
        public Action<FPCollision2D> onWallHit { get; set; }

        /// <summary>角色顶到天花板时触发。</summary>
        public Action<FPCollision2D> onCeilingHit { get; set; }

        /// <summary>创建一个 2D 角色控制器（自动标记为动态碰撞器）。</summary>
        public FPCharacterController2D()
        {
            isDynamic = true;
        }

        /// <summary>便捷工厂：创建一个位于指定位置的 2D 角色控制器。</summary>
        public static FPCharacterController2D Create(
            FixedPointVector2 position,
            FixedPointVector2 size,
            int layer = 0,
            CharacterShape2D shapeType = CharacterShape2D.Box)
        {
            var controller = new FPCharacterController2D
            {
                fpTransform = new FPTransform2D { position = position },
                layer = layer,
                shapeType = shapeType
            };
            controller.size = size;
            return controller;
        }

        /// <summary>设置水平移动速度（保留当前竖直速度，适合横版平台跳跃）。</summary>
        public void SetHorizontalVelocity(FixedPoint64 speedX)
        {
            velocity.x = speedX;
        }

        /// <summary>直接设置 XY 平面目标速度（适合俯视角 2D 或冲刺技能）。</summary>
        public void Move(FixedPointVector2 targetVelocity)
        {
            velocity = targetVelocity;
        }

        /// <summary>施加瞬时速度冲量（击退、弹跳板等）。</summary>
        public void AddImpulse(FixedPointVector2 impulse)
        {
            velocity += impulse;
        }

        /// <summary>施加持续力，在下一个物理步按质量积分到速度。</summary>
        public void AddForce(FixedPointVector2 additionalForce)
        {
            force += additionalForce;
        }

        /// <summary>
        /// 按目标跳跃高度计算精确向上的初速度并起跳（v = Sqrt(2 * |g| * h)）。
        /// </summary>
        /// <param name="jumpHeight">非负目标跳跃高度。</param>
        public void Jump(FixedPoint64 jumpHeight)
        {
            if (jumpHeight.RawValue < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(jumpHeight), "跳跃高度不能小于零。");
            }

            if (jumpHeight.RawValue == 0)
            {
                return;
            }

            var g = world != null
                ? FixedPointMath.Abs(world.Gravity.y * gravityScale)
                : FixedPointMath.Abs(FPWorld2D.DefaultGravity.y * gravityScale);
            if (g.RawValue <= 0)
            {
                return;
            }

            velocity.y = FixedPointMath.Sqrt(g * jumpHeight * (FixedPoint64)2);
            isGrounded = false;
        }

        /// <summary>主动穿透当前脚下的单向平台，在接下来指定逻辑帧数内忽略单向平台顶部阻挡。</summary>
        /// <param name="frames">忽略帧数，默认 6 帧。</param>
        public void DropThroughOneWayPlatform(int frames = 6)
        {
            if (frames <= 0)
            {
                return;
            }

            if (frames > dropThroughFrames)
            {
                dropThroughFrames = frames;
            }

            isGrounded = false;
        }

        /// <summary>获取当前形状对应的世界 AABB（Box 模式）。</summary>
        public FixedPointAABB2D ToAABB()
        {
            var hs = scaledHalfSize;
            if (m_shapeType == CharacterShape2D.Circle)
            {
                hs = new FixedPointVector2(hs.x, hs.x);
            }

            return FixedPointAABB2D.FromCenter(position, hs);
        }

        /// <summary>获取当前形状对应的世界圆形（Circle 模式）。</summary>
        public FixedPointCircle2D ToCircle()
        {
            return new FixedPointCircle2D(position, scaledHalfSize.x);
        }

        /// <summary>获取当前形状对应的世界竖直胶囊体（Capsule 模式）。</summary>
        public FixedPointCapsule2D ToCapsule()
        {
            var center = position;
            var hs = scaledHalfSize;
            var r = hs.x;
            var segHalf = hs.y > r ? hs.y - r : FixedPoint64.Zero;
            if (segHalf.RawValue == 0)
            {
                return new FixedPointCapsule2D(center, center, r);
            }

            return new FixedPointCapsule2D(
                new FixedPointVector2(center.x, center.y - segHalf),
                new FixedPointVector2(center.x, center.y + segHalf),
                r);
        }

        /// <inheritdoc />
        public override void UpdateBounds()
        {
            m_bounds = ToAABB();
        }
    }
}
