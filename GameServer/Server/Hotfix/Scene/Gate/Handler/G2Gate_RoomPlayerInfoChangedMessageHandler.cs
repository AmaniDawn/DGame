using System.Linq;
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
        var sessions = entity.GetComponent<PlayerManagerComponent>().GetSessions(message.SessionPeerIds).ToList();
        if (sessions.Count == 0)
        {
            return;
        }

        var notify = G2C_RoomPlayerInfoChangedNotify.Create();
        notify.PlayerCount = message.PlayerCount;
        if (message.PlayerCount == 0)
        {
            // 房主解散房间后，其他成员也可以再次建房。
            foreach (var session in sessions)
            {
                var flag = session.GetComponent<PlayerDataFlagComponent>();
                if (flag?.CurrentRoomId == message.RoomId)
                {
                    flag.ClearRoom();
                }
            }
        }
        else
        {
            var roomInfo = CSRoomInfo.Create();
            roomInfo.RoomId = message.RoomId;
            roomInfo.RoomSeq = message.RoomSeq;
            roomInfo.CaptainRoleId = (ulong)message.CaptainRoleId;
            notify.RoomInfo = roomInfo;
        }

        notify.PlayerInfos.AddRange(message.PlayerInfos.ToCSRoomPlayerInfos());
        Session.Broadcast(sessions, notify);
        await FTask.CompletedTask;
    }
}
