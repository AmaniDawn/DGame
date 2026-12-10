using System;

namespace GameBattle
{
    /// <summary>
    /// 配合 <see cref="ObjectPool{T}"/> 使用的作用域归还句柄，在 <see cref="IDisposable.Dispose"/> 时将对象归还到对象池。
    /// </summary>
    /// <typeparam name="T">池化对象类型</typeparam>
    public readonly struct PooledObject<T> : IDisposable where T : class, IObjectPool, new()
    {
        private readonly T m_value;

        /// <summary>
        /// 使用已租借的对象实例初始化作用域归还句柄。
        /// </summary>
        /// <param name="value">要管理归还的对象实例</param>
        public PooledObject(T value)
        {
            m_value = value;
        }

        void IDisposable.Dispose()
        {
            ObjectPool<T>.Return(m_value);
        }
    }
}
