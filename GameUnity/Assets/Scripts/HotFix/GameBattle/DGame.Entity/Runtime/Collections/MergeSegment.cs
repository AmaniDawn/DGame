namespace GameBattle
{
    /// <summary>
    /// 用于合并字典的单个数据段，保存一组按键值并行排列的数组。
    /// </summary>
    /// <typeparam name="T">键类型</typeparam>
    /// <typeparam name="T1">值类型</typeparam>
    internal sealed class MergeSegment<T, T1>
    {
        /// <summary>
        /// 当前段包含的元素数量。
        /// </summary>
        public readonly int Count;

        /// <summary>
        /// 键数组。
        /// </summary>
        public readonly T[] TArray;

        /// <summary>
        /// 与 <see cref="TArray"/> 按下标对应的值数组。
        /// </summary>
        public readonly T1[] T1Array;

        /// <summary>
        /// 初始化一个键值合并数据段。
        /// </summary>
        /// <param name="count">有效元素数量</param>
        /// <param name="tArray">键数组</param>
        /// <param name="t1Array">值数组</param>
        public MergeSegment(int count, T[] tArray, T1[] t1Array)
        {
            Count = count;
            TArray = tArray;
            T1Array = t1Array;
        }
    }
}
