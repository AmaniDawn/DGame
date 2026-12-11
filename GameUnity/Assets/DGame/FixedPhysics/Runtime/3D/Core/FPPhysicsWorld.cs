using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 承载一个定点物理世界的状态、固定步长更新和空间查询。
    /// </summary>
    /// <remarks>
    /// 每个战斗世界由客户端或服务端独立持有，避免通过静态单例共享状态。
    /// 底层采用动静分离空间索引（静态扁平 BVH + 动态 BVH 或 2D 扁平空间哈希网格），
    /// 实例会复用查询缓冲以保持零 GC 分配，因此不支持并发更新或并发查询。
    /// </remarks>
    public partial class FPPhysicsWorld
    {
        private static readonly List<WeakReference<FPPhysicsWorld>> s_activeWorlds = new();

        private readonly FastList<FPTransform> m_transforms = new(0);

        /// <summary>注册此世界独立持有的定点变换。</summary>
        public void AddTransform(FPTransform transform) => m_transforms.Add(transform);

        /// <summary>解除此世界对变换的持有。</summary>
        public void RemoveTransform(FPTransform transform) => m_transforms.Remove(transform);

        /// <summary>当前物理世界中的刚体更新列表。</summary>
        internal readonly FastList<FPRigidbody> fixedPointRigidbodies = new(0);

        /// <summary>当前物理世界中的角色控制器更新列表。</summary>
        internal readonly List<FPCharacterController> fixedPointCharacterControllers = new();

        /// <summary>当前物理世界中的定点逻辑对象更新列表。</summary>
        internal readonly FastList<FPGameObject> fixedPointGameObjectFastList = new(0);

        /// <summary>获取定点物理使用的重力加速度。</summary>
        public static readonly FixedPointVector3 GravitationalAcceleration = new(0, -9.82, 0);

        /// <summary>当前物理世界使用的动静分离空间索引。</summary>
        internal FPSpatialIndex spatialIndex { get; private set; }

        /// <summary>获取当前物理世界配置的动态广相模式。</summary>
        public FPBroadphaseMode BroadphaseMode => spatialIndex.Mode;

        /// <summary>获取当前物理世界配置的逻辑边界尺寸。</summary>
        public int WorldSize => spatialIndex.WorldSize;

        /// <summary>获取当前物理世界已注册的碰撞器总数。</summary>
        public int ColliderCount => spatialIndex.Count;

        /// <summary>获取静态碰撞器数量。</summary>
        public int StaticColliderCount => spatialIndex.StaticCount;

        /// <summary>获取动态碰撞器数量。</summary>
        public int DynamicColliderCount => spatialIndex.DynamicCount;

        /// <summary>低速碰撞不产生反弹的法向速度阈值。</summary>
        private static readonly FixedPoint64 CharacterReboundThreshold = -4;

        /// <summary>将千分制配置值转换为定点数倍率的公共除数。</summary>
        public static readonly FixedPoint64 CommonDivision = 0.001;

        /// <summary>千分制配置值使用的公共倍数。</summary>
        internal const int CommonMultiple = 1000;

        /// <summary>地面判定高度使用的微小负偏移。</summary>
        private static readonly FixedPoint64 AdditionRadius = -FixedPoint64.EN4;

        /// <summary>获取每次物理更新使用的固定时间步长。</summary>
        public FixedPoint64 DeltaTime { get; private set; }

        /// <summary>获取当前物理世界已经模拟的累计时间。</summary>
        public FixedPoint64 TimeSinceStart { get; private set; }

        /// <summary>已完成的物理更新帧数。</summary>
        private int frame { get; set; }

        /// <summary>获取当前物理世界独占的确定性随机源。</summary>
        public FixedPointRandom Random { get; private set; }

        /// <summary>未指定固定步长时使用的默认秒数。</summary>
        public const double DefaultDeltaTime = 0.0333;

        /// <summary>角色和刚体约束求解期间复用的碰撞结果列表。</summary>
        private List<FPCollision> collisions = new(32);

        /// <summary>
        /// 创建独立的定点物理世界。
        /// </summary>
        /// <remarks>
        /// 使用建议：
        /// <list type="bullet">
        /// <item>
        /// <description><b>百人 MOBA / 通用 3D / 频繁射线与精细地形</b>：保持默认 <see cref="FPBroadphaseMode.DynamicBvh"/>，每房间内存约数百 KB，支持 OBB、胶囊、圆柱与网格精确检测。</description>
        /// </item>
        /// <item>
        /// <description><b>1k~10k 割草 / RTS / 大规模 2.5D 群体移动</b>：选择 <see cref="FPBroadphaseMode.FlatGrid2D"/>，<paramref name="gridCellSize"/> 建议取常见动态单位直径的 2~4 倍（如半径 0.5m 时取 4）；群体防重叠可直接调用 <see cref="ResolveDynamicSphereSeparation"/>。</description>
        /// </item>
        /// <item>
        /// <description><b>动静分离</b>：地形、墙体、固定障碍物请保持 <c>isDynamic = false</c>（落入静态扁平 BVH，无每帧维护开销）；仅移动单位设为 <c>isDynamic = true</c>。</description>
        /// </item>
        /// <item>
        /// <description><b>零 GC 与自动同步</b>：高频查询复用调用方结果列表或使用 <see cref="Raycast"/> / <c>*NonAlloc</c> 重载；修改已注册碰撞体的位置、旋转、缩放、尺寸或层后会自动标脏并在下次查询或 <see cref="OnUpdate"/> 时刷新，无需手动维护。</description>
        /// </item>
        /// <item>
        /// <description><b>帧同步与并发约束</b>：每个战斗房间独立持有一个实例，不支持多线程并发更新或并发查询；双端须保持相同的 <paramref name="seed"/>、<paramref name="deltaTime"/> 及一致的增删与更新顺序。</description>
        /// </item>
        /// </list>
        /// </remarks>
        /// <param name="worldSize">世界逻辑边界尺寸。</param>
        /// <param name="seed">确定性随机种子，两端必须传入同步种子。</param>
        /// <param name="deltaTime">固定物理步长；传入默认值时使用 <see cref="DefaultDeltaTime"/>。</param>
        /// <param name="broadphaseMode">动态碰撞体使用的空间索引策略：默认 <see cref="FPBroadphaseMode.DynamicBvh"/> 适合 MOBA/通用 3D，大规模割草/RTS 可选 <see cref="FPBroadphaseMode.FlatGrid2D"/>。</param>
        /// <param name="gridCellSize">当 <paramref name="broadphaseMode"/> 为 <see cref="FPBroadphaseMode.FlatGrid2D"/> 时使用的单元格尺寸（自动向上取 2 的幂，默认 4）。</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="worldSize"/> 或最终物理步长小于等于 0。</exception>
        public FPPhysicsWorld(
            int worldSize = 1024,
            int seed = 0,
            FixedPoint64 deltaTime = default,
            FPBroadphaseMode broadphaseMode = FPBroadphaseMode.DynamicBvh,
            int gridCellSize = 4)
        {
            if (worldSize <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(worldSize), "物理世界逻辑尺寸必须大于 0。");
            }

            var resolvedDeltaTime = deltaTime == default ? (FixedPoint64)DefaultDeltaTime : deltaTime;
            if (resolvedDeltaTime <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "固定物理步长必须大于 0。");
            }

            spatialIndex = new FPSpatialIndex(worldSize, broadphaseMode, gridCellSize);
            Random = new FixedPointRandom(seed);
            DeltaTime = resolvedDeltaTime;
            TrackWorld(this);
        }

        private static void TrackWorld(FPPhysicsWorld world)
        {
            for (var i = s_activeWorlds.Count - 1; i >= 0; i--)
            {
                if (!s_activeWorlds[i].TryGetTarget(out _))
                {
                    s_activeWorlds.RemoveAt(i);
                }
            }

            s_activeWorlds.Add(new WeakReference<FPPhysicsWorld>(world));
        }

        /// <summary>
        /// 收集当前进程内仍存活的全部物理世界实例（供调试监视器读取，不延长对象生命周期）。
        /// </summary>
        public static void GetActiveWorlds(List<FPPhysicsWorld> results)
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

        /// <summary>导出静态与动态空间索引的调试包围盒（供编辑器可视化使用）。</summary>
        public void CollectBroadphaseBounds(List<FixedPointAABB> staticBounds, List<FixedPointAABB> dynamicBounds)
        {
            spatialIndex.CollectDebugBounds(staticBounds, dynamicBounds);
        }

        /// <summary>
        /// 清空全部已注册对象和碰撞结果，并将模拟时间重置到初始状态。
        /// </summary>
        public void Clear()
        {
            m_transforms.Clear();
            for (var i = 0; i < fixedPointRigidbodies.Count; i++)
            {
                var rb = fixedPointRigidbodies[i];
                if (rb?.collider != null && ReferenceEquals(rb.collider.attachedRigidbody, rb))
                {
                    rb.collider.attachedRigidbody = null;
                }
            }
            fixedPointRigidbodies.Clear();
            for (var i = 0; i < fixedPointCharacterControllers.Count; i++)
            {
                fixedPointCharacterControllers[i].characterListIndex = -1;
            }
            fixedPointCharacterControllers.Clear();
            fixedPointGameObjectFastList.Clear();
            spatialIndex.Reset();
            collisions.Clear();
            TimeSinceStart = 0;
            frame = 0;
        }

        /// <summary>
        /// 推进一个固定物理步长，依次更新碰撞器、角色、刚体和定点逻辑对象。
        /// </summary>
        public void OnUpdate()
        {
            spatialIndex.UpdateColliders();

            #region 更新角色
            if (fixedPointCharacterControllers.Count > 0)
            {
                CharacterApplyForces();
                CharacterInteractions();
                CharacterOnUpdates();
            }
            #endregion

            #region 更新刚体
            var rigidbodyCount = fixedPointRigidbodies.Count;
            if (rigidbodyCount > 0)
            {
                for (var i = 0; i < rigidbodyCount; i++)
                {
                    fixedPointRigidbodies[i].ApplyForces();
                }

                for (var i = 0; i < rigidbodyCount; i++)
                {
                    fixedPointRigidbodies[i].OnUpdate();
                }

                // 同步刚体本步位移后的包围盒，再通过空间索引做 O(N log N)/O(N) 碰撞对检测。
                spatialIndex.UpdateColliders();
                SolveRigidbodyInteractions();

                for (var i = 0; i < rigidbodyCount; i++)
                {
                    fixedPointRigidbodies[i].SolveConstraints();
                }
            }
            #endregion

            var goCount = fixedPointGameObjectFastList.Count;
            for (var i = 0; i < goCount; i++)
            {
                var go = fixedPointGameObjectFastList[i];
                if (go == null)
                {
                    continue;
                }

                go.OnLogicUpdate();
            }

            TimeSinceStart += DeltaTime;
            frame++;
        }

        /// <summary>
        /// 手动刷新所有变换已脏的碰撞器空间索引（适用于不调用 <see cref="OnUpdate"/> 的纯查询场景）。
        /// </summary>
        public void UpdateColliders()
        {
            spatialIndex.UpdateColliders();
        }

        private struct RigidbodyPairVisitor : IFPColliderVisitor
        {
            public FPRigidbody Self;
            public int SelfColliderId;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider otherCol)
            {
                if (otherCol.colliderId <= SelfColliderId)
                {
                    return true;
                }

                var targetRigidbody = otherCol.attachedRigidbody;
                if (targetRigidbody != null && targetRigidbody.CanSimulate)
                {
                    FPRigidbody.ResolveCollision(Self, targetRigidbody);
                }

                return true;
            }
        }

        /// <summary>
        /// 通过空间索引检测并求解当前物理世界中全部启用刚体之间的成对碰撞（值类型访客内联、按确定性 ID 去重）。
        /// </summary>
        private void SolveRigidbodyInteractions()
        {
            var count = fixedPointRigidbodies.Count;
            for (var i = 0; i < count; i++)
            {
                var rigidbody = fixedPointRigidbodies[i];
                if (!rigidbody.CanSimulate || rigidbody.collider.isTrigger)
                {
                    continue;
                }

                var col = rigidbody.collider;
                var visitor = new RigidbodyPairVisitor
                {
                    Self = rigidbody,
                    SelfColliderId = col.colliderId
                };
                spatialIndex.QueryAabb(in col.m_min, in col.m_max, rigidbody.targetLayerMask, false,
                    ref visitor, FPSpatialQueryScope.DynamicOnly, flushDirty: false);
            }
        }

        private struct DynamicSeparationVisitor : IFPColliderVisitor
        {
            public FPCollider Self;
            public int SelfColliderId;
            public int SelfLayer;
            public FixedPointVector3 PosA;
            public FixedPoint64 RadiusA;
            public FixedPoint64 Strength;
            public int MaxNeighbors;
            public int Handled;
            public int ResolvedPairs;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool Visit(FPCollider other)
            {
                if (other.colliderId <= SelfColliderId || other.layer != SelfLayer)
                {
                    return true;
                }

                FixedPoint64 radiusB;
                if (other is FPSphereCollider sphereB)
                {
                    radiusB = sphereB.scaledRadius;
                }
                else if (other is FPCharacterController ccB)
                {
                    radiusB = ccB.scaledRadius;
                }
                else
                {
                    return true;
                }

                var posB = other.position;
                var dx = PosA.x - posB.x;
                var dz = PosA.z - posB.z;
                var rSum = RadiusA + radiusB;
                var sqrDist = dx * dx + dz * dz;
                if (sqrDist >= rSum * rSum)
                {
                    return true;
                }

                FixedPointVector3 push;
                if (sqrDist.RawValue > FixedPointMath.Epsilon.RawValue)
                {
                    var dist = FixedPointMath.Sqrt(sqrDist);
                    var overlap = (rSum - dist) * Strength / dist;
                    push = new FixedPointVector3(dx * overlap, FixedPoint64.Zero, dz * overlap);
                }
                else
                {
                    push = new FixedPointVector3(rSum * Strength, FixedPoint64.Zero, FixedPoint64.Zero);
                }

                Self.fpTransform.position += push;
                other.fpTransform.position -= push;
                PosA += push;
                Handled++;
                ResolvedPairs++;
                return Handled < MaxNeighbors;
            }
        }

        /// <summary>
        /// 面向 1k~10k 割草 / RTS 场景的轻量动态球体/角色 2D 软分离（零中间列表内联，达邻域上限立即提前终止）。
        /// </summary>
        /// <param name="maxNeighborsPerUnit">每个单位每帧最多处理的邻域冲突数，用于限制极端聚怪时的最坏耗时。</param>
        /// <param name="pushStrength">单步分离系数（0~1），默认值 0.5 表示每对各退一半穿透量。</param>
        /// <returns>本步实际发生推离修正的碰撞对数。</returns>
        public int ResolveDynamicSphereSeparation(int maxNeighborsPerUnit = 8, FixedPoint64 pushStrength = default)
        {
            spatialIndex.UpdateColliders();
            var strength = pushStrength == default ? FixedPoint64.Half : pushStrength;
            var all = spatialIndex.Colliders;
            var total = all.Count;
            var resolvedPairs = 0;

            for (var i = 0; i < total; i++)
            {
                var col = all[i];
                if (!col.isDynamic || !col.enabled || col.isTrigger)
                {
                    continue;
                }

                FixedPoint64 radiusA;
                if (col is FPSphereCollider sphereA)
                {
                    radiusA = sphereA.scaledRadius;
                }
                else if (col is FPCharacterController ccA)
                {
                    radiusA = ccA.scaledRadius;
                }
                else
                {
                    continue;
                }

                var visitor = new DynamicSeparationVisitor
                {
                    Self = col,
                    SelfColliderId = col.colliderId,
                    SelfLayer = col.layer,
                    PosA = col.position,
                    RadiusA = radiusA,
                    Strength = strength,
                    MaxNeighbors = maxNeighborsPerUnit,
                    Handled = 0,
                    ResolvedPairs = 0
                };

                spatialIndex.QueryAabb(in col.m_min, in col.m_max, -1, false,
                    ref visitor, FPSpatialQueryScope.DynamicOnly, flushDirty: false);
                resolvedPairs += visitor.ResolvedPairs;
            }

            return resolvedPairs;
        }

        /// <summary>转发逻辑对象已注册的表现帧回调，不推进模拟。</summary>
        public void UpdateGameObjectViews()
        {
            for (var i = 0; i < fixedPointGameObjectFastList.Count; i++)
            {
                fixedPointGameObjectFastList[i].OnViewUpdate();
            }
        }

        /// <summary>为全部已启用角色计算当前物理帧的内部力。</summary>
        private void CharacterApplyForces()
        {
            for (var i = 0; i < fixedPointCharacterControllers.Count; i++)
            {
                var actor = fixedPointCharacterControllers[i];
                if (actor.enabled)
                {
                    actor.AddForce();
                }
            }
        }

        /// <summary>
        /// 通过空间索引一次查询同时处理角色与动态碰撞体、刚体及其他角色之间的碰撞（彻底消除 O(N^2)）。
        /// </summary>
        private void CharacterInteractions()
        {
            var actorCount = fixedPointCharacterControllers.Count;
            for (var i = 0; i < actorCount; i++)
            {
                var actor = fixedPointCharacterControllers[i];
                if (!actor.enabled)
                {
                    continue;
                }

                var count = actor.characterColliderType == CharacterCollider.Sphere
                    ? spatialIndex.OverlapSphereCollision(
                        actor.position, actor.scaledRadius, ref collisions, -1, true, FPSpatialQueryScope.DynamicOnly)
                    : spatialIndex.OverlapAACapsuleCollision(
                        actor.startPos, actor.endPos, actor.scaledRadius, ref collisions, -1, true, FPSpatialQueryScope.DynamicOnly);

                for (var j = 0; j < count; j++)
                {
                    var collision = collisions[j];
                    if (!collision.hit)
                    {
                        continue;
                    }

                    var hitCollider = collision.collider;
                    if (ReferenceEquals(hitCollider, actor))
                    {
                        continue;
                    }

                    if (hitCollider is FPCharacterController otherActor)
                    {
                        if (otherActor.colliderId > actor.colliderId && otherActor.enabled)
                        {
                            ApplyCharacterPairImpulse(actor, otherActor, collision);
                        }

                        continue;
                    }

                    if (hitCollider.isTrigger)
                    {
                        continue;
                    }

                    var hitRigidbody = hitCollider.attachedRigidbody;
                    if (hitRigidbody != null)
                    {
                        ResolveCharacterRigidbodyCollision(actor, hitRigidbody, collision);
                    }
                    else
                    {
                        actor.AddImpulse(collision.normal * collision.depth * 2);
                    }

                    collision.collider = actor;
                    hitCollider.onCharacterCollide?.Invoke(collision);
                }
            }
        }

        /// <summary>按逆质量分配角色与刚体之间的位置修正，并调整双方速度。</summary>
        private static void ResolveCharacterRigidbodyCollision(
            FPCharacterController actor,
            FPRigidbody rigidbody,
            FPCollision collision)
        {
            if (!GridLayerMask.ValidateLayerMask(actor.targetLayerMask, 1 << rigidbody.collider.layer) ||
                !GridLayerMask.ValidateLayerMask(rigidbody.targetLayerMask, 1 << actor.layer))
            {
                return;
            }

            var actorInvMass = actor.mass > 0 ? actor.reverseMass : FixedPoint64.Zero;
            var rigidbodyInvMass = rigidbody.CanSimulate ? rigidbody.invMass : FixedPoint64.Zero;
            var invMassSum = actorInvMass + rigidbodyInvMass;
            if (invMassSum <= 0)
            {
                return;
            }

            var penetration = collision.depth * 2;
            var actorNormal = collision.normal;
            actor.AddImpulse(actorNormal * penetration * (actorInvMass / invMassSum));
            rigidbody.AddConstraints(-actorNormal * penetration * (rigidbodyInvMass / invMassSum));

            AdjustVelocityByCollision(actor, actorNormal, rigidbody.collider.rebound);
            rigidbody.AdjustVelocityByCollision(-actorNormal, actor.rebound);
        }

        /// <summary>按质量比例将已求出的碰撞冲量分配到两个角色控制器。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyCharacterPairImpulse(
            FPCharacterController fpCharacter,
            FPCharacterController targetFpCharacter,
            in FPCollision collision)
        {
            if (fpCharacter.layer != targetFpCharacter.layer)
            {
                return;
            }

            var totalMass = fpCharacter.mass + targetFpCharacter.mass;
            if (totalMass <= 0)
            {
                return;
            }

            var depth1 = collision.depth * 2 * targetFpCharacter.mass / totalMass;
            var depth2 = collision.depth * 2 * fpCharacter.mass / totalMass;
            fpCharacter.AddImpulse(collision.normal * depth1);
            targetFpCharacter.AddImpulse(-collision.normal * depth2);
        }

        /// <summary>更新全部已启用角色的移动状态。</summary>
        private void CharacterOnUpdates()
        {
            for (var i = 0; i < fixedPointCharacterControllers.Count; i++)
            {
                var actor = fixedPointCharacterControllers[i];
                if (actor.enabled)
                {
                    actor.OnUpdate();
                }
            }
        }

        /// <summary>检测并求解指定角色与静态碰撞器之间的穿透约束。</summary>
        public void SolveConstraints(FPCharacterController actor)
        {
            if (!actor.enabled)
            {
                return;
            }

            var count = actor.characterColliderType == CharacterCollider.Sphere
                ? spatialIndex.OverlapSphereCollision(
                    actor.position, actor.scaledRadius, ref collisions, -1, true, FPSpatialQueryScope.StaticOnly)
                : spatialIndex.OverlapAACapsuleCollision(
                    actor.startPos, actor.endPos, actor.scaledRadius, ref collisions, -1, true, FPSpatialQueryScope.StaticOnly);
            actor.isGround = false;

            for (var i = 0; i < count; i++)
            {
                var collision = collisions[i];
                if (!collision.hit)
                {
                    continue;
                }

                if (!collision.collider.isTrigger)
                {
                    if (collision.closestPoint.y < actor.fpTransform.position.y + actor.scaledRadius + AdditionRadius)
                    {
                        if (collision.collider.layer != LayerConstant.WallLayer)
                        {
                            actor.isGround = true;
                            actor.groundNormal = collision.normal;
                            if (actor.preVelocity != FixedPointVector3.zero &&
                                FixedPointVector3.Dot(actor.preVelocity, collision.normal) < 0)
                            {
                                actor.AddConstraints(FixedPointVector3.up * collision.depth * 2);
                                AdjustVelocityByCollision(actor, FixedPointVector3.up, collision.collider.rebound);
                            }
                            else
                            {
                                actor.AddConstraints(collision.normal * (collision.depth * 2));
                                AdjustVelocityByCollision(actor, collision.normal, collision.collider.rebound);
                            }
                        }
                        else
                        {
                            actor.AddConstraints(collision.normal * (collision.depth * 2));
                            AdjustVelocityByCollision(actor, collision.normal, collision.collider.rebound);
                        }
                    }
                    else
                    {
                        actor.AddConstraints(collision.normal * (collision.depth * 2));
                        AdjustVelocityByCollision(actor, collision.normal, collision.collider.rebound);
                    }
                }

                var hitCollider = collision.collider;
                collision.collider = actor;
                hitCollider.onCharacterCollide?.Invoke(collision);
            }

            if (actor.isGround)
            {
                actor.fallDuration = 0;
                if (actor.colliderState == FPCharacterController.CharacterColliderState.Fall)
                {
                    actor.onLand?.Invoke();
                }

                actor.colliderState = FPCharacterController.CharacterColliderState.Ground;
            }
            else
            {
                // 使用零分配且仅探测静态层的射线，避免 GC 分配与误命中角色自身。
                if (!RaycastInternal(
                        actor.fpTransform.position + new FixedPointVector3(0, actor.scaledRadius, 0),
                        FixedPointVector3.down,
                        actor.scaledRadius + FPCharacterController.stepHeight,
                        out _,
                        0,
                        false,
                        FPSpatialQueryScope.StaticOnly))
                {
                    actor.fallDuration += DeltaTime;
                    if (actor.fallDuration > 0.1 &&
                        actor.colliderState == FPCharacterController.CharacterColliderState.Ground)
                    {
                        actor.colliderState = FPCharacterController.CharacterColliderState.Fall;
                        actor.onOffGround?.Invoke();
                    }
                }
                else
                {
                    actor.fallDuration = 0;
                    if (actor.colliderState == FPCharacterController.CharacterColliderState.Fall)
                    {
                        actor.onLand?.Invoke();
                    }

                    actor.colliderState = FPCharacterController.CharacterColliderState.Ground;
                }
            }

            var constraint = actor.constraint;
            var normal = constraint.normalized;
            var dot = FixedPointVector3.Dot(actor.velocity.normalized, normal);
            if ((dot <= 0 && constraint != FixedPointVector3.zero) || actor.isGround)
            {
                actor.velocity -= actor.velocity * (1 + dot) * FixedPointVector3.Dot(normal, FixedPointVector3.up);
            }

            var speed = actor.knockBackVelocity.magnitude;
            speed = FixedPointMath.Min(speed, actor.frictionKnockBack);
            actor.knockBackVelocity -= actor.knockBackVelocity * speed;
            actor.SolveConstraints();
        }

        private static void AdjustVelocityByCollision(
            FPCharacterController actor,
            FixedPointVector3 constraintNormal,
            FixedPoint64 rebound)
        {
            var dot = FixedPointVector3.Dot(actor.velocity, constraintNormal);
            if (dot < 0)
            {
                if (dot > CharacterReboundThreshold)
                {
                    rebound = 0;
                }

                actor.velocity = actor.velocity - constraintNormal * dot * (1 + rebound + actor.rebound);
                actor.knockBackVelocity -= FixedPointVector3.Project(actor.knockBackVelocity, constraintNormal);
            }
        }

        /// <summary>注册需要参与固定步长更新的刚体。</summary>
        public void AddRigidbody(FPRigidbody rigidbody)
        {
            fixedPointRigidbodies.Add(rigidbody);
        }

        /// <summary>从当前物理上下文移除刚体，并解除其与碰撞器的绑定关系。</summary>
        public void RemoveRigidbody(FPRigidbody rigidbody)
        {
            if (rigidbody == null)
            {
                return;
            }

            if (rigidbody.collider != null && ReferenceEquals(rigidbody.collider.attachedRigidbody, rigidbody))
            {
                rigidbody.collider.attachedRigidbody = null;
            }

            fixedPointRigidbodies.Remove(rigidbody);
        }

        /// <summary>注册需要参与角色更新和相互作用计算的角色控制器（O(1) 去重）。</summary>
        public void AddCharacter(FPCharacterController controller)
        {
            if (controller == null || controller.characterListIndex >= 0)
            {
                return;
            }

            controller.characterListIndex = fixedPointCharacterControllers.Count;
            fixedPointCharacterControllers.Add(controller);
        }

        /// <summary>从当前物理上下文移除角色控制器更新项（O(1) 交换移除）。</summary>
        public void RemoveCharacter(FPCharacterController controller)
        {
            if (controller == null)
            {
                return;
            }

            var idx = controller.characterListIndex;
            if (idx < 0 || idx >= fixedPointCharacterControllers.Count ||
                !ReferenceEquals(fixedPointCharacterControllers[idx], controller))
            {
                return;
            }

            var lastIdx = fixedPointCharacterControllers.Count - 1;
            if (idx != lastIdx)
            {
                var swapped = fixedPointCharacterControllers[lastIdx];
                fixedPointCharacterControllers[idx] = swapped;
                swapped.characterListIndex = idx;
            }

            fixedPointCharacterControllers.RemoveAt(lastIdx);
            controller.characterListIndex = -1;
        }

        /// <summary>注册需要参与空间索引更新和查询的碰撞器。</summary>
        public void AddCollider(FPCollider collider)
        {
            if (collider == null || collider.worldListIndex >= 0)
            {
                return;
            }

            collider.SetPhysicsWorld(this);
            spatialIndex.AddCollider(collider);
        }

        /// <summary>从当前物理上下文注销碰撞器，并同步清理关联刚体/角色及空间索引。</summary>
        public bool RemoveCollider(FPCollider collider)
        {
            if (collider == null)
            {
                return false;
            }

            if (collider is FPCharacterController controller)
            {
                RemoveCharacter(controller);
            }

            if (collider.attachedRigidbody != null)
            {
                RemoveRigidbody(collider.attachedRigidbody);
                collider.attachedRigidbody = null;
            }

            return spatialIndex.RemoveCollider(collider);
        }

        /// <summary>注册需要参与逻辑更新的定点游戏对象。</summary>
        public void AddGameObject(FPGameObject gameObject)
        {
            fixedPointGameObjectFastList.Add(gameObject);
        }

        /// <summary>从当前物理上下文移除定点逻辑对象。</summary>
        public void RemoveGameObject(FPGameObject gameObject)
        {
            fixedPointGameObjectFastList.Remove(gameObject);
        }

        #region 物理查询入口

        /// <summary>获取当前物理世界已注册的碰撞器只读视图。</summary>
        public IReadOnlyList<FPCollider> Colliders => spatialIndex.Colliders;

        /// <summary>查找与指定球体重叠的碰撞器，并复用调用方提供的结果列表。</summary>
        public int OverlapSphere(
            FixedPointVector3 position,
            FixedPoint64 radius,
            List<FPCollider> colliders,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            return spatialIndex.OverlapSphere(position, radius, ref colliders, layerMask, includeTrigger);
        }

        /// <summary>使用调用方提供的数组查找与指定球体重叠的碰撞器（零分配，不含触发器）。</summary>
        public int OverlapSphereNonAlloc(
            FPCollider[] colliders,
            FixedPointVector3 center,
            FixedPoint64 radius,
            int layerMask = -1)
        {
            return spatialIndex.OverlapSphereNonAlloc(colliders, center, radius, layerMask);
        }

        /// <summary>检测指定胶囊体与角色控制器之间的碰撞。</summary>
        public int OverlapCharacterWithCapsule(
            FixedPointVector3 position,
            FixedPoint64 height,
            FixedPointVector3 startPos,
            FixedPointVector3 endPos,
            FixedPoint64 radius,
            List<FPCollision> collisions)
        {
            return spatialIndex.OverlapCharacterWithCapsule(position, height, startPos, endPos, radius, ref collisions);
        }

        /// <summary>检测指定有向包围盒与碰撞器之间的碰撞（复用调用方结果列表，零堆分配）。</summary>
        public int OverlapBoxCollision(
            FixedPointVector3 position,
            FixedPointVector3 halfSize,
            FixedPointMatrix orientation,
            List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            return spatialIndex.OverlapBoxCollision(
                position, halfSize, orientation, ref collisions, layerMask, includeTrigger);
        }

        /// <summary>以已有碰撞器作为查询体，通过空间索引粗检测后执行精确碰撞组合。</summary>
        public int OverlapColliderCollision(
            FPCollider queryCollider,
            List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            return spatialIndex.OverlapColliderCollision(queryCollider, ref collisions, layerMask, includeTrigger);
        }

        /// <summary>检测指定球体与当前物理世界中碰撞器的精确碰撞，并复用调用方提供的结果列表。</summary>
        public int OverlapSphereCollision(
            FixedPointVector3 position,
            FixedPoint64 radius,
            List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            return spatialIndex.OverlapSphereCollision(
                position, radius, ref collisions, layerMask, includeTrigger, scope);
        }

        /// <summary>检测指定轴对齐胶囊体与当前物理世界中碰撞器的精确碰撞。</summary>
        public int OverlapAACapsuleCollision(
            FixedPointVector3 startPos,
            FixedPointVector3 endPos,
            FixedPoint64 radius,
            List<FPCollision> collisions,
            int layerMask = -1,
            bool includeTrigger = false,
            FPSpatialQueryScope scope = FPSpatialQueryScope.All)
        {
            return spatialIndex.OverlapAACapsuleCollision(
                startPos, endPos, radius, ref collisions, layerMask, includeTrigger, scope);
        }

        /// <summary>计算点到无限直线的平方距离。</summary>
        public static FixedPoint64 SqrDistanceToLine(FixedPointRay ray, FixedPointVector3 point)
        {
            return FixedPointVector3.Cross(ray.Dir, point - ray.Point).sqrMagnitude;
        }

        private static bool IsPointStrictlyInsideAabb(
            FixedPointVector3 point,
            FixedPointVector3 min,
            FixedPointVector3 max)
        {
            return point.x > min.x && point.x < max.x &&
                   point.y > min.y && point.y < max.y &&
                   point.z > min.z && point.z < max.z;
        }

        private static bool IsPointStrictlyInsideObb(
            FixedPointVector3 point,
            FixedPointVector3 position,
            FixedPointVector3 halfSize,
            FixedPointMatrix orientation)
        {
            var offset = point - position;
            var axisX = new FixedPointVector3(orientation.M11, orientation.M12, orientation.M13);
            var axisY = new FixedPointVector3(orientation.M21, orientation.M22, orientation.M23);
            var axisZ = new FixedPointVector3(orientation.M31, orientation.M32, orientation.M33);
            var localPoint = new FixedPointVector3(
                FixedPointVector3.Dot(offset, axisX),
                FixedPointVector3.Dot(offset, axisY),
                FixedPointVector3.Dot(offset, axisZ));
            return FixedPointMath.Abs(localPoint.x) < halfSize.x &&
                   FixedPointMath.Abs(localPoint.y) < halfSize.y &&
                   FixedPointMath.Abs(localPoint.z) < halfSize.z;
        }

        private static bool IsPointStrictlyInsideCapsule(
            FixedPointVector3 point,
            FixedPointVector3 start,
            FixedPointVector3 end,
            FixedPoint64 radius)
        {
            var pointOnAxis = FixedPointIntersection.ClosestPointWithPointAndLine(start, end, point);
            return (point - pointOnAxis).sqrMagnitude < radius * radius;
        }

        private struct ClosestRaycastVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPointVector3 Direction;
            public FixedPoint64 BestDistance;
            public FPCollider BestCollider;
            public FixedPointVector3 BestPoint;
            public FixedPointVector3 BestNormal;
            public FixedPointVector3 BestOutPoint;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance)
            {
                if (!World.TryRaycastCollider(collider, Origin, Direction, currentMaxDistance, out var collision))
                {
                    return currentMaxDistance;
                }

                if (collision.t < BestDistance)
                {
                    BestDistance = collision.t;
                    BestCollider = collider;
                    BestPoint = collision.closestPoint;
                    BestNormal = collision.normal;
                    BestOutPoint = collision.outsidePoint;
                    return collision.t;
                }

                return currentMaxDistance;
            }
        }

        private struct RaycastAllVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPointVector3 Direction;
            public FixedPoint64 Length;
            public List<FPRaycastHit> Results;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance)
            {
                if (World.TryRaycastCollider(collider, Origin, Direction, Length, out var collision))
                {
                    InsertSortedHit(Results, new FPRaycastHit(
                        collider, collision.closestPoint, collision.normal,
                        collision.outsidePoint, collision.t));
                }

                return currentMaxDistance;
            }
        }

        private struct RaycastNonAllocVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPointVector3 Direction;
            public FixedPoint64 Length;
            public FPRaycastHit[] Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance)
            {
                if (!World.TryRaycastCollider(collider, Origin, Direction, currentMaxDistance, out var collision))
                {
                    return currentMaxDistance;
                }

                InsertSortedHit(Results, ref Count, collider, collision.closestPoint,
                    collision.normal, collision.outsidePoint, collision.t);

                // 当数组已满时，最大有效距离可直接收紧为当前数组最远命中距离！
                if (Count == Results.Length)
                {
                    var tailDist = Results[Count - 1].distance;
                    if (tailDist < currentMaxDistance)
                    {
                        return tailDist;
                    }
                }

                return currentMaxDistance;
            }
        }

        private struct ClosestSphereCastVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPoint64 Radius;
            public FixedPointVector3 Direction;
            public FPCollider IgnoreCollider;
            public FixedPoint64 ClosestDistance;
            public FixedPointVector3 CenterAtHit;
            public FixedPointVector3 HitNormal;
            public FPCollider HitCollider;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider item, FixedPoint64 currentMaxDistance)
            {
                if (ReferenceEquals(item, IgnoreCollider) ||
                    !World.TrySphereCastCollider(item, Origin, Radius, Direction, currentMaxDistance, out var collision))
                {
                    return currentMaxDistance;
                }

                if (collision.t < ClosestDistance)
                {
                    ClosestDistance = collision.t;
                    CenterAtHit = collision.closestPoint;
                    HitNormal = collision.normal;
                    HitCollider = item;
                    return collision.t;
                }

                return currentMaxDistance;
            }
        }

        private struct SphereCastAllVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPoint64 Radius;
            public FixedPointVector3 Direction;
            public FixedPoint64 Length;
            public FPCollider IgnoreCollider;
            public List<FPRaycastHit> Results;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance)
            {
                if (ReferenceEquals(collider, IgnoreCollider) ||
                    !World.TrySphereCastCollider(collider, Origin, Radius, Direction, Length, out var collision))
                {
                    return currentMaxDistance;
                }

                var point = collision.closestPoint - collision.normal * Radius;
                InsertSortedHit(Results, new FPRaycastHit(
                    collider, point, collision.normal, FixedPointVector3.zero, collision.t));
                return currentMaxDistance;
            }
        }

        private struct SphereCastNonAllocVisitor : IFPRayVisitor
        {
            public FPPhysicsWorld World;
            public FixedPointVector3 Origin;
            public FixedPoint64 Radius;
            public FixedPointVector3 Direction;
            public FPCollider IgnoreCollider;
            public FPRaycastHit[] Results;
            public int Count;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public FixedPoint64 Visit(FPCollider collider, FixedPoint64 currentMaxDistance)
            {
                if (ReferenceEquals(collider, IgnoreCollider) ||
                    !World.TrySphereCastCollider(collider, Origin, Radius, Direction, currentMaxDistance, out var collision))
                {
                    return currentMaxDistance;
                }

                var point = collision.closestPoint - collision.normal * Radius;
                InsertSortedHit(Results, ref Count, collider, point, collision.normal,
                    FixedPointVector3.zero, collision.t);

                if (Count == Results.Length)
                {
                    var tailDist = Results[Count - 1].distance;
                    if (tailDist < currentMaxDistance)
                    {
                        return tailDist;
                    }
                }

                return currentMaxDistance;
            }
        }

        /// <summary>
        /// 在指定长度内发射射线，零堆分配返回距离起点最近的碰撞结果（支持近到远动态剪枝）。
        /// </summary>
        public bool Raycast(
            FixedPointVector3 origin,
            FixedPointVector3 direct,
            FixedPoint64 length,
            out FPRaycastHit fpRaycastHit,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            return RaycastInternal(origin, direct, length, out fpRaycastHit, layerMask, includeTrigger, FPSpatialQueryScope.All);
        }

        private bool RaycastInternal(
            FixedPointVector3 origin,
            FixedPointVector3 direct,
            FixedPoint64 length,
            out FPRaycastHit hitData,
            int layerMask,
            bool includeTrigger,
            FPSpatialQueryScope scope)
        {
            hitData = default;
            if (direct.IsZero() || length < FixedPoint64.Zero)
            {
                return false;
            }

            var direction = direct.normalized;
            var visitor = new ClosestRaycastVisitor
            {
                World = this,
                Origin = origin,
                Direction = direction,
                BestDistance = FixedPoint64.MaxValue
            };

            spatialIndex.QueryRay(in origin, in direction, length, FixedPoint64.Zero,
                layerMask, includeTrigger, ref visitor, scope);

            if (visitor.BestCollider == null)
            {
                return false;
            }

            hitData = new FPRaycastHit(
                visitor.BestCollider, visitor.BestPoint, visitor.BestNormal,
                visitor.BestOutPoint, visitor.BestDistance);
            return true;
        }

        /// <summary>
        /// 沿指定方向连续扫描球体，零堆分配返回距离起点最近的碰撞结果（支持近到远动态剪枝）。
        /// </summary>
        public bool SphereCast(
            FixedPointVector3 origin,
            FixedPoint64 radius,
            FixedPointVector3 direct,
            FixedPoint64 length,
            out FPRaycastHit fpRaycastHit,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider ignoreCollider = null)
        {
            fpRaycastHit = default;
            if (radius < FixedPoint64.Zero || length < FixedPoint64.Zero || direct.IsZero())
            {
                return false;
            }

            var direction = direct.normalized;
            var visitor = new ClosestSphereCastVisitor
            {
                World = this,
                Origin = origin,
                Radius = radius,
                Direction = direction,
                IgnoreCollider = ignoreCollider,
                ClosestDistance = FixedPoint64.MaxValue
            };

            spatialIndex.QueryRay(in origin, in direction, length, radius,
                layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All);

            if (visitor.HitCollider == null)
            {
                return false;
            }

            var contactPoint = visitor.CenterAtHit - visitor.HitNormal * radius;
            fpRaycastHit = new FPRaycastHit(
                visitor.HitCollider, contactPoint, visitor.HitNormal,
                FixedPointVector3.zero, visitor.ClosestDistance);
            return true;
        }

        /// <summary>收集射线命中的全部碰撞器，并按命中距离从近到远排序。</summary>
        public int RaycastAll(
            FixedPointVector3 origin,
            FixedPointVector3 direct,
            FixedPoint64 length,
            List<FPRaycastHit> results,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            if (direct.IsZero() || length < FixedPoint64.Zero)
            {
                return 0;
            }

            var direction = direct.normalized;
            var visitor = new RaycastAllVisitor
            {
                World = this,
                Origin = origin,
                Direction = direction,
                Length = length,
                Results = results
            };
            spatialIndex.QueryRay(in origin, in direction, length, FixedPoint64.Zero,
                layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All);
            return results.Count;
        }

        /// <summary>将射线命中结果写入调用方提供的数组，并按命中距离从近到远排序（零堆分配，数组满时自动收紧查询距离）。</summary>
        public int RaycastNonAlloc(
            FixedPointVector3 origin,
            FixedPointVector3 direct,
            FixedPoint64 length,
            FPRaycastHit[] results,
            int layerMask = -1,
            bool includeTrigger = false)
        {
            if (results == null || results.Length == 0 || direct.IsZero() || length < FixedPoint64.Zero)
            {
                return 0;
            }

            var direction = direct.normalized;
            var visitor = new RaycastNonAllocVisitor
            {
                World = this,
                Origin = origin,
                Direction = direction,
                Length = length,
                Results = results,
                Count = 0
            };
            spatialIndex.QueryRay(in origin, in direction, length, FixedPoint64.Zero,
                layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All);
            return visitor.Count;
        }

        /// <summary>收集球体扫掠命中的全部碰撞器，并按命中距离从近到远排序。</summary>
        public int SphereCastAll(
            FixedPointVector3 origin,
            FixedPoint64 radius,
            FixedPointVector3 direct,
            FixedPoint64 length,
            List<FPRaycastHit> results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider ignoreCollider = null)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            if (radius < FixedPoint64.Zero || direct.IsZero() || length < FixedPoint64.Zero)
            {
                return 0;
            }

            var direction = direct.normalized;
            var visitor = new SphereCastAllVisitor
            {
                World = this,
                Origin = origin,
                Radius = radius,
                Direction = direction,
                Length = length,
                IgnoreCollider = ignoreCollider,
                Results = results
            };
            spatialIndex.QueryRay(in origin, in direction, length, radius,
                layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All);
            return results.Count;
        }

        /// <summary>将球体扫掠命中结果写入调用方提供的数组，并按命中距离从近到远排序（零堆分配）。</summary>
        public int SphereCastNonAlloc(
            FixedPointVector3 origin,
            FixedPoint64 radius,
            FixedPointVector3 direct,
            FixedPoint64 length,
            FPRaycastHit[] results,
            int layerMask = -1,
            bool includeTrigger = false,
            FPCollider ignoreCollider = null)
        {
            if (results == null || results.Length == 0 || radius < FixedPoint64.Zero ||
                direct.IsZero() || length < FixedPoint64.Zero)
            {
                return 0;
            }

            var direction = direct.normalized;
            var visitor = new SphereCastNonAllocVisitor
            {
                World = this,
                Origin = origin,
                Radius = radius,
                Direction = direction,
                IgnoreCollider = ignoreCollider,
                Results = results,
                Count = 0
            };
            spatialIndex.QueryRay(in origin, in direction, length, radius,
                layerMask, includeTrigger, ref visitor, FPSpatialQueryScope.All);
            return visitor.Count;
        }

        private static FPCollision IntersectSphereCastWithSphere(
            FixedPointVector3 origin,
            FixedPointVector3 direction,
            FixedPoint64 length,
            FixedPoint64 castRadius,
            FixedPointVector3 targetCenter,
            FixedPoint64 targetRadius)
        {
            var collision = FixedPointIntersection.IntersectWithSphereAndSphere(
                origin, castRadius, targetCenter, targetRadius);

            if (collision.hit)
            {
                collision.t = FixedPoint64.Zero;
                collision.closestPoint = origin;
                return collision;
            }

            FixedPointIntersection.IntersectWithRayAndSphereFixedPoint(
                origin, direction, length, targetCenter, castRadius + targetRadius, out collision);
            return collision;
        }

        private static FPCollision IntersectSphereCastWithCapsule(
            FixedPointVector3 origin,
            FixedPointVector3 direction,
            FixedPoint64 length,
            FixedPoint64 castRadius,
            FixedPointVector3 capsuleStart,
            FixedPointVector3 capsuleEnd,
            FixedPoint64 capsuleRadius)
        {
            var collision = FixedPointIntersection.IntersectWithSphereAndCapsule(
                origin, castRadius, capsuleStart, capsuleEnd, capsuleRadius);

            if (collision.hit)
            {
                collision.t = FixedPoint64.Zero;
                collision.closestPoint = origin;
                return collision;
            }

            return FixedPointIntersection.IntersectWithRayAndCapsule(
                origin, direction, length, capsuleStart, capsuleEnd, castRadius + capsuleRadius);
        }

        private bool TryRaycastCollider(
            FPCollider collider,
            FixedPointVector3 origin,
            FixedPointVector3 direction,
            FixedPoint64 length,
            out FPCollision collision)
        {
            switch (collider.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var sphere = (FPSphereCollider)collider;
                    return FixedPointIntersection.IntersectWithRayAndSphereFixedPoint(
                        origin, direction, length, sphere.position, sphere.scaledRadius, out collision);
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)collider;
                    if (IsPointStrictlyInsideObb(origin, obb.position, obb.halfSize, obb.fpTransform.fixedPointMatrix))
                    {
                        collision = default;
                        return false;
                    }

                    return FixedPointIntersection.IntersectWithRayAndOBBFixedPoint(
                        origin, direction, length, obb.position, obb.halfSize,
                        obb.fpTransform.fixedPointMatrix, out collision) >= FixedPoint64.Zero;
                }
                case ColliderType.AABB:
                {
                    if (IsPointStrictlyInsideAabb(origin, collider.min, collider.max))
                    {
                        collision = default;
                        return false;
                    }

                    return FixedPointIntersection.IntersectWithRayAndAABBFixedPointA(
                        origin, direction, length, collider.min, collider.max, out collision);
                }
                case ColliderType.Capsule:
                {
                    var capsule = (FPCapsuleCollider)collider;
                    return TryRaycastCapsule(origin, direction, length,
                        capsule.startPos, capsule.endPos, capsule.scaledRadius, out collision);
                }
                case ColliderType.AACapsule:
                {
                    var aaCapsule = (FPAACapsuleCollider)collider;
                    return TryRaycastCapsule(origin, direction, length,
                        aaCapsule.startPos, aaCapsule.endPos, aaCapsule.scaledRadius, out collision);
                }
                case ColliderType.Cylinder:
                {
                    var cylinder = (FPCylinderCollider)collider;
                    collision = FixedPointIntersection.IntersectWithRayAndCylinder(
                        origin, direction, length, cylinder.startPos, cylinder.endPos, cylinder.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.CharacterController:
                {
                    var character = (FPCharacterController)collider;
                    if (character.characterColliderType == CharacterCollider.Sphere)
                    {
                        return FixedPointIntersection.IntersectWithRayAndSphereFixedPoint(
                            origin, direction, length, character.position, character.scaledRadius, out collision);
                    }

                    return TryRaycastCapsule(origin, direction, length,
                        character.startPos, character.endPos, character.scaledRadius, out collision);
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)collider;
                    var candidates = spatialIndex.meshTriangleCandidates;
                    var end = origin + direction * length;
                    mesh.CollectTriangleCandidates(
                        FixedPointVector3.Min(origin, end), FixedPointVector3.Max(origin, end),
                        candidates);
                    var bestDistance = FixedPoint64.MaxValue;
                    var best = new FPCollision();
                    for (var i = 0; i < candidates.Count; i++)
                    {
                        mesh.GetWorldTriangle(candidates[i], out var a, out var b, out var c);
                        if (FixedPointIntersection.IntersectWithRayAndTriangleFixedPoint(
                                origin, direction, FixedPointVector3.zero, a, b, c, out var current) &&
                            current.t <= length && current.t < bestDistance)
                        {
                            bestDistance = current.t;
                            best = current;
                        }
                    }

                    collision = best;
                    return best.hit;
                }
                default:
                    collision = default;
                    return false;
            }
        }

        private static bool TryRaycastCapsule(
            FixedPointVector3 origin,
            FixedPointVector3 direction,
            FixedPoint64 length,
            FixedPointVector3 start,
            FixedPointVector3 end,
            FixedPoint64 radius,
            out FPCollision collision)
        {
            if (IsPointStrictlyInsideCapsule(origin, start, end, radius))
            {
                collision = default;
                return false;
            }

            collision = FixedPointIntersection.IntersectWithRayAndCapsule(
                origin, direction, length, start, end, radius);
            return collision.hit;
        }

        private bool TrySphereCastCollider(
            FPCollider collider,
            FixedPointVector3 origin,
            FixedPoint64 radius,
            FixedPointVector3 direction,
            FixedPoint64 length,
            out FPCollision collision)
        {
            switch (collider.colliderType)
            {
                case ColliderType.Sphere:
                {
                    var sphere = (FPSphereCollider)collider;
                    collision = IntersectSphereCastWithSphere(
                        origin, direction, length, radius, sphere.position, sphere.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.OBB:
                {
                    var obb = (FPBoxCollider)collider;
                    collision = FixedPointIntersection.IntersectWithRayAndRoundedOBB(
                        origin, direction, length, obb.position, obb.halfSize,
                        obb.fpTransform.fixedPointMatrix, radius);
                    return collision.hit;
                }
                case ColliderType.AABB:
                {
                    collision = FixedPointIntersection.IntersectWithRayAndRoundedAABB(
                        origin, direction, length, collider.min, collider.max, radius);
                    return collision.hit;
                }
                case ColliderType.Capsule:
                {
                    var capsule = (FPCapsuleCollider)collider;
                    collision = IntersectSphereCastWithCapsule(
                        origin, direction, length, radius,
                        capsule.startPos, capsule.endPos, capsule.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.AACapsule:
                {
                    var aaCapsule = (FPAACapsuleCollider)collider;
                    collision = IntersectSphereCastWithCapsule(
                        origin, direction, length, radius,
                        aaCapsule.startPos, aaCapsule.endPos, aaCapsule.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.Cylinder:
                {
                    var cylinder = (FPCylinderCollider)collider;
                    collision = FixedPointIntersection.IntersectWithSphereCastAndCylinder(
                        origin, direction, length, radius,
                        cylinder.startPos, cylinder.endPos, cylinder.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.CharacterController:
                {
                    var character = (FPCharacterController)collider;
                    collision = character.characterColliderType == CharacterCollider.Sphere
                        ? IntersectSphereCastWithSphere(
                            origin, direction, length, radius, character.position, character.scaledRadius)
                        : IntersectSphereCastWithCapsule(
                            origin, direction, length, radius,
                            character.startPos, character.endPos, character.scaledRadius);
                    return collision.hit;
                }
                case ColliderType.Mesh:
                {
                    var mesh = (FPMeshCollider)collider;
                    var candidates = spatialIndex.meshTriangleCandidates;
                    var end = origin + direction * length;
                    var radiusVector = new FixedPointVector3(radius, radius, radius);
                    mesh.CollectTriangleCandidates(
                        FixedPointVector3.Min(origin, end) - radiusVector,
                        FixedPointVector3.Max(origin, end) + radiusVector,
                        candidates);
                    var bestDistance = FixedPoint64.MaxValue;
                    var best = new FPCollision();
                    for (var i = 0; i < candidates.Count; i++)
                    {
                        mesh.GetWorldTriangle(candidates[i], out var a, out var b, out var c);
                        var current = FixedPointIntersection.IntersectWithSphereCastAndTriangle(
                            origin, direction, length, radius, a, b, c);
                        if (current.hit && current.t < bestDistance)
                        {
                            bestDistance = current.t;
                            best = current;
                        }
                    }

                    collision = best;
                    return best.hit;
                }
                default:
                    collision = default;
                    return false;
            }
        }

        private static void InsertSortedHit(List<FPRaycastHit> results, FPRaycastHit hit)
        {
            var index = results.Count;
            while (index > 0 && results[index - 1].distance > hit.distance)
            {
                index--;
            }

            results.Insert(index, hit);
        }

        private static void InsertSortedHit(
            FPRaycastHit[] results,
            ref int count,
            FPCollider collider,
            FixedPointVector3 point,
            FixedPointVector3 normal,
            FixedPointVector3 outPoint,
            FixedPoint64 distance)
        {
            int index;
            if (count < results.Length)
            {
                index = count;
                count++;
            }
            else
            {
                index = count - 1;
                if (results[index].distance <= distance)
                {
                    return;
                }
            }

            results[index] = new FPRaycastHit(collider, point, normal, outPoint, distance);

            while (index > 0 && results[index - 1].distance > results[index].distance)
            {
                (results[index - 1], results[index]) = (results[index], results[index - 1]);
                index--;
            }
        }

        #endregion
    }
}
