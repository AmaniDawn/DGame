using Fantasy;
using Fantasy.Tasks;
using Fantasy.Entitas;
using Fantasy.Exceptions;
using Fantasy.Network;
using GameProto;

namespace Hotfix;

[Entity("Gate")]
public sealed class PlayerDataFlagComponentDestroySystem : DestroySystem<PlayerDataFlagComponent>
{
    protected override void Destroy(PlayerDataFlagComponent self)
    {
        var player = self.playerData.Value;
        var roomId = self.CurrentRoomId;
        self.Unbind();
        if (player == null)
        {
            return;
        }

        // 组件即将回池，异步退房只使用销毁前的快照。
        if (RoomIdHelper.IsValid(roomId))
        {
            LeaveCurrentRoom(self.Scene, roomId, player.Id).Coroutine();
        }

        player.Session = default;
        player.Offline(TbFuncParamConfig.DelayOfflineTime).Coroutine();
    }

    private static async FTask LeaveCurrentRoom(Scene scene, int roomId, long roleId)
    {
        var game = RoomGateHelper.GetGameSceneConfigByRoomId(roomId);
        if (game == null)
        {
            return;
        }

        var request = G2Game_LeaveRoomRequest.Create();
        request.RoomId = roomId;
        request.RoleId = roleId;
        try
        {
            using var response = await scene.PeerMessenger.Call(game.PeerId, request);
            if (response.ErrorCode != ErrorCode.SUCCESS)
            {
                Log.Warning($"断线退房失败，房间 {roomId}，错误码 {response.ErrorCode}");
            }
        }
        catch (Exception e) when (e is PeerDisconnectedException or TimeoutException)
        {
            Log.Warning($"断线退房未收到回执，房间 {roomId}，{e.GetType().Name}");
        }
    }
}

public static class PlayerDataFlagComponentSystem
{
    /// <summary>
    /// 登记 Gate 会话。顶号时，Game 记录的入房地址也要转交给新连接。
    /// </summary>
    public static void Bind(this PlayerDataFlagComponent self, PlayerData player, PlayerDataFlagComponent? previous)
    {
        if (previous != null)
        {
            if (previous.HasRoom())
            {
                self.CurrentRoomId = previous.CurrentRoomId;
                self.PreviousRoomPeerId = previous.PreviousRoomPeerId != 0
                    ? previous.PreviousRoomPeerId
                    : previous.GetHost<Session>().PeerId;
            }

            previous.Unbind();
        }

        var session = self.GetHost<Session>();
        self.playerData = player;
        player.RecordSession(session);
        var sessions = self.Scene.GetComponent<PlayerManagerComponent>().Sessions;
        sessions.Add(session.PeerId, session);
        if (self.PreviousRoomPeerId != 0)
        {
            sessions.Add(self.PreviousRoomPeerId, session);
        }
    }

    public static void Unbind(this PlayerDataFlagComponent self)
    {
        var session = self.GetHost<Session>();
        var sessions = self.Scene.GetComponent<PlayerManagerComponent>().Sessions;
        // 旧连接延迟销毁时，原地址可能已经转交给新连接。
        if (sessions.TryGetValue(session.PeerId, out var current) && current.Value == session)
        {
            sessions.Remove(session.PeerId);
        }

        self.ClearRoom();
        self.playerData = default;
    }

    public static void SetRoom(this PlayerDataFlagComponent self, int roomId)
    {
        self.CurrentRoomId = roomId;
    }

    public static void ClearRoom(this PlayerDataFlagComponent self)
    {
        if (self.PreviousRoomPeerId != 0)
        {
            self.Scene.GetComponent<PlayerManagerComponent>().Sessions.Remove(self.PreviousRoomPeerId);
            self.PreviousRoomPeerId = 0;
        }

        self.CurrentRoomId = 0;
    }

    public static bool HasRoom(this PlayerDataFlagComponent self)
        => self.CurrentRoomId > 0;
}
