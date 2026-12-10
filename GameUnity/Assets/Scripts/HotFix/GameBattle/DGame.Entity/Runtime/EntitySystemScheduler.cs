using System;
using System.Collections.Generic;

namespace GameBattle
{
    /// <summary>
    /// 源码生成器为每个程序集生成一个实现：这个程序集里的全部实体系统和实体类型。
    /// </summary>
    public interface IEntitySystemRegistrar
    {
        /// <summary>
        /// 程序集的标识：同一个程序集重新注册（热重载）时替换掉旧的。
        /// </summary>
        long AssemblyId { get; }

        /// <summary>
        /// 每个系统处理的实体类型，和 <see cref="Systems"/> 按下标一一对应。
        /// </summary>
        RuntimeTypeHandle[] EntityTypeHandles();

        /// <summary>
        /// 返回当前程序集包含的全部实体生命周期系统实例，与 <see cref="EntityTypeHandles"/> 按下标一一对应。
        /// </summary>
        IEntitySystem[] Systems();

        /// <summary>
        /// 这个程序集里全部可以创建的实体类型。
        /// </summary>
        EntityFactory[] Factories();
    }

    /// <summary>
    /// 全部已注册的程序集。
    /// 纯逻辑无引擎程序集（如 GameBattle）或动态加载的程序集（如 HybridCLR 热更）需在初始化时手动调用生成的 <c>XXX_EntitySystemRegistrar.Register()</c>。
    /// </summary>
    public static class EntitySystemRegistry
    {
        private static readonly Dictionary<long, IEntitySystemRegistrar> Registrars = new Dictionary<long, IEntitySystemRegistrar>();
        private static readonly List<EntitySystemScheduler> Schedulers = new List<EntitySystemScheduler>();

        /// <summary>
        /// 注册指定程序集的实体系统与工厂；同 AssemblyId 再次注册时会替换旧版本并通知全部调度器刷新。
        /// </summary>
        /// <param name="registrar">程序集对应的实体系统注册器</param>
        public static void Register(IEntitySystemRegistrar registrar)
        {
            var assemblyId = registrar.AssemblyId;

            if (Registrars.TryGetValue(assemblyId, out var old))
            {
                foreach (var factory in old.Factories())
                {
                    EntityFactory.Unregister(factory);
                }
            }

            Registrars[assemblyId] = registrar;

            // 新注册器构造时已经登记过一次；上面注销旧版本时，同一个类型（没有重新加载程序集的情况）会被一起移除，所以再登记一遍。
            foreach (var factory in registrar.Factories())
            {
                EntityFactory.Register(factory);
            }

            foreach (var scheduler in Schedulers)
            {
                scheduler.Load(registrar);
            }
        }

        /// <summary>
        /// 卸载程序集之前调用，否则这里会一直引用它里面的类型。
        /// </summary>
        public static void Unregister(long assemblyId)
        {
            if (!Registrars.Remove(assemblyId, out var registrar))
            {
                return;
            }

            foreach (var factory in registrar.Factories())
            {
                EntityFactory.Unregister(factory);
            }

            foreach (var scheduler in Schedulers)
            {
                scheduler.Unload(assemblyId);
            }
        }

        /// <summary>
        /// 将调度器加入全局列表，并把当前已注册的全部程序集系统加载到该调度器中。
        /// </summary>
        /// <param name="scheduler">要登记的调度器</param>
        internal static void Add(EntitySystemScheduler scheduler)
        {
            Schedulers.Add(scheduler);

            foreach (var registrar in Registrars.Values)
            {
                scheduler.Load(registrar);
            }
        }

        /// <summary>
        /// 从全局列表中移除指定调度器。
        /// </summary>
        /// <param name="scheduler">要移除的调度器</param>
        internal static void Remove(EntitySystemScheduler scheduler) => Schedulers.Remove(scheduler);
    }

