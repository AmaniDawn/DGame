using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    public class LoginNetMgr : DataCenterModule<LoginNetMgr>
    {
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RepeatLogin>(OnRepeatLoginNotify);
        }

        #region 服务器下发消息

        private void OnRepeatLoginNotify(G2C_RepeatLogin message)
        {
            GameModule.UIModule.ShowErrorTipsUI(G.R("账号在别处登录"));
            // GameClient.Instance.Disconnect();
            GameModule.UIModule.CloseAllWindows();
            GameModule.UIModule.ShowWindowAsync<MainLoginUI>();
        }

        #endregion

        #region RegisterRequest

        public async FTask RegisterRequest(string username, string password)
        {
            GameClient.Instance.Disconnect();
            if (!await GameClient.Instance.ConnectAsync(TbFuncParamConfig.AuthenticationAddress, TbFuncParamConfig.AuthenticationPort))
            {
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusRegister;
            var request = C2A_RegisterRequest.Create();
            request.UserName = username;
            request.Password = password;
            using var response = await GameClient.Instance.Call(request);
            OnRegisterResponse(response);
        }

        private void OnRegisterResponse(IResponse message)
        {
            if (message is not A2C_RegisterResponse response)
            {
                return;
            }

            GameClient.Instance.Disconnect();
            if (response.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(response.ErrorCode);
                return;
            }

            GameModule.UIModule.ShowTipsUI(G.R("注册成功"));
        }

        #endregion

        #region LoginAuthRequest

        public async FTask LoginAuthRequest(string username, string password)
        {
            if (!await GameClient.Instance.ConnectAsync(TbFuncParamConfig.AuthenticationAddress, TbFuncParamConfig.AuthenticationPort))
            {
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            var request = C2A_LoginRequest.Create();
            request.UserName = username;
            request.Password = password;
            using var response = await GameClient.Instance.Call(request);
            OnLoginAuthResponse(response);
        }

        private void OnLoginAuthResponse(IResponse message)
        {
            if (message is not A2C_LoginResponse response)
            {
                return;
            }

            GameClient.Instance.Disconnect();
            if (response.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(response.ErrorCode);
                return;
            }

            LoginDataMgr.Instance.UpdateServerInfos(response);
            GameEvent.Get<ILoginUI>().OnLoginAuthSuccess();
        }

        #endregion

        #region LoginGateRequest

        public async FTask LoginGateRequest()
        {
            var quickAuthSaveData = QuickAuthSaveData.Get;
            if (quickAuthSaveData == null)
            {
                return;
            }

            if (quickAuthSaveData.Token == null)
            {
                GameModule.UIModule.ShowTipsUI(G.R("登录异常，请重新登录"));
                return;
            }

            var curSveInfo = LoginDataMgr.Instance.CurServerInfo;
            if (curSveInfo == null)
            {
                GameModule.UIModule.ShowTipsUI(G.R("请先选择服务器"));
                return;
            }

            if (!await GameClient.Instance.ConnectAsync(curSveInfo.Address, curSveInfo.Port))
            {
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusLogin;
            var request = C2G_LoginRequest.Create();
            request.Token = quickAuthSaveData.Token;
            request.ServerID = curSveInfo.ServerID;
            using var response = await GameClient.Instance.Call(request);
            OnLoginGateResponse(response);
        }

        private void OnLoginGateResponse(IResponse message)
        {
            if (message is not G2C_LoginResponse response)
            {
                return;
            }

            if (response.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(response.ErrorCode);
                return;
            }

            GameClient.Instance.Status = GameClientStatus.StatusEnter;
            // _ = BattleNetMgr.Instance;
            DataCenterSys.Instance.SetCurPlayerData(response.PlayerData);
            GameEvent.Get<ILoginUI>().OnLoginGateSuccess();
        }

        #endregion
    }
}
