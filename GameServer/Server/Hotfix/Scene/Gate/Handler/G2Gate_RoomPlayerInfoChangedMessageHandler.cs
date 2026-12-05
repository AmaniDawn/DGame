using System.Collections.Generic;
using Fantasy;
using Fantasy.Tasks;
using Fantasy.Network;

namespace Hotfix;

/// <summary>
/// Game 通知 Gate 同步房间信息。Gate 再转发给房间内各个玩家的客户端会话。
/// </summary>
[Message("Gate")]
public sealed class G2Gate_RoomPlayerInfoChangedMessageHandler : Peer<Scene, G2Gate_RoomPlayerInfoChangedMessage>
{
    protected override async FTask Run(Scene entity, G2Gate_RoomPlayerInfoChangedMessage message)
    {
        // 只通知仍连接在本 Gate 上的会话。
        var sessions = new List<Session>();
        foreach (var sessionPeerId in message.SessionPeerIds)
        {
            if (entity.TryGetEntity<Session>(sessionPeerId, out var session))
            {
                sessions.Add(session);
            }
        }

        foreach (var session in sessions)
        {
            var notify = G2C_RoomPlayerInfoChangedNotify.Create();
            notify.PlayerCount = message.PlayerCount;
            if (message.RoomId > 0)
            {
                var roomInfo = CSRoomInfo.Create();
                roomInfo.RoomId = message.RoomId;
                roomInfo.RoomSeq = message.RoomSeq;
                roomInfo.CaptainRoleId = (ulong)message.CaptainRoleId;
                notify.RoomInfo = roomInfo;
            }

            notify.PlayerInfos.AddRange(message.PlayerInfos.ToCSRoomPlayerInfos());
            session.Send(notify);
        }

        await FTask.CompletedTask;
    }
}
