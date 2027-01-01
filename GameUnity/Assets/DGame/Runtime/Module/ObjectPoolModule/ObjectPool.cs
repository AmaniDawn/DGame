using System;
using System.Collections.Generic;

namespace DGame
{
    // 资源的多个地址或类型可能命中同一 Unity 对象，由已有的目标索引共享引用。
    internal interface ITargetObjectPool<T> : IObjectPool<T> where T : BasePoolObject
    {
        T SpawnByTarget(object target);
        int GetSpawnCount(object target);
    }

    internal sealed partial class ObjectPoolModule
    {
        /// <summary>
        /// 内部泛型对象池
        /// </summary>
        /// <typeparam name="T"></typeparam>
        private sealed class ObjectPool<T> : BaseObjectPool, ITargetObjectPool<T> where T : BasePoolObject
        {
            private static string EMPTY_NAME = string.Empty;
            /// <summary>
            /// 同名对象按注册顺序形成双向循环链表。按节点摘除，避免释放时遍历整个同名组。
            /// </summary>
            private readonly Dictionary<string, PoolObject<T>> m_poolObjects;

            /// <summary>
            /// key -> 资源对象 value -> 内部对象池对象
            /// </summary>
            private readonly Dictionary<object, PoolObject<T>> m_poolObjectsMap;

            private readonly ReleaseObjectFilterCallback<T> m_defaultReleaseObjectFilterCallback;
            private readonly List<T> m_cachedCanReleaseObjects;
            private readonly List<T> m_cachedToReleaseObjects;
            private readonly bool m_allowMultiSpawn;

            // 每个池在 Update 开始时重置预算，注册和归还的快速路径也消耗同一份预算。
            private const int AUTO_SCAN_BATCH = 256;
            private const int AUTO_RELEASE_BATCH = 64;
            private int m_scanBudget = AUTO_SCAN_BATCH;
            private int m_releaseBudget = AUTO_RELEASE_BATCH;

            // 空闲表分为三段：[0, heapCount) 超容量候选堆、[heapCount, scanEnd) 待检查、余下已检查。
            private readonly List<PoolObject<T>> m_idle = new List<PoolObject<T>>();
            private readonly Action<BasePoolObject> m_priorityChanged;
            private int m_heapCount;
            private int m_scanEnd;
            private bool m_trimOverflow;
            private bool m_maintaining;
            private DateTime m_expiredBefore;
            private int m_capacity;
            private float m_expireTime;
            private float m_autoReleaseTime;

            /// <summary>
            /// 对象池对象类型
            /// </summary>
            public override Type ObjectType => typeof(T);

            /// <summary>
            /// 对象池中对象数量
            /// </summary>
            public override int Count => m_poolObjectsMap.Count;

            public override int CanReleaseCount
            {
                get
                {
                    GetCanReleaseObjects(m_cachedCanReleaseObjects);
                    return m_cachedCanReleaseObjects.Count;
                }
            }

            public override bool AllowMultiSpawn => m_allowMultiSpawn;
            public override float AutoReleaseInterval { get; set; }

            public override int Capacity
            {
                get => m_capacity;
                set
                {
                    if (value < 0)
                    {
                        throw new DGameException("对象池容量异常：小于0");
                    }

                    if (value == m_capacity)
                    {
                        return;
                    }

                    m_capacity = value;
                    RequestMaintenance();
                }
            }

            public override float ExpireTime
            {
                get => m_expireTime;
                set
                {
                    if (value < 0f)
                    {
                        throw new DGameException("无效的过期时间：小于0");
                    }

                    if (Math.Abs(ExpireTime - value) < 0.01f)
                    {
                        return;
                    }

                    m_expireTime = value;
                    RequestMaintenance();
                }
            }

            public override int Priority { get; set; }

            public ObjectPool(string name, bool allowMultiSpawn, float autoReleaseInterval, int capacity,
                float expireTime, int priority) : base(name)
            {
                m_poolObjects = new Dictionary<string, PoolObject<T>>();
                m_poolObjectsMap = new Dictionary<object, PoolObject<T>>();
                m_priorityChanged = OnPriorityChanged;
                m_defaultReleaseObjectFilterCallback = DefaultReleaseObjectFilterCallback;
                m_cachedCanReleaseObjects = new List<T>();
                m_cachedToReleaseObjects = new List<T>();
                m_allowMultiSpawn = allowMultiSpawn;
                AutoReleaseInterval = autoReleaseInterval;
                Capacity = capacity;
                ExpireTime = expireTime;
                Priority = priority;
                m_autoReleaseTime = 0f;
            }

