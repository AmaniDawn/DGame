using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Object = UnityEngine.Object;

namespace DGame
{
    internal partial class ResourceExtComponent
    {
        internal class SharedLoad
        {
            public readonly HashSet<Object> Targets = new();
            public bool Dispatching;
            public UniTaskCompletionSource Completion;
        }

        // 每个散图地址只向资源模块申请一次，单个目标的令牌不能取消其他目标的等待。
        private sealed class SpriteLoad : SharedLoad
        {
            public readonly string Location;
            public readonly CancellationTokenSource Cancellation = new();

            public SpriteLoad(string location) => Location = location;

            // 由摘除加载组的一方释放令牌源。取消时可能同步完成本组或同批的其他组。
            public void Cancel()
            {
                using (Cancellation)
                {
                    Cancellation.Cancel();
                }
            }
        }

        private static IResourceModule m_resourceModule;

        public static IResourceModule ResourceModule => m_resourceModule;

        // 目标决定哪个请求有效，地址决定复用哪次加载。调用方的取消令牌只影响自身。
        private readonly Dictionary<Object, (ISetAssetObject Request, CancellationToken Token, SharedLoad Load)> m_pending = new();
        private readonly Dictionary<string, SpriteLoad> m_loading = new();
        private readonly List<SetSpriteObject> m_pendingTargets = new();
        private int m_nextPendingTarget;

        private void InitializedResources()
        {
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
        }

        private bool BeginRequest(ISetAssetObject request, CancellationToken token,
            out (Atlas Atlas, SpriteLoad Sprite) previous)
        {
            // 即使本次命中当前图片，也要撤下此前尚未完成的换图请求。
            previous = default;
            var target = request.TargetObject;
            if (target == null)
            {
                MemoryPool.Release(request);
                return false;
            }

            previous = DetachRequest(target);

            if (token.IsCancellationRequested)
            {
                MemoryPool.Release(request);
                ReleaseUnusedLoad(previous);
                return false;
            }
            return true;
        }

        // 替换请求可能复用同一组，取消又可能同步唤醒旧任务。先发布新请求，再检查旧组。
        private (Atlas Atlas, SpriteLoad Sprite) DetachRequest(Object target)
        {
            if (!m_pending.Remove(target, out var old))
            {
                return default;
            }
            RemovePendingTarget(old.Request);
            if (!old.Load.Dispatching)
            {
                old.Load.Targets.Remove(target);
            }
            var atlas = (old.Request as SetSpriteObject)?.Atlas;
            MemoryPool.Release(old.Request);
            return old.Load.Dispatching ? default : (atlas, old.Load as SpriteLoad);
        }

        private void ReleaseUnusedLoad((Atlas Atlas, SpriteLoad Sprite) previous)
        {
            var load = previous.Sprite;
            if (previous.Atlas != null)
            {
                ReleaseUnusedAtlas(previous.Atlas);
            }
            else if (load != null && load.Targets.Count == 0 &&
                     m_loading.TryGetValue(load.Location, out var current) && current == load)
            {
                m_loading.Remove(load.Location);
                load.Cancel();
            }
        }

        // 散图和图集共用每帧预算。单独销毁目标组件时，所在物体不会收到 OnDestroy。
        private void CheckPendingTargets(int budget)
        {
            // 全量检查从头开始，否则末尾已检查的目标前移后会挤掉尚未检查的目标。
            if (budget >= m_pendingTargets.Count)
            {
                m_nextPendingTarget = 0;
            }
            int remaining = Math.Min(budget, m_pendingTargets.Count);
            while (remaining-- > 0 && m_pendingTargets.Count > 0)
            {
                if (m_nextPendingTarget >= m_pendingTargets.Count)
                {
                    m_nextPendingTarget = 0;
                }
                var request = m_pendingTargets[m_nextPendingTarget];
                if (request.TargetObject == null || request.IsCancelled)
                {
                    ReleaseUnusedLoad(DetachRequest(request.TargetObject));
                }
                else
                {
                    ++m_nextPendingTarget;
                }
            }
        }

        private void RemovePendingTarget(ISetAssetObject request)
        {
            if (request is not SetSpriteObject sprite || sprite.PendingIndex < 0)
            {
                return;
            }
            int index = sprite.PendingIndex;
            sprite.PendingIndex = -1;
            // 末项填空，异步完成、取消或覆盖均可常数时间摘除。
            int last = m_pendingTargets.Count - 1;
            if (index != last)
            {
                var moved = m_pendingTargets[last];
                m_pendingTargets[index] = moved;
                moved.PendingIndex = index;
            }
            m_pendingTargets.RemoveAt(last);
        }

        private void Enqueue(SharedLoad load, ISetAssetObject request, CancellationToken token)
        {
            var target = request.TargetObject;
            if (request is SetSpriteObject sprite)
            {
                sprite.PendingIndex = m_pendingTargets.Count;
                m_pendingTargets.Add(sprite);
            }
            m_pending.Add(target, (request, token, load));
            load.Targets.Add(target);
        }

        private ISetAssetObject TakeRequest(SharedLoad load, Object target, bool success)
        {
            if (!m_pending.TryGetValue(target, out var pending) || pending.Load != load)
            {
                return null;
            }
            m_pending.Remove(target);
            RemovePendingTarget(pending.Request);
            if (!success || target == null || pending.Token.IsCancellationRequested)
            {
                MemoryPool.Release(pending.Request);
                return null;
            }
            return pending.Request;
        }

