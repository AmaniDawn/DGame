using DGame;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;

namespace GameLogic
{
    /// <summary>
    /// 房间相关网络请求管理器。
    /// </summary>
    public sealed class RoomNetMgr : DataCenterModule<RoomNetMgr>
    {
        /// <summary>
        /// 初始化房间网络消息监听。
        /// </summary>
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(OnRoomPlayerInfoChangedNotify);
        }

        /// <summary>
        /// 请求创建房间。
        /// </summary>
        /// <param name="playerCount">房间最大玩家数量。</param>
        /// <returns>成功时返回 true。</returns>
        public async FTask<bool> CreateRoomRequest(int playerCount)
        {
            var request = C2G_CreateRoomRequest.Create();
            request.PlayerCount = playerCount;
            using var response = await GameClient.Instance.Call(request);

            if (response is not G2C_CreateRoomResponse createRoomResponse)
            {
                return false;
            }

            if (createRoomResponse.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(createRoomResponse.ErrorCode);
                return false;
            }

            RoomDataMgr.Instance.SyncRoom(createRoomResponse.RoomInfo, createRoomResponse.PlayerCount, createRoomResponse.PlayerInfos);
            return true;
        }

        /// <summary>
        /// 请求加入房间。
        /// </summary>
        /// <param name="roomId">房间 ID。</param>
        /// <returns>成功时返回 true。</returns>
        public async FTask<bool> JoinRoomRequest(int roomId)
        {
            var request = C2G_JoinRoomRequest.Create();
            request.RoomId = roomId;
            using var response = await GameClient.Instance.Call(request);

            if (response is not G2C_JoinRoomResponse joinRoomResponse)
            {
                return false;
            }

            if (joinRoomResponse.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(joinRoomResponse.ErrorCode);
                return false;
            }

            RoomDataMgr.Instance.SyncRoom(joinRoomResponse.RoomInfo, joinRoomResponse.PlayerCount, joinRoomResponse.PlayerInfos);
            return true;
        }

        /// <summary>
        /// 请求离开当前房间。
        /// </summary>
        /// <returns>成功时返回 true。</returns>
        public async FTask<bool> LeaveRoomRequest()
        {
            using var response = await GameClient.Instance.Call(C2G_LeaveRoomRequest.Create());

            if (response is not G2C_LeaveRoomResponse leaveRoomResponse)
            {
                return false;
            }

            if (leaveRoomResponse.ErrorCode != 0)
            {
                GameModule.UIModule.ShowTipsUI(leaveRoomResponse.ErrorCode);
                return false;
            }

            RoomDataMgr.Instance.Clear();
            return true;
        }

        /// <summary>
        /// 房间玩家信息变更推送。
        /// </summary>
        /// <param name="message">服务器推送消息。回调返回后消息会被回收，这里只读取它的内容。</param>
        private void OnRoomPlayerInfoChangedNotify(G2C_RoomPlayerInfoChangedNotify message)
        {
            RoomDataMgr.Instance.SyncRoom(message.RoomInfo, message.PlayerCount, message.PlayerInfos);
        }
    }
}
