using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace GameBattle
{
    /// <summary>
    /// 专用于 <see cref="RuntimeTypeHandle"/> 键的冻结字典（不可变只读字典）。
    /// </summary>
    /// <typeparam name="TValue">字典中值的类型。</typeparam>
    public sealed class RuntimeTypeHandleFrozenDictionary<TValue>
    {
        private readonly FrozenHashTable m_hashTable;
        private readonly TValue[] m_values;
        private readonly RuntimeTypeHandle[] m_keys;

        /// <summary>
        /// 使用键数组和值数组构建只读冻结字典。
        /// </summary>
        /// <param name="keys">非空且无重复的键数组</param>
        /// <param name="values">与 <paramref name="keys"/> 等长的值数组</param>
        public RuntimeTypeHandleFrozenDictionary(RuntimeTypeHandle[] keys, TValue[] values)
        {
            if (keys == null)
            {
                throw new ArgumentNullException(nameof(keys));
            }

            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            if (keys.Length != values.Length)
            {
                throw new ArgumentException("Keys and values arrays must have the same length");
            }

            if (keys.Length == 0)
            {
                throw new ArgumentException("Arrays cannot be empty");
            }

            int[] arrayPoolHashCodes = ArrayPool<int>.Shared.Rent(keys.Length);
            Span<int> hashCodes = arrayPoolHashCodes.AsSpan(0, keys.Length);

            for (int i = 0; i < keys.Length; i++)
            {
                hashCodes[i] = keys[i].GetHashCode();
            }

            m_hashTable = FrozenHashTable.Create(hashCodes, hashCodesAreUnique: false);

            m_keys = new RuntimeTypeHandle[keys.Length];
            m_values = new TValue[keys.Length];

            for (int srcIndex = 0; srcIndex < hashCodes.Length; srcIndex++)
            {
                int destIndex = hashCodes[srcIndex];
                m_keys[destIndex] = keys[srcIndex];
                m_values[destIndex] = values[srcIndex];
            }

            ArrayPool<int>.Shared.Return(arrayPoolHashCodes);
        }

        /// <summary>
        /// 从使用默认比较器的非空普通字典构建只读冻结字典。
        /// </summary>
        /// <param name="source">源字典</param>
        public RuntimeTypeHandleFrozenDictionary(Dictionary<RuntimeTypeHandle, TValue> source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (!ReferenceEquals(source.Comparer, EqualityComparer<RuntimeTypeHandle>.Default))
            {
                throw new ArgumentException("Source dictionary must use default comparer", nameof(source));
            }

            if (source.Count == 0)
            {
                throw new ArgumentException("Source dictionary cannot be empty", nameof(source));
            }

            KeyValuePair<RuntimeTypeHandle, TValue>[] entries = new KeyValuePair<RuntimeTypeHandle, TValue>[source.Count];
            ((ICollection<KeyValuePair<RuntimeTypeHandle, TValue>>)source).CopyTo(entries, 0);

            m_keys = new RuntimeTypeHandle[entries.Length];
            m_values = new TValue[entries.Length];

            int[] arrayPoolHashCodes = ArrayPool<int>.Shared.Rent(entries.Length);
            Span<int> hashCodes = arrayPoolHashCodes.AsSpan(0, entries.Length);

            for (int i = 0; i < entries.Length; i++)
            {
                hashCodes[i] = entries[i].Key.GetHashCode();
            }

            m_hashTable = FrozenHashTable.Create(hashCodes, hashCodesAreUnique: false);

            for (int srcIndex = 0; srcIndex < hashCodes.Length; srcIndex++)
            {
                int destIndex = hashCodes[srcIndex];
                m_keys[destIndex] = entries[srcIndex].Key;
                m_values[destIndex] = entries[srcIndex].Value;
            }

            ArrayPool<int>.Shared.Return(arrayPoolHashCodes);
        }

        /// <summary>
        /// 获取字典中包含的键值对总数。
        /// </summary>
        public int Count => m_hashTable.Count;

        /// <summary>
        /// 获取与指定 <see cref="RuntimeTypeHandle"/> 关联的值；键不存在时抛出 <see cref="KeyNotFoundException"/>。
        /// </summary>
        /// <param name="key">要查找的类型句柄</param>
        /// <returns>关联的值</returns>
        public TValue this[RuntimeTypeHandle key]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                int index = FindEntryIndex(key);

                if (index < 0)
                {
                    throw new KeyNotFoundException("RuntimeTypeHandle not found in dictionary");
                }

                return m_values[index];
            }
        }

        /// <summary>
        /// 判断字典中是否包含指定的 <see cref="RuntimeTypeHandle"/> 键。
        /// </summary>
        /// <param name="key">要查找的类型句柄</param>
        /// <returns>存在返回 true，否则返回 false</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ContainsKey(RuntimeTypeHandle key)
        {
            return FindEntryIndex(key) >= 0;
        }

        /// <summary>
        /// 尝试获取与指定 <see cref="RuntimeTypeHandle"/> 关联的值。
        /// </summary>
        /// <param name="key">要查找的类型句柄</param>
        /// <param name="value">查找到时返回对应的值，否则为默认值</param>
        /// <returns>查找成功返回 true，否则返回 false</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGetValue(RuntimeTypeHandle key, out TValue value)
        {
            int index = FindEntryIndex(key);

            if (index >= 0)
            {
                value = m_values[index];
                return true;
            }

            value = default;
            return false;
        }

        /// <summary>
        /// 返回遍历当前字典所有键值对的枚举器。
        /// </summary>
        /// <returns>键值对枚举器</returns>
        public IEnumerator<KeyValuePair<RuntimeTypeHandle, TValue>> GetEnumerator()
        {
            RuntimeTypeHandle[] keys = m_keys;
            TValue[] values = m_values;

            for (int i = 0; i < keys.Length; i++)
            {
                yield return new KeyValuePair<RuntimeTypeHandle, TValue>(keys[i], values[i]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindEntryIndex(RuntimeTypeHandle key)
        {
            int hashCode = key.GetHashCode();
            m_hashTable.FindMatchingEntries(hashCode, out int index, out int endIndex);

            RuntimeTypeHandle[] keys = m_keys;

            while (index <= endIndex)
            {
                if (key.Equals(keys[index]))
                {
                    return index;
                }

                index++;
            }

            return -1;
        }
    }
}