        public UniTaskVoid SetAssetByResources<T>(ISetAssetObject setAssetObject, CancellationToken cancellationToken)
            where T : Object
        {
            if (!BeginRequest(setAssetObject, cancellationToken, out var previous))
            {
                return default;
            }
            try
            {
                var target = setAssetObject.TargetObject;
                var binding = GetBinding(target);
                // 首次等待就接收销毁通知，连续换图时沿用已登记的跟踪组件。
                if (binding == null && previous.Sprite == null && previous.Atlas == null)
                {
                    TrackSpriteTarget((UnityEngine.Component)target);
                }
                return SetSpriteByAddress<T>(setAssetObject, binding, cancellationToken);
            }
            finally
            {
                ReleaseUnusedLoad(previous);
            }
        }

        private UniTaskVoid SetSpriteByAddress<T>(ISetAssetObject setAssetObject, LoadedAssetObject binding,
            CancellationToken cancellationToken) where T : Object
        {
            var location = setAssetObject.Location;
            if (binding?.assetObject is SetSpriteObject current && !current.IsStale &&
                current.Location == location && current.SubSpriteName == null && binding.assetTarget != null)
            {
                SetAsset(setAssetObject, binding.assetTarget, binding, reuseReference: true);
                return default;
            }

            if (m_spritesByAddress.TryGetValue(location, out var cached) && (Object)cached.Target != null)
            {
                m_assetItemPool.SpawnByTarget(cached.Target);
                SetAsset(setAssetObject, (T)cached.Target, binding);
                return default;
            }

            if (m_loading.TryGetValue(location, out var load))
            {
                Enqueue(load, setAssetObject, cancellationToken);
                return default;
            }

            load = new SpriteLoad(location);
            Enqueue(load, setAssetObject, cancellationToken);
            m_loading.Add(location, load);
            return LoadShared<T>(load);
        }

        private async UniTaskVoid LoadShared<T>(SpriteLoad load) where T : Object
        {
            var resources = m_resourceModule;
            var location = load.Location;
            var lifetime = this.GetCancellationTokenOnDestroy();
            T asset = null;
            try
            {
                asset = await resources.LoadAssetAsync<T>(location, load.Cancellation.Token);
                if (asset == null && !lifetime.IsCancellationRequested &&
                    m_loading.TryGetValue(location, out var active) && active == load)
                {
                    DLogger.Error($"加载资源失败，资源为空: {location}");
                }
            }
            catch (OperationCanceledException) when (load.Cancellation.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                DLogger.Error($"加载资源失败 '{location}': {e}");
            }

            // 先摘除加载组。回调可重入，替换尚未分发的其他目标，不能改动当前枚举。
            if (!m_loading.TryGetValue(location, out var current) || current != load)
            {
                if (asset != null)
                {
                    resources.UnloadAsset(asset);
                }
                load.Completion?.TrySetResult();
                return;
            }
            m_loading.Remove(location);
            load.Cancellation.Dispose();
            load.Dispatching = true;
            bool registered = false;
            try
            {
                foreach (var target in load.Targets)
                {
                    var request = TakeRequest(load, target, asset != null && !lifetime.IsCancellationRequested);
                    if (request == null)
                    {
                        continue;
                    }

                    if (!registered)
                    {
                        // 同一 Sprite 的多个地址共享底层引用，分发期间暂持一份以支持回调重入。
                        var item = m_assetItemPool.SpawnByTarget(asset);
                        if (item == null)
                        {
                            item = AssetItemObject.Create(location, asset);
                            m_assetItemPool.Register(item, true);
                        }
                        else
                        {
                            resources.UnloadAsset(asset);
                        }
                        registered = true;
                        item.Bind(location, m_spritesByAddress, resources);
                    }
                    m_assetItemPool.SpawnByTarget(asset);
                    SetAsset(request, asset, GetBinding(target));
                }
            }
            finally
            {
                if (registered && m_assetItemPool.Count > 0)
                {
                    m_assetItemPool.Recycle(asset);
                    // 回调若销毁了扩展组件，OnDestroy 扫描时这份临时引用尚未归还。
                    if (!ReferenceEquals(Instance, this))
                    {
                        m_assetItemPool.ReleaseAllUnused();
                    }
                }
                else if (!registered && asset != null)
                {
                    resources.UnloadAsset(asset);
                }
                load.Completion?.TrySetResult();
            }
        }

        internal void InvalidateSprites()
        {
            // 旧图继续显示至下一次成功换图，不能作为新版本命中。
            foreach (var node in m_bindings.Values)
            {
                if (node.Value.assetObject is SetSpriteObject sprite)
                {
                    sprite.IsStale = true;
                }
            }
            m_spritesByAddress.Clear();
            ClearRequests();
            m_assetItemPool?.ReleaseAllUnused();
        }

        private void ClearRequests()
        {
            foreach (var pending in m_pending.Values)
            {
                MemoryPool.Release(pending.Request);
            }
            m_pending.Clear();
            m_pendingTargets.Clear();
            m_nextPendingTarget = 0;
            // 先摘除整批旧请求和图集。取消散图可能同步唤醒同地址的图集加载。
            var cancelled = m_loading.Count > 0 ? new List<SpriteLoad>(m_loading.Values) : null;
            m_loading.Clear();
            ClearAtlases();
            if (cancelled != null)
            {
                foreach (var load in cancelled)
                {
                    load.Targets.Clear();
                    load.Cancel();
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            ClearRequests();
            while (m_loadedAssetObjectsLinkedList?.First != null)
            {
                ReleaseBinding(m_loadedAssetObjectsLinkedList.First);
            }
            foreach (var atlas in m_manualAtlases.Values)
            {
                ReleaseAtlas(atlas);
            }
            m_manualAtlases.Clear();
            m_assetItemPool?.ReleaseAllUnused();
            m_spritesByAddress.Clear();
            m_currentProcessNode = null;
            if (Instance == null)
            {
                m_resourceModule = null;
            }
        }
    }
}
