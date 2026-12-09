using System;

namespace GameBattle
{
    /// <summary>
    /// 自己不是 <see cref="Entity"/>、但可以挂组件的对象（Scene）。
    /// 组件实际挂在一个隐藏的根实体 <see cref="ComponentRoot"/> 下，组件操作见 <see cref="ComponentHostExtensions"/>。
    /// </summary>
    public interface IComponentHost : IEntity
    {
        /// <summary>
        /// 框架内部使用：取这个对象的根实体。
        /// </summary>
        /// <param name="create">还没有时是否创建；不创建、或对象已经销毁时返回 null</param>
        ComponentRoot GetComponentRoot(bool create);
    }

    /// <summary>
    /// Scene 用来挂组件的根实体：Scene 的组件都是这个实体的组件，它销毁时组件一起销毁。
    /// 组件里用 <see cref="Entity.GetHost{T}"/> 拿到所属的 Scene。
    /// </summary>
    public sealed class ComponentRoot : Entity
    {
        /// <summary>
        /// 这个根实体所属的 Scene。
        /// </summary>
        public IEntity Host { get; private set; }

        /// <summary>
        /// 获取或按需创建宿主对应的根实体。第一次挂组件时才创建，未挂组件的 Scene 不产生开销。
        /// </summary>
        /// <param name="root">宿主当前持有的根实体引用</param>
        /// <param name="scene">所属的 Scene</param>
        /// <param name="create">尚未创建时是否自动创建</param>
        /// <returns>根实体实例；不创建或 Scene 已销毁时返回 null</returns>
        internal static ComponentRoot Get(ref ComponentRoot root, Scene scene, bool create)
        {
            if (root is { IsDisposed: false })
            {
                return root;
            }

            if (!create)
            {
                return null;
            }

            if (scene.IsDisposed)
            {
                BLogger.Error("Scene: cannot add a component to a disposed object");
                return null;
            }

            // 不走对象池：Host 不用在销毁时清掉，组件的 Destroy 系统里还能拿到它。
            root = Create<ComponentRoot>(scene, false);
            root.Host = scene;
            return root;
        }
    }

    /// <summary>
    /// Scene 的组件操作，用法和 <see cref="Entity"/> 上的同名方法一样。
    /// </summary>
    public static class ComponentHostExtensions
    {
        /// <summary>
        /// 在宿主上创建并挂载指定类型的组件。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="isPool">是否从对象池创建</param>
        /// <returns>创建并挂载后的组件；宿主已销毁或同类型组件已存在时返回 null</returns>
        public static T AddComponent<T>(this IComponentHost host, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.AddComponent<T>(isPool);
        }

        /// <summary>
        /// 在宿主上创建并挂载指定 Id 的组件。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="id">组件 Id</param>
        /// <param name="isPool">是否从对象池创建</param>
        /// <returns>创建并挂载后的组件；宿主已销毁或冲突时返回 null</returns>
        public static T AddComponent<T>(this IComponentHost host, long id, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.AddComponent<T>(id, isPool);
        }

        /// <summary>
        /// 按运行时类型在宿主上创建并挂载组件。
        /// </summary>
        /// <param name="host">组件宿主</param>
        /// <param name="type">组件运行时类型</param>
        /// <param name="isPool">是否从对象池创建</param>
        /// <returns>创建并挂载后的组件；宿主已销毁或同类型组件已存在时返回 null</returns>
        public static Entity AddComponent(this IComponentHost host, Type type, bool isPool = true)
        {
            return host.GetComponentRoot(true)?.AddComponent(type, isPool);
        }

        /// <summary>
        /// 将已存在的组件实体挂载到宿主上。
        /// </summary>
        /// <param name="host">组件宿主</param>
        /// <param name="component">要挂载的组件实体</param>
        /// <returns>挂载成功返回 true，否则返回 false</returns>
        public static bool AddComponent(this IComponentHost host, Entity component)
        {
            return host.GetComponentRoot(true)?.AddComponent(component) ?? false;
        }

