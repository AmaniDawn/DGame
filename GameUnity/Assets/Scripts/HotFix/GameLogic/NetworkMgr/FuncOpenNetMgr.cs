using System.Collections.Generic;
using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    public class FuncOpenNetMgr : DataCenterModule<FuncOpenNetMgr>
    {
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_FuncOpenNotify>(OnFuncOpenNotify);
            GameEvent.AddEventListener(ILoginUI_Event.OnLoginGateSuccess, OnLoginGateSuccess);
            GameEvent.AddEventListener(IPlayerLogicEvent_Event.OnMainPlayerLevelChange, OnMainPlayerLevelChange);
        }

        public override void OnRoleLogout()
        {
            FuncOpenMgr.Instance.Clear();
        }

        private void OnLoginGateSuccess()
        {
            RequestFuncOpenList().Coroutine();
        }

        private void OnMainPlayerLevelChange()
        {
            RequestFuncOpenList().Coroutine();
        }

        private void OnFuncOpenNotify(G2C_FuncOpenNotify message)
        {
            FuncOpenMgr.Instance.SyncOpenFuncList(message.NewOpenFuncList, true);
        }

        public async FTask RequestFuncOpenList()
        {
            using var response = await GameClient.Instance.Call(C2G_QueryFuncOpenListRequest.Create());
            if (response is not G2C_QueryFuncOpenListResponse funcOpenResponse)
            {
                return;
            }

            if (funcOpenResponse.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(funcOpenResponse.ErrorCode);
                return;
            }

            FuncOpenMgr.Instance.SyncOpenFuncList(funcOpenResponse.OpenFuncList ?? new List<int>(), true);
        }
    }
}
