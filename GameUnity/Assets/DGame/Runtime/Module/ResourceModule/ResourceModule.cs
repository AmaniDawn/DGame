using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;
using SceneHandle = YooAsset.SceneHandle;

namespace DGame
{
    internal sealed partial class ResourceModule : Module, IResourceModule
    {
        #region Properties

        private string m_applicableGameVersion;
        public string ApplicableGameVersion => m_applicableGameVersion;
        private int m_internalResourceVersion;
        public int InternalResourceVersion => m_internalResourceVersion;
        public EPlayMode PlayMode { get; set; }  = EPlayMode.OfflinePlayMode;
        public EncryptionType EncryptionType { get; set; } = EncryptionType.None;
        public bool UpdatableWhilePlaying { get; set; }
        public int DownloadingMaxNum { get; set; }
        public int FailedTryAgainNum { get; set; }
        public string DefaultPackageName { get; set; } = "DefaultPackage";
        public long Milliseconds { get; set; } = 30;
        public bool AutoUnloadBundleWhenUnused { get; set; } = false;
        public string HostServerURL { get; set; }
        public string FallbackHostServerURL { get; set; }
        public LoadResWayWebGL LoadResWayWebGL { get; set; }
        public string PackageVersion { get; set; }
        public ResourceDownloaderOperation Downloader { get; set; }

        #endregion

        #region internal

        /// <summary>
        /// 默认资源包
        /// </summary>
        private ResourcePackage DefaultPackage { get; set; }

        /// <summary>
        /// 资源包Dict key->packageName
        /// </summary>
        private Dictionary<string, ResourcePackage> m_packagesMap { get; } = new Dictionary<string, ResourcePackage>();

        private readonly Dictionary<string, Dictionary<string, AssetInfo>> m_assetInfosMap = new();
        private readonly Dictionary<AssetKey, AssetObject> m_cachedAssets = new();
        private readonly Dictionary<AssetKey, PendingLoad> m_pendingLoads = new();
        private readonly List<AssetReference> m_references = new();
        private readonly HashSet<string> m_usedPackages = new();
        private readonly HashSet<string> m_changingPackages = new();
        private readonly List<HandleBase> m_externalHandles = new();
        private int m_externalHandleCursor;
        private int m_forcedUnloads;
        public event Action DefaultPackageInvalidated;
        private bool m_destroyed;

        #endregion

        #region Override

        public override int Priority => 4;

        public override void OnCreate() { }

        public override void OnDestroy()
        {
            m_destroyed = true;
            m_forceUnloadUnusedAssetsAction = null;
            DefaultPackageInvalidated = null;
            ReleaseWebGLAssets();
            CompleteCancelledLoads(DetachPendingLoads());
            while (m_references.Count > 0)
            {
                m_references[m_references.Count - 1].ReleaseReferences();
            }
            m_assetInfosMap.Clear();
            m_externalHandles.Clear();
            m_changingPackages.Clear();
            m_usedPackages.Clear();
            m_assetObjectPool = null;
            m_cachedAssets.Clear();
        }

        // 完成通知可能同步重试同包的其他地址。先移除整批旧请求并释放句柄，再唤醒等待者。
        private List<KeyValuePair<AssetKey, PendingLoad>> DetachPendingLoads(string packageName = null)
        {
            List<KeyValuePair<AssetKey, PendingLoad>> cancelled = null;
            foreach (var entry in m_pendingLoads)
            {
                if (packageName == null || packageName == entry.Key.Package)
                {
                    cancelled ??= new List<KeyValuePair<AssetKey, PendingLoad>>();
                    cancelled.Add(entry);
                }
            }
            if (cancelled != null)
            {
                foreach (var entry in cancelled)
                {
                    m_pendingLoads.Remove(entry.Key);
                    entry.Value.ReleaseHandle();
                }
            }
            return cancelled;
        }

        private static void CompleteCancelledLoads(List<KeyValuePair<AssetKey, PendingLoad>> cancelled)
        {
            if (cancelled == null)
            {
                return;
            }
            foreach (var entry in cancelled)
            {
                entry.Value.Completion.TrySetResult();
            }
        }

        #endregion

        #region Initialize

        public void Initialize()
        {
            // YooAsset初始化
            YooAssets.Initialize(new ResourceLogger());
            YooAssets.SetOperationSystemMaxTimeSlice(Milliseconds);

            // 创建默认资源包
            DefaultPackage = YooAssets.TryGetPackage(DefaultPackageName);
            if (DefaultPackage == null)
            {
                DefaultPackage = YooAssets.CreatePackage(DefaultPackageName);
            }
            YooAssets.SetDefaultPackage(DefaultPackage);

            IObjectPoolModule objectPoolManager = ModuleSystem.GetModule<IObjectPoolModule>();
            SetObjectPoolModule(objectPoolManager);
        }

