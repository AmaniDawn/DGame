#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR

using Sirenix.OdinInspector;

#endif

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace DGame
{
    [DisallowMultipleComponent]
    internal sealed partial class ResourceExtComponent : MonoBehaviour
    {
        public static ResourceExtComponent Instance { get; private set; }

        // 每个目标只持有一份资源。换图原地更新记录，分帧扫描的游标保持有效。
        private readonly Dictionary<UnityEngine.Object, LoadedAssetObject> m_bindings = new();

        /// <summary>
        /// 检查是否可以释放资源时间间隔
        /// </summary>
        [SerializeField]
        private float checkCanReleaseInternal = 30f;

        private float m_checkCanReleaseTime = 0.0f;

        /// <summary>
        /// 对象池自动释放时间间隔
        /// </summary>
        [SerializeField]
        private float autoReleaseInternal = 60.0f;

        /// <summary>
        /// 每帧最大处理资源数量，用于分帧处理避免卡顿。
        /// </summary>
        [SerializeField]
        private int m_maxProcessPerFrame = 50;

        /// <summary>
        /// 当前正在处理的节点，用于分帧处理。
        /// </summary>
#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector]
#endif
        private LinkedListNode<LoadedAssetObject> m_currentProcessNode;

        /// <summary>
        /// 保存加载的图片对象
        /// </summary>
#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector, LabelText("保存加载的图片对象"), DisableInPlayMode]
#endif
        private LinkedList<LoadedAssetObject> m_loadedAssetObjectsLinkedList;

        /// <summary>
        /// 散图集合对象池
        /// </summary>
        private IObjectPool<AssetItemObject> m_assetItemPool;


#if UNITY_EDITOR
        public LinkedList<LoadedAssetObject> LoadAssetObjectsLinkedList
        {
            get => m_loadedAssetObjectsLinkedList;
            set => m_loadedAssetObjectsLinkedList = value;
        }
#endif

        private async void Start()
        {
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate);
            if (this == null)
            {
                return;
            }
            IObjectPoolModule poolModule = ModuleSystem.GetModule<IObjectPoolModule>();
            m_assetItemPool = poolModule.CreateMultiSpawnObjectPool<AssetItemObject>("SetAssetPool",
                autoReleaseInternal, 16, 60, 0);
            m_loadedAssetObjectsLinkedList = new LinkedList<LoadedAssetObject>();
            InitializedResources();
            Instance = this;
        }

        private void Update()
        {
            m_checkCanReleaseTime += Time.unscaledDeltaTime;

            if (m_checkCanReleaseTime < (double)checkCanReleaseInternal)
            {
                return;
            }
            ReleaseUnused();
        }

#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [Button("释放无引用资源", ButtonHeight = 30)]
#endif
        public void ReleaseUnused()
        {
            if (m_loadedAssetObjectsLinkedList == null || m_loadedAssetObjectsLinkedList.Count == 0)
            {
                m_currentProcessNode = null;
                m_checkCanReleaseTime = 0f;
                return;
            }

            // 如果当前没有正在处理的节点，从头开始
            if (m_currentProcessNode == null)
            {
                m_currentProcessNode = m_loadedAssetObjectsLinkedList.First;
            }

            int processedCount = 0;
            LinkedListNode<LoadedAssetObject> current = m_currentProcessNode;

            // 分帧处理：每帧最多处理 maxProcessPerFrame 个资源
            while (current != null && processedCount < m_maxProcessPerFrame)
            {
                var next = current.Next;
                if (current.Value.assetObject.IsCanRelease())
                {
                    m_bindings.Remove(current.Value.assetObject.TargetObject);
                    m_assetItemPool.Recycle(current.Value.assetTarget);
                    MemoryPool.Release(current.Value.assetObject);
                    m_loadedAssetObjectsLinkedList.Remove(current);
                }
                current = next;
                processedCount++;
            }
            m_currentProcessNode = current;

            if (m_currentProcessNode == null)
            {
                m_checkCanReleaseTime = 0.0f;
            }
        }

        internal bool IsSpriteBound(UnityEngine.Object target, string location)
        {
            // 外部可能直接改写 sprite，或有另一张图正在加载，此时仍须走正常设置流程。
            return m_bindings.TryGetValue(target, out var binding) && binding.assetObject.Location == location &&
                !m_pending.ContainsKey(target) && !binding.assetObject.IsCanRelease();
        }

        private void SetAsset(ISetAssetObject request, UnityEngine.Object asset, LoadedAssetObject binding)
        {
            // 回调可能立刻再次 SetSprite，先发布新绑定，再执行用户代码。
            var target = request.TargetObject;
            var previous = binding?.assetObject;
            var previousAsset = binding?.assetTarget;
            if (binding == null)
            {
                binding = new LoadedAssetObject(request, asset);
                m_bindings.Add(target, binding);
                m_loadedAssetObjectsLinkedList.AddLast(binding);
            }
            else
            {
                binding.Replace(request, asset);
            }

            try
            {
                request.SetAsset(asset);
            }
            catch (Exception e)
            {
                DLogger.Error($"设置资源失败 '{request.Location}': {e}");
            }
            finally
            {
                // 已完成的绑定不再持有业务闭包和取消令牌。重入时请求可能已回池。
                if (request is SetSpriteObject sprite && m_bindings.TryGetValue(target, out var current) &&
                    ReferenceEquals(current.assetObject, request))
                {
                    sprite.ClearRequest();
                }
                if (previous != null)
                {
                    if (!ReferenceEquals(previousAsset, asset))
                    {
                        m_assetItemPool.Recycle(previousAsset);
                    }
                    MemoryPool.Release(previous);
                }
            }
        }
    }
}
