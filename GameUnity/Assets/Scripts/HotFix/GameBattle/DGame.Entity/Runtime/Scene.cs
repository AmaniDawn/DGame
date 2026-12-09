using System.Collections.Generic;

namespace GameBattle
{
    /// <summary>
    /// 实体所归属的根：每个实体都属于一个 Scene，Scene 销毁时它下面的实体全部销毁。
    /// 纯逻辑层不依赖 Unity 引擎，可随意创建多个，通过 <see cref="EntityRuntime"/> 或直接手动调用 Update、LateUpdate 和 FixedUpdate 驱动。
    /// </summary>
    public sealed class Scene : IComponentHost
    {
        private static long _idGenerator;

        private ComponentRoot _componentRoot;
        private readonly Dictionary<long, Entity> _entities = new Dictionary<long, Entity>();

        ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref _componentRoot, this, create);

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

        private Scene() { }

        /// <summary>
        /// 生成进程内唯一的递增 Id（从 1 开始，0 表示已销毁），用于分配实体 Id 与 RuntimeId。
        /// </summary>
        /// <returns>新生成的唯一 Id</returns>
        internal static long NextId() => ++_idGenerator;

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
        /// 执行这个 Scene 下全部实体的 FixedUpdate 系统。
        /// </summary>
        public void FixedUpdate()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.FixedUpdate();
            }
        }

        /// <summary>
        /// 当前 Scene 下存活的全部实体（包括组件）。
        /// </summary>
        public IReadOnlyCollection<Entity> Entities => _entities.Values;

        /// <summary>
        /// 将新创建的实体按 RuntimeId 登记到当前 Scene。
        /// </summary>
        /// <param name="entity">要登记的实体</param>
        internal void AddEntity(Entity entity) => _entities.Add(entity.RuntimeId, entity);

        /// <summary>
        /// 按 RuntimeId 从当前 Scene 中移除已销毁的实体记录。
        /// </summary>
        /// <param name="runtimeId">实体运行时 Id</param>
        internal void RemoveEntity(long runtimeId) => _entities.Remove(runtimeId);

        /// <summary>
        /// 按 RuntimeId 查找这个 Scene 下的实体，没有时返回 null。
        /// </summary>
        public Entity GetEntity(long runtimeId)
        {
            return _entities.TryGetValue(runtimeId, out var entity) ? entity : null;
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
            _componentRoot?.Dispose();
            _componentRoot = null;

            if (_entities.Count > 0)
            {
                // 实体销毁时会把自己从表里移除，所以遍历一份拷贝；父实体销毁时带走的子实体，轮到时已经销毁，Dispose 直接返回。
                foreach (var entity in new List<Entity>(_entities.Values))
                {
                    entity.Dispose();
                }

                _entities.Clear();
            }

            EntityRuntime.Remove(this);
            EntitySystemScheduler.Close();
            RuntimeId = 0;
        }
    }
}