        public async UniTask<InitializationOperation> InitPackage(string packageName, bool needInitMainFest = false)
        {
#if UNITY_EDITOR

            // 编辑器模式下
            EPlayMode playMode = (EPlayMode)UnityEditor.EditorPrefs.GetInt("EditorPlayMode");
            DLogger.Warning($"======== 编辑器模式下使用的资源加载模式：{playMode} ========");

#else
            EPlayMode playMode = (EPlayMode)PlayMode;
#endif
            if (m_packagesMap.TryGetValue(packageName, out var resourcePackage))
            {
                if (resourcePackage.InitializeStatus is EOperationStatus.Processing or EOperationStatus.Succeed)
                {
                    DLogger.Error($"资源系统已经初始化过资源包：{packageName}");
                    return null;
                }
                // 没初始化成功，但是存在缓存字典中，就删除重新进行初始化
                m_packagesMap.Remove(packageName);
            }

            // 创建资源包类 并缓存
            var package = YooAssets.TryGetPackage(packageName);
            if (package == null)
            {
                package = YooAssets.CreatePackage(packageName);
            }
            m_packagesMap[packageName] = package;
            InvalidatePackage(packageName);

            InitializationOperation initOperation = null;
            // 创建解密服务
            IDecryptionServices decryptionServices = CreateDecryptionServices();

            switch (playMode)
            {
                case EPlayMode.EditorSimulateMode:
                    // 编辑器模式下
                    var buildResult = EditorSimulateModeHelper.SimulateBuild(packageName);
                    var editorPackageRoot = buildResult.PackageRootDirectory;
                    var editorCreateParam = new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(editorPackageRoot),
                        AutoUnloadBundleWhenUnused = AutoUnloadBundleWhenUnused
                    };
                    initOperation = package.InitializeAsync(editorCreateParam);
                    break;

                case EPlayMode.OfflinePlayMode:
                    // 单机运行模式
                    var offlineCreateParam = new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(decryptionServices),
                        AutoUnloadBundleWhenUnused = AutoUnloadBundleWhenUnused
                    };
                    initOperation = package.InitializeAsync(offlineCreateParam);
                    break;

                case EPlayMode.HostPlayMode:
                    // 联机运行模式
                    IRemoteServices hostPlayRemoteServices = new RemoteServices(HostServerURL, FallbackHostServerURL);
                    var hostPlayCreateParam = new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(decryptionServices),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters(hostPlayRemoteServices, decryptionServices),
                        AutoUnloadBundleWhenUnused = AutoUnloadBundleWhenUnused
                    };
                    initOperation = package.InitializeAsync(hostPlayCreateParam);
                    break;

