using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace GameBattle
{
    /// <summary>
    /// 哈希辅助类，提供哈希表相关的工具方法。
    /// </summary>
    internal static class HashHelpers
    {
        /// <summary>
        /// 哈希冲突阈值。
        /// </summary>
        public const uint HashCollisionThreshold = 100;

        /// <summary>
        /// 小于数组最大长度的最大质数。
        /// </summary>
        public const int MaxPrimeArrayLength = 0x7FFFFFC3;

        /// <summary>
        /// 哈希计算使用的质数常量。
        /// </summary>
        public const int HashPrime = 101;

        private static readonly int[] PrimesArray =
        {
            3, 7, 11, 17, 23, 29, 37, 47, 59, 71, 89, 107, 131, 163, 197, 239, 293, 353, 431, 521, 631, 761, 919,
            1103, 1327, 1597, 1931, 2333, 2801, 3371, 4049, 4861, 5839, 7013, 8419, 10103, 12143, 14591,
            17519, 21023, 25229, 30293, 36353, 43627, 52361, 62851, 75431, 90523, 108631, 130363, 156437,
            187751, 225307, 270371, 324449, 389357, 467237, 560689, 672827, 807403, 968897, 1162687, 1395263,
            1674319, 2009191, 2411033, 2893249, 3471899, 4166287, 4999559, 5999471, 7199369
        };

        /// <summary>
        /// 预计算质数只读视图。
        /// </summary>
        internal static ReadOnlySpan<int> Primes => PrimesArray;

        /// <summary>
        /// 判断指定整数是否为质数。
        /// </summary>
        /// <param name="candidate">待判断的整数</param>
        /// <returns>是质数返回 true，否则返回 false</returns>
        public static bool IsPrime(int candidate)
        {
            if ((candidate & 1) != 0)
            {
                int limit = (int)Math.Sqrt(candidate);

                for (int divisor = 3; divisor <= limit; divisor += 2)
                {
                    if ((candidate % divisor) == 0)
                    {
                        return false;
                    }
                }

                return true;
            }

            return candidate == 2;
        }

        /// <summary>
        /// 获取大于或等于指定下限的最小质数。
        /// </summary>
        /// <param name="min">最小容量下限</param>
        /// <returns>不小于 <paramref name="min"/> 的质数</returns>
        public static int GetPrime(int min)
        {
            if (min < 0)
            {
                throw new ArgumentException("Capacity overflow");
            }

            foreach (int prime in Primes)
            {
                if (prime >= min)
                {
                    return prime;
                }
            }

            for (int i = (min | 1); i < int.MaxValue; i += 2)
            {
                if (IsPrime(i) && ((i - 1) % HashPrime != 0))
                {
                    return i;
                }
            }

            return min;
        }

        /// <summary>
        /// 计算哈希表扩容后的新质数容量。
        /// </summary>
        /// <param name="oldSize">旧容量</param>
        /// <returns>扩容后的质数容量</returns>
        public static int ExpandPrime(int oldSize)
        {
            int newSize = 2 * oldSize;

            if ((uint)newSize > MaxPrimeArrayLength && MaxPrimeArrayLength > oldSize)
            {
                Debug.Assert(MaxPrimeArrayLength == GetPrime(MaxPrimeArrayLength), "Invalid MaxPrimeArrayLength");
                return MaxPrimeArrayLength;
            }

            return GetPrime(newSize);
        }

        /// <summary>
        /// 预计算 64 位平台上快速取模所需的乘数。
        /// </summary>
        /// <param name="divisor">除数</param>
        /// <returns>快速取模乘数</returns>
        public static ulong GetFastModMultiplier(uint divisor) =>
            ulong.MaxValue / divisor + 1;

        /// <summary>
        /// 使用预计算乘数执行快速无符号取模运算。
        /// </summary>
        /// <param name="value">被除数</param>
        /// <param name="divisor">除数</param>
        /// <param name="multiplier">由 <see cref="GetFastModMultiplier"/> 计算的乘数</param>
        /// <returns>取模结果</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint FastMod(uint value, uint divisor, ulong multiplier)
        {
            if (Environment.Is64BitProcess)
            {
                var highbits = (uint)(((((multiplier * value) >> 32) + 1) * divisor) >> 32);
                Debug.Assert(highbits == value % divisor);
                return highbits;
            }
            else
            {
                return value % divisor;
            }
        }
    }
}