            /// <summary>
            /// 注册对象
            /// </summary>
            /// <param name="obj">对象</param>
            /// <param name="spawned">是否已在使用</param>
            public void Register(T obj, bool spawned)
            {
                if (obj == null)
                {
                    throw new DGameException("注册的对象无效");
                }

                if (obj.Target == null || m_poolObjectsMap.ContainsKey(obj.Target))
                {
                    throw new DGameException($"对象池 '{Name}' 注册目标无效或已注册: {obj.Name}");
                }
                PoolObject<T> poolObject = PoolObject<T>.Create(obj, spawned);
                m_poolObjectsMap.Add(obj.Target, poolObject);
                if (m_poolObjects.TryGetValue(obj.Name, out var first))
                {
                    poolObject.Previous = first.Previous;
                    poolObject.Next = first;
                    first.Previous.Next = poolObject;
                    first.Previous = poolObject;
                }
                else
                {
                    poolObject.Previous = poolObject.Next = poolObject;
                    m_poolObjects.Add(obj.Name, poolObject);
                }
                if (!spawned)
                {
                    AddIdle(poolObject);
                }
                if (Count > m_capacity)
                {
                    TrimOverflow(poolObject);
                }
            }

            public bool CanSpawn()
            {
                return CanSpawn(EMPTY_NAME);
            }

            public bool CanSpawn(string name) => FindAvailable(name) != null;

            private PoolObject<T> FindAvailable(string name)
            {
                if (name == null)
                {
                    throw new DGameException("对象名称无效");
                }
                if (!m_poolObjects.TryGetValue(name, out var first))
                {
                    return null;
                }
                var item = first;
                do
                {
                    if (m_allowMultiSpawn || !item.IsUsing)
                    {
                        return item;
                    }
                    item = item.Next;
                } while (item != first);
                return null;
            }

            public T Spawn() => Spawn(EMPTY_NAME);

            public T Spawn(string name)
            {
                var item = FindAvailable(name);
                return item == null ? null : SpawnItem(item);
            }

            public T SpawnByTarget(object target)
            {
                var item = GetPoolObject(target);
                return item != null && (m_allowMultiSpawn || !item.IsUsing) ? SpawnItem(item) : null;
            }

            public int GetSpawnCount(object target) => GetPoolObject(target)?.SpawnCount ?? 0;

            private T SpawnItem(PoolObject<T> item)
            {
                if (!item.IsUsing)
                {
                    RemoveIdle(item);
                }
                return item.OnSpawn();
            }

            public void Recycle(T obj)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                Recycle(obj.Target);
            }

            public void Recycle(object obj)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                // 尝试从对象池中获取
                var poolObject = GetPoolObject(obj);

                if (poolObject != null)
                {
                    poolObject.OnRecycle();

                    if (!poolObject.IsUsing)
                    {
                        AddIdle(poolObject);
                        if (Count > m_capacity)
                        {
                            TrimOverflow(poolObject);
                        }
                    }
                }
                else
                {
                    throw new DGameException(Utility.StringUtil.Format("对象池中无此对象{0}，对象类型：{1}，对象的值是{2}",
                        new TypeNamePair(typeof(T), Name), obj.GetType().FullName, obj));
                }
            }

            private void RequestMaintenance()
            {
                m_autoReleaseTime = 0f;
                m_trimOverflow = Count > m_capacity;
                m_heapCount = 0;
                m_scanEnd = m_trimOverflow || m_expireTime < float.MaxValue ? m_idle.Count : 0;
                if (m_scanEnd > 0)
                {
                    m_expiredBefore = m_expireTime < float.MaxValue
                        ? DateTime.UtcNow.AddSeconds(-m_expireTime)
                        : DateTime.MinValue;
                }
            }

