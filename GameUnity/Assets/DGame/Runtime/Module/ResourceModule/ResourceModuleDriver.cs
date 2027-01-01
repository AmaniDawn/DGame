using System;
using UnityEngine;
using YooAsset;

namespace DGame
{
    public class ResourceModuleDriver : MonoBehaviour
    {
        private IResourceModule m_resourceModule;
        private bool m_forceUnloadUnusedAssets;
        private bool m_waitingForPackages;
        private bool m_performGCCollect;
        private AsyncOperation m_asyncOperation;
        private float m_lastUnloadUnusedAssetsOperationElapsedSeconds;
        private float m_referenceCheckElapsed;
        public float LastUnloadUnusedAssetsOperationElapsedSeconds => m_lastUnloadUnusedAssetsOperationElapsedSeconds;

        [SerializeField]
        private float minUnloadUnusedAssetsInterval = 60f;
        public float MinUnloadUnusedAssetsInterval { get => minUnloadUnusedAssetsInterval; set => minUnloadUnusedAssetsInterval = value; }

        [SerializeField]
        private float maxUnloadUnusedAssetsInterval = 300f;
        public float MaxUnloadUnusedAssetsInterval { get => maxUnloadUnusedAssetsInterval; set => maxUnloadUnusedAssetsInterval = value; }

        [SerializeField]
        private bool useSystemUnloadUnusedAssets = true;
        public bool UseSystemUnloadUnusedAssets { get => useSystemUnloadUnusedAssets; set => useSystemUnloadUnusedAssets = value; }

        /// <summary>
        /// 当前最新的包裹版本
        /// </summary>
        public string PackageVersion { get; set; }

        [SerializeField]
        private string packageName = "DefaultPackage";

        /// <summary>
        /// 资源包名称。
        /// </summary>
        public string PackageName { get => packageName; set => packageName = value; }

        [SerializeField]
        private EPlayMode playMode = EPlayMode.EditorSimulateMode;

        /// <summary>
        /// 资源系统运行模式
        /// <remarks>编辑器内优先使用</remarks>
        /// </summary>
        public EPlayMode PlayMode
        {
            get
            {
#if UNITY_EDITOR

                return (EPlayMode)UnityEditor.EditorPrefs.GetInt("EditorPlayMode", (int)playMode);

#else

                if (playMode == EPlayMode.EditorSimulateMode)
                {
                    return EPlayMode.OfflinePlayMode;
                }
                return playMode;

#endif
            }
            set
            {
#if UNITY_EDITOR
                playMode = value;
#endif
            }
        }

        [SerializeField]
        private EncryptionType encryptionType = EncryptionType.None;

        /// <summary>
        /// 资源模块的加密类型
        /// </summary>
        public EncryptionType EncryptionType => encryptionType;

        [SerializeField]
        public bool updatableWhilePlaying;

        /// <summary>
        /// 是否支持边玩边下载
        /// </summary>
        public bool UpdatableWhilePlaying => updatableWhilePlaying;

        /// <summary>
        /// 设置异步系统参数，每帧执行消耗的最大时间切片（单位：毫秒）
        /// </summary>
        [SerializeField]
        public long milliseconds = 30;

        /// <summary>
        /// 自动释放资源引用计数为0的资源包
        /// </summary>
        [SerializeField]
        public bool autoUnloadBundleWhenUnused = false;

        [SerializeField]
        private int downloadingMaxNum = 10;

        /// <summary>
        /// 同时最大下载数目
        /// </summary>
        public int DownloadingMaxNum { get => downloadingMaxNum; set => downloadingMaxNum = value; }

        [SerializeField]
        private int failedTryAgain = 3;

        /// <summary>
        /// 重试次数
        /// </summary>
        public int FailedTryAgain { get => failedTryAgain; set => failedTryAgain = value; }

        /// <summary>
        /// 获取当前资源适用的游戏版本号
        /// </summary>
        public string ApplicableGameVersion => m_resourceModule?.ApplicableGameVersion;

        /// <summary>
        /// 获取当前内部资源版本号
        /// </summary>
        public int InternalResourceVersion => m_resourceModule?.InternalResourceVersion ?? 0;

        [SerializeField]
        private float assetAutoReleaseInterval = 60f;

        /// <summary>
        /// 资源对象池自动释放可释放对象的间隔秒数
        /// </summary>
        public float AssetAutoReleaseInterval
        {
            get => m_resourceModule?.AssetPoolAutoReleaseInterval ?? assetAutoReleaseInterval;
            set
            {
                if (m_resourceModule != null)
                {
                    m_resourceModule.AssetPoolAutoReleaseInterval = value;
                }
                assetAutoReleaseInterval = value;
            }
        }
        [SerializeField]
        private int assetPoolCapacity = 64;

        /// <summary>
        /// 资源对象池的容量
        /// </summary>
        public int AssetCapacity
        {
            get => m_resourceModule?.AssetPoolCapacity ?? assetPoolCapacity;
            set
            {
                if (m_resourceModule != null)
                {
                    m_resourceModule.AssetPoolCapacity = value;
                }
                assetPoolCapacity = value;
            }
        }
        [SerializeField]
        private float assetExpireTime = 60f;

        /// <summary>
        /// 资源对象池对象过期秒数
        /// </summary>
        public float AssetExpireTime
        {
            get => m_resourceModule?.AssetExpireTime ?? assetExpireTime;
            set
            {
                if (m_resourceModule != null)
                {
                    m_resourceModule.AssetExpireTime = value;
                }
                assetExpireTime = value;
            }
        }
        [SerializeField]
        private int assetPoolPriority;