        /// <summary>
        /// 检查宿主上是否存在指定类型的普通组件。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <returns>存在返回 true，否则返回 false</returns>
        public static bool HasComponent<T>(this IComponentHost host) where T : Entity
        {
            return host.GetComponentRoot(false)?.HasComponent<T>() ?? false;
        }

        /// <summary>
        /// 按运行时类型检查宿主上是否存在对应的普通组件。
        /// </summary>
        /// <param name="host">组件宿主</param>
        /// <param name="type">组件运行时类型</param>
        /// <returns>存在返回 true，否则返回 false</returns>
        public static bool HasComponent(this IComponentHost host, Type type)
        {
            return host.GetComponentRoot(false)?.HasComponent(type) ?? false;
        }

        /// <summary>
        /// 获取宿主上指定类型的普通组件。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <returns>组件实例；不存在时返回 null</returns>
        public static T GetComponent<T>(this IComponentHost host) where T : Entity
        {
            return host.GetComponentRoot(false)?.GetComponent<T>();
        }

        /// <summary>
        /// 按 Id 获取宿主上的 <see cref="IMultiComponent"/> 组件。
        /// </summary>
        /// <typeparam name="T">多实例组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="id">组件 Id</param>
        /// <returns>组件实例；不存在或类型不匹配时返回 null</returns>
        public static T GetComponent<T>(this IComponentHost host, long id) where T : Entity, IMultiComponent
        {
            return host.GetComponentRoot(false)?.GetComponent<T>(id);
        }

        /// <summary>
        /// 按运行时类型获取宿主上的普通组件。
        /// </summary>
        /// <param name="host">组件宿主</param>
        /// <param name="type">组件运行时类型</param>
        /// <returns>组件实例；不存在时返回 null</returns>
        public static Entity GetComponent(this IComponentHost host, Type type)
        {
            return host.GetComponentRoot(false)?.GetComponent(type);
        }

        /// <summary>
        /// 获取宿主上指定类型的组件；若不存在则创建并挂载。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="isPool">新建时是否从对象池创建</param>
        /// <returns>已有或新建的组件实例；宿主已销毁时返回 null</returns>
        public static T GetOrAddComponent<T>(this IComponentHost host, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.GetOrAddComponent<T>(isPool);
        }

        /// <summary>
        /// 移除宿主上指定类型的普通组件。
        /// </summary>
        /// <typeparam name="T">组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="isDispose">true 同时销毁组件，false 仅从宿主解绑</param>
        public static void RemoveComponent<T>(this IComponentHost host, bool isDispose = true) where T : Entity
        {
            host.GetComponentRoot(false)?.RemoveComponent<T>(isDispose);
        }

        /// <summary>
        /// 按 Id 移除宿主上的 <see cref="IMultiComponent"/> 组件。
        /// </summary>
        /// <typeparam name="T">多实例组件类型</typeparam>
        /// <param name="host">组件宿主</param>
        /// <param name="id">组件 Id</param>
        /// <param name="isDispose">true 同时销毁组件，false 仅从宿主解绑</param>
        public static void RemoveComponent<T>(this IComponentHost host, long id, bool isDispose = true) where T : Entity, IMultiComponent
        {
            host.GetComponentRoot(false)?.RemoveComponent<T>(id, isDispose);
        }

        /// <summary>
        /// 移除宿主上指定的组件实例。
        /// </summary>
        /// <param name="host">组件宿主</param>
        /// <param name="component">要移除的组件实例</param>
        /// <param name="isDispose">true 同时销毁组件，false 仅从宿主解绑</param>
        public static void RemoveComponent(this IComponentHost host, Entity component, bool isDispose = true)
        {
            host.GetComponentRoot(false)?.RemoveComponent(component, isDispose);
        }
    }
}
