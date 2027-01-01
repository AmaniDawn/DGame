using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.U2D;
using UnityEngine.UI;
using YooAsset;

namespace DGame
{
    internal partial class ResourceExtComponent
    {
        internal sealed class Atlas
        {
            private const int INITIAL_INDEX_LIMIT = 32;
            public readonly string Path;
            public SharedLoad Loading = new();
            public HandleBase Handle;
            public Action<HandleBase> OnCompleted;
            private Dictionary<string, Sprite> m_sprites;
            private int m_indexed;
            public int RefCount;

            public Atlas(string path) => Path = path;

            public Sprite Find(string name)
            {
                if (Handle?.IsValid != true)
                {
                    return null;
                }
                if (m_sprites != null && m_sprites.TryGetValue(name, out var cached))
                {
                    return cached;
                }

                if (Handle is AssetHandle asset)
                {
                    // GetSprite 返回克隆，同名子图共享一份，随图集释放。
                    m_sprites ??= new Dictionary<string, Sprite>(StringComparer.Ordinal);
                    var clone = ((SpriteAtlas)asset.AssetObject).GetSprite(name);
                    if (clone != null)
                    {
                        m_sprites.Add(name, clone);
                    }
                    return clone;
                }

                // 按需向前索引，找到即停。未访问的尾部无需读取名称，重名时取第一个。
                var assets = ((SubAssetsHandle)Handle).SubAssetObjects;
                bool first = m_sprites == null;
                m_sprites ??= new Dictionary<string, Sprite>(Math.Min(assets.Count, INITIAL_INDEX_LIMIT), StringComparer.Ordinal);
                // 大图集首次访问尾部也只保留有限条目，后续未命中时从已索引的前缀继续。
                for (int i = m_indexed; i < assets.Count; ++i)
                {
                    bool index = !first || i < INITIAL_INDEX_LIMIT - 1;
                    if (index)
                    {
                        m_indexed = i + 1;
                    }
                    if (assets[i] is Sprite sprite && sprite != null)
                    {
                        string key = sprite.name;
                        if (index || key == name)
                        {
                            m_sprites.TryAdd(key, sprite);
                        }
                        if (key == name)
                        {
                            return sprite;
                        }
                    }
                }
                return null;
            }

            // 完成、最后一个等待者退出和清单失效都先退订，再释放句柄。
            public SharedLoad DetachLoad()
            {
                var load = Loading;
                Loading = null;
                if (OnCompleted != null && Handle?.IsValid == true)
                {
                    if (Handle is AssetHandle asset)
                    {
                        asset.Completed -= OnCompleted;
                    }
                    else
                    {
                        ((SubAssetsHandle)Handle).Completed -= OnCompleted;
                    }
                }
                OnCompleted = null;
                return load;
            }

            public void Dispose()
            {
                if (Handle is AssetHandle && m_sprites != null)
                {
                    foreach (var clone in m_sprites.Values)
                    {
                        Destroy(clone);
                    }
                }
                if (Handle != null && Handle.IsValid)
                {
                    Handle.Dispose();
                }
                Handle = null;
            }
        }

        private readonly Dictionary<string, Atlas> m_atlases = new();
        private readonly Dictionary<SubSpriteReference, Atlas> m_manualAtlases = new();

        public UniTask SetSubSprite(Image image, string location, string spriteName, bool setNativeSize = false,
            CancellationToken cancellationToken = default)
        {
            return SetSubSprite(SetSpriteObject.Create(image, location, setNativeSize, ct: cancellationToken),
                spriteName, cancellationToken);
        }

        public UniTask SetSubSprite(SpriteRenderer spriteRenderer, string location, string spriteName,
            CancellationToken cancellationToken = default)
        {
            return SetSubSprite(SetSpriteObject.Create(spriteRenderer, location, ct: cancellationToken),
                spriteName, cancellationToken);
        }

        private UniTask SetSubSprite(SetSpriteObject request, string spriteName, CancellationToken token)
        {
            if (!BeginRequest(request, token, out var previous))
            {
                return UniTask.CompletedTask;
            }
            try
            {
                return SetSpriteFromAtlas(request, spriteName, token);
            }
            finally
            {
                ReleaseUnusedLoad(previous);
            }
        }