            // 保留全在用和唯一空闲项的快速路径，其他超容量情况交给 Update。
            private void TrimOverflow(PoolObject<T> changed)
            {
                if (m_idle.Count == 0)
                {
                    return;
                }
                if (m_scanEnd == 0 || !m_trimOverflow)
                {
                    RequestMaintenance();
                }
                if (m_idle.Count == 1 && !changed.IsUsing && !m_maintaining)
                {
                    Maintain();
                }
            }

            private void AddIdle(PoolObject<T> item)
            {
                item.IdleVersion++;
                item.IdleIndex = m_idle.Count;
                m_idle.Add(item);
                if (m_scanEnd > 0 && m_trimOverflow)
                {
                    SwapIdle(item.IdleIndex, m_scanEnd++);
                }
            }

            private void RemoveIdle(PoolObject<T> item)
            {
                // 每段都用末项补位，跨帧获取、手动释放和回调重入不会跳过待检查项。
                if (item.IdleIndex < m_heapCount)
                {
                    RemoveCandidate(item.IdleIndex);
                }
                if (item.IdleIndex < m_scanEnd)
                {
                    SwapIdle(item.IdleIndex, --m_scanEnd);
                }
                int last = m_idle.Count - 1;
                if (item.IdleIndex != last)
                {
                    SetIdle(item.IdleIndex, m_idle[last]);
                }
                m_idle.RemoveAt(last);
                item.IdleIndex = -1;
            }

            private void SwapIdle(int a, int b)
            {
                if (a != b)
                {
                    var item = m_idle[a];
                    SetIdle(a, m_idle[b]);
                    SetIdle(b, item);
                }
            }

            private void SetIdle(int index, PoolObject<T> item)
            {
                m_idle[index] = item;
                item.IdleIndex = index;
            }

            private void OnPriorityChanged(BasePoolObject item)
            {
                // 直接修改对象属性与调用 SetPriority 均需调整候选顺序。
                int index = m_poolObjectsMap[item.Target].IdleIndex;
                if (index >= 0 && index < m_heapCount)
                {
                    RestoreHeap(index, m_idle[index]);
                }
            }

            private void RemoveCandidate(int index)
            {
                var last = m_idle[--m_heapCount];
                if (index != m_heapCount)
                {
                    SetIdle(m_heapCount, m_idle[index]);
                    RestoreHeap(index, last);
                }
            }

            // 新增、移除和优先级变更均只调整一条堆路径，排序规则与显式 Release 一致。
            private void RestoreHeap(int index, PoolObject<T> item)
            {
                int start = index;
                while (index > 0)
                {
                    int parent = (index - 1) / 2;
                    if (SortCandidateObjects(item.Peek(), m_idle[parent].Peek()) >= 0)
                    {
                        break;
                    }
                    SetIdle(index, m_idle[parent]);
                    index = parent;
                }
                if (index == start)
                {
                    while (index < m_heapCount / 2)
                    {
                        int child = index * 2 + 1;
                        if (child + 1 < m_heapCount &&
                            SortCandidateObjects(m_idle[child + 1].Peek(), m_idle[child].Peek()) < 0)
                        {
                            child++;
                        }
                        if (SortCandidateObjects(item.Peek(), m_idle[child].Peek()) <= 0)
                        {
                            break;
                        }
                        SetIdle(index, m_idle[child]);
                        index = child;
                    }
                }
                SetIdle(index, item);
            }

