using System.Collections.Generic;
using GameBattle.FixedPoint;

namespace GameBattle
{
    /// <summary>
    /// 实体所归属的根：每个实体都属于一个 Scene，Scene 销毁时它下面的实体全部销毁。
    /// 纯逻辑层不依赖 Unity 引擎，可随意创建多个，通过 <see cref="EntityRuntime"/> 或直接手动调用 Update、LateUpdate 和 FixedUpdate 驱动。
    /// </summary>
    public sealed class Scene : IComponentHost
    {
        private static long m_idGenerator;

        private ComponentRoot m_componentRoot;
        private readonly Dictionary<long, Entity> m_entities = new Dictionary<long, Entity>();

        ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref m_componentRoot, this, create);

        /// <summary>
        /// Scene 的运行时 Id；销毁后为 0。
        /// </summary>
        public long RuntimeId { get; private set; }

        /// <summary>
        /// Scene 是否已经销毁。
        /// </summary>
        public bool IsDisposed => RuntimeId == 0;

        /// <summary>
        /// 实体系统调度器
        /// </summary>
        public EntitySystemScheduler EntitySystemScheduler { get; private set; }

        /// <summary>
        /// 这个 Scene 累计推进的逻辑时间（秒），是该 Scene 下唯一的逻辑时间来源。
        /// </summary>
        public FixedPoint64 LogicTime { get; private set; }

        /// <summary>
        /// 这个 Scene 累计推进的逻辑帧数（每次 <see cref="FixedUpdate"/> 递增 1）。
        /// </summary>
        public long LogicFrame { get; private set; }

        private Scene() { }

        /// <summary>
        /// 生成进程内唯一的递增 Id（从 1 开始，0 表示已销毁），用于分配实体 Id 与 RuntimeId。
        /// </summary>
        /// <returns>新生成的唯一 Id</returns>
        internal static long NextId() => ++m_idGenerator;

        /// <summary>
        /// 创建一个纯逻辑 Scene，并登记到 <see cref="EntityRuntime"/>。由外部实例化的 <see cref="EntityRuntime"/>（或直接对 Scene）手动驱动 <see cref="Update"/>、<see cref="LateUpdate"/> 和 <see cref="FixedUpdate"/>。
        /// </summary>
        public static Scene Create()
        {
            var scene = new Scene
            {
                RuntimeId = NextId(),
                EntitySystemScheduler = new EntitySystemScheduler()
            };

            EntityRuntime.Add(scene);
            return scene;
        }

        /// <summary>
        /// 执行这个 Scene 下全部实体的 Update 系统。
        /// </summary>
        public void Update()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.Update();
            }
        }

        /// <summary>
        /// 执行这个 Scene 下全部实体的 LateUpdate 系统。
        /// </summary>
        public void LateUpdate()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.LateUpdate();
            }
        }

        /// <summary>
        /// 按固定步长推进这个 Scene 的逻辑时间，并执行全部实体的 FixedUpdate 系统。
        /// 步长由驱动方（如 <see cref="EntityRuntime"/> 或战斗入口）决定，Scene 只负责累加与保存。
        /// </summary>
        /// <param name="step">本次推进的固定逻辑步长（秒），必须大于 0。</param>
        public void FixedUpdate(FixedPoint64 step)
        {
            if (IsDisposed)
            {
                return;
            }

            if (step <= FixedPoint64.Zero)
            {
                BLogger.Error($"Scene.FixedUpdate 的固定步长必须大于 0，实际为 {step}。");
                return;
            }

            LogicTime += step;
            LogicFrame++;
            EntitySystemScheduler.FixedUpdate();
        }

        /// <summary>
        /// 当前 Scene 下存活的全部实体（包括组件）。
        /// </summary>
        public IReadOnlyCollection<Entity> Entities => m_entities.Values;

        /// <summary>
        /// 将新创建的实体按 RuntimeId 登记到当前 Scene。
        /// </summary>
        /// <param name="entity">要登记的实体</param>
        internal void AddEntity(Entity entity) => m_entities.Add(entity.RuntimeId, entity);

        /// <summary>
        /// 按 RuntimeId 从当前 Scene 中移除已销毁的实体记录。
        /// </summary>
        /// <param name="runtimeId">实体运行时 Id</param>
        internal void RemoveEntity(long runtimeId) => m_entities.Remove(runtimeId);

        /// <summary>
        /// 按 RuntimeId 查找这个 Scene 下的实体，没有时返回 null。
        /// </summary>
        public Entity GetEntity(long runtimeId)
        {
            return m_entities.TryGetValue(runtimeId, out var entity) ? entity : null;
        }

        /// <summary>
        /// 按 RuntimeId 查找这个 Scene 下的实体；不存在或类型不是 T 时返回 null。
        /// </summary>
        public T GetEntity<T>(long runtimeId) where T : Entity => GetEntity(runtimeId) as T;

        /// <summary>
        /// 销毁 Scene 和它下面的全部实体。
        /// </summary>
        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            // 先销毁挂在 Scene 上的组件：这时其他实体还在。
            m_componentRoot?.Dispose();
            m_componentRoot = null;

            if (m_entities.Count > 0)
            {
                // 实体销毁时会把自己从表里移除，所以遍历一份拷贝；父实体销毁时带走的子实体，轮到时已经销毁，Dispose 直接返回。
                foreach (var entity in new List<Entity>(m_entities.Values))
                {
                    entity.Dispose();
                }

                m_entities.Clear();
            }

            EntityRuntime.Remove(this);
            EntitySystemScheduler.Close();
            RuntimeId = 0;
        }
    }
}
