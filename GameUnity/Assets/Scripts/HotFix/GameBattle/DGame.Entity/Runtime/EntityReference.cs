namespace GameBattle
{
    /// <summary>
    /// 对实体的安全引用：实体销毁（包括被对象池复用）后自动失效，取出来是 null。
    /// </summary>
    public struct EntityReference<T> where T : IEntity
    {
        private T m_entity;
        private long m_runtimeId;

        private EntityReference(T t)
        {
            // 已销毁的实体 RuntimeId 是 0，不拦住的话会和 m_runtimeId 的 0 相等，被当成有效引用。
            if (t == null || t.IsDisposed)
            {
                m_entity = default(T);
                m_runtimeId = 0;
                return;
            }

            m_entity = t;
            m_runtimeId = t.RuntimeId;
        }

        /// <summary>
        /// 获取实体引用
        /// </summary>
        public T Value => IsValid ? m_entity : default(T);

        /// <summary>
        /// 检查引用是否有效
        /// </summary>
        public bool IsValid => m_entity != null && m_entity.RuntimeId == m_runtimeId;

        /// <summary>
        /// 清空实体引用，用于对象池回收时重置
        /// </summary>
        public void Clear()
        {
            m_entity = default(T);
            m_runtimeId = 0;
        }

        /// <summary>
        /// 将实体隐式包装为安全引用。
        /// </summary>
        /// <param name="t">目标实体</param>
        /// <returns>对应的实体安全引用</returns>
        public static implicit operator EntityReference<T>(T t)
        {
            return new EntityReference<T>(t);
        }

        /// <summary>
        /// 当实体已经被销毁过会返回 null
        /// </summary>
        public static implicit operator T(EntityReference<T> v)
        {
            return v.Value;
        }
    }
}
