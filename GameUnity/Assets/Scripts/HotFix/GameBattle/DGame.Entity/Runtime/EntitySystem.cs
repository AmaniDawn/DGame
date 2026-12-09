using System;

namespace GameBattle
{
    /// <summary>
    /// 可被安全引用的实体基础接口（包括 <see cref="Entity"/> 与 <see cref="Scene"/>）。
    /// </summary>
    public interface IEntity : IDisposable
    {
        /// <summary>
        /// 运行时唯一 Id；销毁后为 0。
        /// </summary>
        long RuntimeId { get; }

        /// <summary>
        /// 当前实例是否已经销毁。
        /// </summary>
        bool IsDisposed { get; }
    }

    /// <summary>
    /// 标在实体系统类（AwakeSystem&lt;T&gt;、UpdateSystem&lt;T&gt;、LateUpdateSystem&lt;T&gt;、FixedUpdateSystem&lt;T&gt;、DestroySystem&lt;T&gt;）上，源码生成器据此注册这个系统，没标的系统不会执行。
    /// 实体类本身不需要标：继承 <see cref="Entity"/> 就会被自动发现。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class EntityAttribute : Attribute { }

    /// <summary>
    /// 实体的生命周期系统。实现类要标注 <see cref="EntityAttribute"/> 才会被注册；
    /// 每个系统只对类型完全等于 T 的实体生效，不会作用到 T 的子类。
    /// </summary>
    public interface IEntitySystem
    {
        /// <summary>
        /// 对指定实体执行当前生命周期系统逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        void Invoke(Entity entity);
    }

    /// <summary>
    /// 实体 Awake 生命周期系统标记接口。
    /// </summary>
    public interface IAwakeSystem : IEntitySystem { }

    /// <summary>
    /// 实体 Update 生命周期系统标记接口。
    /// </summary>
    public interface IUpdateSystem : IEntitySystem { }

    /// <summary>
    /// 实体 LateUpdate 生命周期系统标记接口。
    /// </summary>
    public interface ILateUpdateSystem : IEntitySystem { }

    /// <summary>
    /// 实体 FixedUpdate 生命周期系统标记接口。
    /// </summary>
    public interface IFixedUpdateSystem : IEntitySystem { }

    /// <summary>
    /// 实体 Destroy 生命周期系统标记接口。
    /// </summary>
    public interface IDestroySystem : IEntitySystem { }

    /// <summary>
    /// 实体创建完成（组件已经挂到父实体上）后执行一次。
    /// </summary>
    /// <typeparam name="T">目标实体类型</typeparam>
    public abstract class AwakeSystem<T> : IAwakeSystem where T : Entity
    {
        protected abstract void Awake(T self);

        /// <summary>
        /// 调用当前系统的 Awake 逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        public void Invoke(Entity entity) => Awake((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 Update 执行一次。
    /// </summary>
    /// <typeparam name="T">目标实体类型</typeparam>
    public abstract class UpdateSystem<T> : IUpdateSystem where T : Entity
    {
        protected abstract void Update(T self);

        /// <summary>
        /// 调用当前系统的 Update 逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        public void Invoke(Entity entity) => Update((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 LateUpdate 执行一次。
    /// </summary>
    /// <typeparam name="T">目标实体类型</typeparam>
    public abstract class LateUpdateSystem<T> : ILateUpdateSystem where T : Entity
    {
        protected abstract void LateUpdate(T self);

        /// <summary>
        /// 调用当前系统的 LateUpdate 逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        public void Invoke(Entity entity) => LateUpdate((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 FixedUpdate 执行一次。
    /// </summary>
    /// <typeparam name="T">目标实体类型</typeparam>
    public abstract class FixedUpdateSystem<T> : IFixedUpdateSystem where T : Entity
    {
        protected abstract void FixedUpdate(T self);

        /// <summary>
        /// 调用当前系统的 FixedUpdate 逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        public void Invoke(Entity entity) => FixedUpdate((T)entity);
    }

    /// <summary>
    /// 实体销毁时执行一次：此时它的子组件已经销毁、IsDisposed 已经为 true，但 Scene、Id、Parent 还在。
    /// </summary>
    /// <typeparam name="T">目标实体类型</typeparam>
    public abstract class DestroySystem<T> : IDestroySystem where T : Entity
    {
        protected abstract void Destroy(T self);

        /// <summary>
        /// 调用当前系统的 Destroy 逻辑。
        /// </summary>
        /// <param name="entity">目标实体</param>
        public void Invoke(Entity entity) => Destroy((T)entity);
    }
}