        /// <summary>
        /// 资源对象池的优先级
        /// </summary>
        public int AssetPriority
        {
            get => m_resourceModule?.AssetPoolPriority ?? assetPoolPriority;
            set
            {
                if (m_resourceModule != null)
                {
                    m_resourceModule.AssetPoolPriority = value;
                }
                assetPoolPriority = value;
            }
        }

        private void Start()
        {
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
            if (m_resourceModule == null)
            {
                DLogger.Fatal("资源模块无效！");
                return;
            }

            var mode = PlayMode;
            if (mode == EPlayMode.EditorSimulateMode)
            {
                DLogger.Info("在此模式下运行，资源模块会优先使用编辑器资源，应该首先验证这些资源是否有效");
#if !UNITY_EDITOR
                mode = EPlayMode.OfflinePlayMode;
#endif
            }

            m_resourceModule.DefaultPackageName = packageName;
            m_resourceModule.PlayMode = mode;
            m_resourceModule.EncryptionType = EncryptionType;
            m_resourceModule.Milliseconds = milliseconds;
            m_resourceModule.AutoUnloadBundleWhenUnused = autoUnloadBundleWhenUnused;
            m_resourceModule.SetRemoteServerURL(
                Settings.UpdateSettings.GetResDownloadPath(),
                Settings.UpdateSettings.GetFallbackResDownloadPath());
            // m_resourceModule.HostServerURL = Settings.UpdateSettings.GetResDownloadPath();
            // m_resourceModule.FallbackHostServerURL = Settings.UpdateSettings.GetFallbackResDownloadPath();
            m_resourceModule.LoadResWayWebGL = Settings.UpdateSettings.GetLoadResWayWebGL();
            m_resourceModule.DownloadingMaxNum = DownloadingMaxNum;
            m_resourceModule.FailedTryAgainNum = FailedTryAgain;
            m_resourceModule.UpdatableWhilePlaying = UpdatableWhilePlaying;
            m_resourceModule.Initialize();
            m_resourceModule.AssetPoolAutoReleaseInterval = assetAutoReleaseInterval;
            m_resourceModule.AssetPoolCapacity = assetPoolCapacity;
            m_resourceModule.AssetExpireTime = assetExpireTime;
            m_resourceModule.AssetPoolPriority = assetPoolPriority;
            m_resourceModule.SetForceUnloadUnusedAssetsAction(ForceUnloadUnusedAssets);
            // DLogger.Info($"======== 资源加载模式: {PlayMode} ========");
        }

        #region 资源自动释放

        private void OnDestroy()
        {
            if (m_resourceModule is ResourceModule module)
            {
                module.RemoveForceUnloadUnusedAssetsAction(ForceUnloadUnusedAssets);
            }
            else
            {
                m_resourceModule?.SetForceUnloadUnusedAssetsAction(null);
            }
            m_resourceModule = null;
        }

        /// <summary>
        /// 强制执行释放未被使用的资源。
        /// </summary>
        /// <param name="performGCCollect">是否使用垃圾回收。</param>
        private void ForceUnloadUnusedAssets(bool performGCCollect)
        {
            m_forceUnloadUnusedAssets = true;
            m_performGCCollect |= performGCCollect;
        }

        private void Update()
        {
            (m_resourceModule as ResourceModule)?.PruneExternalHandles();
            float delta = GameTime.UnscaledDeltaTime;
            m_lastUnloadUnusedAssetsOperationElapsedSeconds += delta;
            m_referenceCheckElapsed += delta;
            if (m_asyncOperation != null)
            {
                if (m_asyncOperation.isDone)
                {
                    m_asyncOperation = null;
                    if (ConsumeGCRequest())
                    {
                        GC.Collect();
                    }
                }
                return;
            }

            if (ReadyForUnityUnload())
            {
                m_asyncOperation = m_resourceModule.UnloadUnusedUnityAssets();
            }
        }

        // 进行中收到的强制请求合并到下一轮，最后一轮完成时只做一次 GC。
        private bool ConsumeGCRequest()
        {
            if (!m_performGCCollect || m_forceUnloadUnusedAssets)
            {
                return false;
            }
            m_performGCCollect = false;
            return true;
        }

        private bool ReadyForUnityUnload()
        {
            if (!m_waitingForPackages)
            {
                if (!m_forceUnloadUnusedAssets &&
                    m_lastUnloadUnusedAssetsOperationElapsedSeconds < maxUnloadUnusedAssetsInterval)
                {
                    // 最小间隔只检查失效引用。完整扫描仍由最大间隔与强制请求触发。
                    if (useSystemUnloadUnusedAssets && minUnloadUnusedAssetsInterval > 0f &&
                        m_referenceCheckElapsed >= minUnloadUnusedAssetsInterval)
                    {
                        m_referenceCheckElapsed = 0f;
                        (m_resourceModule as ResourceModule)?.PruneReferences();
                    }
                    return false;
                }

                m_forceUnloadUnusedAssets = false;
                m_referenceCheckElapsed = 0f;
                m_lastUnloadUnusedAssetsOperationElapsedSeconds = 0f;
                if (useSystemUnloadUnusedAssets)
                {
                    m_resourceModule?.UnloadUnusedAssets();
                }
                m_waitingForPackages = true;
            }

            // 先断开资源池和 YooAsset 的引用，再启动 Unity 的全局扫描。
            if (m_resourceModule is ResourceModule module && module.IsUnloadingPackages)
            {
                return false;
            }
            m_waitingForPackages = false;
            return true;
        }

        #endregion
    }
}
