using Fantasy;
using Fantasy.Tasks;
using Fantasy.Helper;
using Fantasy.Network;
using GameProto;

// ReSharper disable InconsistentNaming

namespace Hotfix;

[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        if (string.IsNullOrWhiteSpace(request.Token) || request.ServerID == 0)
        {
            // 1.客户端逻辑问题
            // 2.恶意攻击
            session.Dispose();
            return;
        }
        var scene = session.Scene;

        if (!TbServerConfig.IsExist(request.ServerID))
        {
            session.Dispose();
            return;
        }

        if (!scene.ValidationToken(request.Token, out var accountId, out _))
        {
            // Token验证不通过
            session.Dispose();
            response.ErrorCode = ErrorCode.RLOGIN_TOKEN_ERROR;
            return;
        }

        if (session.HasComponent<PlayerDataFlagComponent>())
        {
            response.ErrorCode = ErrorCode.LOGIN_ACCOUNT_ALREADY_ONLINE;
            return;
        }

        var playerManager = scene.GetComponent<PlayerManagerComponent>();
        if (!playerManager.TryGet(accountId, request.ServerID, out var playerData))
        {
            playerData = await playerManager.Create(accountId, request.ServerID);
            await playerData.Online();
        }

        playerData.CancelOfflineTimeout();
        var newOpenFuncList = playerData.RefreshOpenFuncState();
        if (newOpenFuncList.Count > 0)
        {
            await playerData.SaveDatabase();
        }

        // 登录期间可能断开或收到并发请求，完成数据库操作后再一次性切换会话。
        if (session.IsDisposed || session.HasComponent<PlayerDataFlagComponent>())
        {
            if (!playerData.Session.IsValid)
            {
                playerData.Offline(TbFuncParamConfig.DelayOfflineTime).Coroutine();
            }

            response.ErrorCode = ErrorCode.LOGIN_ACCOUNT_ALREADY_ONLINE;
            return;
        }

        var oldSession = playerData.Session.Value;
        session.AddComponent<PlayerDataFlagComponent>().Bind(playerData, oldSession?.GetComponent<PlayerDataFlagComponent>());
        if (oldSession != null)
        {
            oldSession.Send(G2C_RepeatLogin.Create());
            // 给重复登录通知留出发送时间，旧会话已不能再接收房间推送。
            scene.TimerScheduler.OnceTimer(TbFuncParamConfig.OldSessionLifeTime, oldSession.Dispose);
        }

        response.ErrorCode = ErrorCode.SUCCESS;
        response.PlayerData = playerData.ToCSPlayerData();
        playerData.LastLoginTime = TimeHelper.Now;
    }
}
