using System;
using System.Collections.Generic;

namespace GameBattle
{
    /// <summary>
    /// 每个实体类型一个：按运行时 <see cref="Type"/> 创建实体。
    /// 由源码生成器写出 <c>EntityFactory.Of&lt;T&gt;()</c>：T 在编译期就确定，所以不需要反射（IL2CPP 下也能用），也能走 T 自己的对象池。
    /// </summary>
    public abstract class EntityFactory
    {
        private static readonly Dictionary<Type, EntityFactory> ByType = new Dictionary<Type, EntityFactory>();

        /// <summary>
        /// 对应的实体运行时 <see cref="System.Type"/>。
        /// </summary>
        internal readonly Type Type;

        /// <summary>
        /// 对应的实体 <see cref="RuntimeTypeHandle"/>。
        /// </summary>
        internal readonly RuntimeTypeHandle TypeHandle;

        /// <summary>
        /// 对应实体类型的完整名称。
        /// </summary>
        internal readonly string TypeName;

        /// <summary>
        /// 这个类型是否实现了 <see cref="IMultiComponent"/>。
        /// </summary>
        internal readonly bool IsMulti;

        // 每个类型只在第一次用到时算一次；之后实体身上直接带着工厂，运行中不再查询类型信息。
        private EntityFactory(Type type, bool isMulti)
        {
            Type = type;
            TypeHandle = type.TypeHandle;
            TypeName = type.FullName;
            IsMulti = isMulti;
        }

        /// <summary>
        /// 创建实体并登记到 Scene（不触发 Awake）。
        /// </summary>
        /// <param name="scene">所属的 Scene</param>
        /// <param name="id">实体 Id</param>
        /// <param name="isPool">是否从对象池创建</param>
        /// <returns>创建的实体实例</returns>
        internal abstract Entity Create(Scene scene, long id, bool isPool);

        /// <summary>
        /// 获取指定泛型实体类型对应的静态工厂实例。
        /// </summary>
        /// <typeparam name="T">实体类型</typeparam>
        /// <returns>对应的实体工厂</returns>
        internal static EntityFactory For<T>() where T : Entity, new() => Factory<T>.Instance;

        /// <summary>
        /// 由生成的注册器调用：登记实体类型，之后可以按运行时类型创建它。
        /// </summary>
        /// <typeparam name="T">实体类型</typeparam>
        /// <returns>登记后的实体工厂</returns>
        public static EntityFactory Of<T>() where T : Entity, new()
        {
            var factory = Factory<T>.Instance;
            Register(factory);
            return factory;
        }

        /// <summary>
        /// 将指定工厂登记到按运行时类型查找的映射表。
        /// </summary>
        /// <param name="factory">实体工厂</param>
        internal static void Register(EntityFactory factory) => ByType[factory.Type] = factory;

        /// <summary>
        /// 从按运行时类型查找的映射表中移除指定工厂。
        /// </summary>
        /// <param name="factory">实体工厂</param>
        internal static void Unregister(EntityFactory factory) => ByType.Remove(factory.Type);

        /// <summary>
        /// 按运行时类型查找已注册的实体工厂；未注册时抛出异常。
        /// </summary>
        /// <param name="type">实体运行时类型</param>
        /// <returns>对应的实体工厂</returns>
        internal static EntityFactory Get(Type type)
        {
            if (ByType.TryGetValue(type, out var factory))
            {
                return factory;
            }

            throw new InvalidOperationException($"{type.FullName} is not a registered Entity type: it must be a non-abstract, non-generic class that inherits Entity, has a public parameterless constructor, and lives in an assembly built with DGameEntityGenerator.");
        }

        private sealed class Factory<T> : EntityFactory where T : Entity, new()
        {
            /// <summary>
            /// 当前泛型实体类型对应的单例工厂。
            /// </summary>
            public static readonly Factory<T> Instance = new Factory<T>();

            private Factory() : base(typeof(T), typeof(IMultiComponent).IsAssignableFrom(typeof(T))) { }

            /// <summary>
            /// 通过泛型路径创建实体并登记到 Scene（不触发 Awake）。
            /// </summary>
            /// <param name="scene">所属的 Scene</param>
            /// <param name="id">实体 Id</param>
            /// <param name="isPool">是否从对象池创建</param>
            /// <returns>创建的实体实例</returns>
            internal override Entity Create(Scene scene, long id, bool isPool) => Entity.CreateCore<T>(scene, id, isPool);
        }
    }
}