        private UniTask SetSpriteFromAtlas(SetSpriteObject request, string spriteName, CancellationToken token)
        {
            request.SubSpriteName = spriteName;
            var target = (Component)request.TargetObject;
            var binding = GetBinding(target);
            var location = request.Location;
            if (binding?.assetObject is SetSpriteObject current && !current.IsStale &&
                current.Atlas != null && current.Location == location)
            {
                // 同一目标切换子图时直接复用当前图集，清单失效后必须重新解析。
                request.Atlas = current.Atlas;
                BindSubSprite(request, binding);
                return UniTask.CompletedTask;
            }

            // 按当前清单的路径合并别名。
            var path = GetAtlasPath(location);
            if (path == null)
            {
                MemoryPool.Release(request);
                return UniTask.CompletedTask;
            }

            bool start = !m_atlases.TryGetValue(path, out var atlas);
            if (start)
            {
                atlas = new Atlas(path);
                m_atlases.Add(path, atlas);
            }

            request.Atlas = atlas;
            if (binding == null)
            {
                TrackSpriteTarget(target);
            }
            if (atlas.Loading == null)
            {
                BindSubSprite(request, binding);
                return UniTask.CompletedTask;
            }

            var load = atlas.Loading;
            Enqueue(load, request, token);
            var completion = load.Completion ??= new UniTaskCompletionSource();
            if (start)
            {
                LoadAtlasAsync(location, atlas).Forget();
            }
            return completion.Task;
        }

        private static string GetAtlasPath(string location, bool reportInvalid = true)
        {
            try
            {
                var info = m_resourceModule.GetAssetInfo(location);
                if (info is { IsInvalid: false })
                {
                    return info.AssetPath;
                }
                if (reportInvalid && info is { IsInvalid: true })
                {
                    DLogger.Error($"图集地址无效: {location}");
                }
            }
            catch (Exception e)
            {
                DLogger.Error($"查询图集地址失败 '{location}': {e}");
            }
            return null;
        }

        private async UniTaskVoid LoadAtlasAsync(string location, Atlas atlas)
        {
            try
            {
                // 旧散图延迟返回时，同地址可能已有新加载。只等待仍有效的组，不逐帧轮询。
                while (atlas.Loading != null && m_loading.TryGetValue(location, out var sprite))
                {
                    await (sprite.Completion ??= new UniTaskCompletionSource()).Task;
                }
                if (atlas.Loading == null)
                {
                    return;
                }
                bool isAtlas = atlas.Path.EndsWith(".spriteatlas", StringComparison.OrdinalIgnoreCase) ||
                               atlas.Path.EndsWith(".spriteatlasv2", StringComparison.OrdinalIgnoreCase);
                HandleBase LoadHandle() => isAtlas
                    ? m_resourceModule.LoadAssetAsyncHandle<SpriteAtlas>(location)
                    : m_resourceModule.LoadSubAssetsAsyncHandle<Sprite>(location);
                atlas.Handle = LoadHandle();
                if (atlas.Loading != null && m_resourceModule is DGame.ResourceModule resources &&
                    resources.TryReleaseCachedFailure(atlas.Handle))
                {
                    atlas.Handle = LoadHandle();
                }
                if (atlas.Loading == null)
                {
                    // 创建句柄期间可能重入清单失效或换图，此时尚未订阅完成事件。
                    atlas.Dispose();
                    return;
                }
                if (atlas.Handle?.IsValid == true && !atlas.Handle.IsDone)
                {
                    atlas.OnCompleted = _ => FinishAtlas(location, atlas);
                    if (atlas.Handle is AssetHandle asset)
                    {
                        asset.Completed += atlas.OnCompleted;
                    }
                    else
                    {
                        ((SubAssetsHandle)atlas.Handle).Completed += atlas.OnCompleted;
                    }
                    return;
                }
            }
            catch (Exception e)
            {
                DLogger.Error($"加载图集失败 '{location}': {e}");
            }
            FinishAtlas(location, atlas);
        }

        private void FinishAtlas(string location, Atlas atlas)
        {
            var load = atlas.DetachLoad();
            if (load == null)
            {
                // 已失效的句柄由 ClearAtlases 或最后一个仍显示旧图的目标负责释放。
                return;
            }
            load.Dispatching = true;
            var handle = atlas.Handle;
            bool success = handle != null && handle.IsValid && handle.Status == EOperationStatus.Succeed &&
                           (handle is AssetHandle asset
                               ? asset.AssetObject is SpriteAtlas sprites && sprites != null
                               : ((SubAssetsHandle)handle).SubAssetObjects is { Count: > 0 });
            if (!success)
            {
                // 清单切换或强卸期间可能拿不到句柄。手动引用也不能使失败结果留在缓存。
                m_atlases.Remove(atlas.Path);
                if (handle?.IsValid == true)
                {
                    string error = handle.LastError;
                    atlas.Handle = null;
                    DGame.ResourceModule.ReleaseFailedAssetHandle(handle);
                    DLogger.Error($"加载图集失败 '{location}': {error}");
                }
            }

            // 分发期间暂持一份引用，最后一个有效目标消失时立即释放。
            atlas.RefCount++;
            try
            {
                foreach (var target in load.Targets)
                {
                    var request = TakeRequest(load, target, success);
                    if (request != null)
                    {
                        BindSubSprite((SetSpriteObject)request, GetBinding(target));
                    }
                }
            }
            finally
            {
                ReleaseAtlas(atlas);
                load.Completion.TrySetResult();
            }
        }

