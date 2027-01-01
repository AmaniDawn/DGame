#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR

using Sirenix.OdinInspector;

#elif UNITY_EDITOR

using UnityEditor;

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
        private readonly Dictionary<UnityEngine.Object, LinkedListNode<LoadedAssetObject>> m_bindings = new();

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
        private ITargetObjectPool<AssetItemObject> m_assetItemPool;
        private readonly Dictionary<string, AssetItemObject> m_spritesByAddress = new();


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
            InitializeSpritePool(ModuleSystem.GetModule<IObjectPoolModule>());
            m_loadedAssetObjectsLinkedList = new LinkedList<LoadedAssetObject>();
            InitializedResources();
            Instance = this;
        }

        private void InitializeSpritePool(IObjectPoolModule poolModule)
        {
            var pool = poolModule.GetObjectPool<AssetItemObject>("SetAssetPool") ??
                       poolModule.CreateMultiSpawnObjectPool<AssetItemObject>("SetAssetPool", autoReleaseInternal, 16, 60, 0);
            pool.AutoReleaseInterval = autoReleaseInternal;
            m_assetItemPool = (ITargetObjectPool<AssetItemObject>)pool;
        }

        private void Update()
        {
            CheckPendingTargets(m_maxProcessPerFrame);
            m_checkCanReleaseTime += GameTime.UnscaledDeltaTime;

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
            ScanBindings(m_maxProcessPerFrame);
        }

        internal void ReleaseAllUnused()
        {
            CheckPendingTargets(int.MaxValue);
            m_currentProcessNode = null;
            ScanBindings(int.MaxValue);
            m_assetItemPool?.ReleaseAllUnused();
        }

        private void ScanBindings(int budget)
        {
            if (m_currentProcessNode == null && m_manualAtlases.Count > 0)
            {
                ReleaseDestroyedAtlasReferences();
            }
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

            // 定时扫描有预算，显式清理需要检查全部绑定。
            while (current != null && processedCount < budget)
            {
                var next = current.Next;
                if (current.Value.assetObject.IsCanRelease())
                {
                    ReleaseBinding(current);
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

        private LoadedAssetObject GetBinding(UnityEngine.Object target)
        {
            return m_bindings.TryGetValue(target, out var node) ? node.Value : null;
        }

        internal bool IsSpriteBound(UnityEngine.Object target, string location, string spriteName = null)
        {
            // 外部可能直接改写 sprite，或有另一张图正在加载，此时仍须走正常设置流程。
            return m_bindings.TryGetValue(target, out var node) && node.Value.assetObject is SetSpriteObject binding &&
                   !binding.IsStale && binding.Location == location && binding.SubSpriteName == spriteName &&
                   (m_pending.Count == 0 || !m_pending.ContainsKey(target)) && binding.IsDisplayingSprite;
        }

        private void ReleaseBinding(LinkedListNode<LoadedAssetObject> node)
        {
            if (m_currentProcessNode == node)
            {
                m_currentProcessNode = node.Next;
            }
            var binding = node.Value;
            m_bindings.Remove(binding.assetObject.TargetObject);
            m_loadedAssetObjectsLinkedList.Remove(node);
            ReleaseAsset(binding.assetObject, binding.assetTarget);
            MemoryPool.Release(binding.assetObject);
        }

        private void ReleaseAsset(ISetAssetObject request, UnityEngine.Object asset)
        {
            if (request is SetSpriteObject sprite && sprite.Atlas != null)
            {
                ReleaseAtlas(sprite.Atlas);
            }
            else if (m_assetItemPool.Count > 0) // 退出时 RootModule 可能已先销毁对象池。
            {
                m_assetItemPool.Recycle(asset);
            }
        }

        private static void TrackSpriteTarget(Component component)
        {
            if (!component.TryGetComponent<SubSpriteReference>(out var reference))
            {
                reference = component.gameObject.AddComponent<SubSpriteReference>();
            }
            reference.Track(component);
        }

        private void SetAsset(ISetAssetObject request, UnityEngine.Object asset, LoadedAssetObject binding,
            bool reuseReference = false)
        {
            // 回调可能立刻再次 SetSprite，先发布新绑定，再执行用户代码。
            var target = request.TargetObject;
            var previous = binding?.assetObject;
            var previousAsset = binding?.assetTarget;
            if (binding == null)
            {
                binding = new LoadedAssetObject(request, asset);
                m_bindings.Add(target, m_loadedAssetObjectsLinkedList.AddLast(binding));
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
                if (request is SetSpriteObject sprite && ReferenceEquals(GetBinding(target)?.assetObject, request))
                {
                    sprite.ClearRequest();
                }
                if (previous != null)
                {
                    if (!reuseReference)
                    {
                        ReleaseAsset(previous, previousAsset);
                    }
                    MemoryPool.Release(previous);
                }
            }
        }
    }

#if UNITY_EDITOR && (!ODIN_INSPECTOR || !ENABLE_ODIN_INSPECTOR)
    // 启用 Odin 时保留组件原有的运行时列表与释放操作。
    [CustomEditor(typeof(ResourceExtComponent)), CanEditMultipleObjects]
    internal sealed class ResourceExtComponentInspector : UnityEditor.Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying && targets.Length == 1;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var interval = serializedObject.FindProperty("checkCanReleaseInternal");
            var release = serializedObject.FindProperty("autoReleaseInternal");
            var budget = serializedObject.FindProperty("m_maxProcessPerFrame");
            var component = (ResourceExtComponent)target;
            bool multi = serializedObject.isEditingMultipleObjects;
            using var page = DGameEditorGUI.Page(true);

            var bindings = multi || !Application.isPlaying ? null : component.LoadAssetObjectsLinkedList;
            string status = multi ? $"已选 {targets.Length} 项" :
                bindings == null ? "分帧扫描" : $"已绑定 {bindings.Count} 项";
            DGameEditorGUI.Header("资源回收", status);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"), new GUIContent("脚本"));
            }
            using (DGameEditorGUI.Panel())
            {
                EditorGUILayout.PropertyField(interval, new GUIContent("检查间隔（秒）", interval.displayName));
                EditorGUILayout.PropertyField(release, new GUIContent("池释放间隔（秒）", release.displayName));
                EditorGUILayout.PropertyField(budget, new GUIContent("每帧处理上限", budget.displayName));
                if (!budget.hasMultipleDifferentValues && budget.intValue <= 0)
                {
                    DGameEditorGUI.Note("每帧上限小于 1，定时扫描无法处理绑定。", MessageType.Warning);
                }
                else if (bindings != null && bindings.Count > 0)
                {
                    DGameEditorGUI.KeyValue("扫描一轮至少", $"{Mathf.CeilToInt((float)bindings.Count / budget.intValue)} 帧");
                }
            }
            serializedObject.ApplyModifiedProperties();
        }
    }
#endif
}
