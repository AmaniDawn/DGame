using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Object = UnityEngine.Object;

namespace DGame
{
    internal partial class ResourceExtComponent
    {
        private sealed class SharedLoad
        {
            public readonly HashSet<Object> Targets = new();
            public UniTaskCompletionSource Completion;
        }

        private static IResourceModule m_resourceModule;

        public static IResourceModule ResourceModule => m_resourceModule;

        // 目标决定哪个请求有效，地址决定复用哪次加载。调用方的取消令牌只影响自身。
        private readonly Dictionary<Object, (ISetAssetObject Request, CancellationToken Token)> m_pending = new();
        private readonly Dictionary<string, SharedLoad> m_loading = new();

        private void InitializedResources()
        {
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
        }

        public UniTaskVoid SetAssetByResources<T>(ISetAssetObject setAssetObject, CancellationToken cancellationToken)
            where T : Object
        {
            var target = setAssetObject.TargetObject;
            if (target == null)
            {
                MemoryPool.Release(setAssetObject);
                return default;
            }

            // 即使本次命中当前图片，也要撤下此前尚未完成的换图请求。
            if (m_pending.Remove(target, out var old))
            {
                if (m_loading.TryGetValue(old.Request.Location, out var previousLoad))
                {
                    previousLoad.Targets.Remove(target);
                }
                MemoryPool.Release(old.Request);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                MemoryPool.Release(setAssetObject);
                return default;
            }

            var location = setAssetObject.Location;
            m_bindings.TryGetValue(target, out var binding);
            if (binding != null && binding.assetObject.Location == location)
            {
                SetAsset(setAssetObject, binding.assetTarget, binding);
                return default;
            }

            var cached = m_assetItemPool.Spawn(location);
            if (cached != null)
            {
                SetAsset(setAssetObject, (T)cached.Target, binding);
                return default;
            }

            m_pending.Add(target, (setAssetObject, cancellationToken));
            if (m_loading.TryGetValue(location, out var load))
            {
                load.Targets.Add(target);
                return default;
            }

            load = new SharedLoad();
            load.Targets.Add(target);
            m_loading.Add(location, load);
            return LoadShared<T>(location, load);
        }

        // 图集子图仍等待同地址散图完成，无需逐帧查询。
        private UniTask TryWaitingLoading(string location)
        {
            return m_loading.TryGetValue(location, out var load)
                ? (load.Completion ??= new UniTaskCompletionSource()).Task
                : UniTask.CompletedTask;
        }

        private async UniTaskVoid LoadShared<T>(string location, SharedLoad load) where T : Object
        {
            var resources = m_resourceModule;
            var lifetime = destroyCancellationToken;
            T asset = null;
            try
            {
                asset = await resources.LoadAssetAsync<T>(location, lifetime);
                if (asset == null && !lifetime.IsCancellationRequested)
                {
                    DLogger.Error($"加载资源失败，资源为空: {location}");
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                DLogger.Error($"加载资源失败 '{location}': {e}");
            }

            // 先摘除加载组。回调可重入，替换尚未分发的其他目标，不能改动当前枚举。
            m_loading.Remove(location);
            bool registered = false;
            try
            {
                foreach (var target in load.Targets)
                {
                    if (!m_pending.TryGetValue(target, out var pending) || pending.Request.Location != location)
                    {
                        continue;
                    }

                    m_pending.Remove(target);
                    if (target == null || asset == null || lifetime.IsCancellationRequested ||
                        pending.Token.IsCancellationRequested)
                    {
                        MemoryPool.Release(pending.Request);
                        continue;
                    }

                    if (!registered)
                    {
                        // 分发期间保留一个临时引用，避免首个回调换图导致池在超容量时提前释放。
                        m_assetItemPool.Register(AssetItemObject.Create(location, asset), true);
                        registered = true;
                    }

                    m_assetItemPool.Spawn(location);
                    m_bindings.TryGetValue(target, out var binding);
                    SetAsset(pending.Request, asset, binding);
                }
            }
            finally
            {
                if (registered)
                {
                    m_assetItemPool.Recycle(asset);
                }
                else if (asset != null)
                {
                    resources.UnloadAsset(asset);
                }
                load.Completion?.TrySetResult();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            foreach (var pending in m_pending.Values)
            {
                MemoryPool.Release(pending.Request);
            }
            m_pending.Clear();
            m_loading.Clear();

            foreach (var binding in m_bindings.Values)
            {
                // 退出时 RootModule 可能已先销毁全部对象池。
                if (m_assetItemPool.Count > 0)
                {
                    m_assetItemPool.Recycle(binding.assetTarget);
                }
                MemoryPool.Release(binding.assetObject);
            }
            m_bindings.Clear();
            m_loadedAssetObjectsLinkedList?.Clear();
            m_currentProcessNode = null;
        }
    }
}
