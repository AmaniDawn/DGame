using System;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Hotfix;

[Message("Game")]
public sealed class G2Game_LeaveRoomRequestHandler : PeerRPC<Scene, G2Game_LeaveRoomRequest, G2Game_LeaveRoomResponse>
{
    protected override async FTask Run(Scene entity, G2Game_LeaveRoomRequest request, G2Game_LeaveRoomResponse response, Action reply)
    {
        if (!RoomIdHelper.IsValid(request.RoomId) || request.RoleId <= 0)
        {
            response.ErrorCode = ErrorCode.SUCCESS;
            return;
        }

        if (!entity.TryGetRoom(request.RoomId, out var roomComponent))
        {
            response.ErrorCode = ErrorCode.SUCCESS;
            return;
        }

        if (roomComponent.CaptainRoleId == request.RoleId)
        {
            entity.BroadcastRoomDismissed(roomComponent);
            entity.RemoveRoom(request.RoomId);
            response.ErrorCode = ErrorCode.SUCCESS;
            await FTask.CompletedTask;
            return;
        }

        roomComponent.RemovePlayer(request.RoleId);
        if (roomComponent.GetPlayerCount() <= 0)
        {
            entity.RemoveRoom(request.RoomId);
        }
        else
        {
            entity.BroadcastRoomPlayerInfos(roomComponent);
        }

        response.ErrorCode = ErrorCode.SUCCESS;
        await FTask.CompletedTask;
    }
}
