using Fantasy;

namespace GameLogic
{
    public sealed class BattleNetMgr : DataCenterModule<BattleNetMgr>
    {
        public override void OnInit()
        {
            // 战斗玩法尚未接入：接收这四条推送，暂不执行业务逻辑。
            var client = GameClient.Instance;
            client.RegisterMsgHandler<S2C_NotifyBattleLoading>(_ => { });
            client.RegisterMsgHandler<S2C_NotifyEnterBattle>(_ => { });
            client.RegisterMsgHandler<S2C_BroadcastFrameData>(_ => { });
            client.RegisterMsgHandler<S2C_BattleFinClientDataReq>(_ => { });
        }
    }
}
