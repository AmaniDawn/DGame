---
name: fantasy-unity
description: DGame Unity 客户端的 Fantasy-Next 接入、KCP 登录和重连、GameClient 收发与推送订阅、RPC 响应回收、热更程序集注册及收包排查。
---

# DGame Unity 客户端

UI 通过网络模块 `XxxNetMgr`（位于 `Assets/Scripts/HotFix/GameLogic/NetworkMgr/`）发起请求，经 `GameEvent` 接收通知并从数据模块 `XxxDataMgr`（位于 `Assets/Scripts/HotFix/GameLogic/DataMgr/`）读取状态。`XxxNetMgr` 通过 `GameClient.Instance` 收发协议，把需要保留的数据写入 `XxxDataMgr` 后通过事件中心分发；不通过请求方法的异步返回值直接返回消息或业务结果。独立 .NET 工具的 `Session` 示例见[独立客户端](../fantasy/references/startup-dotnet-client.md)。

## 启动与连接

- 框架源码在 `GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity`，已接入，无需安装 OpenUPM 包。当前没有接入 Fantasy 的可选 Unity 实体包。
- `GameProto` 和 `GameLogic` 的 `csc.rsp` 各含 `-define:FANTASY`。热更 DLL 加载后，`GameClient.InitAsync` 按生成器命名规则逐个查找并执行热更程序集中的 `*_AssemblyInitializer`，跳过 Fantasy 框架自身及无初始化器的程序集，最后启动客户端。Editor 列表为空时按 `UpdateSettings.HotUpdateAssemblies` 从当前域查找。新增需要注册的热更程序集只需纳入热更配置并启用生成器；本工程不依赖 `FantasySettings.asset`，无需再维护注册名称列表。
- `GameStart` 在显示登录界面前调用 `DataCenterSys.Instance.Active()`，各网络模块在自己的 `OnInit` 中订阅推送。
- 连接、断开和重连由 `GameClient` 在 Unity 主线程处理。登录先用 `ConnectAsync(address, port)` 连 Authentication，认证成功后再用选服地址、端口连 Gate；两者都是 KCP。业务不用自行创建 Session 或重挂心跳。WebGL 需要 WebSocket；当前 KCP 配置不会自动切换。
- KCP 和 TCP 支持每帧多次读取 Socket。`Session.Connect` 的 `maxReceivePerFrame` 限制读取次数，默认 0 表示不限。当前 `GameClient` 沿用默认值。排查房间推送缺失时，同时核对 [Gate 的会话登记](../fantasy/references/session.md) 与客户端订阅。

## 业务范例：请求/响应、推送与事件分发

RPC 必须拆成无返回值的 `FTask XxxRequest` 与 `void OnXxxResponse`，写入 `XxxDataMgr` 后经 `GameEvent` 通知 UI，不通过 `FTask<T>` 直接返回消息。接入已有玩法时复用对应模块。

```csharp
// GameLogic/IEvent/
[EventInterface(EEventGroup.GroupUI)]
public interface IRoomRosterEvent
{
    void OnRoomRosterUpdated();
}

// GameLogic/NetworkMgr/
public sealed class RoomRosterNetMgr : DataCenterModule<RoomRosterNetMgr>
{
    public override void OnInit()
    {
        GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(OnRoomRosterNotify);
    }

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

    private void OnRoomRosterNotify(G2C_RoomPlayerInfoChangedNotify notice)
    {
        RoomRosterDataMgr.Instance.SaveSnapshot(notice.RoomInfo, notice.PlayerInfos);
        GameEvent.Get<IRoomRosterEvent>().OnRoomRosterUpdated();
    }
}

// GameLogic/DataMgr/：只拷贝业务字段，不保存池化消息及其集合
public sealed class RoomRosterDataMgr : DataCenterModule<RoomRosterDataMgr>
{
    public int RoomId { get; private set; }

    public void SaveSnapshot(CSRoomInfo room, List<CSRoomPlayerInfo> players)
    {
        // 拷贝所需字段，不直接保存 room / players 引用
    }
}

// UI：发起请求用 .Coroutine()，刷新经 AddUIEvent 从 DataMgr 读取
// RoomRosterNetMgr.Instance.CreateRoomRequest(capacity).Coroutine();
// AddUIEvent(IRoomRosterEvent_Event.OnRoomRosterUpdated, RefreshView);
```

- **RPC 与错误码**：`Call` 可能返回 null，`using` 覆盖正常与提前返回；响应方法先做类型匹配，再统一判断 `if (res.ErrorCode != 0)` 并调用 `GameModule.UIModule.ShowTipsUI(res.ErrorCode); return;`——框架会通过 `TextConfigMgr` 自动按文本配置表显示提示，**不要在客户端硬编码 `ErrorCode == 1001` / `1002` 等具体错误码分支**（除非业务明确要求差异化流程）。
- **推送**：首次连接前用 `RegisterMsgHandler<T>` 注册一次（同回调重复注册自动去重；动态模块可配对调用 `UnregisterMsgHandler<T>`）。`GameClient` 按消息类型维护槽位，在切服和重连后自动通过 `session.On<T>` 重绑，业务侧无需重复注册。推送在主线程回调，回调结束后框架按 `AutoReturn` 回收。已知推送既无业务订阅也无原生 Handler 时会记警告并丢弃（不断线）；暂不实现的战斗推送在 `BattleNetMgr` 显式注册空回调以消除警告。
- **收发日志**：`GameClient` 直接订阅静态事件 `Session.MessageSending` / `Session.MessageReceived`（对所有 Session 生效），`Fantasy-Next.Unity` 目录保持纯上游源码无本地补丁。
- **单向发送**：用协议的 `Create()` 建立并填写消息，再调用 `GameClient.Instance.Send(message)`；例如 `C2S_SyncFrameDataReq` 是单向消息，虽以 `Req` 命名也不用 `Call`。

## 验证

1. 确认 Outer 代码导出到 `GameProto`，两端使用同一批协议，程序集已初始化，推送在首次连接前已注册。
2. 在本工程编译；如需跑自动化测试先通过 `test list` 确认是否存在可用用例（如 `DGame.Fantasy.PlayModeTests`），零用例时按 blocked 记录，且回环验证不能代替实际 KCP 服务端登录或 HybridCLR 真机验证。
3. 推送与原生 Handler 的收包日志应只触发一次；测试 RPC 时同时核对响应释放后快照仍然有效。
