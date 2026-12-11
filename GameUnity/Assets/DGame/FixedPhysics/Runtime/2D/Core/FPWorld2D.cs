using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 独立的 XY 平面纯 2D 定点物理世界，支持横版平台跳跃（重力、斜坡、单向平台、角色控制器）、
    /// 2D 刚体动力学模拟与零 GC 空间查询。
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>动静分离：静态地形与动态实体分别存入独立的 <see cref="FPFlatHashGrid2D{T}"/>，静态地形无每帧重建开销。</item>
    /// <item>横版 / 俯视角通用：默认重力为 <c>(0, -9.82)</c>；做俯视角 2D 时可将 <see cref="Gravity"/> 设为零向量或关闭单位的 <c>useGravity</c>。</item>
    /// <item>帧同步确定性：每个房间独立持有实例，按单调递增 <c>colliderId</c> 保证遍历和碰撞配对顺序完全稳定；不支持并发读写。</item>
    /// </list>
    /// </remarks>
    public sealed class FPWorld2D
    {
        private static readonly List<WeakReference<FPWorld2D>> s_activeWorlds = new List<WeakReference<FPWorld2D>>();

        /// <summary>未指定步长时的默认物理步长（秒，约 30Hz）。</summary>
        public const double DefaultDeltaTime = 0.0333;

        /// <summary>默认 2D 重力加速度（XY 平面向下）。</summary>
        public static readonly FixedPointVector2 DefaultGravity = new FixedPointVector2(FixedPoint64.Zero, (FixedPoint64)(-9.82));

        private static readonly FixedPoint64 MinWallNormalX = (FixedPoint64)0.5;
        private static readonly FixedPoint64 SkinEpsilon = FixedPoint64.EN4;
        private const int StaticSolverIterations = 2;

        private readonly FPFlatHashGrid2D<FPCollider2D> m_staticGrid;
        private readonly FPFlatHashGrid2D<FPCollider2D> m_dynamicGrid;
        private readonly List<FPCollider2D> m_colliders = new List<FPCollider2D>(64);
        private readonly List<FPCollider2D> m_dirtyColliders = new List<FPCollider2D>(32);
        private readonly List<FPRigidbody2D> m_rigidbodies = new List<FPRigidbody2D>(32);
        private readonly List<FPCharacterController2D> m_characters = new List<FPCharacterController2D>(16);

        // 复用查询缓冲以保持零 GC 分配
        private readonly List<FPCollider2D> m_candidateBuffer = new List<FPCollider2D>(64);
        private readonly List<FPCollider2D> m_auxCandidateBuffer = new List<FPCollider2D>(64);
        private readonly List<FPCollision2D> m_internalCollisions = new List<FPCollision2D>(16);

        private int m_nextColliderId = 1;
        private int m_staticCount;
        private int m_dynamicCount;

        /// <summary>获取或设置当前物理世界的重力加速度（默认 (0, -9.82)）。</summary>
        public FixedPointVector2 Gravity { get; set; }

        /// <summary>获取每次步进使用的固定时间步长。</summary>
        public FixedPoint64 DeltaTime { get; private set; }

        /// <summary>获取当前物理世界已经模拟的累计时间。</summary>
        public FixedPoint64 TimeSinceStart { get; private set; }

        /// <summary>获取已完成的物理步进帧数。</summary>
        public int Frame { get; private set; }

        /// <summary>获取当前物理世界独占的确定性随机源。</summary>
        public FixedPointRandom Random { get; private set; }

        /// <summary>获取当前已注册的 2D 碰撞器总数。</summary>
        public int ColliderCount => m_colliders.Count;

        /// <summary>获取静态 2D 碰撞器数量。</summary>
        public int StaticColliderCount => m_staticCount;

        /// <summary>获取动态 2D 碰撞器数量。</summary>
        public int DynamicColliderCount => m_dynamicCount;

        /// <summary>获取已注册的 2D 刚体数量。</summary>
        public int RigidbodyCount => m_rigidbodies.Count;

        /// <summary>获取已注册的 2D 角色控制器数量。</summary>
        public int CharacterCount => m_characters.Count;

        /// <summary>获取全部已注册碰撞器的只读视图。</summary>
        public IReadOnlyList<FPCollider2D> Colliders => m_colliders;

        /// <summary>
        /// 创建一个独立的 2D 定点物理世界。
        /// </summary>
        /// <param name="cellSize">空间哈希网格单元格边长（自动向上取 2 的幂，默认 4）。</param>
        /// <param name="seed">确定性随机种子，双端须保持一致。</param>
        /// <param name="deltaTime">固定时间步长；传默认值时采用 <see cref="DefaultDeltaTime"/>。</param>
        /// <param name="gravity">重力加速度；传 null 时使用 <see cref="DefaultGravity"/>。</param>
        public FPWorld2D(
            FixedPoint64 cellSize = default,
            int seed = 0,
            FixedPoint64 deltaTime = default,
            FixedPointVector2? gravity = null)
        {
            var resolvedCellSize = cellSize.RawValue <= 0 ? (FixedPoint64)4 : cellSize;
            var resolvedDeltaTime = deltaTime == default ? (FixedPoint64)DefaultDeltaTime : deltaTime;
            if (resolvedDeltaTime <= FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "固定物理步长必须大于 0。");
            }

            m_staticGrid = new FPFlatHashGrid2D<FPCollider2D>(resolvedCellSize);
            m_dynamicGrid = new FPFlatHashGrid2D<FPCollider2D>(resolvedCellSize);
            DeltaTime = resolvedDeltaTime;
            Gravity = gravity ?? DefaultGravity;
            Random = new FixedPointRandom(seed);
            TrackWorld(this);
        }

        private static void TrackWorld(FPWorld2D world)
        {
            for (var i = s_activeWorlds.Count - 1; i >= 0; i--)
            {
                if (!s_activeWorlds[i].TryGetTarget(out _))
                {
                    s_activeWorlds.RemoveAt(i);
                }
            }

            s_activeWorlds.Add(new WeakReference<FPWorld2D>(world));
        }

        /// <summary>收集当前进程内仍存活的全部 2D 物理世界实例（供调试工具读取）。</summary>
        public static void GetActiveWorlds(List<FPWorld2D> results)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            results.Clear();
            for (var i = s_activeWorlds.Count - 1; i >= 0; i--)
            {
                if (s_activeWorlds[i].TryGetTarget(out var world))
                {
                    results.Add(world);
                }
                else
                {
                    s_activeWorlds.RemoveAt(i);
                }
            }
        }

        /// <summary>获取当前 2D 物理世界的只读统计快照。</summary>
        public FPPhysicsStats2D GetStats()
        {
            return new FPPhysicsStats2D(
                m_colliders.Count,
                m_staticCount,
                m_dynamicCount,
                m_rigidbodies.Count,
                m_characters.Count,
                m_dynamicGrid.CellSize);
        }

        #region 注册与注销

        /// <summary>向 2D 物理世界注册碰撞器。</summary>
        public void AddCollider(FPCollider2D collider)
        {
            if (collider == null)
            {
                throw new ArgumentNullException(nameof(collider));
            }

            if (collider.world != null)
            {
                if (ReferenceEquals(collider.world, this))
                {
                    return;
                }

                throw new InvalidOperationException("碰撞器已注册到另一个 FPWorld2D 实例。");
            }

            collider.world = this;
            collider.colliderId = m_nextColliderId++;
            collider.worldListIndex = m_colliders.Count;
            m_colliders.Add(collider);

            collider.UpdateBounds();
            collider.spatialDirty = false;
            RegisterIntoGrid(collider);

            if (collider is FPCharacterController2D character)
            {
                RegisterCharacterInternal(character);
            }
        }

        /// <summary>从 2D 物理世界移除碰撞器，返回是否成功移除。</summary>
        public bool RemoveCollider(FPCollider2D collider)
        {
            if (collider == null || !ReferenceEquals(collider.world, this))
            {
                return false;
            }

            if (collider.attachedRigidbody != null && ReferenceEquals(collider.attachedRigidbody.world, this))
            {
                RemoveRigidbody(collider.attachedRigidbody);
            }

            if (collider is FPCharacterController2D character)
            {
                UnregisterCharacterInternal(character);
            }

            UnregisterFromGrid(collider);

            var index = collider.worldListIndex;
            var lastIndex = m_colliders.Count - 1;
            if (index >= 0 && index <= lastIndex)
            {
                if (index != lastIndex)
                {
                    var moved = m_colliders[lastIndex];
                    m_colliders[index] = moved;
                    moved.worldListIndex = index;
                }

                m_colliders.RemoveAt(lastIndex);
            }

            collider.worldListIndex = -1;
            collider.colliderId = -1;
            collider.world = null;
            collider.spatialDirty = true;
            collider.inDirtyList = false;
            return true;
        }

        /// <summary>注册 2D 刚体（若其绑定的碰撞器尚未注册，会自动一并注册）。</summary>
        public void AddRigidbody(FPRigidbody2D rigidbody)
        {
            if (rigidbody == null)
            {
                throw new ArgumentNullException(nameof(rigidbody));
            }

            if (rigidbody.world != null)
            {
                if (ReferenceEquals(rigidbody.world, this))
                {
                    return;
                }

                throw new InvalidOperationException("刚体已注册到另一个 FPWorld2D 实例。");
            }

            if (rigidbody.collider != null && !ReferenceEquals(rigidbody.collider.world, this))
            {
                rigidbody.collider.isDynamic = true;
                AddCollider(rigidbody.collider);
            }

            rigidbody.world = this;
            rigidbody.rigidbodyListIndex = m_rigidbodies.Count;
            m_rigidbodies.Add(rigidbody);
        }

        /// <summary>从 2D 物理世界移除刚体（不移除其碰撞器）。</summary>
        public bool RemoveRigidbody(FPRigidbody2D rigidbody)
        {
            if (rigidbody == null || !ReferenceEquals(rigidbody.world, this))
            {
                return false;
            }

            var index = rigidbody.rigidbodyListIndex;
            var lastIndex = m_rigidbodies.Count - 1;
            if (index >= 0 && index <= lastIndex)
            {
                if (index != lastIndex)
                {
                    var moved = m_rigidbodies[lastIndex];
                    m_rigidbodies[index] = moved;
                    moved.rigidbodyListIndex = index;
                }

                m_rigidbodies.RemoveAt(lastIndex);
            }

            rigidbody.rigidbodyListIndex = -1;
            rigidbody.world = null;
            return true;
        }

        /// <summary>注册 2D 角色控制器（等价于 <see cref="AddCollider"/>，提供语义化入口）。</summary>
        public void AddCharacter(FPCharacterController2D character)
        {
            if (character == null)
            {
                throw new ArgumentNullException(nameof(character));
            }

            character.isDynamic = true;
            AddCollider(character);
        }

        /// <summary>移除 2D 角色控制器。</summary>
        public bool RemoveCharacter(FPCharacterController2D character)
        {
            return RemoveCollider(character);
        }

        /// <summary>清空全部碰撞器、刚体、角色与模拟时钟。</summary>
        public void Clear()
        {
            for (var i = 0; i < m_rigidbodies.Count; i++)
            {
                m_rigidbodies[i].rigidbodyListIndex = -1;
                m_rigidbodies[i].world = null;
            }

            m_rigidbodies.Clear();

            for (var i = 0; i < m_characters.Count; i++)
            {
                m_characters[i].characterListIndex = -1;
            }

            m_characters.Clear();

            for (var i = 0; i < m_colliders.Count; i++)
            {
                var col = m_colliders[i];
                col.worldListIndex = -1;
                col.colliderId = -1;
                col.gridItemId = -1;
                col.world = null;
                col.spatialDirty = true;
                col.inDirtyList = false;
            }

            m_colliders.Clear();
            m_dirtyColliders.Clear();
            m_staticGrid.Clear();
            m_dynamicGrid.Clear();
            m_staticCount = 0;
            m_dynamicCount = 0;
            TimeSinceStart = FixedPoint64.Zero;
            Frame = 0;
        }

        private void RegisterCharacterInternal(FPCharacterController2D character)
        {
            if (character.characterListIndex >= 0)
            {
                return;
            }

            character.characterListIndex = m_characters.Count;
            m_characters.Add(character);
        }

        private void UnregisterCharacterInternal(FPCharacterController2D character)
        {
            var index = character.characterListIndex;
            var lastIndex = m_characters.Count - 1;
            if (index >= 0 && index <= lastIndex)
            {
                if (index != lastIndex)
                {
                    var moved = m_characters[lastIndex];
                    m_characters[index] = moved;
                    moved.characterListIndex = index;
                }

                m_characters.RemoveAt(lastIndex);
            }

            character.characterListIndex = -1;
        }

        private void RegisterIntoGrid(FPCollider2D collider)
        {
            var grid = collider.isDynamic ? m_dynamicGrid : m_staticGrid;
            if (collider is FPCircleCollider2D circle)
            {
                collider.gridItemId = grid.Register(collider, circle.position, circle.scaledRadius);
            }
            else if (collider is FPCharacterController2D character && character.shapeType == CharacterShape2D.Circle)
            {
                collider.gridItemId = grid.Register(collider, character.position, character.scaledHalfSize.x);
            }
            else
            {
                collider.gridItemId = grid.Register(collider, collider.bounds);
            }

            collider.registeredInDynamicGrid = collider.isDynamic;
            if (collider.isDynamic)
            {
                m_dynamicCount++;
            }
            else
            {
                m_staticCount++;
            }
        }

        private void UnregisterFromGrid(FPCollider2D collider)
        {
            if (collider.gridItemId < 0)
            {
                return;
            }

            if (collider.registeredInDynamicGrid)
            {
                m_dynamicGrid.Remove(collider);
                m_dynamicCount--;
            }
            else
            {
                m_staticGrid.Remove(collider);
                m_staticCount--;
            }

            collider.gridItemId = -1;
        }

        internal void OnColliderDynamicChanged(FPCollider2D collider)
        {
            if (!ReferenceEquals(collider.world, this) || collider.registeredInDynamicGrid == collider.isDynamic)
            {
                return;
            }

            UnregisterFromGrid(collider);
            collider.UpdateBounds();
            collider.spatialDirty = false;
            RegisterIntoGrid(collider);
        }

        internal void MarkColliderDirty(FPCollider2D collider)
        {
            if (!ReferenceEquals(collider.world, this) || collider.inDirtyList)
            {
                return;
            }

            collider.inDirtyList = true;
            m_dirtyColliders.Add(collider);
        }

        /// <summary>手动刷新全部标脏的 2D 碰撞器空间索引。</summary>
        public void UpdateColliders()
        {
            if (m_dirtyColliders.Count == 0)
            {
                return;
            }

            for (var i = 0; i < m_dirtyColliders.Count; i++)
            {
                var collider = m_dirtyColliders[i];
                collider.inDirtyList = false;
                if (!ReferenceEquals(collider.world, this) || !collider.spatialDirty)
                {
                    continue;
                }

                UpdateSingleColliderInGrid(collider);
            }

            m_dirtyColliders.Clear();
        }

        private void UpdateSingleColliderInGrid(FPCollider2D collider)
        {
            collider.UpdateBounds();
            collider.spatialDirty = false;
            var grid = collider.registeredInDynamicGrid ? m_dynamicGrid : m_staticGrid;
            if (collider is FPCircleCollider2D circle)
            {
                grid.UpdateCircle(collider.gridItemId, circle.position, circle.scaledRadius);
            }
            else if (collider is FPCharacterController2D character && character.shapeType == CharacterShape2D.Circle)
            {
                grid.UpdateCircle(collider.gridItemId, character.position, character.scaledHalfSize.x);
            }
            else
            {
                grid.UpdateBounds(collider.gridItemId, collider.bounds);
            }
        }

        #endregion

        #region 固定步长模拟步进

        /// <summary>
        /// 推进一个固定物理步长：刷新空间索引 → 步进 2D 角色控制器 → 步进 2D 刚体并求解动/静态碰撞 → 推进时钟。
        /// </summary>
        public void OnUpdate()
        {
            UpdateColliders();

            if (m_characters.Count > 0)
            {
                StepCharacters();
            }

            if (m_rigidbodies.Count > 0)
            {
                StepRigidbodies();
            }

            TimeSinceStart += DeltaTime;
            Frame++;
        }

        private void StepCharacters()
        {
            var dt = DeltaTime;
            var charCount = m_characters.Count;

            for (var i = 0; i < charCount; i++)
            {
                var actor = m_characters[i];
                if (!actor.enabled || actor.fpTransform == null)
                {
                    continue;
                }

                StepSingleCharacter(actor, dt);
            }

            UpdateColliders();

            // 角色与动态碰撞体/刚体/其他角色的互推交互
            for (var i = 0; i < charCount; i++)
            {
                var actor = m_characters[i];
                if (!actor.enabled || actor.fpTransform == null)
                {
                    continue;
                }

                ResolveCharacterDynamicInteractions(actor);
            }
        }

        private void StepSingleCharacter(FPCharacterController2D actor, FixedPoint64 dt)
        {
            var wasGrounded = actor.isGrounded;
            actor.wasGrounded = wasGrounded;
            actor.isGrounded = false;
            actor.isTouchingCeiling = false;
            actor.isTouchingLeftWall = false;
            actor.isTouchingRightWall = false;
            actor.groundNormal = FixedPointVector2.up;

            if (actor.dropThroughFrames > 0)
            {
                actor.dropThroughFrames--;
            }

            // 1. 施力与重力积分
            var acceleration = actor.force * actor.invMass;
            if (actor.useGravity)
            {
                acceleration += Gravity * actor.gravityScale;
            }

            actor.velocity += acceleration * dt;
            actor.force = FixedPointVector2.zero;

            if (actor.useGravity && actor.maxFallSpeed.RawValue > 0 && actor.velocity.y < -actor.maxFallSpeed)
            {
                actor.velocity.y = -actor.maxFallSpeed;
            }

            var prevBottom = actor.bounds.min.y;
            var delta = actor.velocity * dt;

            // 2. 水平 X 轴位移与静态碰撞（斜坡抬升 / 墙体阻挡 / 忽略单向平台侧面）
            if (delta.x.RawValue != 0)
            {
                actor.fpTransform.position += new FixedPointVector2(delta.x, FixedPoint64.Zero);
                actor.UpdateBounds();
                actor.spatialDirty = false;
                ResolveCharacterHorizontalStatic(actor, ref wasGrounded);
            }

            // 3. 竖直 Y 轴位移与静态碰撞（地面 / 天花板 / 陡坡 / 单向平台顶部）
            if (delta.y.RawValue != 0 || actor.useGravity)
            {
                actor.fpTransform.position += new FixedPointVector2(FixedPoint64.Zero, delta.y);
                actor.UpdateBounds();
                actor.spatialDirty = false;
                ResolveCharacterVerticalStatic(actor, prevBottom, wasGrounded);
            }

            // 4. 下坡贴地探测：上一帧接地且未主动起跳时，向下探测 groundSnapDistance 保持平滑下坡
            if (wasGrounded && !actor.isGrounded && actor.useGravity && actor.velocity.y.RawValue <= 0 &&
                actor.groundSnapDistance.RawValue > 0)
            {
                TrySnapCharacterToGround(actor, prevBottom);
            }

            UpdateSingleColliderInGrid(actor);
        }

        private void ResolveCharacterHorizontalStatic(FPCharacterController2D actor, ref bool wasGrounded)
        {
            for (var iter = 0; iter < StaticSolverIterations; iter++)
            {
                var queryBounds = actor.bounds;
                m_candidateBuffer.Clear();
                m_staticGrid.QueryAABB(queryBounds, m_candidateBuffer);

                var resolvedAny = false;
                for (var i = 0; i < m_candidateBuffer.Count; i++)
                {
                    var other = m_candidateBuffer[i];
                    if (!CanCharacterCollideWith(actor, other))
                    {
                        continue;
                    }

                    if (other.isTrigger)
                    {
                        other.onTrigger?.Invoke(actor);
                        continue;
                    }

                    // 水平方向始终忽略单向平台
                    if (other.isOneWayPlatform)
                    {
                        continue;
                    }

                    if (!TestColliderPair(actor, other, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    resolvedAny = true;

                    // 可行走斜坡：沿 Y 轴抬升站上斜坡，不阻断水平移动
                    if (collision.normal.y >= actor.minGroundNormalY)
                    {
                        var liftY = collision.normal.y.RawValue > 0
                            ? collision.depth / collision.normal.y
                            : collision.depth;
                        actor.fpTransform.position += new FixedPointVector2(FixedPoint64.Zero, liftY);
                        actor.isGrounded = true;
                        actor.groundNormal = collision.normal;
                        if (actor.velocity.y.RawValue < 0)
                        {
                            actor.velocity.y = FixedPoint64.Zero;
                        }
                    }
                    else
                    {
                        // 墙面或不可走陡坡：沿法线推出
                        actor.fpTransform.position += collision.normal * collision.depth;
                        if (collision.normal.x >= MinWallNormalX)
                        {
                            actor.isTouchingLeftWall = true;
                            if (actor.velocity.x.RawValue < 0)
                            {
                                actor.velocity.x = FixedPoint64.Zero;
                            }

                            actor.onWallHit?.Invoke(collision);
                        }
                        else if (collision.normal.x <= -MinWallNormalX)
                        {
                            actor.isTouchingRightWall = true;
                            if (actor.velocity.x.RawValue > 0)
                            {
                                actor.velocity.x = FixedPoint64.Zero;
                            }

                            actor.onWallHit?.Invoke(collision);
                        }
                    }

                    actor.onCollide?.Invoke(collision);
                    actor.UpdateBounds();
                    actor.spatialDirty = false;
                }

                if (!resolvedAny)
                {
                    break;
                }
            }
        }

        private void ResolveCharacterVerticalStatic(
            FPCharacterController2D actor,
            FixedPoint64 prevBottom,
            bool wasGrounded)
        {
            for (var iter = 0; iter < StaticSolverIterations; iter++)
            {
                var queryBounds = actor.bounds;
                m_candidateBuffer.Clear();
                m_staticGrid.QueryAABB(queryBounds, m_candidateBuffer);

                var resolvedAny = false;
                for (var i = 0; i < m_candidateBuffer.Count; i++)
                {
                    var other = m_candidateBuffer[i];
                    if (!CanCharacterCollideWith(actor, other))
                    {
                        continue;
                    }

                    if (other.isTrigger)
                    {
                        other.onTrigger?.Invoke(actor);
                        continue;
                    }

                    if (other.isOneWayPlatform)
                    {
                        if (!ShouldCollideOneWayPlatform(actor, other, prevBottom))
                        {
                            continue;
                        }
                    }

                    if (!TestColliderPair(actor, other, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    // 单向平台只响应法线向上的顶部接触
                    if (other.isOneWayPlatform && collision.normal.y < actor.minGroundNormalY)
                    {
                        continue;
                    }

                    resolvedAny = true;

                    if (collision.normal.y >= actor.minGroundNormalY)
                    {
                        actor.fpTransform.position += collision.normal * collision.depth;
                        actor.isGrounded = true;
                        actor.groundNormal = collision.normal;
                        if (actor.velocity.y.RawValue < 0)
                        {
                            actor.velocity.y = FixedPoint64.Zero;
                        }

                        if (!wasGrounded)
                        {
                            wasGrounded = true;
                            actor.onLanded?.Invoke(collision);
                        }
                    }
                    else if (collision.normal.y <= -actor.minGroundNormalY)
                    {
                        actor.fpTransform.position += collision.normal * collision.depth;
                        actor.isTouchingCeiling = true;
                        if (actor.velocity.y.RawValue > 0)
                        {
                            actor.velocity.y = FixedPoint64.Zero;
                        }

                        actor.onCeilingHit?.Invoke(collision);
                    }
                    else
                    {
                        actor.fpTransform.position += collision.normal * collision.depth;
                    }

                    actor.onCollide?.Invoke(collision);
                    actor.UpdateBounds();
                    actor.spatialDirty = false;
                }

                if (!resolvedAny)
                {
                    break;
                }
            }
        }

        private void TrySnapCharacterToGround(FPCharacterController2D actor, FixedPoint64 prevBottom)
        {
            var originalPos = actor.fpTransform.position;
            actor.fpTransform.position = new FixedPointVector2(originalPos.x, originalPos.y - actor.groundSnapDistance);
            actor.UpdateBounds();
            actor.spatialDirty = false;

            m_candidateBuffer.Clear();
            m_staticGrid.QueryAABB(actor.bounds, m_candidateBuffer);

            var snapped = false;
            var bestY = originalPos.y - actor.groundSnapDistance;
            var bestNormal = FixedPointVector2.up;

            for (var i = 0; i < m_candidateBuffer.Count; i++)
            {
                var other = m_candidateBuffer[i];
                if (!CanCharacterCollideWith(actor, other) || other.isTrigger)
                {
                    continue;
                }

                if (other.isOneWayPlatform && !ShouldCollideOneWayPlatform(actor, other, prevBottom))
                {
                    continue;
                }

                if (!TestColliderPair(actor, other, out var collision) ||
                    collision.depth.RawValue <= 0 ||
                    collision.normal.y < actor.minGroundNormalY)
                {
                    continue;
                }

                var candidateY = actor.fpTransform.position.y + collision.normal.y * collision.depth;
                if (candidateY <= originalPos.y + SkinEpsilon && (!snapped || candidateY > bestY))
                {
                    snapped = true;
                    bestY = candidateY;
                    bestNormal = collision.normal;
                }
            }

            if (snapped)
            {
                actor.fpTransform.position = new FixedPointVector2(originalPos.x, bestY);
                actor.isGrounded = true;
                actor.groundNormal = bestNormal;
                if (actor.velocity.y.RawValue < 0)
                {
                    actor.velocity.y = FixedPoint64.Zero;
                }
            }
            else
            {
                actor.fpTransform.position = originalPos;
            }

            actor.UpdateBounds();
            actor.spatialDirty = false;
        }

        private void ResolveCharacterDynamicInteractions(FPCharacterController2D actor)
        {
            m_candidateBuffer.Clear();
            m_dynamicGrid.QueryAABB(actor.bounds, m_candidateBuffer);

            for (var i = 0; i < m_candidateBuffer.Count; i++)
            {
                var other = m_candidateBuffer[i];
                if (ReferenceEquals(other, actor) || !CanCharacterCollideWith(actor, other))
                {
                    continue;
                }

                if (other.isTrigger)
                {
                    if (TestColliderPair(actor, other, out _))
                    {
                        other.onTrigger?.Invoke(actor);
                    }

                    continue;
                }

                if (other is FPCharacterController2D otherActor)
                {
                    if (otherActor.colliderId <= actor.colliderId)
                    {
                        continue;
                    }

                    if (!TestColliderPair(actor, otherActor, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    var invSum = actor.invMass + otherActor.invMass;
                    if (invSum.RawValue > 0)
                    {
                        var correction = collision.normal * (collision.depth / invSum);
                        actor.fpTransform.position += correction * actor.invMass;
                        otherActor.fpTransform.position -= correction * otherActor.invMass;
                    }

                    actor.onCollide?.Invoke(collision);
                    var flipped = FlipCollision(collision, actor);
                    otherActor.onCollide?.Invoke(flipped);
                    continue;
                }

                var rb = other.attachedRigidbody;
                if (rb != null)
                {
                    if (!TestColliderPair(actor, other, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    var invA = actor.invMass;
                    var invB = rb.effectiveInvMass;
                    var invSum = invA + invB;
                    if (invSum.RawValue > 0)
                    {
                        var correction = collision.normal * (collision.depth / invSum);
                        actor.fpTransform.position += correction * invA;
                        if (invB.RawValue > 0 && other.fpTransform != null)
                        {
                            other.fpTransform.position -= correction * invB;
                        }
                    }

                    actor.onCollide?.Invoke(collision);
                    var flipped = FlipCollision(collision, actor);
                    other.onCollide?.Invoke(flipped);
                }
            }
        }

        private void StepRigidbodies()
        {
            var dt = DeltaTime;
            var rbCount = m_rigidbodies.Count;

            for (var i = 0; i < rbCount; i++)
            {
                m_rigidbodies[i].ApplyForces(Gravity, dt);
            }

            // 记录步进前各刚体底部高度，用于单向平台判定
            for (var i = 0; i < rbCount; i++)
            {
                var rb = m_rigidbodies[i];
                if (!rb.CanSimulate)
                {
                    continue;
                }

                var prevBottom = rb.collider.bounds.min.y;
                rb.IntegratePosition(dt);
                rb.collider.UpdateBounds();
                rb.collider.spatialDirty = false;
                SolveRigidbodyStaticConstraints(rb, prevBottom);
                UpdateSingleColliderInGrid(rb.collider);
            }

            // 动态刚体成对碰撞求解
            for (var i = 0; i < rbCount; i++)
            {
                var rb = m_rigidbodies[i];
                if (!rb.enable || rb.collider == null || !rb.collider.enabled || rb.collider.isTrigger)
                {
                    continue;
                }

                m_candidateBuffer.Clear();
                m_dynamicGrid.QueryAABB(rb.collider.bounds, m_candidateBuffer);

                for (var j = 0; j < m_candidateBuffer.Count; j++)
                {
                    var otherCol = m_candidateBuffer[j];
                    if (otherCol.colliderId <= rb.collider.colliderId || !otherCol.enabled || otherCol.isTrigger)
                    {
                        continue;
                    }

                    var otherRb = otherCol.attachedRigidbody;
                    if (otherRb == null || !otherRb.enable)
                    {
                        continue;
                    }

                    if (!GridLayerMask.ValidateLayerMask(rb.targetLayerMask, 1 << otherCol.layer) ||
                        !GridLayerMask.ValidateLayerMask(otherRb.targetLayerMask, 1 << rb.collider.layer))
                    {
                        continue;
                    }

                    if (!TestColliderPair(rb.collider, otherCol, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    FPRigidbody2D.ResolvePair(rb, otherRb, in collision);
                    rb.collider.onCollide?.Invoke(collision);
                    var flipped = FlipCollision(collision, rb.collider);
                    otherCol.onCollide?.Invoke(flipped);
                }
            }

            UpdateColliders();
        }

        private void SolveRigidbodyStaticConstraints(FPRigidbody2D rb, FixedPoint64 prevBottom)
        {
            for (var iter = 0; iter < StaticSolverIterations; iter++)
            {
                m_candidateBuffer.Clear();
                m_staticGrid.QueryAABB(rb.collider.bounds, m_candidateBuffer);

                var resolvedAny = false;
                for (var i = 0; i < m_candidateBuffer.Count; i++)
                {
                    var other = m_candidateBuffer[i];
                    if (!other.enabled || !GridLayerMask.ValidateLayerMask(rb.targetLayerMask, 1 << other.layer))
                    {
                        continue;
                    }

                    if (other.isTrigger)
                    {
                        if (TestColliderPair(rb.collider, other, out _))
                        {
                            other.onTrigger?.Invoke(rb.collider);
                        }

                        continue;
                    }

                    if (other.isOneWayPlatform)
                    {
                        if (!rb.collideWithOneWayPlatforms || rb.velocity.y.RawValue > 0)
                        {
                            continue;
                        }

                        var platformTop = other.bounds.max.y;
                        if (prevBottom < platformTop - (FixedPoint64)0.08)
                        {
                            continue;
                        }
                    }

                    if (!TestColliderPair(rb.collider, other, out var collision) || collision.depth.RawValue <= 0)
                    {
                        continue;
                    }

                    if (other.isOneWayPlatform && collision.normal.y < (FixedPoint64)0.5)
                    {
                        continue;
                    }

                    resolvedAny = true;
                    rb.ResolveStaticContact(in collision);
                    rb.collider.onCollide?.Invoke(collision);
                    rb.collider.UpdateBounds();
                    rb.collider.spatialDirty = false;
                }

                if (!resolvedAny)
                {
                    break;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CanCharacterCollideWith(FPCharacterController2D actor, FPCollider2D other)
        {
            return other != null && other.enabled &&
                   GridLayerMask.ValidateLayerMask(actor.targetLayerMask, 1 << other.layer);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ShouldCollideOneWayPlatform(
            FPCharacterController2D actor,
            FPCollider2D platform,
            FixedPoint64 prevBottom)
        {
            if (!actor.collideWithOneWayPlatforms || actor.dropThroughFrames > 0 || actor.velocity.y.RawValue > 0)
            {
                return false;
            }

            var platformTop = platform.bounds.max.y;
            return prevBottom >= platformTop - actor.oneWayPlatformTolerance;
        }

        #endregion

        #region 空间查询与轻量移动

        /// <summary>查找与指定圆形区域重叠的 2D 碰撞器（复用调用方列表，零堆分配）。</summary>
        public int OverlapCircle(
            FixedPointVector2 center,
            FixedPoint64 radius,
            List<FPCollider2D> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            var circle = new FixedPointCircle2D(center, radius);
            var queryBounds = circle.bounds;
            var added = 0;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                added += CollectCircleOverlaps(m_staticGrid, circle, queryBounds, results, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                added += CollectCircleOverlaps(m_dynamicGrid, circle, queryBounds, results, layerMask, includeTrigger);
            }

            return added;
        }

        /// <summary>查找与指定 AABB 重叠的 2D 碰撞器（复用调用方列表，零堆分配）。</summary>
        public int OverlapAABB(
            FixedPointAABB2D box,
            List<FPCollider2D> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            var added = 0;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                added += CollectAabbOverlaps(m_staticGrid, box, results, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                added += CollectAabbOverlaps(m_dynamicGrid, box, results, layerMask, includeTrigger);
            }

            return added;
        }

        /// <summary>查找与指定有向矩形（OBB）重叠的 2D 碰撞器（复用调用方列表，零堆分配）。</summary>
        public int OverlapOBB(
            FixedPointOBB2D obb,
            List<FPCollider2D> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            var queryBounds = obb.ToAABB();
            var added = 0;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                added += CollectObbOverlaps(m_staticGrid, obb, queryBounds, results, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                added += CollectObbOverlaps(m_dynamicGrid, obb, queryBounds, results, layerMask, includeTrigger);
            }

            return added;
        }

        /// <summary>查找与指定 2D 胶囊体重叠的 2D 碰撞器（复用调用方列表，零堆分配）。</summary>
        public int OverlapCapsule(
            FixedPointCapsule2D capsule,
            List<FPCollider2D> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            var queryBounds = capsule.bounds;
            var added = 0;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                added += CollectCapsuleOverlaps(m_staticGrid, capsule, queryBounds, results, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                added += CollectCapsuleOverlaps(m_dynamicGrid, capsule, queryBounds, results, layerMask, includeTrigger);
            }

            return added;
        }

        /// <summary>查找与指定 2D 扇形区域重叠的碰撞器（复用调用方列表，零堆分配）。</summary>
        public int OverlapSector(
            FixedPointSector2D sector,
            List<FPCollider2D> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            var circle = new FixedPointCircle2D(sector.center, sector.radius);
            var queryBounds = circle.bounds;
            var added = 0;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                added += CollectSectorOverlaps(m_staticGrid, sector, queryBounds, results, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                added += CollectSectorOverlaps(m_dynamicGrid, sector, queryBounds, results, layerMask, includeTrigger);
            }

            return added;
        }

        /// <summary>以指定 2D 碰撞器作为查询体，输出所有精确碰撞接触信息。</summary>
        public int OverlapCollider(
            FPCollider2D queryCollider,
            List<FPCollision2D> collisions,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            if (queryCollider == null)
            {
                throw new ArgumentNullException(nameof(queryCollider));
            }

            if (collisions == null)
            {
                throw new ArgumentNullException(nameof(collisions));
            }

            UpdateColliders();
            collisions.Clear();
            var queryBounds = queryCollider.bounds;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                CollectColliderCollisions(m_staticGrid, queryCollider, queryBounds, collisions, layerMask, includeTrigger);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                CollectColliderCollisions(m_dynamicGrid, queryCollider, queryBounds, collisions, layerMask, includeTrigger);
            }

            return collisions.Count;
        }

        /// <summary>在 XY 平面上发射 2D 射线（基于 2D DDA 网格步进，命中后实时收紧步进距离）。</summary>
        public bool Raycast(
            FixedPointVector2 origin,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out FPRaycastHit2D hit,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider2D ignoreCollider = null,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            hit = default;
            if (length.RawValue < 0)
            {
                return false;
            }

            var unitDir = FixedPointIntersection2D.SafeNormalize(direction, out var dirLen);
            if (dirLen.RawValue <= 0)
            {
                return false;
            }

            UpdateColliders();
            var visitor = new RaycastGridVisitor
            {
                Origin = origin,
                UnitDir = unitDir,
                LayerMask = layerMask,
                IncludeTrigger = includeTrigger,
                IgnoreCollider = ignoreCollider,
                HasHit = false,
                BestDistance = length,
                BestHit = default
            };

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                m_staticGrid.TraverseRay(origin, unitDir, visitor.BestDistance, ref visitor);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                m_dynamicGrid.TraverseRay(origin, unitDir, visitor.BestDistance, ref visitor);
            }

            if (visitor.HasHit)
            {
                hit = visitor.BestHit;
                return true;
            }

            return false;
        }

        /// <summary>查找与指定圆形区域重叠的首个 2D 碰撞器，命中后立即早退（零堆分配，适合弹幕/技能首命中）。</summary>
        public bool QueryFirstCircle(
            FixedPointVector2 center,
            FixedPoint64 radius,
            out FPCollider2D result,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider2D ignoreCollider = null,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            result = null;
            if (radius.RawValue < 0)
            {
                return false;
            }

            UpdateColliders();
            var circle = new FixedPointCircle2D(center, radius);
            var filter = new FirstCircleFilter(circle, layerMask, includeTrigger, ignoreCollider);

            if (scope != FPSpatialQueryScope.DynamicOnly &&
                m_staticGrid.QueryFirstCircle(center, radius, ref filter, out result))
            {
                return true;
            }

            if (scope != FPSpatialQueryScope.StaticOnly &&
                m_dynamicGrid.QueryFirstCircle(center, radius, ref filter, out result))
            {
                return true;
            }

            return false;
        }

        /// <summary>查找与指定 2D 胶囊体重叠的首个碰撞器，命中后立即早退（零堆分配，适合高速弹道连续检测）。</summary>
        public bool QueryFirstCapsule(
            FixedPointCapsule2D capsule,
            out FPCollider2D result,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider2D ignoreCollider = null,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            result = null;
            if (capsule.radius.RawValue < 0)
            {
                return false;
            }

            UpdateColliders();
            var filter = new FirstCapsuleFilter(capsule, layerMask, includeTrigger, ignoreCollider);

            if (scope != FPSpatialQueryScope.DynamicOnly &&
                m_staticGrid.QueryFirstCapsule(capsule, ref filter, out result))
            {
                return true;
            }

            if (scope != FPSpatialQueryScope.StaticOnly &&
                m_dynamicGrid.QueryFirstCapsule(capsule, ref filter, out result))
            {
                return true;
            }

            return false;
        }

        /// <summary>在最大半径内使用螺旋扩格查找距离最近的 2D 碰撞器（零堆分配，适合大视野索敌）。</summary>
        public bool QueryNearestCircle(
            FixedPointVector2 center,
            FixedPoint64 maxRadius,
            out FPCollider2D result,
            out FixedPoint64 distanceSqr,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider2D ignoreCollider = null,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            result = null;
            distanceSqr = FixedPoint64.MaxValue;
            if (maxRadius.RawValue < 0)
            {
                return false;
            }

            UpdateColliders();
            var filter = new ColliderQueryFilter(layerMask, includeTrigger, ignoreCollider);
            var found = false;
            var bestDistSqr = FixedPoint64.MaxValue;
            var searchRadius = maxRadius;

            if (scope != FPSpatialQueryScope.DynamicOnly &&
                m_staticGrid.QueryNearestCircle(center, searchRadius, ref filter, out var staticCol, out var staticDistSqr))
            {
                found = true;
                result = staticCol;
                bestDistSqr = staticDistSqr;
                var shrunk = FixedPointMath.Sqrt(staticDistSqr);
                if (shrunk < searchRadius)
                {
                    searchRadius = shrunk;
                }
            }

            if (scope != FPSpatialQueryScope.StaticOnly &&
                m_dynamicGrid.QueryNearestCircle(center, searchRadius, ref filter, out var dynCol, out var dynDistSqr))
            {
                if (!found ||
                    dynDistSqr.RawValue < bestDistSqr.RawValue ||
                    (dynDistSqr.RawValue == bestDistSqr.RawValue && dynCol.colliderId < result.colliderId))
                {
                    found = true;
                    result = dynCol;
                    bestDistSqr = dynDistSqr;
                }
            }

            if (found)
            {
                distanceSqr = bestDistSqr;
            }

            return found;
        }

        /// <summary>在 XY 平面上扫掠圆形，返回距离起点最近的命中结果。</summary>
        public bool CircleCast(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 direction,
            FixedPoint64 length,
            out FPRaycastHit2D hit,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider2D ignoreCollider = null,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            hit = default;
            if (radius.RawValue < 0 || length.RawValue < 0)
            {
                return false;
            }

            var unitDir = FixedPointIntersection2D.SafeNormalize(direction, out var dirLen);
            if (dirLen.RawValue <= 0)
            {
                return false;
            }

            UpdateColliders();
            var end = origin + unitDir * length;
            var sweepBounds = new FixedPointAABB2D(
                new FixedPointVector2(FixedPointMath.Min(origin.x, end.x) - radius, FixedPointMath.Min(origin.y, end.y) - radius),
                new FixedPointVector2(FixedPointMath.Max(origin.x, end.x) + radius, FixedPointMath.Max(origin.y, end.y) + radius));

            var hasHit = false;
            var bestDist = length;

            if (scope != FPSpatialQueryScope.DynamicOnly)
            {
                CircleCastInGrid(m_staticGrid, origin, radius, unitDir, sweepBounds, layerMask, includeTrigger, ignoreCollider,
                    ref hasHit, ref bestDist, ref hit);
            }

            if (scope != FPSpatialQueryScope.StaticOnly)
            {
                CircleCastInGrid(m_dynamicGrid, origin, radius, unitDir, sweepBounds, layerMask, includeTrigger, ignoreCollider,
                    ref hasHit, ref bestDist, ref hit);
            }

            return hasHit;
        }

        /// <summary>沿位移方向扫掠 2D 碰撞器，命中时停在接触面之前并返回 true。</summary>
        public bool SweepMove(
            FPCollider2D collider,
            FixedPointVector2 delta,
            out FPRaycastHit2D hit,
            int layerMask = -1)
        {
            hit = default;
            if (collider?.fpTransform == null)
            {
                return false;
            }

            var dir = FixedPointIntersection2D.SafeNormalize(delta, out var length);
            if (length <= FixedPoint64.Epsilon)
            {
                return false;
            }

            var radius = GetSweepRadius(collider);
            if (!CircleCast(collider.position, radius, dir, length, out hit, layerMask, false, collider))
            {
                collider.fpTransform.position += delta;
                return false;
            }

            var travel = hit.distance - SkinEpsilon;
            if (travel > FixedPoint64.Zero)
            {
                collider.fpTransform.position += dir * travel;
            }

            return true;
        }

        /// <summary>沿位移方向移动 2D 碰撞器，撞到障碍后把剩余位移投影到切线继续贴墙滑动（最多迭代两次）。</summary>
        public bool MoveWithSlide(FPCollider2D collider, FixedPointVector2 delta, int layerMask = -1)
        {
            if (collider?.fpTransform == null)
            {
                return false;
            }

            var radius = GetSweepRadius(collider);
            var remaining = delta;
            var moved = false;

            for (var iter = 0; iter < 2; iter++)
            {
                var dir = FixedPointIntersection2D.SafeNormalize(remaining, out var length);
                if (length <= FixedPoint64.Epsilon)
                {
                    break;
                }

                if (!CircleCast(collider.position, radius, dir, length, out var hit, layerMask, false, collider))
                {
                    collider.fpTransform.position += remaining;
                    moved = true;
                    break;
                }

                var travel = hit.distance - SkinEpsilon;
                if (travel > FixedPoint64.Zero)
                {
                    collider.fpTransform.position += dir * travel;
                    remaining -= dir * travel;
                }

                remaining -= hit.normal * FixedPointVector2.Dot(remaining, hit.normal);
                collider.fpTransform.position += hit.normal * SkinEpsilon;
                moved = true;
            }

            return moved;
        }

        /// <summary>收集当前世界中所有动态 2D 碰撞器与其他碰撞器的非触发器接触对。</summary>
        public int GetPairsNonAlloc(List<FPColliderPair2D> results, int layerMask = -1)
        {
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            UpdateColliders();
            results.Clear();

            for (var i = 0; i < m_colliders.Count; i++)
            {
                var self = m_colliders[i];
                if (!self.isDynamic || !self.enabled || self.isTrigger)
                {
                    continue;
                }

                OverlapCollider(self, m_internalCollisions, layerMask, false, FPSpatialQueryScope.All);
                for (var k = 0; k < m_internalCollisions.Count; k++)
                {
                    var other = m_internalCollisions[k].collider;
                    if (other == null || ReferenceEquals(other, self) || !other.enabled || other.isTrigger)
                    {
                        continue;
                    }

                    if (other.isDynamic && other.colliderId <= self.colliderId)
                    {
                        continue;
                    }

                    results.Add(new FPColliderPair2D(self, other));
                }
            }

            return results.Count;
        }

        /// <summary>面向俯视角群体/割草场景的动态圆形 2D 轻量软分离（复用底层半邻域配对访客，零列表分配）。</summary>
        public int ResolveDynamicCircleSeparation(int maxNeighborsPerUnit = 8, FixedPoint64 pushStrength = default)
        {
            UpdateColliders();
            var strength = pushStrength == default ? FixedPoint64.Half : pushStrength;
            var visitor = new DynamicCircleSeparationVisitor
            {
                Grid = m_dynamicGrid,
                Strength = strength,
                ResolvedPairs = 0
            };
            m_dynamicGrid.ForEachSelfCirclePair(ref visitor, maxNeighborsPerUnit);
            return visitor.ResolvedPairs;
        }

        private struct DynamicCircleSeparationVisitor : ICirclePairVisitor2D
        {
            public FPFlatHashGrid2D<FPCollider2D> Grid;
            public FixedPoint64 Strength;
            public int ResolvedPairs;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void OnPair(
                int entityA,
                int entityB,
                FixedPointVector2 delta,
                FixedPoint64 distanceSqr,
                FixedPoint64 radiusSum)
            {
                var colA = Grid.GetItem(entityA);
                var colB = Grid.GetItem(entityB);
                if (colA == null || colB == null || !colA.enabled || !colB.enabled ||
                    colA.isTrigger || colB.isTrigger || colA.layer != colB.layer ||
                    colA.fpTransform == null || colB.fpTransform == null)
                {
                    return;
                }

                // ForEachSelfCirclePair 允许相切（<=），严格重叠才推离
                if (distanceSqr >= radiusSum * radiusSum)
                {
                    return;
                }

                FixedPointVector2 push;
                if (distanceSqr.RawValue > FixedPointMath.Epsilon.RawValue)
                {
                    var dist = FixedPointMath.Sqrt(distanceSqr);
                    var scale = (radiusSum - dist) * Strength / dist;
                    push = new FixedPointVector2(delta.x * scale, delta.y * scale);
                }
                else
                {
                    push = new FixedPointVector2(radiusSum * Strength, FixedPoint64.Zero);
                }

                // delta 由 A 指向 B，因此 A 沿 -push 退离，B 沿 +push 退离
                colA.fpTransform.position -= push;
                colB.fpTransform.position += push;
                ResolvedPairs++;
            }
        }

        private struct RaycastGridVisitor : IRayVisitor2D<FPCollider2D>
        {
            public FixedPointVector2 Origin;
            public FixedPointVector2 UnitDir;
            public int LayerMask;
            public bool IncludeTrigger;
            public FPCollider2D IgnoreCollider;
            public bool HasHit;
            public FixedPoint64 BestDistance;
            public FPRaycastHit2D BestHit;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider2D col, FixedPoint64 currentMaxDistance)
            {
                if (ReferenceEquals(col, IgnoreCollider) || !MatchQueryFilter(col, LayerMask, IncludeTrigger))
                {
                    return currentMaxDistance;
                }

                if (!RaycastCollider(Origin, UnitDir, currentMaxDistance, col, out var raw))
                {
                    return currentMaxDistance;
                }

                if (!HasHit || raw.t < BestDistance)
                {
                    HasHit = true;
                    BestDistance = raw.t;
                    BestHit = new FPRaycastHit2D(col, raw.point, raw.normal, raw.t);
                    return raw.t;
                }

                return currentMaxDistance;
            }
        }

        private readonly struct ColliderQueryFilter : IItemFilter2D<FPCollider2D>
        {
            private readonly int m_layerMask;
            private readonly bool m_includeTrigger;
            private readonly FPCollider2D m_ignore;

            public ColliderQueryFilter(int layerMask, bool includeTrigger, FPCollider2D ignore)
            {
                m_layerMask = layerMask;
                m_includeTrigger = includeTrigger;
                m_ignore = ignore;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Match(FPCollider2D col)
            {
                return !ReferenceEquals(col, m_ignore) && MatchQueryFilter(col, m_layerMask, m_includeTrigger);
            }
        }

        private readonly struct FirstCircleFilter : IItemFilter2D<FPCollider2D>
        {
            private readonly FixedPointCircle2D m_circle;
            private readonly int m_layerMask;
            private readonly bool m_includeTrigger;
            private readonly FPCollider2D m_ignore;

            public FirstCircleFilter(FixedPointCircle2D circle, int layerMask, bool includeTrigger, FPCollider2D ignore)
            {
                m_circle = circle;
                m_layerMask = layerMask;
                m_includeTrigger = includeTrigger;
                m_ignore = ignore;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Match(FPCollider2D col)
            {
                if (ReferenceEquals(col, m_ignore) || !MatchQueryFilter(col, m_layerMask, m_includeTrigger))
                {
                    return false;
                }

                // 圆形和 AABB 由底层网格直接完成精确检测；OBB 和胶囊在此执行精确窄相过滤
                var shape = ResolveEffectiveShapeType(col);
                if (shape == ColliderType2D.OBB)
                {
                    return FixedPointIntersection2D.OverlapsCircleAndOBB(m_circle, ((FPBoxCollider2D)col).ToOBB());
                }

                if (shape == ColliderType2D.Capsule)
                {
                    return FixedPointIntersection2D.OverlapsCapsuleAndCircle(ExtractCapsule(col), m_circle);
                }

                return true;
            }
        }

        private readonly struct FirstCapsuleFilter : IItemFilter2D<FPCollider2D>
        {
            private readonly FixedPointCapsule2D m_capsule;
            private readonly int m_layerMask;
            private readonly bool m_includeTrigger;
            private readonly FPCollider2D m_ignore;

            public FirstCapsuleFilter(FixedPointCapsule2D capsule, int layerMask, bool includeTrigger, FPCollider2D ignore)
            {
                m_capsule = capsule;
                m_layerMask = layerMask;
                m_includeTrigger = includeTrigger;
                m_ignore = ignore;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Match(FPCollider2D col)
            {
                if (ReferenceEquals(col, m_ignore) || !MatchQueryFilter(col, m_layerMask, m_includeTrigger))
                {
                    return false;
                }

                var shape = ResolveEffectiveShapeType(col);
                if (shape == ColliderType2D.OBB)
                {
                    return FixedPointIntersection2D.OverlapsCapsuleAndOBB(m_capsule, ((FPBoxCollider2D)col).ToOBB());
                }

                if (shape == ColliderType2D.Capsule)
                {
                    return FixedPointIntersection2D.OverlapsCapsuleAndCapsule(m_capsule, ExtractCapsule(col));
                }

                return true;
            }
        }

        #endregion

        #region 内部查询分发与窄相求交

        private int CollectCircleOverlaps(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointCircle2D circle,
            FixedPointAABB2D queryBounds,
            List<FPCollider2D> results,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(queryBounds, m_auxCandidateBuffer);
            var added = 0;

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (!MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                if (OverlapsCircleWithCollider(circle, col))
                {
                    results.Add(col);
                    added++;
                }
            }

            return added;
        }

        private int CollectAabbOverlaps(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointAABB2D box,
            List<FPCollider2D> results,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(box, m_auxCandidateBuffer);
            var added = 0;

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (!MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                if (OverlapsAabbWithCollider(box, col))
                {
                    results.Add(col);
                    added++;
                }
            }

            return added;
        }

        private int CollectObbOverlaps(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointOBB2D obb,
            FixedPointAABB2D queryBounds,
            List<FPCollider2D> results,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(queryBounds, m_auxCandidateBuffer);
            var added = 0;

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (!MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                if (OverlapsObbWithCollider(obb, col))
                {
                    results.Add(col);
                    added++;
                }
            }

            return added;
        }

        private int CollectCapsuleOverlaps(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointCapsule2D capsule,
            FixedPointAABB2D queryBounds,
            List<FPCollider2D> results,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(queryBounds, m_auxCandidateBuffer);
            var added = 0;

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (!MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                if (OverlapsCapsuleWithCollider(capsule, col))
                {
                    results.Add(col);
                    added++;
                }
            }

            return added;
        }

        private int CollectSectorOverlaps(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointSector2D sector,
            FixedPointAABB2D queryBounds,
            List<FPCollider2D> results,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(queryBounds, m_auxCandidateBuffer);
            var added = 0;

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (!MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                var hit = col is FPCircleCollider2D circle
                    ? FixedPointIntersection2D.OverlapsSectorAndCircle(sector, circle.ToCircle())
                    : FixedPointIntersection2D.OverlapsSectorAndAABB(sector, col.bounds);
                if (hit)
                {
                    results.Add(col);
                    added++;
                }
            }

            return added;
        }

        private void CollectColliderCollisions(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FPCollider2D queryCollider,
            FixedPointAABB2D queryBounds,
            List<FPCollision2D> collisions,
            int layerMask,
            bool includeTrigger)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(queryBounds, m_auxCandidateBuffer);

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var other = m_auxCandidateBuffer[i];
                if (ReferenceEquals(other, queryCollider) || !MatchQueryFilter(other, layerMask, includeTrigger))
                {
                    continue;
                }

                if (TestColliderPair(queryCollider, other, out var collision))
                {
                    collisions.Add(collision);
                }
            }
        }

        private void CircleCastInGrid(
            FPFlatHashGrid2D<FPCollider2D> grid,
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 unitDir,
            FixedPointAABB2D sweepBounds,
            int layerMask,
            bool includeTrigger,
            FPCollider2D ignoreCollider,
            ref bool hasHit,
            ref FixedPoint64 bestDist,
            ref FPRaycastHit2D bestHit)
        {
            m_auxCandidateBuffer.Clear();
            grid.QueryAABB(sweepBounds, m_auxCandidateBuffer);

            for (var i = 0; i < m_auxCandidateBuffer.Count; i++)
            {
                var col = m_auxCandidateBuffer[i];
                if (ReferenceEquals(col, ignoreCollider) || !MatchQueryFilter(col, layerMask, includeTrigger))
                {
                    continue;
                }

                if (!SweepCircleCollider(origin, radius, unitDir, bestDist, col, out var raw))
                {
                    continue;
                }

                if (!hasHit || raw.t < bestDist)
                {
                    hasHit = true;
                    bestDist = raw.t;
                    bestHit = new FPRaycastHit2D(col, raw.point, raw.normal, raw.t);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool MatchQueryFilter(FPCollider2D col, int layerMask, bool includeTrigger)
        {
            if (col == null || !col.enabled)
            {
                return false;
            }

            if (!includeTrigger && col.isTrigger)
            {
                return false;
            }

            return GridLayerMask.ValidateLayerMask(layerMask, 1 << col.layer);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FixedPoint64 GetSweepRadius(FPCollider2D collider)
        {
            if (collider is FPCircleCollider2D circle)
            {
                return circle.scaledRadius;
            }

            if (collider is FPCapsuleCollider2D capsule)
            {
                return capsule.scaledRadius;
            }

            if (collider is FPCharacterController2D character)
            {
                return character.scaledHalfSize.x;
            }

            return FixedPoint64.Zero;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ColliderType2D ResolveEffectiveShapeType(FPCollider2D collider)
        {
            if (collider is FPCharacterController2D character)
            {
                switch (character.shapeType)
                {
                    case CharacterShape2D.Circle:
                        return ColliderType2D.Circle;
                    case CharacterShape2D.Capsule:
                        return ColliderType2D.Capsule;
                    default:
                        return ColliderType2D.AABB;
                }
            }

            return collider.colliderType;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FixedPointCircle2D ExtractCircle(FPCollider2D collider)
        {
            return collider is FPCircleCollider2D circle
                ? circle.ToCircle()
                : ((FPCharacterController2D)collider).ToCircle();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FixedPointAABB2D ExtractAABB(FPCollider2D collider)
        {
            return collider is FPAABBCollider2D box
                ? box.ToAABB()
                : ((FPCharacterController2D)collider).ToAABB();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FixedPointCapsule2D ExtractCapsule(FPCollider2D collider)
        {
            return collider is FPCapsuleCollider2D capsule
                ? capsule.ToCapsule()
                : ((FPCharacterController2D)collider).ToCapsule();
        }

        private static bool OverlapsCircleWithCollider(FixedPointCircle2D circle, FPCollider2D col)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.OverlapsCircleAndCircle(circle, ExtractCircle(col));
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.OverlapsCircleAndAABB(circle, ExtractAABB(col));
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.OverlapsCircleAndOBB(circle, ((FPBoxCollider2D)col).ToOBB());
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.OverlapsCapsuleAndCircle(ExtractCapsule(col), circle);
                default:
                    return false;
            }
        }

        private static bool OverlapsAabbWithCollider(FixedPointAABB2D box, FPCollider2D col)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.OverlapsCircleAndAABB(ExtractCircle(col), box);
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.OverlapsAABBAndAABB(box, ExtractAABB(col));
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.OverlapsAABBAndOBB(box, ((FPBoxCollider2D)col).ToOBB());
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.OverlapsCapsuleAndAABB(ExtractCapsule(col), box);
                default:
                    return false;
            }
        }

        private static bool OverlapsObbWithCollider(FixedPointOBB2D obb, FPCollider2D col)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.OverlapsCircleAndOBB(ExtractCircle(col), obb);
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.OverlapsAABBAndOBB(ExtractAABB(col), obb);
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.OverlapsOBBAndOBB(obb, ((FPBoxCollider2D)col).ToOBB());
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.OverlapsCapsuleAndOBB(ExtractCapsule(col), obb);
                default:
                    return false;
            }
        }

        private static bool OverlapsCapsuleWithCollider(FixedPointCapsule2D capsule, FPCollider2D col)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.OverlapsCapsuleAndCircle(capsule, ExtractCircle(col));
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.OverlapsCapsuleAndAABB(capsule, ExtractAABB(col));
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.OverlapsCapsuleAndOBB(capsule, ((FPBoxCollider2D)col).ToOBB());
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.OverlapsCapsuleAndCapsule(capsule, ExtractCapsule(col));
                default:
                    return false;
            }
        }

        private static bool RaycastCollider(
            FixedPointVector2 origin,
            FixedPointVector2 unitDir,
            FixedPoint64 length,
            FPCollider2D col,
            out FixedPointCollision2D collision)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.RayAndCircle(origin, unitDir, length, ExtractCircle(col), out collision);
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.RayAndAABB(origin, unitDir, length, ExtractAABB(col), out collision);
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.RayAndOBB(origin, unitDir, length, ((FPBoxCollider2D)col).ToOBB(), out collision);
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.RayAndCapsule(origin, unitDir, length, ExtractCapsule(col), out collision);
                default:
                    collision = default;
                    return false;
            }
        }

        private static bool SweepCircleCollider(
            FixedPointVector2 origin,
            FixedPoint64 radius,
            FixedPointVector2 unitDir,
            FixedPoint64 length,
            FPCollider2D col,
            out FixedPointCollision2D collision)
        {
            switch (ResolveEffectiveShapeType(col))
            {
                case ColliderType2D.Circle:
                    return FixedPointIntersection2D.SweepCircleAndCircle(origin, radius, unitDir, length, ExtractCircle(col), out collision);
                case ColliderType2D.AABB:
                    return FixedPointIntersection2D.SweepCircleAndAABB(origin, radius, unitDir, length, ExtractAABB(col), out collision);
                case ColliderType2D.OBB:
                    return FixedPointIntersection2D.SweepCircleAndOBB(origin, radius, unitDir, length, ((FPBoxCollider2D)col).ToOBB(), out collision);
                case ColliderType2D.Capsule:
                    return FixedPointIntersection2D.SweepCircleAndCapsule(origin, radius, unitDir, length, ExtractCapsule(col), out collision);
                default:
                    collision = default;
                    return false;
            }
        }

        /// <summary>
        /// 精确检测两个 2D 碰撞器是否重叠，并输出由 <paramref name="b"/> 指向 <paramref name="a"/> 的分离法线与穿透深度。
        /// </summary>
        public static bool TestColliderPair(FPCollider2D a, FPCollider2D b, out FPCollision2D collision)
        {
            collision = default;
            if (a == null || b == null)
            {
                return false;
            }

            var typeA = ResolveEffectiveShapeType(a);
            var typeB = ResolveEffectiveShapeType(b);

            FixedPointCollision2D raw;
            bool hit;
            bool negateNormal;

            switch (typeA)
            {
                case ColliderType2D.Circle:
                {
                    var circleA = ExtractCircle(a);
                    switch (typeB)
                    {
                        case ColliderType2D.Circle:
                            hit = FixedPointIntersection2D.CircleAndCircle(circleA, ExtractCircle(b), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.AABB:
                            hit = FixedPointIntersection2D.CircleAndAABB(circleA, ExtractAABB(b), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.OBB:
                            hit = FixedPointIntersection2D.CircleAndOBB(circleA, ((FPBoxCollider2D)b).ToOBB(), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.Capsule:
                            hit = FixedPointIntersection2D.CapsuleAndCircle(ExtractCapsule(b), circleA, out raw);
                            negateNormal = false;
                            break;
                        default:
                            return false;
                    }

                    break;
                }
                case ColliderType2D.AABB:
                {
                    var boxA = ExtractAABB(a);
                    switch (typeB)
                    {
                        case ColliderType2D.Circle:
                            hit = FixedPointIntersection2D.CircleAndAABB(ExtractCircle(b), boxA, out raw);
                            negateNormal = false;
                            break;
                        case ColliderType2D.AABB:
                            hit = FixedPointIntersection2D.AABBAndAABB(boxA, ExtractAABB(b), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.OBB:
                            hit = FixedPointIntersection2D.AABBAndOBB(boxA, ((FPBoxCollider2D)b).ToOBB(), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.Capsule:
                            hit = FixedPointIntersection2D.CapsuleAndAABB(ExtractCapsule(b), boxA, out raw);
                            negateNormal = false;
                            break;
                        default:
                            return false;
                    }

                    break;
                }
                case ColliderType2D.OBB:
                {
                    var obbA = ((FPBoxCollider2D)a).ToOBB();
                    switch (typeB)
                    {
                        case ColliderType2D.Circle:
                            hit = FixedPointIntersection2D.CircleAndOBB(ExtractCircle(b), obbA, out raw);
                            negateNormal = false;
                            break;
                        case ColliderType2D.AABB:
                            hit = FixedPointIntersection2D.AABBAndOBB(ExtractAABB(b), obbA, out raw);
                            negateNormal = false;
                            break;
                        case ColliderType2D.OBB:
                            hit = FixedPointIntersection2D.OBBAndOBB(obbA, ((FPBoxCollider2D)b).ToOBB(), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.Capsule:
                            hit = FixedPointIntersection2D.CapsuleAndOBB(ExtractCapsule(b), obbA, out raw);
                            negateNormal = false;
                            break;
                        default:
                            return false;
                    }

                    break;
                }
                case ColliderType2D.Capsule:
                {
                    var capA = ExtractCapsule(a);
                    switch (typeB)
                    {
                        case ColliderType2D.Circle:
                            hit = FixedPointIntersection2D.CapsuleAndCircle(capA, ExtractCircle(b), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.AABB:
                            hit = FixedPointIntersection2D.CapsuleAndAABB(capA, ExtractAABB(b), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.OBB:
                            hit = FixedPointIntersection2D.CapsuleAndOBB(capA, ((FPBoxCollider2D)b).ToOBB(), out raw);
                            negateNormal = true;
                            break;
                        case ColliderType2D.Capsule:
                            hit = FixedPointIntersection2D.CapsuleAndCapsule(capA, ExtractCapsule(b), out raw);
                            negateNormal = true;
                            break;
                        default:
                            return false;
                    }

                    break;
                }
                default:
                    return false;
            }

            if (!hit)
            {
                return false;
            }

            collision.hit = true;
            collision.collider = b;
            collision.normal = negateNormal ? -raw.normal : raw.normal;
            collision.depth = raw.depth;
            collision.point = raw.point;
            collision.t = raw.t;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static FPCollision2D FlipCollision(in FPCollision2D collision, FPCollider2D newCollider)
        {
            return new FPCollision2D
            {
                hit = collision.hit,
                collider = newCollider,
                normal = -collision.normal,
                depth = collision.depth,
                point = collision.point,
                t = collision.t
            };
        }

        #endregion
    }
}
