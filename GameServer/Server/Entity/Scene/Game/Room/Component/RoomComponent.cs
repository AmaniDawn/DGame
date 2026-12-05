using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// 房间实体，挂在 GameScene 下。
/// </summary>
public sealed class RoomComponent : Entity
{
    public int RoomId;

    public int RoomSeq;

    public long CaptainRoleId;

    public int MaxPlayerCount;

    public long CreateTime;

    public bool IsBattleStarted;

    public bool IsBattleEntered;

    public readonly Dictionary<long, RoomPlayerInfo> PlayerInfos = new Dictionary<long, RoomPlayerInfo>();
}