    /// <summary>
    /// 实体生命周期系统的调度器：按实体类型找到 Awake / Update / LateUpdate / FixedUpdate / Destroy 系统并执行。
    /// </summary>
    public sealed class EntitySystemScheduler
    {
        private readonly struct UpdateEntry
        {
            /// <summary>
            /// 被调度的目标实体。
            /// </summary>
            public readonly Entity Entity;

            /// <summary>
            /// 登记时的 RuntimeId。实体销毁（或被对象池复用）后 RuntimeId 会变，据此判断这一条已经失效。
            /// </summary>
            public readonly long RuntimeId;

            /// <summary>
            /// 该实体对应的更新系统。
            /// </summary>
            public readonly IEntitySystem System;

            /// <summary>
            /// 初始化一条更新调度项。
            /// </summary>
            /// <param name="entity">目标实体</param>
            /// <param name="system">对应的更新系统</param>
            public UpdateEntry(Entity entity, IEntitySystem system)
            {
                Entity = entity;
                RuntimeId = entity.RuntimeId;
                System = system;
            }
        }

        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> m_awakeSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> m_updateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> m_lateUpdateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> m_fixedUpdateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> m_destroySystems;

        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> m_awakeMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> m_updateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> m_lateUpdateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> m_fixedUpdateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> m_destroyMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();

        // 直接存实体引用和系统，Update 时不用再按 Id 回 Scene 查实体。
        private readonly List<UpdateEntry> m_updates = new List<UpdateEntry>();
        private readonly List<UpdateEntry> m_lateUpdates = new List<UpdateEntry>();
        private readonly List<UpdateEntry> m_fixedUpdates = new List<UpdateEntry>();

        /// <summary>
        /// 初始化调度器并订阅全局 <see cref="EntitySystemRegistry"/>。
        /// </summary>
        internal EntitySystemScheduler()
        {
            // 还没有注册任何程序集时也可以创建、销毁实体（没有系统，直接返回）。
            Refresh();
            EntitySystemRegistry.Add(this);
        }

        /// <summary>
        /// 加载指定注册器提供的全部生命周期系统并刷新查询表。
        /// </summary>
        /// <param name="registrar">程序集注册器</param>
        internal void Load(IEntitySystemRegistrar registrar)
        {
            var assemblyId = registrar.AssemblyId;
            var typeHandles = registrar.EntityTypeHandles();
            var systems = registrar.Systems();

            Merge<IAwakeSystem>(m_awakeMerger, assemblyId, typeHandles, systems);
            Merge<IUpdateSystem>(m_updateMerger, assemblyId, typeHandles, systems);
            Merge<ILateUpdateSystem>(m_lateUpdateMerger, assemblyId, typeHandles, systems);
            Merge<IFixedUpdateSystem>(m_fixedUpdateMerger, assemblyId, typeHandles, systems);
            Merge<IDestroySystem>(m_destroyMerger, assemblyId, typeHandles, systems);
            Refresh();
        }

        /// <summary>
        /// 卸载指定程序集对应的全部生命周期系统并刷新查询表。
        /// </summary>
        /// <param name="assemblyId">程序集标识</param>
        internal void Unload(long assemblyId)
        {
            m_awakeMerger.Remove(assemblyId);
            m_updateMerger.Remove(assemblyId);
            m_lateUpdateMerger.Remove(assemblyId);
            m_fixedUpdateMerger.Remove(assemblyId);
            m_destroyMerger.Remove(assemblyId);
            Refresh();
        }

        private static void Merge<TSystem>(TypeHandleMergerFrozenDictionary<IEntitySystem> merger, long assemblyId, RuntimeTypeHandle[] typeHandles, IEntitySystem[] systems)
        {
            var keys = new List<RuntimeTypeHandle>();
            var values = new List<IEntitySystem>();

            for (var index = 0; index < systems.Length; index++)
            {
                if (systems[index] is TSystem)
                {
                    keys.Add(typeHandles[index]);
                    values.Add(systems[index]);
                }
            }

            if (keys.Count > 0)
            {
                merger.Add(assemblyId, keys.ToArray(), values.ToArray());
            }
            else
            {
                merger.Remove(assemblyId);
            }
        }

        private void Refresh()
        {
            m_awakeSystems = m_awakeMerger.GetFrozenDictionary();
            m_updateSystems = m_updateMerger.GetFrozenDictionary();
            m_lateUpdateSystems = m_lateUpdateMerger.GetFrozenDictionary();
            m_fixedUpdateSystems = m_fixedUpdateMerger.GetFrozenDictionary();
            m_destroySystems = m_destroyMerger.GetFrozenDictionary();

            Rebind(m_updates, m_updateSystems);
            Rebind(m_lateUpdates, m_lateUpdateSystems);
            Rebind(m_fixedUpdates, m_fixedUpdateSystems);
        }

