using Cysharp.Threading.Tasks;
using DGame;
using Launcher;
using UnityEngine;
using YooAsset;

namespace Procedure
{
    /// <summary>
    /// 4 - 初始化资源
    /// </summary>
    public sealed class InitResourceProcedure : ProcedureBase
    {
        public override bool UseNativeDialog => true;

        private bool m_initResourcesComplete;

        public override void OnEnter()
        {
            // DLogger.Info("======== 4-进入资源初始化 InitResourceProcedure 流程 ========");
            m_initResourcesComplete = false;
            // 初始化资源中...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Resource_Tips);

            // 使用单机资源模式时：需要在初始化资源前 先构建 AssetBundle 并复制到 StreamingAssets 中 否则会提示 HTTP 404 错误
            InitResources().Forget();
        }

        private async UniTaskVoid InitResources()
        {
            // DLogger.Info("======== 更新资源清单 ========");
            // 更新清单文件...
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Init_Resource_Update_Manifest_Tips);
            // 1.获取资源清单的版本信息
            var operation1 = m_resourceModule.RequestPackageVersionAsync();
            await operation1.ToUniTask();

            if (operation1.Status != EOperationStatus.Succeed)
            {
                OnInitResourcesError(operation1.Error);
                return;
            }

            await ApplyManifest(operation1.PackageVersion, useLocalVersion: false);
        }

        private async UniTask ApplyManifest(string version, bool useLocalVersion)
        {
            var update = await m_resourceModule.UpdatePackageManifestAsync(version);
            if (update?.Status != EOperationStatus.Succeed)
            {
                // 本地清单也不可用时只提供重试，不能带着旧版本号直接进入预加载。
                OnInitResourcesError(update?.Error ?? "资源包暂时不可用，请稍后重试。", allowFallback: !useLocalVersion);
                return;
            }

            // 运行时版本对应已生效的清单。可离线回退的版本只在 DownloadOverProcedure 写入。
            m_resourceModule.PackageVersion = version;
            DLogger.Info($"======== 初始化资源版本 : {version} ========");
            if (useLocalVersion)
            {
                SwitchState<PreloadProcedure>();
                return;
            }
            m_initResourcesComplete = true;
        }

        private void OnInitResourcesError(string message, bool allowFallback = true)
        {
            if (m_resourceModule.PlayMode == EPlayMode.HostPlayMode)
            {
                if (allowFallback && Settings.UpdateSettings.UpdateStyle == UpdateStyle.Optional &&
                    !m_resourceModule.UpdatableWhilePlaying)
                {
                    OfferLocalVersion();
                    return;
                }

                DLogger.Error(message);
                LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Init_Resource_Error_Try_Again_Tips, message),
                    () => InitResources().Forget(), Application.Quit);
                return;
            }

            DLogger.Error(message);
            LauncherMgr.ShowMessageBox(Utility.StringUtil.Format(UpdateUIDefine.Instance.Init_Resource_Error_Try_Again_WebGL_Tips, message),
                () => InitResources().Forget(), Application.Quit);
        }

        private void OfferLocalVersion()
        {
            var ui = UpdateUIDefine.Instance;
            string version = Utility.PlayerPrefsUtil.GetString(ui.Game_Version_Key, string.Empty);
            if (string.IsNullOrEmpty(version))
            {
                LauncherMgr.ShowUI<LoadUpdateUI>(ui.Init_Resource_Network_Error_Try_Again_WebGL_Tips);
                LauncherMgr.ShowMessageBox(ui.Init_Resource_No_Find_Local_Record_Tips,
                    () => InitResources().Forget(), Application.Quit);
                return;
            }

            if (Settings.UpdateSettings.UpdateNotice == UpdateNotice.Notice)
            {
                LauncherMgr.ShowUI<LoadUpdateUI>(ui.Init_Resource_Have_Notice_No_Force_Update_Tips);
                LauncherMgr.ShowMessageBox(ui.Init_Resource_Have_Notice_No_Force_Update_Suggestion_Tips,
                    () => InitResources().Forget(), () => ApplyManifest(version, useLocalVersion: true).Forget());
                return;
            }
            ApplyManifest(version, useLocalVersion: true).Forget();
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            if (!m_initResourcesComplete)
            {
                return;
            }

            // 联机模式和WEBGL模式
            if (m_resourceModule.PlayMode == EPlayMode.HostPlayMode ||
                m_resourceModule.PlayMode == EPlayMode.WebPlayMode)
            {
                // 如果当前是WebGL或者边玩边下直接进入预加载阶段
                if (m_resourceModule.PlayMode == EPlayMode.WebPlayMode || m_resourceModule.UpdatableWhilePlaying)
                {
                    // 边玩边下载还可以拓展首包支持
                    SwitchState<PreloadProcedure>();
                    return;
                }

                SwitchState<CreateDownloaderProcedure>();
                return;
            }

            // 单机模式和编辑器模式直接预载资源
            SwitchState<PreloadProcedure>();
        }
    }
}
