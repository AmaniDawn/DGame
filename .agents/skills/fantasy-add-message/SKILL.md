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
| Gate → Unity 推送 | Outer：`IMessage`；在 `XxxNetMgr.OnInit` 中调用 `RegisterMsgHandler<T>` | 单发用 `session.Send(notify)`，群发用 `Session.Broadcast(sessions, notify)` |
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

`ErrorCode` 由导出器生成。给 Outer 响应新增字段时，避开 `Outer.Cache` 为它保留的 `errorCode` 编号。文件头的 `option (NetworkProtocol)` 要包含实际处理协议的 Scene，如 `"Gate"`。推送沿用发送方前缀，如 `G2C_`、`S2C_`。Inner 可嵌入 Outer 类型，导出器会自动处理序列化，见 [网络协议定义](../fantasy/references/protocol.md)；现有独立内部结构保持现状即可。

从仓库根目录执行（会更新两端生成物和协议缓存）：

```powershell
Set-Location GameServer/Tools/ProtocolExport/ProtocolExport
dotnet run
```

工具的 `Properties/launchSettings.json` 已配置服务端 `GameServer/Server/Entity/Generate/NetworkProtocol` 和 Unity `GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol`。核对双端生成差异及 `Outer.Cache` / `Inner.Cache`；不要手改生成的 C#。已有协议改变接口类型时先评估 OpCode 兼容性，不要直接重建整份缓存。

## 2. Unity 客户端：发送 RPC 与处理响应

请求方法写成无返回值的 `async FTask XxxRequest`，响应交给 `void OnXxxResponse` 处理，写入 `XxxDataMgr` 后通过 `GameEvent` 分发，不通过异步返回值返回消息：

```csharp
// GameLogic/NetworkMgr/ 中的 XxxNetMgr
public async FTask CreateRoomRequest(int capacity)
{
    var req = C2G_CreateRoomRequest.Create();
    req.PlayerCount = capacity;
    using var res = await GameClient.Instance.Call(req);
    OnCreateRoomResponse(res);
}

private void OnCreateRoomResponse(IResponse msg)
{
    if (msg is not G2C_CreateRoomResponse res)
    {
        return;
    }

    if (res.ErrorCode != 0)
    {
        GameModule.UIModule.ShowTipsUI(res.ErrorCode);
        return;
    }

    RoomRosterDataMgr.Instance.SaveSnapshot(res.RoomInfo, res.PlayerInfos);
    GameEvent.Get<IRoomRosterEvent>().OnRoomRosterUpdated();
}
```

非零 `ErrorCode` 统一通过 `GameModule.UIModule.ShowTipsUI(res.ErrorCode); return;` 由 `TextConfigMgr` 自动查文本配置表提示，不要在客户端硬编码 `ErrorCode == 1001` 等逐条分支。单向消息同样用 `Create()` 填字段后调 `GameClient.Instance.Send(message)`。不要把请求、响应或推送对象留给界面。

## 3. 服务端：Gate 调用 Game

Outer 建房请求由 `[Message("Gate")]` 的 `MessageRPC<C2G_CreateRoomRequest, G2C_CreateRoomResponse>` 处理。Gate 从已登录会话中校验玩家，选定同世界的 Game，组装可信的内网请求（如 `RoleId`、`SessionPeerId`、`PlayerCount`）。下面示范转发步骤，参数分别是服务端会话、目标 Game 的 PeerId、已校验的 Inner 请求、当前 Outer 响应：

```csharp
// 服务端示例；使用 System、Fantasy、Fantasy.Network、Fantasy.Tasks。
static async FTask ForwardCreateRoom(Session session, UInt128 gamePeerId,
    G2Game_CreateRoomRequest inner, G2C_CreateRoomResponse outer)
{
    using var result = await session.Scene.PeerMessenger.Call(gamePeerId, inner);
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

**Game** 用 `scene.PeerMessenger.Broadcast` 向 Gate 场景分发房间变更。**Gate** 用 `PlayerManagerComponent.GetSessions` 解析本地连接，再调用 `Session.Broadcast`。下面的简例只填房间 ID 和成员 ID。

```csharp
static void NotifyRoom(Scene gate, IEnumerable<UInt128> peerIds, int roomId, IReadOnlyList<ulong> memberIds)
{
    var sessions = gate.GetComponent<PlayerManagerComponent>().GetSessions(peerIds);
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
    Session.Broadcast(sessions, notice);
}
```

**Unity** 在 `XxxNetMgr.OnInit`（`Assets/Scripts/HotFix/GameLogic/NetworkMgr/`）注册一次推送，切服/重连自动重绑，未处理推送仅记警告不断线；回调写入 `XxxDataMgr`（`Assets/Scripts/HotFix/GameLogic/DataMgr/`）并经 `GameEvent` 通知：

```csharp
public override void OnInit()
{
    GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(OnRoomCountNotify);
}

private void OnRoomCountNotify(G2C_RoomPlayerInfoChangedNotify notice)
{
    RoomCountDataMgr.Instance.SetPlayerCount(notice.PlayerCount);
    GameEvent.Get<IRoomRosterEvent>().OnRoomRosterUpdated();
}
```

完整范例见 [DGame Unity 客户端](../fantasy-unity/SKILL.md)。

## 5. 验证

从仓库根目录用 `dotnet build GameServer/Server/Server.sln --nologo` 编译服务端，并在当前 DGame Editor 编译客户端。RPC 检查成功、空响应/错误的处理及响应释放；推送检查首次连接与重连均只通知一次。说明已导出、已运行的检查和未联调的部分。