        private void BindSubSprite(SetSpriteObject request, LoadedAssetObject binding)
        {
            var atlas = request.Atlas;
            var sprite = atlas.Find(request.SubSpriteName);
            if (sprite == null)
            {
                DLogger.Error($"图集 '{request.Location}' 中找不到子图 '{request.SubSpriteName}'");
                MemoryPool.Release(request);
                return;
            }

            // 清单更新前后的同名图集分别归还句柄。
            bool reuseReference = binding?.assetObject is SetSpriteObject old && old.Atlas == atlas;
            if (!reuseReference)
            {
                atlas.RefCount++;
            }
            SetAsset(request, sprite, binding, reuseReference);
        }

        internal void ReferenceAtlas(SubSpriteReference owner, string location)
        {
            Atlas atlas = null;
            if (!string.IsNullOrEmpty(location) && m_atlases.Count > 0 && GetAtlasPath(location, false) is string path)
            {
                m_atlases.TryGetValue(path, out atlas);
            }
            m_manualAtlases.TryGetValue(owner, out var previous);
            if (previous == atlas)
            {
                return;
            }
            if (atlas == null)
            {
                m_manualAtlases.Remove(owner);
            }
            else
            {
                ++atlas.RefCount;
                m_manualAtlases[owner] = atlas;
            }
            if (previous != null)
            {
                ReleaseAtlas(previous);
            }
        }

        private void ReleaseDestroyedAtlasReferences()
        {
            // 从未激活的 GameObject 销毁时不会收到 OnDestroy。
            List<SubSpriteReference> destroyed = null;
            foreach (var owner in m_manualAtlases.Keys)
            {
                if (owner == null)
                {
                    (destroyed ??= new List<SubSpriteReference>()).Add(owner);
                }
            }
            if (destroyed != null)
            {
                foreach (var owner in destroyed)
                {
                    ReferenceAtlas(owner, null);
                }
            }
        }

        internal void ReleaseSpriteTarget(Component target)
        {
            if (ReferenceEquals(target, null))
            {
                return;
            }
            var previous = DetachRequest(target);
            if (m_bindings.TryGetValue(target, out var node))
            {
                ReleaseBinding(node);
            }
            ReleaseUnusedLoad(previous);
        }

        private void ReleaseAtlas(Atlas atlas)
        {
            --atlas.RefCount;
            ReleaseUnusedAtlas(atlas);
        }

        private void ReleaseUnusedAtlas(Atlas atlas)
        {
            if (atlas == null || atlas.RefCount != 0 || atlas.Loading?.Targets.Count > 0)
            {
                return;
            }
            if (m_atlases.TryGetValue(atlas.Path, out var current) && current == atlas)
            {
                m_atlases.Remove(atlas.Path);
            }
            var pending = atlas.DetachLoad();
            atlas.Dispose();
            pending?.Completion.TrySetResult();
        }

        private void ClearAtlases()
        {
            if (m_atlases.Count == 0)
            {
                return;
            }
            // 唤醒任一等待者都可能同步重试其他地址。先将整批旧句柄退订和释放。
            var cancelled = new List<(Atlas Atlas, UniTaskCompletionSource Completion)>();
            foreach (var atlas in m_atlases.Values)
            {
                var load = atlas.DetachLoad();
                if (load != null || atlas.RefCount == 0)
                {
                    cancelled.Add((atlas, load?.Completion));
                }
            }
            m_atlases.Clear();
            foreach (var item in cancelled)
            {
                item.Atlas.Dispose();
            }
            foreach (var item in cancelled)
            {
                item.Completion?.TrySetResult();
            }
        }
    }

    [DisallowMultipleComponent]
    public class SubSpriteReference : MonoBehaviour
    {
        // 同一 GameObject 上的 Image 和 SpriteRenderer 可以使用不同图集。
        private Image m_image;
        private SpriteRenderer m_renderer;

        internal void Track(Component target)
        {
            if (target is Image image)
            {
                m_image = image;
            }
            else
            {
                m_renderer = (SpriteRenderer)target;
            }
        }

        /// <summary>独立保留已请求的图集，传空地址释放。不会改变同一物体上的图片绑定。</summary>
        public void Reference(string location)
        {
            ResourceExtComponent.Instance?.ReferenceAtlas(this, location);
        }

        private void OnDestroy()
        {
            var resources = ResourceExtComponent.Instance;
            resources?.ReferenceAtlas(this, null);
            resources?.ReleaseSpriteTarget(m_image);
            resources?.ReleaseSpriteTarget(m_renderer);
        }
    }
}
