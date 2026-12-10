using System;
using System.Runtime.CompilerServices;

namespace GameBattle
{
    /// <summary>
    /// 为对象池提供实例的租借状态。
    /// </summary>
    public interface IObjectPool
    {
        /// <summary>
        /// 对象当前是否处于租借状态：租出时为 true，归还后为 false。
        /// </summary>
        bool IsRented { get; set; }
    }

    /// <summary>
    /// 按泛型参数 T 划分缓存的静态线程本地对象池。
    /// </summary>
    /// <typeparam name="T">实现 <see cref="IObjectPool"/> 且具有公共无参构造函数的具体引用类型。</typeparam>
    public static class ObjectPool<T> where T : class, IObjectPool, new()
    {
        private sealed class Cache
        {
            /// <summary>
            /// 当前线程的对象池底层数组。
            /// </summary>
            public T[] Items = new T[16];

            /// <summary>
            /// 当前缓存中的空闲对象数量。
            /// </summary>
            public int Count;
        }

        [ThreadStatic]
        private static Cache m_cache;

        private const int MaxPoolSize = 8192;

        /// <summary>
        /// 租借一个对象，池为空时通过 T 的公共无参构造函数创建新对象。
        /// </summary>
        public static T Rent()
        {
            var instance = TryPop(m_cache ??= new Cache()) ?? new T();
            instance.IsRented = true;
            return instance;
        }

        /// <summary>
        /// 租借一个对象，并返回用于在 <c>using</c> 块结束时自动归还的包装结构。
        /// </summary>
        /// <param name="item">输出租借到的对象实例</param>
        /// <returns>可在释放时自动归还对象的句柄</returns>
        public static PooledObject<T> Rent(out T item) => new PooledObject<T>(item = Rent());

        /// <summary>
        /// 租借一个对象，池为空时才调用指定生成器。
        /// </summary>
        public static T Rent(Func<T> generator)
        {
            if (generator == null)
            {
                throw new ArgumentNullException(nameof(generator));
            }

            var instance = TryPop(m_cache ??= new Cache()) ?? generator();
            instance.IsRented = true;
            return instance;
        }

        /// <summary>
        /// 将对象归还到当前线程的对象池，缓存已满时不再保留该对象。
        /// </summary>
        public static void Return(T item)
        {
            if (item == null || !item.IsRented)
            {
                return;
            }

            item.IsRented = false;

            var cache = m_cache ??= new Cache();
            var count = cache.Count;
            var items = cache.Items;

            if ((uint)count < (uint)items.Length)
            {
                items[count] = item;
                cache.Count = count + 1;
            }
            else
            {
                Grow(cache, item);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static T TryPop(Cache cache)
        {
            var index = cache.Count - 1;
            var items = cache.Items;

            if ((uint)index >= (uint)items.Length)
            {
                return null;
            }

            var instance = items[index];
            items[index] = null;
            cache.Count = index;
            return instance;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Grow(Cache cache, T item)
        {
            var count = cache.Count;

            if (count >= MaxPoolSize)
            {
                return;
            }

            Array.Resize(ref cache.Items, Math.Min(MaxPoolSize, count * 2));
            cache.Items[count] = item;
            cache.Count = count + 1;
        }

        /// <summary>
        /// 清空当前线程、当前泛型参数 T 对应的对象池。
        /// </summary>
        public static void Clear()
        {
            var cache = m_cache;

            if (cache == null)
            {
                return;
            }

            Array.Clear(cache.Items, 0, cache.Count);
            cache.Count = 0;
        }
    }
}