            public void SetLocked(T obj, bool locked)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                SetLocked(obj.Target, locked);
            }

            public void SetLocked(object obj, bool locked)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                var poolObject = GetPoolObject(obj);

                if (poolObject != null)
                {
                    poolObject.Locked = locked;
                }
                else
                {
                    throw new DGameException(Utility.StringUtil.Format("对象池中无此对象{0}，对象类型：{1}，对象的值是{2}",
                        new TypeNamePair(typeof(T), Name), obj.GetType().FullName, obj));
                }
            }

            public void SetPriority(T obj, int priority)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                SetPriority(obj.Target, priority);
            }

            public void SetPriority(object obj, int priority)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                var poolObject = GetPoolObject(obj);

                if (poolObject != null)
                {
                    poolObject.Priority = priority;
                }
                else
                {
                    throw new DGameException(Utility.StringUtil.Format("对象池中无此对象{0}，对象类型：{1}，对象的值是{2}",
                        new TypeNamePair(typeof(T), Name), obj.GetType().FullName, obj));
                }
            }

            public bool ReleaseObject(T obj)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                return ReleaseObject(obj.Target);
            }

            public bool ReleaseObject(object obj)
            {
                if (obj == null)
                {
                    throw new DGameException("对象无效");
                }

                var poolObject = GetPoolObject(obj);

                return poolObject != null && TryRelease(poolObject);
            }

            private bool TryRelease(PoolObject<T> poolObject)
            {
                if (!poolObject.CanRelease)
                {
                    return false;
                }

                RemoveIdle(poolObject);
                if (poolObject.Next == poolObject)
                {
                    m_poolObjects.Remove(poolObject.Name);
                }
                else
                {
                    poolObject.Previous.Next = poolObject.Next;
                    poolObject.Next.Previous = poolObject.Previous;
                    if (m_poolObjects[poolObject.Name] == poolObject)
                    {
                        m_poolObjects[poolObject.Name] = poolObject.Next;
                    }
                }
                m_poolObjectsMap.Remove(poolObject.Peek().Target);
                if (m_trimOverflow && Count <= m_capacity)
                {
                    m_trimOverflow = false;
                }
                poolObject.ReleaseObj(false);
                MemoryPool.Release(poolObject);
                return true;
            }

            public override void Release()
            {
                Release(Count - m_capacity, m_defaultReleaseObjectFilterCallback);
            }

            public override void Release(int releaseCnt)
            {
                Release(releaseCnt, m_defaultReleaseObjectFilterCallback);
            }

            public void Release(ReleaseObjectFilterCallback<T> releaseObjectFilterCallback)
            {
                Release(Count - m_capacity, releaseObjectFilterCallback);
            }

            public void Release(int releaseCnt,
                ReleaseObjectFilterCallback<T> releaseObjectFilterCallback)
            {
                if (releaseObjectFilterCallback == null)
                {
                    throw new DGameException("释放对象池对象的过滤回调函数无效");
                }

                if (releaseCnt < 0)
                {
                    releaseCnt = 0;
                }

                DateTime expireTime = DateTime.MinValue;

                if (m_expireTime < float.MaxValue)
                {
                    // 计算过期时间
                    expireTime = DateTime.UtcNow.AddSeconds(-m_expireTime);
                }

                m_autoReleaseTime = 0.0f;
                GetCanReleaseObjects(m_cachedCanReleaseObjects);
                List<T> toReleaseObjs = releaseObjectFilterCallback(m_cachedCanReleaseObjects, releaseCnt, expireTime);

                if (toReleaseObjs == null || toReleaseObjs.Count <= 0)
                {
                    return;
                }

                foreach (var releaseObj in toReleaseObjs)
                {
                    ReleaseObject(releaseObj);
                }
            }

            public override void ReleaseAllUnused()
            {
                m_autoReleaseTime = 0.0f;
                m_heapCount = m_scanEnd = 0;
                GetCanReleaseObjects(m_cachedCanReleaseObjects);

                foreach (var recycleObject in m_cachedCanReleaseObjects)
                {
                    ReleaseObject(recycleObject);
                }
            }

            internal override void Update(float elapsedSeconds, float realElapseSeconds)
            {
                if (m_maintaining)
                {
                    return;
                }

                m_scanBudget = AUTO_SCAN_BATCH;
                m_releaseBudget = AUTO_RELEASE_BATCH;
                m_autoReleaseTime += realElapseSeconds;
                if (m_scanEnd == 0)
                {
                    if (m_autoReleaseTime < AutoReleaseInterval)
                    {
                        return;
                    }
                    RequestMaintenance();
                }
                Maintain();
            }

            private void Maintain()
            {
                m_maintaining = true;
                try
                {
                    while (m_scanBudget > 0 && m_scanEnd > 0 && m_releaseBudget > 0)
                    {
                        m_scanBudget--;
                        if (m_heapCount == m_scanEnd)
                        {
                            // 过期检查完成后按全池优先级淘汰，出堆项移至待检查段末位。
                            if (!m_trimOverflow)
                            {
                                m_heapCount = m_scanEnd = 0;
                                break;
                            }
                            RemoveCandidate(0);
                        }
                        else if (m_expiredBefore == DateTime.MinValue ||
                                 m_idle[m_scanEnd - 1].LastUseTime > m_expiredBefore)
                        {
                            int index = m_scanEnd - 1;
                            var item = m_idle[index];
                            bool candidate = m_trimOverflow && item.CanRelease;
                            // 自定义检查可能已经移动该项或重置扫描范围。
                            if (index != m_scanEnd - 1 || item.IdleIndex != index)
                            {
                                continue;
                            }
                            if (candidate)
                            {
                                item.Peek().PriorityChanged = m_priorityChanged;
                                SetIdle(item.IdleIndex, m_idle[m_heapCount]);
                                RestoreHeap(m_heapCount++, item);
                            }
                            else
                            {
                                m_scanEnd--;
                            }
                            continue;
                        }

                        // 先推进游标，再复核释放条件并触发回调。
                        if (TryRelease(m_idle[--m_scanEnd]))
                        {
                            m_releaseBudget--;
                        }
                    }
                }
                finally
                {
                    m_maintaining = false;
                }
            }

            public override PoolObjectInfo[] GetAllPoolObjectInfos()
            {
                var poolObjectInfos = new PoolObjectInfo[Count];
                int index = 0;

                foreach (var first in m_poolObjects.Values)
                {
                    var poolObject = first;
                    do
                    {
                        poolObjectInfos[index++] = new PoolObjectInfo(poolObject.Name, poolObject.Locked,
                            poolObject.CustomCanReleaseFlag, poolObject.Priority, poolObject.LastUseTime,
                            poolObject.SpawnCount);
                        poolObject = poolObject.Next;
                    } while (poolObject != first);
                }

                return poolObjectInfos;
            }

            internal override void Destroy()
            {
                foreach (var poolObj in m_poolObjectsMap.Values)
                {
                    poolObj.ReleaseObj(true);
                    MemoryPool.Release(poolObj);
                }

                m_poolObjectsMap.Clear();
                m_poolObjects.Clear();
                m_idle.Clear();
                m_heapCount = m_scanEnd = 0;
                m_cachedCanReleaseObjects.Clear();
                m_cachedToReleaseObjects.Clear();
            }

            private PoolObject<T> GetPoolObject(object target)
            {
                if (target == null)
                {
                    throw new DGameException("目标对象无效");
                }

                return m_poolObjectsMap.TryGetValue(target, out var item) ? item : null;
            }

            private void GetCanReleaseObjects(List<T> result)
            {
                if (result == null)
                {
                    throw new DGameException("传入的列表参数无效");
                }

                result.Clear();

                foreach (var poolObject in m_poolObjectsMap.Values)
                {
                    if (!poolObject.CanRelease)
                    {
                        continue;
                    }

                    result.Add(poolObject.Peek());
                }
            }

            private List<T> DefaultReleaseObjectFilterCallback(List<T> candidateObjects, int toReleaseCount,
                DateTime expireTime)
            {
                m_cachedToReleaseObjects.Clear();

                // 检查是否有设置过期时间
                if (expireTime > DateTime.MinValue)
                {
                    for (int i = candidateObjects.Count - 1; i >= 0; i--)
                    {
                        var poolObject = candidateObjects[i];

                        // 对象最后使用时间 <= 过期时间阈值
                        if (poolObject.LastUseTime <= expireTime)
                        {
                            m_cachedToReleaseObjects.Add(poolObject);
                            int last = candidateObjects.Count - 1;
                            candidateObjects[i] = candidateObjects[last];
                            candidateObjects.RemoveAt(last);
                        }
                    }

                    toReleaseCount -= m_cachedToReleaseObjects.Count;
                }

                if (toReleaseCount <= 0 || candidateObjects.Count == 0)
                {
                    return m_cachedToReleaseObjects;
                }
                candidateObjects.Sort(SortCandidateObjects);

                for (int i = 0; i < candidateObjects.Count && toReleaseCount > 0; i++)
                {
                    m_cachedToReleaseObjects.Add(candidateObjects[i]);
                    toReleaseCount--;
                }

                return m_cachedToReleaseObjects;
            }

            private int SortCandidateObjects(T a, T b)
            {
                int priorityCompare = b.Priority.CompareTo(a.Priority);
                return priorityCompare != 0 ? priorityCompare : a.LastUseTime.CompareTo(b.LastUseTime);
            }
        }
    }
}
