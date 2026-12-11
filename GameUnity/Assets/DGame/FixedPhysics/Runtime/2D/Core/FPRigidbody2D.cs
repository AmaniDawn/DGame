using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 2D 定点刚体，支持绑定任意 2D 碰撞器（圆、AABB、OBB、胶囊），执行确定性力积分、弹性反弹、摩擦与静态约束求解。
    /// </summary>
    public sealed class FPRigidbody2D
    {
        private static readonly FixedPoint64 RestitutionVelocityThreshold = (FixedPoint64)0.5;

        private FixedPoint64 m_mass = FixedPoint64.One;
        private FixedPoint64 m_restitution = (FixedPoint64)0.3;
        private FixedPoint64 m_friction = (FixedPoint64)0.2;
        private FixedPoint64 m_linearDamping = FixedPoint64.Zero;

        internal int rigidbodyListIndex = -1;

        /// <summary>所属的 2D 物理世界。</summary>
        public FPWorld2D world { get; internal set; }

        /// <summary>绑定的 2D 碰撞器。</summary>
        public FPCollider2D collider { get; private set; }

        /// <summary>是否启用当前刚体模拟。</summary>
        public bool enable { get; set; } = true;

        /// <summary>是否为运动学刚体（不受重力和碰撞推力影响，碰撞时视为无限质量）。</summary>
        public bool isKinematic { get; set; }

        /// <summary>是否应用世界重力（默认 true；俯视角 2D 可设为 false）。</summary>
        public bool useGravity { get; set; } = true;

        /// <summary>重力倍率（默认 1）。</summary>
        public FixedPoint64 gravityScale { get; set; } = FixedPoint64.One;

        /// <summary>碰撞检测目标层掩码（默认 -1 表示全部层）。</summary>
        public int targetLayerMask { get; set; } = -1;

        /// <summary>是否与单向平台发生顶部站立碰撞（默认 true）。</summary>
        public bool collideWithOneWayPlatforms { get; set; } = true;

        /// <summary>当前世界线速度。</summary>
        public FixedPointVector2 velocity;

        /// <summary>本物理步累积的合力，积分完成后自动清零。</summary>
        public FixedPointVector2 force;

        /// <summary>本步是否处于接地状态（接触法线向上）。</summary>
        public bool isGrounded { get; internal set; }

        /// <summary>获取或设置质量（0 表示无限质量）。</summary>
        public FixedPoint64 mass
        {
            get => m_mass;
            set
            {
                if (value.RawValue < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), "刚体质量不能小于零。");
                }

                m_mass = value;
                invMass = m_mass.RawValue == 0 ? FixedPoint64.Zero : FixedPoint64.One / m_mass;
            }
        }

        /// <summary>获取质量倒数（无限质量或运动学刚体在求解中按 0 处理）。</summary>
        public FixedPoint64 invMass { get; private set; } = FixedPoint64.One;

        /// <summary>获取有效逆质量（运动学或未启用时返回 0）。</summary>
        public FixedPoint64 effectiveInvMass => CanSimulate ? invMass : FixedPoint64.Zero;

        /// <summary>获取或设置弹性恢复系数（范围 0~1）。</summary>
        public FixedPoint64 restitution
        {
            get => m_restitution;
            set => m_restitution = FixedPointMath.Clamp01(value);
        }

        /// <summary>获取或设置切向摩擦系数（范围 0~1）。</summary>
        public FixedPoint64 friction
        {
            get => m_friction;
            set => m_friction = FixedPointMath.Clamp01(value);
        }

        /// <summary>获取或设置线性速度阻尼系数（非负，按 <c>1 - damping * dt</c> 衰减）。</summary>
        public FixedPoint64 linearDamping
        {
            get => m_linearDamping;
            set => m_linearDamping = value.RawValue < 0 ? FixedPoint64.Zero : value;
        }

        /// <summary>当前刚体是否参与动力学模拟。</summary>
        public bool CanSimulate =>
            enable && !isKinematic && collider != null && collider.enabled && invMass.RawValue > 0;

        /// <summary>创建并绑定到指定 2D 碰撞器的刚体（自动将碰撞器标记为动态）。</summary>
        public FPRigidbody2D(FPCollider2D collider)
        {
            this.collider = collider ?? throw new ArgumentNullException(nameof(collider));
            this.collider.isDynamic = true;
            this.collider.attachedRigidbody = this;
        }

        /// <summary>向刚体施加持续力（在下次步进时按质量积分到速度）。</summary>
        public void AddForce(FixedPointVector2 additionalForce)
        {
            force += additionalForce;
        }

        /// <summary>向刚体施加瞬时冲量（按质量直接改变速度）。</summary>
        public void AddImpulse(FixedPointVector2 impulse)
        {
            if (!CanSimulate)
            {
                return;
            }

            velocity += impulse * invMass;
        }

        /// <summary>将刚体立即传送到指定位置并刷新碰撞器脏标记。</summary>
        public void MovePosition(FixedPointVector2 targetPosition)
        {
            if (collider?.fpTransform == null)
            {
                return;
            }

            collider.fpTransform.position = targetPosition;
        }

        /// <summary>在步进开始时汇总外力与重力并积分到速度。</summary>
        internal void ApplyForces(FixedPointVector2 gravity, FixedPoint64 dt)
        {
            isGrounded = false;
            if (!CanSimulate)
            {
                force = FixedPointVector2.zero;
                return;
            }

            var acceleration = force * invMass;
            if (useGravity)
            {
                acceleration += gravity * gravityScale;
            }

            velocity += acceleration * dt;
            if (m_linearDamping.RawValue > 0)
            {
                var factor = FixedPoint64.One - m_linearDamping * dt;
                if (factor.RawValue < 0)
                {
                    factor = FixedPoint64.Zero;
                }

                velocity *= factor;
            }

            force = FixedPointVector2.zero;
        }

        /// <summary>按当前速度和步长更新位置。</summary>
        internal void IntegratePosition(FixedPoint64 dt)
        {
            if (!CanSimulate || collider.fpTransform == null)
            {
                return;
            }

            if (velocity.x.RawValue == 0 && velocity.y.RawValue == 0)
            {
                return;
            }

            collider.fpTransform.position += velocity * dt;
        }

        /// <summary>求解单个刚体与静态表面之间的位置分离、弹性反弹与切向摩擦。</summary>
        internal void ResolveStaticContact(in FPCollision2D collision)
        {
            if (!CanSimulate || collider.fpTransform == null)
            {
                return;
            }

            var normal = collision.normal;
            if (collision.depth.RawValue > 0)
            {
                collider.fpTransform.position += normal * collision.depth;
            }

            if (normal.y >= (FixedPoint64)0.5)
            {
                isGrounded = true;
            }

            var vn = FixedPointVector2.Dot(velocity, normal);
            if (vn.RawValue >= 0)
            {
                return;
            }

            var combinedRestitution = m_restitution >= collision.collider.restitution
                ? m_restitution
                : collision.collider.restitution;

            // 低速碰撞抑制微幅反弹，使静止物体稳定落地不抖动
            var bounce = FixedPointMath.Abs(vn) > RestitutionVelocityThreshold
                ? combinedRestitution
                : FixedPoint64.Zero;

            var jn = -(FixedPoint64.One + bounce) * vn;
            velocity += normal * jn;

            // 切向库仑摩擦
            var combinedFriction = m_friction >= collision.collider.friction
                ? m_friction
                : collision.collider.friction;
            if (combinedFriction.RawValue > 0)
            {
                var tangent = new FixedPointVector2(-normal.y, normal.x);
                var vt = FixedPointVector2.Dot(velocity, tangent);
                if (vt.RawValue != 0)
                {
                    var maxJt = jn * combinedFriction;
                    var jt = FixedPointMath.Clamp(-vt, -maxJt, maxJt);
                    velocity += tangent * jt;
                }
            }
        }

        /// <summary>求解两个动态/运动学刚体之间的成对碰撞（<paramref name="collisionBToA"/> 的法线由 B 指向 A）。</summary>
        internal static void ResolvePair(FPRigidbody2D a, FPRigidbody2D b, in FPCollision2D collisionBToA)
        {
            var invA = a.effectiveInvMass;
            var invB = b.effectiveInvMass;
            var invSum = invA + invB;
            if (invSum.RawValue <= 0)
            {
                return;
            }

            var normal = collisionBToA.normal;

            // 1. 按逆质量比例分离穿透
            if (collisionBToA.depth.RawValue > 0)
            {
                var correction = normal * (collisionBToA.depth / invSum);
                if (invA.RawValue > 0 && a.collider.fpTransform != null)
                {
                    a.collider.fpTransform.position += correction * invA;
                }

                if (invB.RawValue > 0 && b.collider.fpTransform != null)
                {
                    b.collider.fpTransform.position -= correction * invB;
                }
            }

            // 2. 法向冲量求解
            var relVel = a.velocity - b.velocity;
            var vn = FixedPointVector2.Dot(relVel, normal);
            if (vn.RawValue >= 0)
            {
                return;
            }

            var combinedRestitution = a.m_restitution >= b.m_restitution ? a.m_restitution : b.m_restitution;
            var bounce = FixedPointMath.Abs(vn) > RestitutionVelocityThreshold
                ? combinedRestitution
                : FixedPoint64.Zero;

            var jn = -(FixedPoint64.One + bounce) * vn / invSum;
            var impulseN = normal * jn;
            if (invA.RawValue > 0)
            {
                a.velocity += impulseN * invA;
            }

            if (invB.RawValue > 0)
            {
                b.velocity -= impulseN * invB;
            }

            // 3. 切向库仑摩擦
            var combinedFriction = a.m_friction >= b.m_friction ? a.m_friction : b.m_friction;
            if (combinedFriction.RawValue > 0)
            {
                var tangent = new FixedPointVector2(-normal.y, normal.x);
                var vt = FixedPointVector2.Dot(a.velocity - b.velocity, tangent);
                if (vt.RawValue != 0)
                {
                    var jt = -vt / invSum;
                    var maxJt = jn * combinedFriction;
                    jt = FixedPointMath.Clamp(jt, -maxJt, maxJt);
                    var impulseT = tangent * jt;
                    if (invA.RawValue > 0)
                    {
                        a.velocity += impulseT * invA;
                    }

                    if (invB.RawValue > 0)
                    {
                        b.velocity -= impulseT * invB;
                    }
                }
            }
        }
    }
}