                case EPlayMode.WebPlayMode:
                    // WebGL运行模式
                    var webGLCreateParam = new WebPlayModeParameters();
                    IWebDecryptionServices webDecryptionServices = CreateWebDecryptionServices();
                    IRemoteServices webGLRemoteServices = new RemoteServices(HostServerURL, FallbackHostServerURL);

#if UNITY_WEBGL && WEIXINMINIGAME && !UNITY_EDITOR
                DLogger.Info("======================= WEIXINMINIGAME =======================");
                // 注意：如果有子目录，请修改此处！
                string webGLPackageRoot = $"{WeChatWASM.WX.env.USER_DATA_PATH}/__GAME_FILE_CACHE";
                webGLCreateParam.WebServerFileSystemParameters =
                    WechatFileSystemCreater.CreateFileSystemParameters(webGLPackageRoot, webGLRemoteServices, webDecryptionServices);
#else
                    DLogger.Info("======================= UNITY_WEBGL =======================");
                    if (LoadResWayWebGL == LoadResWayWebGL.Remote)
                    {
                        webGLCreateParam.WebRemoteFileSystemParameters = FileSystemParameters.CreateDefaultWebRemoteFileSystemParameters(webGLRemoteServices, webDecryptionServices);
                    }
                    webGLCreateParam.WebServerFileSystemParameters = FileSystemParameters.CreateDefaultWebServerFileSystemParameters(webDecryptionServices);
#endif
                    webGLCreateParam.AutoUnloadBundleWhenUnused = AutoUnloadBundleWhenUnused;
                    initOperation = package.InitializeAsync(webGLCreateParam);
                    break;
            }

            await initOperation.ToUniTask();
            // DLogger.Info($"======== 初始化资源包版本：{initOperation?.Status} ========");

            if (needInitMainFest)
            {
                // 请求资源清单的版本信息
                var requestPackageVersionOperation = package.RequestPackageVersionAsync();
                await requestPackageVersionOperation;
                if (requestPackageVersionOperation.Status == EOperationStatus.Succeed)
                {
                    // 传入资源版本信息更新资源清单
                    var update = await UpdatePackageManifestAsync(requestPackageVersionOperation.PackageVersion,
                        customPackageName: packageName);

                    if (update?.Status != EOperationStatus.Succeed)
                    {
                        DLogger.Fatal($"更新资源清单失败: {packageName} {update?.Error}");
                    }
                }
                else
                {
                    DLogger.Fatal($"请求资源清单的版本信息失败: {requestPackageVersionOperation.Status}");
                }
            }

            return initOperation;
        }

        #endregion

        #region DecryptionServices

        /// <summary>
        /// 创建解密服务
        /// </summary>
        private IDecryptionServices CreateDecryptionServices()
            => EncryptionType switch
            {
                EncryptionType.FileOffset => new FileOffsetDecryption(),
                EncryptionType.FileStream => new FileStreamDecryption(),
                _ => null
            };

        /// <summary>
        /// 创建WebGL解密服务。
        /// </summary>
        private IWebDecryptionServices CreateWebDecryptionServices()
            => EncryptionType switch
            {
                EncryptionType.FileOffset => new FileOffsetWebDecryption(),
                EncryptionType.FileStream => new FileStreamWebDecryption(),
                _ => null
            };

        #endregion

        #region Other

        public void SetRemoteServerURL(string defaultRemoteServerURL, string fallbackHostServerURL)
        {
            HostServerURL = defaultRemoteServerURL;
            FallbackHostServerURL = fallbackHostServerURL;
        }

        private string PackageKey(string packageName) =>
            string.IsNullOrEmpty(packageName) ? DefaultPackageName ?? string.Empty : packageName;

        private bool IsLoadBlocked(string packageName, bool restoringWebGL = false) =>
            m_destroyed || m_forcedUnloads != 0 ||
            (!restoringWebGL && m_changingPackages.Count != 0 && m_changingPackages.Contains(PackageKey(packageName)));

        private T TrackExternalHandle<T>(T handle) where T : HandleBase
        {
            if (handle?.IsValid == true)
            {
                PruneExternalHandles();
                m_usedPackages.Add(handle.GetAssetInfo().PackageName);
                m_externalHandles.Add(handle);
            }
            return handle;
        }

        // 禁用自动卸载时，仅 Dispose 会留下失败的 Provider，下一次加载会立即复用失败结果。
        internal static void ReleaseFailedAssetHandle(HandleBase handle)
        {
            if (handle?.IsValid != true) return;
            var info = handle.GetAssetInfo();
            handle.Dispose();
            if (YooAssets.Initialized && !info.IsInvalid &&
                YooAssets.TryGetPackage(info.PackageName) is { PackageValid: true } package)
            {
                package.TryUnloadUnusedAsset(info);
            }
        }

        // 这里只检查刚取得、尚未等待的异步句柄。取消后才失败或最后由外部 Dispose 的
        // Provider 可能仍在缓存中。清掉旧结果后只重新取得一次，不重放本次实际 I/O 的失败。
        internal bool TryReleaseCachedFailure(HandleBase handle)
        {
            if (handle?.IsValid != true || handle.Status != EOperationStatus.Failed) return false;
            var info = handle.GetAssetInfo();
            if (info.IsInvalid) return false;
            // 同一 Provider 的句柄共享原始 AssetInfo。还有外部持有者时重新申请也只会拿到旧结果。
            foreach (var other in m_externalHandles)
            {
                if (other != handle && other.IsValid && ReferenceEquals(other.GetAssetInfo(), info)) return false;
            }
            ReleaseFailedAssetHandle(handle);
            return true;
        }

        // 原生句柄由调用方 Dispose，没有释放通知。新增和空闲帧都只检查有限项，不触发资源卸载。
        internal void PruneExternalHandles()
        {
            int remaining = Math.Min(4, m_externalHandles.Count);
            while (remaining-- > 0)
            {
                if (m_externalHandleCursor >= m_externalHandles.Count)
                {
                    m_externalHandleCursor = 0;
                }
                if (m_externalHandles[m_externalHandleCursor].IsValid)
                {
                    ++m_externalHandleCursor;
                    continue;
                }
                int last = m_externalHandles.Count - 1;
                m_externalHandles[m_externalHandleCursor] = m_externalHandles[last];
                m_externalHandles.RemoveAt(last);
            }
        }

        #endregion

        #region GetPackageVersion And UpdatePackageManifest And CreateResourceDownloader

        public string GetPackageVersion(string customPackageName = "")
        {
            var package = string.IsNullOrEmpty(customPackageName)
                ? YooAssets.GetPackage(DefaultPackageName)
                : YooAssets.GetPackage(customPackageName);

            return package == null ? string.Empty : package.GetPackageVersion();
        }

        public RequestPackageVersionOperation RequestPackageVersionAsync(bool appendTimeTicks = false, int timeout = 60,
            string customPackageName = "")
        {
            var package = string.IsNullOrEmpty(customPackageName)
                ? YooAssets.GetPackage(DefaultPackageName)
                : YooAssets.GetPackage(customPackageName);
            return package?.RequestPackageVersionAsync(appendTimeTicks, timeout);
        }

        public async UniTask<UpdatePackageManifestOperation> UpdatePackageManifestAsync(string packageVersion,
            int timeout = 60, string customPackageName = "")
        {
            string name = PackageKey(customPackageName);
            if (IsLoadBlocked(name) || !YooAssets.Initialized || string.IsNullOrEmpty(name))
            {
                return null;
            }
            var package = YooAssets.TryGetPackage(name);
            if (package?.InitializeStatus != EOperationStatus.Succeed)
            {
                return null;
            }

            // 同版检查和无效版本都不会替换清单，保留 YooAsset 的原生成功或失败结果。
            bool hasManifest = package.PackageValid;
            bool webGL = name == DefaultPackageName && m_webGLAssets != null;
            if (string.IsNullOrEmpty(packageVersion) || (hasManifest && package.GetPackageVersion() == packageVersion))
            {
                // 新清单已生效但预载失败时，重试只需补齐该版本的常驻资源。
                if (webGL && !string.IsNullOrEmpty(packageVersion) && !m_webGLReady &&
                    !await PreloadWebGLAssetsAsync()) return null;
                return await UpdatePackageManifestInternal(package, packageVersion, timeout);
            }

            // 旧包清理到新清单生效期间，不能让新加载复用同路径的 Provider 和同名 Bundle。
            m_changingPackages.Add(name);
            UpdatePackageManifestOperation update;
            bool restorePreloads = false;
            bool preloadsReady = true;
            try
            {
                bool drain = hasManifest && m_usedPackages.Contains(name);
                if (drain || webGL)
                {
                    ReleaseUnusedBindings();
                    if (PackageInUse(name))
                    {
                        DLogger.Warning($"资源包 '{name}' 仍在使用，请在释放引用后重试换版。");
                        return null;
                    }
                    if (webGL)
                    {
                        restorePreloads = true;
                        ReleaseWebGLAssets();
                        m_assetObjectPool.ReleaseAllUnused();
                    }
                    if (drain && !await UnloadPackageAsync(package)) return null;
                }
                update = await UpdatePackageManifestInternal(package, packageVersion, timeout);
            }
            finally
            {
                try
                {
                    // YooAsset 只在成功时替换活动清单。失败时按仍生效的旧清单恢复常驻资源。
                    if (restorePreloads && !m_destroyed && package.PackageValid)
                    {
                        preloadsReady = await LoadWebGLAssetsAsync(null);
                    }
                }
                finally
                {
                    m_changingPackages.Remove(name);
                }
            }

            // 唤醒等待者时可能立即重试，必须先恢复该包的加载入口。
            if (!m_destroyed && update.Status == EOperationStatus.Succeed)
            {
                InvalidatePackage(name);
            }
            return preloadsReady ? update : null;
        }

        private static async UniTask<UpdatePackageManifestOperation> UpdatePackageManifestInternal(
            ResourcePackage package, string version, int timeout)
        {
            var operation = package.UpdatePackageManifestAsync(version, timeout);
            await operation.ToUniTask();
            return operation;
        }

        private bool PackageInUse(string name)
        {
            if (name == DefaultPackageName && m_webGLLoading != null) return true;
            foreach (var key in m_pendingLoads.Keys)
            {
                if (key.Package == name) return true;
            }
            foreach (var entry in m_cachedAssets)
            {
                if (entry.Key.Package != name) continue;
                var target = entry.Value.Target;
                // 常驻引用只占一份。即使同一对象还有一个业务持有者，也不能卸载旧包。
                if (name != DefaultPackageName || m_webGLAssets?.Contains(target) != true ||
                    m_assetObjectPool.GetSpawnCount(target) != 1) return true;
            }
            foreach (var handle in m_externalHandles)
            {
                if (handle.IsValid && handle.GetAssetInfo().PackageName == name) return true;
            }
            return false;
        }

        private void InvalidatePackage(string packageName)
        {
            // 已交付的旧资源仍由持有者归还，后续请求必须通过新清单解析。
            m_assetInfosMap.Remove(packageName);
            if (m_cachedAssets.Count > 0)
            {
                var keys = new List<AssetKey>(m_cachedAssets.Keys);
                foreach (var key in keys)
                {
                    if (key.Package != packageName) continue;
                    // 完成换版后，这些键已经属于重新预载的新清单。
                    if (packageName == DefaultPackageName && m_webGLAssets?.Contains(m_cachedAssets[key].Target) == true)
                    {
                        continue;
                    }
                    if (m_cachedAssets.Remove(key, out var item))
                    {
                        item.RemoveKey(key);
                    }
                }
            }
            var cancelled = DetachPendingLoads(packageName);
            foreach (var holder in m_references)
            {
                holder.InvalidateMaterials(packageName);
            }
            if (packageName == DefaultPackageName)
            {
                if (ReferenceEquals(ResourceExtComponent.ResourceModule, this))
                {
                    ResourceExtComponent.Instance?.InvalidateSprites();
                }
                if (DefaultPackageInvalidated != null)
                {
                    foreach (Action clear in DefaultPackageInvalidated.GetInvocationList())
                    {
                        try { clear(); }
                        catch (Exception e) { DLogger.Error($"清理默认包缓存失败: {e}"); }
                    }
                }
            }
            CompleteCancelledLoads(cancelled);
        }

        public ResourceDownloaderOperation CreateResourceDownloader(string customPackageName = "")
        {
            var package = string.IsNullOrEmpty(customPackageName)
                ? YooAssets.GetPackage(DefaultPackageName)
                : YooAssets.GetPackage(customPackageName);
            return Downloader = package?.CreateResourceDownloader(DownloadingMaxNum, FailedTryAgainNum);
        }

        #endregion

        #region Clear

        public ClearCacheFilesOperation ClearCacheFilesAsync(EFileClearMode clearMode = EFileClearMode.ClearUnusedBundleFiles,
            string customPackageName = "")
        {
            var package = string.IsNullOrEmpty(customPackageName)
                ? YooAssets.GetPackage(DefaultPackageName)
                : YooAssets.GetPackage(customPackageName);
            return package?.ClearCacheFilesAsync(clearMode);
        }

        public void ClearAllBundleFiles(string customPackageName = "")
        {
            ClearCacheFilesAsync(EFileClearMode.ClearAllBundleFiles, customPackageName);
        }

        #endregion

        #region 资源回收

        private Action<bool> m_forceUnloadUnusedAssetsAction;
        private int m_unloadingPackages;
        internal bool IsUnloadingPackages => m_unloadingPackages > 0;

        internal void TrackReference(AssetReference holder)
        {
            holder.OwnerIndex = m_references.Count;
            m_references.Add(holder);
        }

        internal void UntrackReference(AssetReference holder)
        {
            int index = holder.OwnerIndex;
            int last = m_references.Count - 1;
            var moved = m_references[last];
            moved.OwnerIndex = index;
            m_references[index] = moved;
            m_references.RemoveAt(last);
            holder.OwnerIndex = -1;
        }

        // 从未激活的实例可能没有 OnDestroy，在维护时补查。
        internal void PruneReferences()
        {
            m_externalHandles.RemoveAll(handle => !handle.IsValid);
            for (int i = m_references.Count - 1; i >= 0; --i)
            {
                var holder = m_references[i];
                if (holder == null)
                {
                    holder.ReleaseReferences();
                }
                else
                {
                    holder.ReleaseUnusedMaterials();
                }
            }
        }

        private void ReleaseUnusedBindings()
        {
            PruneReferences();
            if (ReferenceEquals(ResourceExtComponent.ResourceModule, this))
            {
                ResourceExtComponent.Instance?.ReleaseAllUnused();
            }
            m_assetObjectPool?.ReleaseAllUnused();
        }

        public void OnLowMemory()
        {
            DLogger.Warning("Low memory reported...");
            ReleaseUnusedBindings();
            m_forceUnloadUnusedAssetsAction?.Invoke(true);
        }

        public void SetForceUnloadUnusedAssetsAction(Action<bool> action)
        {
            m_forceUnloadUnusedAssetsAction = action;
        }

        internal void RemoveForceUnloadUnusedAssetsAction(Action<bool> action)
        {
            m_forceUnloadUnusedAssetsAction -= action;
        }

        private void OnPackageUnloaded(AsyncOperationBase operation)
        {
            m_unloadingPackages--;
            if (operation.Status == EOperationStatus.Failed)
            {
                DLogger.Error($"资源包清理失败 '{operation.PackageName}': {operation.Error}");
            }
        }

        public AsyncOperation UnloadUnusedUnityAssets() => Resources.UnloadUnusedAssets();

        public void UnloadUnusedAssets()
        {
            if (m_destroyed || m_forcedUnloads != 0) return;
            ReleaseUnusedBindings();

            foreach (var package in m_packagesMap.Values)
            {
                if (package != null && package.InitializeStatus == EOperationStatus.Succeed &&
                    !m_changingPackages.Contains(package.PackageName))
                {
                    var unload = package.UnloadUnusedAssetsAsync();
                    m_unloadingPackages++;
                    unload.Completed += OnPackageUnloaded;
                }
            }
        }

        public void ForceUnloadAllAssets()
        {
#if UNITY_WEBGL
            DLogger.Warning($"WebGL 不支持 {nameof(ForceUnloadAllAssets)}");
			return;
#else
            if (m_destroyed || m_forcedUnloads != 0) return;
            if (m_changingPackages.Count != 0)
            {
                DLogger.Warning("清单切换中，暂时无法强制卸载全部资源。");
                return;
            }
            // 先关入口再通知等待者，防止同步回调重入。最后一个包完成后才重新开放。
            ++m_forcedUnloads;
            try
            {
                ReleaseWebGLAssets();
                foreach (var name in new List<string>(m_packagesMap.Keys))
                {
                    InvalidatePackage(name);
                }
                foreach (var handle in m_externalHandles)
                {
                    if (!handle.IsValid) continue;
                    if (handle is SceneHandle scene)
                    {
                        if (!scene.IsDone) scene.UnSuspend();
                    }
                    else
                    {
                        // Provider 会先置 IsDone 再依次回调。即便已完成，也要阻断尚未分发的回调。
                        handle.Dispose();
                    }
                }
                ReleaseUnusedBindings();
                foreach (var package in m_packagesMap.Values)
                {
                    if (package == null || !package.PackageValid) continue;
                    UnloadPackageAsync(package, true).Forget();
                }
            }
            finally
            {
                --m_forcedUnloads;
            }
#endif
        }

        private async UniTask<bool> UnloadPackageAsync(ResourcePackage package, bool forced = false)
        {
            if (forced) ++m_forcedUnloads;
            ++m_unloadingPackages;
            try
            {
                // 同帧取消的零引用 Provider 可能尚未启动。先回收它们，避免全卸一直等待其完成。
                var sweep = package.UnloadUnusedAssetsAsync();
                await sweep.ToUniTask();
                if (m_destroyed || sweep.Status != EOperationStatus.Succeed) return false;

                // ReleaseAllHandles 会在遍历提供者时触发自动卸载，且可能使未启动的任务永久挂起。
                var unload = package.UnloadAllAssetsAsync(new UnloadAllAssetsOptions { LockLoadOperation = true });
                await unload.ToUniTask();
                if (m_destroyed) return false;
                if (unload.Status != EOperationStatus.Succeed)
                {
                    DLogger.Error($"资源包卸载失败 '{package.PackageName}': {unload.Error}");
                    return false;
                }
                m_usedPackages.Remove(package.PackageName);
                m_externalHandles.RemoveAll(handle => !handle.IsValid);
                return true;
            }
            finally
            {
                --m_unloadingPackages;
                if (forced) --m_forcedUnloads;
            }
        }

        public void ForceUnloadUnusedAssets(bool performGCCollect)
        {
            m_forceUnloadUnusedAssetsAction?.Invoke(performGCCollect);
        }

        #endregion

        #region GetAssetInfos

        public AssetInfo[] GetAssetInfos(string resTag, string packageName = "")
            => string.IsNullOrEmpty(packageName)
                ? YooAssets.GetAssetInfos(resTag)
                : YooAssets.GetPackage(packageName)?.GetAssetInfos(resTag);

        public AssetInfo[] GetAssetInfos(string[] tags, string packageName = "")
            => string.IsNullOrEmpty(packageName)
                ? YooAssets.GetAssetInfos(tags)
                : YooAssets.GetPackage(packageName)?.GetAssetInfos(tags);

        public AssetInfo GetAssetInfo(string location, string packageName = "")
        {
            if (string.IsNullOrEmpty(location))
            {
                throw new DGameException("资源地址无效的");
            }

            var packageKey = PackageKey(packageName);
            if (!m_assetInfosMap.TryGetValue(packageKey, out var infos))
            {
                infos = new Dictionary<string, AssetInfo>();
                m_assetInfosMap.Add(packageKey, infos);
            }
            if (infos.TryGetValue(location, out var info))
            {
                return info;
            }
            if (string.IsNullOrEmpty(packageName))
            {
                info = YooAssets.GetAssetInfo(location);
            }
            else
            {
                var package = YooAssets.GetPackage(packageName);
                if (package == null)
                {
                    throw new System.Data.DataException($"资源包不存在 资源包名: {packageName}");
                }
                info = package.GetAssetInfo(location);
            }
            if (info != null && !info.IsInvalid)
            {
                infos.Add(location, info);
            }
            return info;
        }

        #endregion

        #region Check

        /// <summary>
        /// 是否需要从远端更新下载
        /// </summary>
        /// <param name="location">资源的定位地址</param>
        /// <param name="packageName">资源包名称</param>
        public bool IsNeedDownloadFromRemote(string location, string packageName = "")
            => string.IsNullOrEmpty(packageName)
                ? YooAssets.IsNeedDownloadFromRemote(location)
                : YooAssets.GetPackage(packageName).IsNeedDownloadFromRemote(location);

        /// <summary>
        /// 是否需要从远端更新下载
        /// </summary>
        /// <param name="assetInfo">资源信息</param>
        /// <param name="packageName">资源包名称</param>
        public bool IsNeedDownloadFromRemote(AssetInfo assetInfo, string packageName = "")
            => string.IsNullOrEmpty(packageName)
                ? YooAssets.IsNeedDownloadFromRemote(assetInfo)
                : YooAssets.GetPackage(packageName).IsNeedDownloadFromRemote(assetInfo);

        public CheckAssetStatus ContainsAsset(string location, string packageName = "")
        {
            if (string.IsNullOrEmpty(location))
            {
                throw new DGameException("资源地址无效的");
            }
            if (!CheckLocationValid(location, packageName))
            {
                return CheckAssetStatus.Invalid;
            }

            AssetInfo assetInfo = GetAssetInfo(location, packageName);
            if (assetInfo == null)
            {
                return CheckAssetStatus.NotExist;
            }

            if (IsNeedDownloadFromRemote(assetInfo, packageName))
            {
                return CheckAssetStatus.AssetOnline;
            }

            return CheckAssetStatus.AssetOnDisk;
        }

        public bool CheckLocationValid(string location, string packageName = "")
            => string.IsNullOrEmpty(packageName)
                ? YooAssets.CheckLocationValid(location)
                : YooAssets.GetPackage(packageName)?.CheckLocationValid(location) == true;

        #endregion

        #region LoadAssetAsync

        private sealed class PendingLoad
        {
            public readonly UniTaskCompletionSource Completion = new();
            public AssetHandle Handle;
            public AssetObject Retained;
            public int Waiters;
            private List<(LoadAssetUpdateCallback Callback, object Data)> m_listeners;

            public void AddProgress(string location, LoadAssetUpdateCallback callback, object userData)
            {
                if (m_listeners == null)
                {
                    m_listeners = new List<(LoadAssetUpdateCallback, object)>();
                    ReportProgress(location).Forget();
                }
                m_listeners.Add((callback, userData));
            }

            private async UniTaskVoid ReportProgress(string location)
            {
                while (Handle != null)
                {
                    await UniTask.Yield();
                    if (Handle == null || !Handle.IsValid || Handle.IsDone)
                    {
                        return;
                    }
                    float progress = Handle.Progress;
                    // 允许回调中追加订阅、切换清单或同步加载完成。新增订阅下一帧生效。
                    int count = m_listeners.Count;
                    for (int i = 0; i < count && Handle != null; i++)
                    {
                        var listener = m_listeners[i];
                        try
                        {
                            listener.Callback(location, progress, listener.Data);
                        }
                        catch (Exception e)
                        {
                            DLogger.Error($"资源进度回调失败 '{location}': {e}");
                            m_listeners.RemoveAt(i--);
                            count--;
                        }
                    }
                }
            }

            public void Cancel()
            {
                ReleaseHandle();
                Completion.TrySetResult();
            }

            public void ReleaseHandle()
            {
                var handle = Handle;
                Handle = null;
                if (handle?.IsValid == true)
                {
                    handle.Dispose();
                }
            }
        }

        public void LoadAssetAsync(string location, int priority, LoadAssetCallbacks loadAssetCallbacks,
            object userData, string packageName = "")
            => LoadAssetAsync(location, null, priority, loadAssetCallbacks, userData, packageName);

        public void LoadAssetAsync(string location, Type assetType, int priority, LoadAssetCallbacks loadAssetCallbacks,
            object userData, string packageName = "")
            => LoadWithCallbacks(location, assetType, priority, loadAssetCallbacks, userData, packageName).Forget();

        private async UniTaskVoid LoadWithCallbacks(string location, Type assetType, int priority,
            LoadAssetCallbacks callbacks, object userData, string packageName)
        {
            if (callbacks == null)
            {
                DLogger.Error("资源加载回调函数无效");
                return;
            }

            float start = GameTime.Time;
            UnityEngine.Object asset = null;
            var status = LoadResourceStatus.NotReady;
            string error = null;
            try
            {
                if (string.IsNullOrEmpty(location) || !CheckLocationValid(location, packageName))
                {
                    status = LoadResourceStatus.NotExist;
                    error = $"资源地址无效: [{location}]";
                }
                else
                {
                    asset = await AcquireAsync(location, assetType, packageName, default, (uint)Math.Max(0, priority),
                        callbacks.LoadAssetUpdateCallback, userData);
                    if (asset == null)
                    {
                        error = $"无法加载资源对象: {location}";
                    }
                }
            }
            catch (Exception e)
            {
                error = $"异步加载资源失败 '{location}': {e}";
            }

            // 成功回调取得引用后，即使业务抛错也不能再通知失败。
            if (error != null)
            {
                if (callbacks.LoadAssetFailureCallback != null)
                {
                    callbacks.LoadAssetFailureCallback(location, status, error, userData);
                }
                else
                {
                    DLogger.Error(error);
                }
                return;
            }
            callbacks.LoadAssetSuccessCallback(location, asset, GameTime.Time - start, userData);
        }

        public async UniTaskVoid LoadAssetAsync<T>(string location, Action<T> callback, string packageName = "")
            where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(location))
            {
                DLogger.Error($"资源地址无效: [{location}]");
                return;
            }
            var asset = await LoadAssetAsync<T>(location, default(CancellationToken), packageName);
            if (callback != null)
            {
                callback(asset);
            }
            else if (asset != null)
            {
                UnloadAsset(asset);
            }
        }

        public async UniTask<T> LoadAssetAsync<T>(string location, CancellationToken cancellationToken = default,
            string packageName = "") where T : UnityEngine.Object
            => await LoadAssetAsync(location, typeof(T), cancellationToken, packageName) as T;

        public UniTask<UnityEngine.Object> LoadAssetAsync(
            string location, Type assetType, CancellationToken cancellationToken = default, string packageName = "")
            => AcquireAsync(location, assetType, packageName, cancellationToken);

        private AssetObject AcquireCached(AssetKey key)
        {
            if (!m_cachedAssets.TryGetValue(key, out var item))
            {
                return null;
            }
            if (!item.HasValidHandle || (UnityEngine.Object)item.Target == null)
            {
                m_cachedAssets.Remove(key);
                item.RemoveKey(key);
                return null;
            }
            return m_assetObjectPool.SpawnByTarget(item.Target);
        }

        private async UniTask<UnityEngine.Object> AcquireAsync(string location, Type type, string packageName,
            CancellationToken token, uint priority = 0, LoadAssetUpdateCallback progress = null, object userData = null,
            bool restoringWebGL = false)
        {
            if (string.IsNullOrEmpty(location))
            {
                throw new DGameException($"资源地址无效: [{location}]");
            }
            if (token.IsCancellationRequested || IsLoadBlocked(packageName, restoringWebGL))
            {
                return null;
            }

            // 模块销毁会清空池字段。异步请求须把未交付的引用归还给原池。
            var pool = m_assetObjectPool;
            var key = new AssetKey(PackageKey(packageName), location, type);
            var cached = AcquireCached(key);
            if (cached != null)
            {
                // 保留缓存异步交付时序，等待期间持有一份引用。
                var target = (UnityEngine.Object)cached.Target;
                await UniTask.Yield();
                if (m_destroyed || token.IsCancellationRequested || !cached.HasValidHandle || target == null ||
                    !m_cachedAssets.TryGetValue(key, out var current) || !ReferenceEquals(current, cached))
                {
                    if (pool.Count != 0)
                    {
                        pool.Recycle(target);
                    }
                    return null;
                }
                return target;
            }

            if (!m_pendingLoads.TryGetValue(key, out var load))
            {
                if (!CheckLocationValid(location, packageName))
                {
                    DLogger.Error($"资源地址无效: [{location}]");
                    return null;
                }
                try
                {
                    var handle = GetPooledAssetHandle(location, type, packageName, priority);
                    if (handle.IsDone)
                    {
                        return (UnityEngine.Object)RegisterAsset(key, handle)?.Target;
                    }

                    load = new PendingLoad { Handle = handle };
                    m_pendingLoads.Add(key, load);
                    ObserveLoad(key, load);
                }
                catch (Exception e)
                {
                    if (load != null && m_pendingLoads.Remove(key))
                    {
                        load.Cancel();
                    }
                    DLogger.Error($"加载资源失败 '{location}': {e}");
                    return null;
                }
            }

            if (progress != null)
            {
                load.AddProgress(location, progress, userData);
            }
            load.Waiters++;
            try
            {
                await load.Completion.Task.AttachExternalCancellation(token);
                var retained = load.Retained;
                if (token.IsCancellationRequested || m_destroyed || retained == null || !retained.HasValidHandle ||
                    !m_cachedAssets.TryGetValue(key, out var current) || current != retained ||
                    (UnityEngine.Object)retained.Target == null)
                {
                    return null;
                }
                // 只有成功取得本次调用的独立引用，才允许把资源交给调用方。
                var acquired = pool.SpawnByTarget(retained.Target);
                return (UnityEngine.Object)acquired?.Target;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                await UniTask.SwitchToMainThread();
                return null;
            }
            finally
            {
                if (--load.Waiters == 0)
                {
                    if (load.Handle != null)
                    {
                        m_pendingLoads.Remove(key);
                        load.Cancel();
                    }
                    else if (load.Retained != null && pool.Count != 0)
                    {
                        // 等待者可能延后恢复，最后一位接手或放弃后才归还临时引用。
                        pool.Recycle(load.Retained);
                        load.Retained = null;
                    }
                }
            }
        }

        private void ObserveLoad(AssetKey key, PendingLoad load)
        {
            load.Handle.Completed += Complete;

            void Complete(AssetHandle handle)
            {
                if (load.Handle != handle)
                {
                    return;
                }
                handle.Completed -= Complete;
                m_pendingLoads.Remove(key);
                load.Handle = null;
                try
                {
                    load.Retained = RegisterAsset(key, handle);
                }
                catch (Exception e)
                {
                    DLogger.Error($"加载资源失败 '{key.Location}': {e}");
                }
                finally
                {
                    load.Completion.TrySetResult();
                }
            }
        }

        // 仅新注册的池项接管句柄。失败、别名和同步异步重叠时归还多余句柄。
        private AssetObject RegisterAsset(AssetKey key, AssetHandle handle)
        {
            if (handle?.IsValid != true) return null;
            var asset = handle.Status == EOperationStatus.Succeed ? handle.AssetObject : null;
            if (asset == null || (key.Type != null && !key.Type.IsInstanceOfType(asset)))
            {
                ReleaseFailedAssetHandle(handle);
                return null;
            }
            try
            {
                var item = m_assetObjectPool.SpawnByTarget(asset);
                if (item == null)
                {
                    item = AssetObject.Create(key, handle, this);
                    m_assetObjectPool.Register(item, true);
                    handle = null;
                }
                else if (!item.HasValidHandle)
                {
                    item.RestoreHandle(handle);
                    handle = null;
                }
                item.AddKey(key);
                return item;
            }
            finally
            {
                if (handle != null && handle.IsValid)
                {
                    handle.Dispose();
                }
            }
        }

        #endregion

        #region LoadAssetSync

        public T LoadAsset<T>(string location, string packageName = "") where T : UnityEngine.Object
            => LoadAsset(location, typeof(T), packageName) as T;

        public UnityEngine.Object LoadAsset(string location, Type assetType, string packageName = "")
        {
            if (string.IsNullOrEmpty(location))
            {
                throw new DGameException($"资源地址无效的: [{location}]");
            }

            if (IsLoadBlocked(packageName))
            {
                return null;
            }
            var key = new AssetKey(PackageKey(packageName), location, assetType);
            var cached = AcquireCached(key);
            if (cached != null)
            {
                return (UnityEngine.Object)cached.Target;
            }
            if (!CheckLocationValid(location, packageName))
            {
                DLogger.Error($"资源地址无效的: [{location}]");
                return null;
            }
            // 与 YooAsset.LoadAssetSync 一样同步等待，但先区分已经失败的缓存与新请求。
            var handle = GetPooledAssetHandle(location, assetType, packageName, 0);
            if (handle?.IsValid == true && !handle.IsDone)
            {
                handle.WaitForAsyncComplete();
            }
            return (UnityEngine.Object)RegisterAsset(key, handle)?.Target;
        }

        #endregion

        #region LoadGameObject

        public async UniTask<GameObject> LoadGameObjectAsync(string location, Transform parent = null,
            CancellationToken cancellationToken = default, string packageName = "")
        {
            var prefab = await LoadAssetAsync<GameObject>(location, cancellationToken, packageName);
            if (prefab == null)
            {
                return null;
            }
            if (cancellationToken.IsCancellationRequested || (parent == null && !ReferenceEquals(parent, null)))
            {
                UnloadAsset(prefab);
                return null;
            }
            try
            {
                return InstantiatePrefab(prefab, parent);
            }
            catch (Exception e)
            {
                DLogger.Error($"实例化资源失败 '{location}': {e}");
                return null;
            }
        }

        public GameObject LoadGameObject(string location, Transform parent = null, string packageName = "")
        {
            var prefab = LoadAsset<GameObject>(location, packageName);
            return prefab == null ? null : InstantiatePrefab(prefab, parent);
        }

        private GameObject InstantiatePrefab(GameObject prefab, Transform parent)
        {
            AssetReference instance = null;
            try
            {
                instance = AssetReference.Instantiate(prefab, parent, this);
                return instance?.gameObject;
            }
            finally
            {
                if (instance == null)
                {
                    UnloadAsset(prefab);
                }
            }
        }

        #endregion

        #region LoadAssetSyncHandle

        internal AssetHandle LoadAssetHandleWithRetry<T>(string location, bool async) where T : UnityEngine.Object
        {
            if (IsLoadBlocked(DefaultPackageName)) return null;

            // YooAsset 2.3.18 的新 Provider 持有本次请求的 AssetInfo。只有复用旧 Provider
            // 才允许在等待前重新取一次句柄，避免重放加载锁、无效地址或本次读取的失败。
            var request = YooAssets.GetAssetInfo(location, typeof(T));
            var handle = YooAssets.LoadAssetAsync(request);
            if (!ReferenceEquals(handle.GetAssetInfo(), request) && TryReleaseCachedFailure(handle))
            {
                handle = YooAssets.LoadAssetAsync(request);
            }
            TrackExternalHandle(handle);
            if (!async && handle.IsValid && !handle.IsDone)
            {
                handle.WaitForAsyncComplete();
            }
            return handle;
        }

        public AssetHandle LoadAssetSyncHandle<T>(string location, string packageName = "") where T : UnityEngine.Object
            => LoadAssetSyncHandle(location, typeof(T), packageName);

        public AssetHandle LoadAssetSyncHandle(string location, Type assetType, string packageName = "")
            => IsLoadBlocked(packageName) ? null : TrackExternalHandle(GetAssetHandleSync(location, assetType, packageName));

        public AssetHandle LoadAssetAsyncHandle<T>(string location, string packageName = "") where T : UnityEngine.Object
            => LoadAssetAsyncHandle(location, typeof(T), packageName);

        public AssetHandle LoadAssetAsyncHandle(string location, Type assetType, string packageName = "")
            => IsLoadBlocked(packageName) ? null : TrackExternalHandle(GetAssetHandleAsync(location, assetType, packageName));

        public SubAssetsHandle LoadSubAssetsAsyncHandle<T>(string location, string packageName = "") where T : UnityEngine.Object
            => IsLoadBlocked(packageName) ? null : TrackExternalHandle(string.IsNullOrEmpty(packageName)
                ? YooAssets.LoadSubAssetsAsync<T>(location)
                : YooAssets.GetPackage(packageName)?.LoadSubAssetsAsync<T>(location));

        public SceneHandle LoadSceneAsyncHandle(string location, LoadSceneMode sceneMode = LoadSceneMode.Single,
            bool suspendLoad = false, uint priority = 100, string packageName = "")
            => IsLoadBlocked(packageName) ? null : TrackExternalHandle(string.IsNullOrEmpty(packageName)
                ? YooAssets.LoadSceneAsync(location, sceneMode, LocalPhysicsMode.None, suspendLoad, priority)
                : YooAssets.GetPackage(packageName)?.LoadSceneAsync(location, sceneMode, LocalPhysicsMode.None, suspendLoad, priority));

        private AssetHandle GetAssetHandleSync(string location, Type assetType, string packageName = "")
        {
            m_usedPackages.Add(PackageKey(packageName));
            return string.IsNullOrEmpty(packageName)
                ? YooAssets.LoadAssetSync(location, assetType)
                : YooAssets.GetPackage(packageName)?.LoadAssetSync(location, assetType);
        }

        private AssetHandle GetPooledAssetHandle(string location, Type type, string packageName, uint priority)
        {
            var handle = GetAssetHandleAsync(location, type, packageName, priority);
            return TryReleaseCachedFailure(handle) ? GetAssetHandleAsync(location, type, packageName, priority) : handle;
        }

        private AssetHandle GetAssetHandleAsync(string location, Type assetType, string packageName = "", uint priority = 0)
        {
            m_usedPackages.Add(PackageKey(packageName));
            return string.IsNullOrEmpty(packageName)
                ? YooAssets.LoadAssetAsync(location, assetType, priority)
                : YooAssets.GetPackage(packageName)?.LoadAssetAsync(location, assetType, priority);
        }

        #endregion
    }
}
