using System;
using System.Collections.Generic;

namespace GameBattle
{
    /// <summary>
    /// 动态合并多个类型映射段到单个 FrozenDictionary 的合并器。
    /// </summary>
    /// <typeparam name="TValue">映射的值类型。</typeparam>
    public sealed class TypeHandleMergerFrozenDictionary<TValue>
    {
        private int m_count;

        private RuntimeTypeHandleFrozenDictionary<TValue> m_mergedDictionary =
            new RuntimeTypeHandleFrozenDictionary<TValue>(
                new RuntimeTypeHandle[1] { typeof(FrozenHashTable).TypeHandle },
                new TValue[1] { default(TValue) });

        private readonly Dictionary<long, MergeSegment<RuntimeTypeHandle, TValue>> m_segments =
            new Dictionary<long, MergeSegment<RuntimeTypeHandle, TValue>>();

        /// <summary>
        /// 添加或替换指定来源标识的数据段，并立即重建合并后的冻结字典。
        /// </summary>
        /// <param name="segmentKey">数据段来源标识（例如程序集 Id）</param>
        /// <param name="runtimeTypeHandles">键数组</param>
        /// <param name="tValueArray">与键数组等长的值数组</param>
        public void Add(long segmentKey, RuntimeTypeHandle[] runtimeTypeHandles, TValue[] tValueArray)
        {
            var length = runtimeTypeHandles.Length;

            if (length != tValueArray.Length)
            {
                throw new ArgumentException("runtimeTypeHandles and tValueArray must have the same length");
            }

            if (length == 0)
            {
                return;
            }

            if (m_segments.TryGetValue(segmentKey, out var oldSegment))
            {
                m_count -= oldSegment.Count;
                m_segments[segmentKey] = new MergeSegment<RuntimeTypeHandle, TValue>(length, runtimeTypeHandles, tValueArray);
            }
            else
            {
                m_segments.Add(segmentKey, new MergeSegment<RuntimeTypeHandle, TValue>(length, runtimeTypeHandles, tValueArray));
            }

            m_count += length;
            RebuildDictionary();
        }

        /// <summary>
        /// 批量添加或替换多个来源的数据段，全部处理完后再一次性重建冻结字典。
        /// </summary>
        /// <param name="items">待添加的数据段序列</param>
        public void AddRange(IEnumerable<(long segmentKey, RuntimeTypeHandle[] runtimeTypeHandles, TValue[] tValueArray)> items)
        {
            var hasChanges = false;

            foreach (var (segmentKey, runtimeTypeHandles, tValueArray) in items)
            {
                var length = runtimeTypeHandles.Length;

                if (length != tValueArray.Length)
                {
                    throw new ArgumentException($"ID {segmentKey}: runtimeTypeHandles and tValueArray must have the same length");
                }

                if (length == 0)
                {
                    continue;
                }

                if (m_segments.TryGetValue(segmentKey, out var oldSegment))
                {
                    m_count -= oldSegment.Count;
                    m_segments[segmentKey] = new MergeSegment<RuntimeTypeHandle, TValue>(length, runtimeTypeHandles, tValueArray);
                }
                else
                {
                    m_segments.Add(segmentKey, new MergeSegment<RuntimeTypeHandle, TValue>(length, runtimeTypeHandles, tValueArray));
                }

                m_count += length;
                hasChanges = true;
            }

            if (hasChanges)
            {
                RebuildDictionary();
            }
        }

        /// <summary>
        /// 移除指定来源标识的数据段，并重建合并后的冻结字典。
        /// </summary>
        /// <param name="segmentKey">要移除的数据段来源标识</param>
        /// <returns>成功移除返回 true，不存在返回 false</returns>
        public bool Remove(long segmentKey)
        {
            if (!m_segments.Remove(segmentKey, out var segment))
            {
                return false;
            }

            m_count -= segment.Count;
            RebuildDictionary();
            return true;
        }

        private void RebuildDictionary()
        {
            if (m_count == 0)
            {
                m_mergedDictionary = new RuntimeTypeHandleFrozenDictionary<TValue>(
                    new RuntimeTypeHandle[1] { typeof(FrozenHashTable).TypeHandle },
                    new TValue[1] { default(TValue) });
                return;
            }

            var index = 0;
            var runtimeTypeHandles = new RuntimeTypeHandle[m_count];
            var tValueArray = new TValue[m_count];

            var keySpan = runtimeTypeHandles.AsSpan();
            var valueSpan = tValueArray.AsSpan();

            foreach (var segment in m_segments.Values)
            {
                var count = segment.Count;
                segment.TArray.AsSpan(0, count).CopyTo(keySpan.Slice(index, count));
                segment.T1Array.AsSpan(0, count).CopyTo(valueSpan.Slice(index, count));
                index += count;
            }

            m_mergedDictionary = new RuntimeTypeHandleFrozenDictionary<TValue>(runtimeTypeHandles, tValueArray);
        }

        /// <summary>
        /// 获取当前合并后的只读冻结字典快照。
        /// </summary>
        /// <returns>冻结字典实例</returns>
        public RuntimeTypeHandleFrozenDictionary<TValue> GetFrozenDictionary() => m_mergedDictionary;
    }
}
