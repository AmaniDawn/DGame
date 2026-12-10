using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace GameBattle
{
    /// <summary>
    /// 为冻结集合提供核心哈希表。
    /// </summary>
    internal readonly struct FrozenHashTable
    {
        private readonly Bucket[] m_buckets;
        private readonly ulong m_fastModMultiplier;

        private FrozenHashTable(int[] hashCodes, Bucket[] buckets, ulong fastModMultiplier)
        {
            Debug.Assert(hashCodes.Length != 0);
            Debug.Assert(buckets.Length != 0);

            HashCodes = hashCodes;
            m_buckets = buckets;
            m_fastModMultiplier = fastModMultiplier;
        }

        /// <summary>
        /// 根据预计算的哈希码数组构建冻结哈希表，并将每个条目的目标索引写回 <paramref name="hashCodes"/>。
        /// </summary>
        /// <param name="hashCodes">输入为哈希码，返回后每个位置被替换为重排后的目标索引</param>
        /// <param name="hashCodesAreUnique">输入哈希码是否已知互不重复</param>
        /// <returns>构建完成的冻结哈希表</returns>
        public static FrozenHashTable Create(Span<int> hashCodes, bool hashCodesAreUnique = false)
        {
            int numBuckets = CalcNumBuckets(hashCodes, hashCodesAreUnique);
            ulong fastModMultiplier = HashHelpers.GetFastModMultiplier((uint)numBuckets);

            int[] arrayPoolBuckets = ArrayPool<int>.Shared.Rent(numBuckets + hashCodes.Length);
            Span<int> bucketStarts = arrayPoolBuckets.AsSpan(0, numBuckets);
            Span<int> nexts = arrayPoolBuckets.AsSpan(numBuckets, hashCodes.Length);
            bucketStarts.Fill(-1);

            for (int index = 0; index < hashCodes.Length; index++)
            {
                int hashCode = hashCodes[index];
                int bucketNum = (int)HashHelpers.FastMod((uint)hashCode, (uint)bucketStarts.Length, fastModMultiplier);

                ref int bucketStart = ref bucketStarts[bucketNum];
                nexts[index] = bucketStart;
                bucketStart = index;
            }

            var hashtableHashcodes = new int[hashCodes.Length];
            var hashtableBuckets = new Bucket[bucketStarts.Length];
            int count = 0;

            for (int bucketNum = 0; bucketNum < hashtableBuckets.Length; bucketNum++)
            {
                int bucketStart = bucketStarts[bucketNum];

                if (bucketStart < 0)
                {
                    continue;
                }

                int bucketCount = 0;
                int index = bucketStart;
                bucketStart = count;

                while (index >= 0)
                {
                    ref int hashCode = ref hashCodes[index];
                    hashtableHashcodes[count] = hashCode;
                    hashCode = count;
                    count++;
                    bucketCount++;

                    index = nexts[index];
                }

                hashtableBuckets[bucketNum] = new Bucket(bucketStart, bucketCount);
            }

            Debug.Assert(count == hashtableHashcodes.Length);

            ArrayPool<int>.Shared.Return(arrayPoolBuckets);

            return new FrozenHashTable(hashtableHashcodes, hashtableBuckets, fastModMultiplier);
        }

        /// <summary>
        /// 查找与指定哈希码落入同一桶的条目索引范围（闭区间）。
        /// </summary>
        /// <param name="hashCode">要查询的哈希码</param>
        /// <param name="startIndex">起始索引</param>
        /// <param name="endIndex">结束索引（包含）</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void FindMatchingEntries(int hashCode, out int startIndex, out int endIndex)
        {
            Bucket[] buckets = m_buckets;
            ref Bucket b = ref buckets[HashHelpers.FastMod((uint)hashCode, (uint)buckets.Length, m_fastModMultiplier)];
            startIndex = b.StartIndex;
            endIndex = b.EndIndex;
        }

        /// <summary>
        /// 哈希表中包含的条目总数。
        /// </summary>
        public int Count => HashCodes.Length;

        /// <summary>
        /// 按桶连续排列的哈希码数组。
        /// </summary>
        internal int[] HashCodes { get; }

        private static int CalcNumBuckets(ReadOnlySpan<int> hashCodes, bool hashCodesAreUnique)
        {
            Debug.Assert(hashCodes.Length != 0);
            Debug.Assert(!hashCodesAreUnique || new HashSet<int>(hashCodes.ToArray()).Count == hashCodes.Length);

            const double AcceptableCollisionRate = 0.05;
            const int LargeInputSizeThreshold = 1000;
            const int MaxSmallBucketTableMultiplier = 16;
            const int MaxLargeBucketTableMultiplier = 3;

            HashSet<int> codes = null;
            int uniqueCodesCount = hashCodes.Length;

            if (!hashCodesAreUnique)
            {
                codes = new HashSet<int>();

                foreach (int hashCode in hashCodes)
                {
                    codes.Add(hashCode);
                }

                uniqueCodesCount = codes.Count;
            }

            Debug.Assert(uniqueCodesCount != 0);

            int minNumBuckets = uniqueCodesCount * 2;

            ReadOnlySpan<int> primes = HashHelpers.Primes;
            int minPrimeIndexInclusive = 0;

            while ((uint)minPrimeIndexInclusive < (uint)primes.Length && minNumBuckets > primes[minPrimeIndexInclusive])
            {
                minPrimeIndexInclusive++;
            }

            if (minPrimeIndexInclusive >= primes.Length)
            {
                return HashHelpers.GetPrime(uniqueCodesCount);
            }

            int maxNumBuckets =
                uniqueCodesCount *
                (uniqueCodesCount >= LargeInputSizeThreshold ? MaxLargeBucketTableMultiplier : MaxSmallBucketTableMultiplier);

            int maxPrimeIndexExclusive = minPrimeIndexInclusive;

            while ((uint)maxPrimeIndexExclusive < (uint)primes.Length && maxNumBuckets > primes[maxPrimeIndexExclusive])
            {
                maxPrimeIndexExclusive++;
            }

            if (maxPrimeIndexExclusive < primes.Length)
            {
                Debug.Assert(maxPrimeIndexExclusive != 0);
                maxNumBuckets = primes[maxPrimeIndexExclusive - 1];
            }

            const int BitsPerInt32 = 32;
            int[] seenBuckets = ArrayPool<int>.Shared.Rent((maxNumBuckets / BitsPerInt32) + 1);

            int bestNumBuckets = maxNumBuckets;
            int bestNumCollisions = uniqueCodesCount;
            int numBuckets = 0;
            int numCollisions = 0;

            for (int primeIndex = minPrimeIndexInclusive; primeIndex < maxPrimeIndexExclusive; primeIndex++)
            {
                numBuckets = primes[primeIndex];
                Array.Clear(seenBuckets, 0, Math.Min(numBuckets, seenBuckets.Length));

                numCollisions = 0;

                if (codes != null && uniqueCodesCount != hashCodes.Length)
                {
                    foreach (int code in codes)
                    {
                        if (!IsBucketFirstVisit(code))
                        {
                            break;
                        }
                    }
                }
                else
                {
                    foreach (int code in hashCodes)
                    {
                        if (!IsBucketFirstVisit(code))
                        {
                            break;
                        }
                    }
                }

                if (numCollisions < bestNumCollisions)
                {
                    bestNumBuckets = numBuckets;

                    if (numCollisions / (double)uniqueCodesCount <= AcceptableCollisionRate)
                    {
                        break;
                    }

                    bestNumCollisions = numCollisions;
                }
            }

            ArrayPool<int>.Shared.Return(seenBuckets);

            return bestNumBuckets;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            bool IsBucketFirstVisit(int code)
            {
                uint bucketNum = (uint)code % (uint)numBuckets;

                if ((seenBuckets[bucketNum / BitsPerInt32] & (1 << (int)bucketNum)) != 0)
                {
                    numCollisions++;

                    if (numCollisions >= bestNumCollisions)
                    {
                        return false;
                    }
                }
                else
                {
                    seenBuckets[bucketNum / BitsPerInt32] |= 1 << (int)bucketNum;
                }

                return true;
            }
        }

        private readonly struct Bucket
        {
            /// <summary>
            /// 当前桶在连续条目数组中的起始索引。
            /// </summary>
            public readonly int StartIndex;

            /// <summary>
            /// 当前桶在连续条目数组中的结束索引（包含）。
            /// </summary>
            public readonly int EndIndex;

            /// <summary>
            /// 使用起始索引和元素数量初始化哈希桶范围。
            /// </summary>
            /// <param name="startIndex">起始索引</param>
            /// <param name="count">桶内元素数量</param>
            public Bucket(int startIndex, int count)
            {
                Debug.Assert(count > 0);

                StartIndex = startIndex;
                EndIndex = startIndex + count - 1;
            }
        }
    }
}
