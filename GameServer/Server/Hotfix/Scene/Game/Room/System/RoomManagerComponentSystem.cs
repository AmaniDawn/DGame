using Fantasy;
using Fantasy.Entitas;
using Fantasy.Helper;
using Fantasy.Tasks;
using System.Diagnostics.CodeAnalysis;

namespace Hotfix;

/// <summary>
/// RoomManagerComponent 销毁时负责清理托管的房间实体。
/// </summary>
public sealed class RoomManagerComponentDestroySystem : DestroySystem<RoomManagerComponent>
{
    protected override void Destroy(RoomManagerComponent self)
    {
        foreach (var room in self.Rooms.Values)
        {
            // EntityReference 取值时核对 PeerId，房间已销毁时得到 null。
            var entity = room.Value;
            entity?.Dispose();
        }

        self.Rooms.Clear();
        self.NextRoomId = 1;
    }
}

public static class RoomManagerComponentSystem
{
    /// <summary>
    /// 创建一个自动分配房间 ID 的房间。
    /// </summary>
    /// <param name="self">房间管理组件。</param>
    /// <param name="playerCount">房间初始玩家数量。</param>
    /// <returns>新创建的房间实体。</returns>
    public static FTask<RoomComponent> CreateRoom(this RoomManagerComponent self, int playerCount)
    {
        if (playerCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playerCount), playerCount, "playerCount must be greater than zero.");
        }

        var roomSeq = self.NextRoomId;
        var sceneConfigId = self.Scene.SceneConfigId;
        var roomId = RoomIdHelper.CreateRoomId(sceneConfigId, roomSeq);
        while (self.Rooms.ContainsKey(roomId))
        {
            roomSeq++;
            roomId = RoomIdHelper.CreateRoomId(sceneConfigId, roomSeq);
        }

        self.NextRoomId = roomSeq + 1;
        return FTask<RoomComponent>.FromResult(self.CreateRoom(roomId, playerCount));
    }

    /// <summary>
    /// 获取指定房间。
    /// </summary>
    /// <param name="self">房间管理组件。</param>
    /// <param name="roomId">业务房间 ID。</param>
    /// <returns>存在则返回房间实体，否则返回 null。</returns>
    public static RoomComponent? Get(this RoomManagerComponent self, int roomId)
        // EntityReference 取值时核对 PeerId，房间已销毁时得到 null。
        => self.Rooms.TryGetValue(roomId, out var room) ? room.Value : null;

    /// <summary>
    /// 尝试获取指定房间。
    /// </summary>
    /// <param name="self">房间管理组件。</param>
    /// <param name="roomId">业务房间 ID。</param>
    /// <param name="room">输出的房间实体。</param>
    /// <returns>查找到房间时返回 true。</returns>
    public static bool TryGet(this RoomManagerComponent self, int roomId, [NotNullWhen(true)] out RoomComponent? room)
    {
        room = self.Get(roomId);
        return room != null;
    }

    /// <summary>
    /// 创建一个房间，并在其上挂载帧同步组件。
    /// </summary>
    /// <param name="self">房间管理组件。</param>
    /// <param name="roomId">业务房间 ID。</param>
    /// <param name="playerCount">房间初始玩家数量。</param>
    /// <returns>已存在则返回已有房间，否则返回新创建的房间实体。</returns>
    /// <exception cref="ArgumentOutOfRangeException">roomId 或 playerCount 非法时抛出。</exception>
    public static RoomComponent CreateRoom(this RoomManagerComponent self, int roomId, int playerCount)
    {
        if (roomId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "roomId must be greater than zero.");
        }

        if (playerCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(playerCount), playerCount, "playerCount must be greater than zero.");
        }

        if (self.TryGet(roomId, out var room))
        {
            return room;
        }

        // 同一个 Scene 的逻辑都在一条线程上执行，这里不需要再加锁。
        room = Entity.Create<RoomComponent>(self.Scene);
        room.RoomId = roomId;
        room.RoomSeq = RoomIdHelper.GetRoomSeq(roomId);
        room.MaxPlayerCount = playerCount;
        room.CreateTime = TimeHelper.Now;

        var frameSyncComponent = room.AddComponent<FrameSyncComponent>();
        frameSyncComponent.FrameID = 0;
        frameSyncComponent.PlayerCount = 0;

        self.Rooms.Add(roomId, room);
        var roomSeq = RoomIdHelper.GetRoomSeq(roomId);
        if (self.NextRoomId <= roomSeq)
        {
            self.NextRoomId = roomSeq + 1;
        }

        return room;
    }

    /// <summary>
    /// 从管理器中移除指定房间。
    /// </summary>
    /// <param name="self">房间管理组件。</param>
    /// <param name="roomId">业务房间 ID。</param>
    /// <param name="dispose">是否同时销毁房间实体。</param>
    /// <returns>删除成功时返回 true。</returns>
    public static bool Remove(this RoomManagerComponent self, int roomId, bool dispose = true)
    {
        if (!self.Rooms.Remove(roomId, out var room))
        {
            return false;
        }

        if (dispose)
        {
            var entity = room.Value;
            entity?.Dispose();
        }

        return true;
    }
}
