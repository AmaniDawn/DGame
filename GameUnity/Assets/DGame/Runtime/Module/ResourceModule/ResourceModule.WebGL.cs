using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YooAsset;

namespace DGame
{
    internal sealed partial class ResourceModule
    {
        // null 表示当前运行未启用 WebGL 常驻。按实际目标持有一份，多个地址仍共享已有句柄。
        private HashSet<object> m_webGLAssets;
        private UniTaskCompletionSource<bool> m_webGLLoading;
        private bool m_webGLReady;

        public UniTask<bool> PreloadWebGLAssetsAsync(Action<string> onLoaded = null)
        {
            if (IsLoadBlocked(DefaultPackageName)) return UniTask.FromResult(false);
            if (m_webGLReady) return UniTask.FromResult(true);
            return m_webGLLoading?.Task ?? LoadWebGLAssetsAsync(onLoaded);
        }

        private async UniTask<bool> LoadWebGLAssetsAsync(Action<string> onLoaded)
        {
            var assets = m_webGLAssets ??= new HashSet<object>();
            var loading = m_webGLLoading = new UniTaskCompletionSource<bool>();
            bool ready = false;
            try
            {
                var infos = GetAssetInfos(Constant.AssetTags.WEBGL_PRELOAD);
                var tasks = new UniTask<bool>[infos.Length];
                for (int i = 0; i < infos.Length; ++i)
                {
                    tasks[i] = LoadWebGLAssetAsync(infos[i], assets, onLoaded);
                }
                var results = await UniTask.WhenAll(tasks);
                ready = ReferenceEquals(assets, m_webGLAssets) && Array.IndexOf(results, false) < 0;
            }
            catch (Exception e)
            {
                DLogger.Error($"WebGL 预加载失败: {e}");
            }
            finally
            {
                if (m_webGLLoading == loading)
                {
                    m_webGLReady = ready;
                    m_webGLLoading = null;
                }
                loading.TrySetResult(ready);
            }
            return ready;
        }

        private async UniTask<bool> LoadWebGLAssetAsync(AssetInfo info, HashSet<object> assets, Action<string> onLoaded)
        {
            // 标签查询返回的 AssetType 通常为空。二进制表必须命中 ConfigSystem 的 TextAsset 缓存键。
            var type = info.AssetPath.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase)
                ? typeof(TextAsset) : info.AssetType;
            var asset = await AcquireAsync(info.Address, type, DefaultPackageName, default, 100, restoringWebGL: true);
            if (asset == null) return false;
            if (!ReferenceEquals(assets, m_webGLAssets) || !assets.Add(asset))
            {
                UnloadAsset(asset);
            }
            if (!ReferenceEquals(assets, m_webGLAssets)) return false;
            onLoaded?.Invoke(info.Address);
            return true;
        }

        private void ReleaseWebGLAssets()
        {
            var assets = m_webGLAssets;
            m_webGLAssets = null;
            m_webGLLoading = null;
            m_webGLReady = false;
            if (assets == null) return;
            foreach (var asset in assets)
            {
                UnloadAsset(asset);
            }
        }
    }
}
