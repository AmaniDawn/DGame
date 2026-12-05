---
name: fantasy-add-message
description: 在 DGame 中新增或修改 Fantasy 外网、内网协议：双端导出、Gate 或 Game 处理器、Unity 的 GameClient 请求与推送订阅，以及协议验证。
---

# 在 DGame 新增协议消息

先确定发送方和接收方。以下示例展示同一条建房链路中 Unity 客户端、Gate 与 Game Scene 的职责；无需为已有协议重复添加处理器。

| 通信方向 | 协议与接收方 | 发送入口 |
| --- | --- | --- |
| Unity → Gate / Authentication，有回包 | Outer：`IRequest,响应名` 和 `IResponse`；服务端 `MessageRPC<,>` | Unity：`GameClient.Instance.Call(request)` |
| Unity → Gate，无回包 | Outer：`IMessage`；服务端 `Message<T>` | Unity：`GameClient.Instance.Send(message)` |
| Gate → Unity 推送 | Outer：`IMessage`；在 `XxxNetMgr.OnInit` 中调用 `RegisterMsgHandler<T>` | Gate：`session.Send(notify)` |
| Scene → Scene | Inner：`IPeerRequest,响应名` / `IPeerResponse` 或 `IPeerMessage`；服务端 `PeerRPC<,,>` 或 `Peer<,>` | 服务端：`scene.PeerMessenger.Call/Send` |

## 1. 定义协议并导出两端

DGame 将 Unity ↔ Gate 的协议放在 `Outer/`，Gate ↔ Game 的协议放在 `Inner/`。下面是创建房间的外网协议示例：

```proto
option (NetworkProtocol) = "Gate";

message C2G_CreateRoomRequest // IRequest,G2C_CreateRoomResponse
{
    int PlayerCount = 1;
}

message G2C_CreateRoomResponse // IResponse
{
    CSRoomInfo RoomInfo = 1;
    int PlayerCount = 2;
    repeated CSRoomPlayerInfo PlayerInfos = 3;
}

message G2C_RoomPlayerInfoChangedNotify // IMessage
{
    CSRoomInfo RoomInfo = 1;
    int PlayerCount = 2;
    repeated CSRoomPlayerInfo PlayerInfos = 3;
}
```

`ErrorCode` 由导出器生成。文件头的 `option (NetworkProtocol)` 要包含实际处理协议的 Scene，如 `"Gate"`。推送沿用发送方前缀，如 `G2C_`、`S2C_`。Inner 不引用 Outer 数据类型；需要时定义对应的内部数据结构。

从仓库根目录执行（会更新两端生成物和协议缓存）：

```powershell
Set-Location GameServer/Tools/ProtocolExport/ProtocolExport
dotnet run
```

工具的 `Properties/launchSettings.json` 已配置服务端 `GameServer/Server/Entity/Generate/NetworkProtocol` 和 Unity `GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol`。核对双端生成差异及 `Outer.Cache` / `Inner.Cache`；不要手改生成的 C#。已有协议改变接口类型时先评估 OpCode 兼容性，不要直接重建整份缓存。

## 2. Unity 客户端：发送 RPC

这个示例把建房结果变成可长期保存的值：成功返回房间 ID，连接无效或业务失败返回 null。参数 `capacity` 是申请的容量，回包中的 `PlayerCount` 是当时房间内的实际人数。

```csharp
// XxxNetMgr 中的方法，位于 namespace GameLogic；使用 Fantasy 和 Fantasy.Tasks。
public async FTask<int?> CreateRoomAsync(int capacity)
{
    var request = C2G_CreateRoomRequest.Create();
    request.PlayerCount = capacity;

    using var response = await GameClient.Instance.Call(request);
    if (response is not G2C_CreateRoomResponse room || room.ErrorCode != 0)
        return null;

    return room.RoomInfo?.RoomId;
}
```

单向消息同样用 `Create()` 填字段，但调用 `GameClient.Instance.Send(message)`。不要把请求、响应或推送对象本身留给稍后打开的界面。

## 3. 服务端：Gate 调用 Game

