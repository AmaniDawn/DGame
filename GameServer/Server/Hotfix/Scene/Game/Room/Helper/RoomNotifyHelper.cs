using System.Collections.Generic;
using System.Linq;
using Fantasy;

namespace Hotfix;

public static class RoomNotifyHelper
{
    /// <summary>
    /// 通知 Gate 向房间内所有玩家同步房间信息。
    /// 内网消息只能发给目标 Scene 上的实体，所以这里发给 Gate Scene，由它再转发给各个客户端会话。
    /// </summary>
    private static void NotifyGate(Scene scene, RoomComponent roomComponent, List<InnerRoomPlayerInfo> playerInfos, int playerCount, long captainRoleId)
    {
        var sessionPeerIds = roomComponent.GetOrderedPlayers()
            .Where(static player => player.SessionPeerId != 0)
            .Select(static player => player.SessionPeerId)
            .Distinct()
            .ToList();
        if (sessionPeerIds.Count <= 0)
        {
            return;
        }

        var gates = Config.Server.GetSceneBySceneType("Gate");
        foreach (var gate in gates)
        {
            var message = G2Gate_RoomPlayerInfoChangedMessage.Create();
            message.SessionPeerIds.AddRange(sessionPeerIds);
            message.RoomId = roomComponent.RoomId;
            message.RoomSeq = roomComponent.RoomSeq;
            message.PlayerCount = playerCount;
            message.PlayerInfos.AddRange(playerInfos);
            message.CaptainRoleId = captainRoleId;
            scene.Send(gate.PeerId, message);
        }
    }

    public static void BroadcastRoomPlayerInfos(this Scene scene, RoomComponent roomComponent)
    {
        var players = roomComponent.GetOrderedPlayers();
        if (players.Count <= 0)
        {
            return;
        }

        var roomPlayerInfos = players.Select(static player => player.ToInnerRoomPlayerInfo()).ToList();
        NotifyGate(scene, roomComponent, roomPlayerInfos, roomComponent.GetPlayerCount(), roomComponent.CaptainRoleId);
    }

    public static void BroadcastRoomDismissed(this Scene scene, RoomComponent roomComponent)
    {
        NotifyGate(scene, roomComponent, new List<InnerRoomPlayerInfo>(), 0, 0);
    }
}