        // 已登记的实体换成新程序集里的系统（热重载），系统被卸载的直接去掉。
        // 重载前就存在、原来没有对应系统的实体不会补登记。
        private static void Rebind(List<UpdateEntry> updates, RuntimeTypeHandleFrozenDictionary<IEntitySystem> systems)
        {
            var write = 0;

            for (var read = 0; read < updates.Count; read++)
            {
                var entity = updates[read].Entity;

                if (entity.RuntimeId == updates[read].RuntimeId && systems.TryGetValue(entity.Factory.TypeHandle, out var system))
                {
                    updates[write++] = new UpdateEntry(entity, system);
                }
            }

            updates.RemoveRange(write, updates.Count - write);
        }

        /// <summary>
        /// 关闭调度器，从全局注册表注销并清空所有待更新实体列表。
        /// </summary>
        internal void Close()
        {
            EntitySystemRegistry.Remove(this);
            m_updates.Clear();
            m_lateUpdates.Clear();
            m_fixedUpdates.Clear();
        }

        /// <summary>
        /// 执行实体的 Awake 系统，并在它有 Update / LateUpdate / FixedUpdate 系统时登记到对应的列表。
        /// </summary>
        internal void Start(Entity entity)
        {
            var typeHandle = entity.Factory.TypeHandle;

            if (m_awakeSystems.TryGetValue(typeHandle, out var system))
            {
                try
                {
                    system.Invoke(entity);
                }
                catch (Exception e)
                {
                    BLogger.Error($"{entity.Factory.TypeName} Awake Error {e}");
                }

                // 系统里把自己销毁了。
                if (entity.IsDisposed)
                {
                    return;
                }
            }

            if (m_updateSystems.TryGetValue(typeHandle, out var updateSystem))
            {
                m_updates.Add(new UpdateEntry(entity, updateSystem));
            }

            if (m_lateUpdateSystems.TryGetValue(typeHandle, out var lateUpdateSystem))
            {
                m_lateUpdates.Add(new UpdateEntry(entity, lateUpdateSystem));
            }

            if (m_fixedUpdateSystems.TryGetValue(typeHandle, out var fixedUpdateSystem))
            {
                m_fixedUpdates.Add(new UpdateEntry(entity, fixedUpdateSystem));
            }
        }

        /// <summary>
        /// 执行指定实体的 Destroy 系统。
        /// </summary>
        /// <param name="entity">正在销毁的实体</param>
        internal void Destroy(Entity entity)
        {
            if (!m_destroySystems.TryGetValue(entity.Factory.TypeHandle, out var destroySystem))
            {
                return;
            }

            try
            {
                destroySystem.Invoke(entity);
            }
            catch (Exception e)
            {
                BLogger.Error($"{entity.Factory.TypeName} Destroy Error {e}");
            }
        }

        /// <summary>
        /// 执行本调度器中全部实体的 Update 系统。
        /// </summary>
        internal void Update() => Run(m_updates, "Update");

        /// <summary>
        /// 执行本调度器中全部实体的 LateUpdate 系统。
        /// </summary>
        internal void LateUpdate() => Run(m_lateUpdates, "LateUpdate");

        /// <summary>
        /// 执行本调度器中全部实体的 FixedUpdate 系统。
        /// </summary>
        internal void FixedUpdate() => Run(m_fixedUpdates, "FixedUpdate");

        private static void Run(List<UpdateEntry> updates, string name)
        {
            // 只跑这一次开始时已经登记的实体；执行过程中新登记的排在后面，下一次才开始执行。
            var count = updates.Count;
            var write = 0;

            for (var read = 0; read < count; read++)
            {
                var entry = updates[read];

                // 已经销毁的实体不再保留，后面的往前补位，顺序不变。
                if (entry.Entity.RuntimeId != entry.RuntimeId)
                {
                    continue;
                }

                try
                {
                    entry.System.Invoke(entry.Entity);
                }
                catch (Exception e)
                {
                    BLogger.Error($"{entry.Entity.Factory.TypeName} {name} Error {e}");
                }

                // 系统里把 Scene 销毁了：列表已经清空，不能再往里写。
                if (updates.Count < count)
                {
                    return;
                }

                if (write != read)
                {
                    updates[write] = entry;
                }

                write++;
            }

            if (write != count)
            {
                // 同时把这一次新登记的实体整体前移。
                updates.RemoveRange(write, count - write);
            }
        }
    }
}