Outer 建房请求由 `[Message("Gate")]` 的 `MessageRPC<C2G_CreateRoomRequest, G2C_CreateRoomResponse>` 处理。Gate 从已登录会话中校验玩家，选定同世界的 Game，组装可信的内网请求（如 `RoleId`、`SessionPeerId`、`PlayerCount`）。下面示范转发步骤，参数分别是服务端会话、目标 Game 的 PeerId、已校验的 Inner 请求、当前 Outer 响应：

```csharp
// 服务端示例；使用 System、Fantasy、Fantasy.Network、Fantasy.Tasks。
static async FTask ForwardCreateRoom(Session session, UInt128 gamePeerId,
    G2Game_CreateRoomRequest inner, G2C_CreateRoomResponse outer)
{
    var result = await session.Scene.PeerMessenger.Call(gamePeerId, inner);
    if (result.ErrorCode != 0)
    {
        outer.ErrorCode = result.ErrorCode;
        return;
    }
    if (result is not G2Game_CreateRoomResponse room)
    {
        outer.ErrorCode = ErrorCode.ROOM_CREATE_FAILED;
        return;
    }

    outer.RoomInfo = CSRoomInfo.Create();
    outer.RoomInfo.RoomId = room.RoomId;
    outer.RoomInfo.RoomSeq = room.RoomSeq;
    outer.RoomInfo.CaptainRoleId = (ulong)room.CaptainRoleId;
    outer.PlayerCount = room.PlayerCount;
    foreach (var member in room.PlayerInfos)
    {
        var copy = CSRoomPlayerInfo.Create();
        copy.RoleId = (ulong)member.RoleId;
        copy.RoleName = member.RoleName;
        copy.Level = member.Level;
        copy.FightValue = member.FightValue;
        outer.PlayerInfos.Add(copy);
    }
}
```

Game 侧的接收类型是 `PeerRPC<Scene, G2Game_CreateRoomRequest, G2Game_CreateRoomResponse>`，标注 `[Message("Game")]`。处理器创建房间、加入房主，再填 Inner 响应；`Run` 结束后框架回复。需要向 Unity 区分超时和对端断开时，在服务端映射为项目业务错误码；断线不代表建房未执行，不要直接重发。

## 4. Gate 发送推送，Unity 接收

**Gate** 逐个向仍在线的目标会话发送。以下简例发布房间 ID 和成员 ID；若客户端需要显示名字、等级等字段，发送时同样填入。每个会话用一条新消息。

```csharp
static void NotifyRoom(Session target, int roomId, IReadOnlyList<ulong> memberIds)
{
    var notice = G2C_RoomPlayerInfoChangedNotify.Create();
    notice.RoomInfo = CSRoomInfo.Create();
    notice.RoomInfo.RoomId = roomId;
    notice.PlayerCount = memberIds.Count;
    foreach (var id in memberIds)
    {
        var member = CSRoomPlayerInfo.Create();
        member.RoleId = id;
        notice.PlayerInfos.Add(member);
    }
    target.Send(notice);
}
```

**Unity** 在网络模块 `XxxNetMgr.OnInit` 中注册一次，切服或重连无需重挂。回调只把人数写入数据模块 `XxxDataMgr`，回调返回后仍能读取这个值：

```csharp
using Fantasy;

namespace GameLogic
{
    public sealed class RoomCountNetMgr : DataCenterModule<RoomCountNetMgr>
    {
        public override void OnInit()
        {
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(
                notice => RoomCountDataMgr.Instance.SetPlayerCount(notice.PlayerCount));
        }
    }

    public sealed class RoomCountDataMgr : DataCenterModule<RoomCountDataMgr>
    {
        public int PlayerCount { get; private set; }
        public void SetPlayerCount(int count) => PlayerCount = count;
    }
}
```

需要同时保存房间和玩家列表时，见 [Unity 技能内的完整快照示例](../fantasy-unity/SKILL.md)。

## 5. 验证

从仓库根目录用 `dotnet build GameServer/Server/Server.sln --nologo` 编译服务端，并在当前 DGame Editor 编译客户端。RPC 检查成功、空响应/错误的处理及响应释放；推送检查首次连接与重连均只通知一次。说明已导出、已运行的检查和未联调的部分。
