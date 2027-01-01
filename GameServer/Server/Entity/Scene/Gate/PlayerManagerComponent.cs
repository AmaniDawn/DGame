using Fantasy.Entitas;
using Fantasy.Network;

namespace Fantasy;

public class PlayerManagerComponent : Entity
{
    /// <summary>
    /// 玩家数据缓存字典 (AccountID, ServerID) => PlayerData
    /// </summary>
    public readonly Dictionary<(long AccountID, int ServerID), PlayerData> PlayerDataDict = new Dictionary<(long AccountID, int ServerID), PlayerData>();

    // Game 按入房时的 Session PeerId 推送，连接只在所属 Gate 上解析。
    public readonly Dictionary<UInt128, EntityReference<Session>> Sessions = new();
}
