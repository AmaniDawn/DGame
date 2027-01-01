using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DGame;
using Launcher;
using UnityEngine;
using YooAsset;

namespace Procedure
{
    public sealed class PreloadProcedure : ProcedureBase
    {
        public override bool UseNativeDialog => true;
        private float m_progress;
        // 每次进入独立持有一批引用，回调通过 userData 识别创建它的批次。
        private Dictionary<string, object> m_preloaded;
        private int m_completedCount;
        private bool m_waitingForWebGL;

        /// <summary>
        /// 预加载资源回调
        /// </summary>
        private LoadAssetCallbacks m_preloadAssetCallbacks;

        public override void OnCreate(IFsm<IProcedureModule> fsm)
        {
            base.OnCreate(fsm);
            m_preloadAssetCallbacks = new LoadAssetCallbacks(OnPreloadAssetSuccess, OnPreLoadAssetFailure);
        }

        public override void OnEnter()
        {
            // DLogger.Info("======== 9-预加载流程 ========");
            m_progress = 0;
            m_preloaded = new Dictionary<string, object>();
            m_completedCount = 0;
            m_waitingForWebGL = false;
            // 正在载入...{0}%
            LauncherMgr.ShowUI<LoadUpdateUI>(Utility.StringUtil.Format(UpdateUIDefine.Instance.Preload_Loading_Tips, 0));
            // GameEvent.Send("UILoadUpdate.RefreshVersion");
            PreloadResources();
        }

        public override void OnExit()
        {
            var batch = m_preloaded;
            if (batch == null) return;
            m_preloaded = null;
            foreach (var asset in batch.Values)
            {
                // 只归还预加载取得的引用，闲置资源仍由资源池按原策略复用。
                if (asset != null)
                {
                    m_resourceModule.UnloadAsset(asset);
                }
            }
            batch.Clear();
        }

        private void PreloadResources()
        {
            if (m_resourceModule.PlayMode == EPlayMode.EditorSimulateMode)
            {
                return;
            }

#if UNITY_WEBGL
            PreloadWebGL();
#endif
            foreach (var assetInfo in m_resourceModule.GetAssetInfos(Constant.AssetTags.PRELOAD))
            {
                PreLoad(assetInfo.Address);
            }
        }

        private void PreloadWebGL()
        {
            // 同地址同时打上两个标签时，常驻预载优先。这里只记录进度，不接管引用。
            foreach (var info in m_resourceModule.GetAssetInfos(Constant.AssetTags.WEBGL_PRELOAD))
            {
                m_preloaded.TryAdd(info.Address, null);
            }
            m_waitingForWebGL = true;
            WaitForWebGLAsync(m_preloaded, m_preloaded.Count).Forget();
        }

        private async UniTaskVoid WaitForWebGLAsync(Dictionary<string, object> batch, int count)
        {
            if (batch != m_preloaded) return;
            int completed = 0;
            bool ready = await m_resourceModule.PreloadWebGLAssetsAsync(_ =>
            {
                if (batch != m_preloaded) return;
                ++completed;
                ++m_completedCount;
            });
            if (batch != m_preloaded) return;
            m_completedCount -= completed;
            if (ready)
            {
                m_completedCount += count;
                m_waitingForWebGL = false;
                return;
            }

            // 配置不能在 WebGL 首次读表时同步下载，预载失败必须停在此阶段。
            await UniTask.Yield();
            if (batch != m_preloaded) return;
            LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(
                UpdateUIDefine.Instance.Init_Resource_Error_Try_Again_WebGL_Tips, Constant.AssetTags.WEBGL_PRELOAD),
                () => WaitForWebGLAsync(batch, count).Forget());
        }

        private void PreLoad(string location)
        {
            if (m_preloaded.TryAdd(location, null))
            {
                m_resourceModule.LoadAssetAsync(location, 100, m_preloadAssetCallbacks, m_preloaded);
            }
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            int totalCnt = m_preloaded.Count;
            if (totalCnt != 0)
            {
                // 正在载入...{0}%
                m_progress = (float)m_completedCount / totalCnt;
                LauncherMgr.ShowUI<LoadUpdateUI>(Utility.StringUtil.Format(UpdateUIDefine.Instance.Preload_Loading_Tips,
                    m_progress * 100));
            }
            else
            {
                string progressStr = $"{m_progress * 100:f1}";

                if (Mathf.Abs(m_progress - 1f) < 0.001f)
                {
                    // 载入完成
                    LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Preload_Loading_Success_Tips);
                }
                else
                {
                    // 正在载入...{0}%
                    LauncherMgr.ShowUI<LoadUpdateUI>(Utility.StringUtil.Format(UpdateUIDefine.Instance.Preload_Loading_Tips, progressStr));
                }
            }

            LauncherMgr.RefreshProgress(m_progress);

            if (m_waitingForWebGL || m_completedCount < totalCnt)
            {
                return;
            }

            SwitchState<LoadAssemblyProcedure>();
        }

        private async UniTaskVoid SmoothValue(float value, float duration, Action callback = null)
        {
            float time = 0f;
            while (time < duration)
            {
                time += GameTime.DeltaTime;
                var result = Mathf.Lerp(0, value, time / duration);
                m_progress = result;
                await UniTask.Yield();
            }

            m_progress = value;
            callback?.Invoke();
        }

        private void OnPreLoadAssetFailure(string assetName, LoadResourceStatus status, string errormessage, object userdata)
        {
            if (!ReferenceEquals(userdata, m_preloaded)) return;
            ++m_completedCount;
            DLogger.Warning("无法预加载资源文件 '{0}' 错误信息: '{1}'.", assetName, errormessage);
        }

        private void OnPreloadAssetSuccess(string assetName, object asset, float duration, object userdata)
        {
            if (!ReferenceEquals(userdata, m_preloaded))
            {
                m_resourceModule.UnloadAsset(asset);
                return;
            }
            m_preloaded[assetName] = asset;
            ++m_completedCount;
            DLogger.Log("成功预加载资源文件 '{0}' 持续时间: '{1}'.", assetName, duration);
        }
    }
}
