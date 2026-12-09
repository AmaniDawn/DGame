# Fantasy-Next 服务端与双端协议

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [3-9 · 帧同步战斗与确定性物理 →](3-9-帧同步战斗与确定性物理.md)

Unity 打开登录页时还没有连接服务器。点登录才建立到 Authentication 的第一条 KCP 连接；选定区服后，客户端拿上一跳签发的凭据连 Gate。创建房间时，客户端仍只认识 Gate，真正的房间实体在 Game Scene。沿这三跳排查，比只看一条“连接成功”日志有效。

<a id="server"></a>

## 启服：三个项目，三个初始化器

| 项目 / 源码 | 编译时装入什么 | 启动时核对什么 |
| --- | --- | --- |
| [Entity](../GameServer/Server/Entity/Entity.csproj) | `Fantasy-Next.Server`、实体组件、Luban 类型及协议生成物 | 协议能否按 opcode 还原为正确类型。 |
| [Hotfix](../GameServer/Server/Hotfix/Hotfix.csproj) | 引用 Entity，按 Scene 放系统、处理器和业务辅助类 | `[Message("Gate")]` 或 `[Message("Game")]` 与实际部署一致。 |
| [Main](../GameServer/Server/Main/Program.cs) | 引用 Hotfix；承载入口与运行配置 | 按 Entity、Hotfix、Main 顺序显式 `new ..._AssemblyInitializer().Initialize()` 并 await，最后 `Fantasy.Host.Run(args)`。 |

三个项目的目标都是 `net10.0`。服务端调用的是**编译期生成的初始化器**，没有运行时反射扫描程序集的步骤。Unity 有不同的装载约束：[GameClient](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataCenter/GameClient.cs) 在已加载的热更程序集中查找初始化器；Editor 模拟模式还可以从当前域补齐。两端不应照抄对方的入口。

从仓库根目录执行；本地 MongoDB 必须可用，账号库与角色库的索引迁移需要建索引权限：

```powershell
dotnet build GameServer/Server/Server.sln --nologo
Push-Location GameServer/Server/Main
dotnet bin/Debug/net10.0/Main.dll -m Develop
Pop-Location
```

`dotnet build` 只能证明代码和引用可编译。启动后看各进程的 `Startup Complete`，再用客户端实际注册、登录、选服和建房；退出本地服务用 Ctrl+C。认证失败时不要在 Console、截图或工单中记录密码、Token 或连接串。

## 部署地图：Scene 是业务边界，World 决定默认数据库

以 [Fantasy.jsonc](../GameServer/Server/Main/Fantasy.jsonc) 为准。以下是本地配置的实例范围；不是要求移动端逐个连接这些端口。

| Scene 类型 | 所在 World | 在这条链路负责什么 |
| --- | --- | --- |
| Operations · 1000 | AuthWorld | 运维初始化；[DbMigration_V1](../GameServer/Server/Hotfix/Scene/Operations/Database/DbMigration/DbMigration_V1.cs) 为 Account.Username 建唯一索引。 |
| Authentication · 1001–1004 | AuthWorld | KCP 20001–20004；校验账号，返回 JWT、区服及最近角色摘要。 |
| Address · 1050 | GameWorld | 地址服务；V1 在这个 Scene 分支为 PlayerData.RoleName 建唯一索引。 |
| Gate · 1051–1058 | GameWorld | KCP 20051–20058；验证选服登录，维护玩家会话，转发房间命令。 |
| Game · 1101–1104 | GameWorld | 内网房间与战斗加载屏障。房间是 Scene 持有的实体，不分配一个新 Scene。 |

第三个 World 是 **LogWorld**。配置定义了 `fantasy_auth / fantasy_game / fantasy_log` 三个 MongoDB 库，但没有给 LogWorld 分配上述五类 Scene 中的独立实例。配置了日志库不等于每条框架日志已经写进它。V1 也没有第三个建索引分支。

<a id="login"></a>

## 从账号密码到房间 ID

```mermaid
sequenceDiagram
    actor P as 玩家
    participant U as MainLoginUI 与 LoginNetMgr
    participant A as Authentication
    participant G as Gate
    participant R as Game
    P->>U: 提交账号
    U->>A: KCP 连接并调用 C2A_LoginRequest
    A-->>U: Token 与区服列表
    P->>U: SelectServerUI 选择区服
    U->>G: 连接选中端点并调用 C2G_LoginRequest
    G-->>U: 玩家数据
    U-->>P: 进入 GameMainUI
    U->>G: C2G_CreateRoomRequest
    G->>R: G2Game_CreateRoomRequest
    R-->>G: 房间号与成员快照
    G-->>U: G2C_CreateRoomResponse
```

[LoginNetMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/LoginNetMgr.cs) 从配置取认证地址，从已选服务器取 Gate 地址；Gate 成功后把玩家数据交给 DataCenter，再派发登录事件。[建房处理器](../GameServer/Server/Hotfix/Scene/Gate/Handler/C2G_CreateRoomRequestHandler.cs) 检查会话玩家和当前房间，从可信玩家状态组装内网请求；客户端没有决定自己身份或目标 Game 的权力。

## 协议先定边界，再一次导出

```mermaid
flowchart LR
    O["Outer 协议：客户端可见"] --> P["ProtocolExport"]
    I["Inner 协议：服务器间"] --> P
    C["保留两份 opcode Cache"] --> P
    P --> E["Entity：Outer 与 Inner"]
    P --> U["GameProto：仅 Outer"]
    E --> H["Hotfix：MessageRPC 或 PeerRPC"]
    U --> N["GameLogic：订阅、Call、快照"]
```

- [Outer](../GameServer/Tools/ProtocolExport/NetworkProtocol/Outer) 使用 ProtoBuf。文件头 `option (NetworkProtocol)` 声明目标 Scene；`// IRequest,响应名` 与 `// IResponse` 成对，`// IMessage` 是单向消息。已有字段保留编号，切勿复用删除字段的编号。
- [Inner](../GameServer/Tools/ProtocolExport/NetworkProtocol/Inner) 使用 MemoryPack。例：`GateToGame.proto` 的范围是 `"Gate,Game"`，建房使用 `IPeerRequest / IPeerResponse`。导出工具支持 Inner 嵌入 Outer 消息并自动注册序列化格式化器；本仓库现有房间协议仍在边界显式复制成员，保持内外网结构解耦。
- Windows 桌面入口是单文件程序 [Fantasy-Next.ProtocolEditor.exe](../GameServer/Tools/ProtocolEditor/Fantasy-Next.ProtocolEditor.exe)，与命令行导出共用协议工具逻辑，双击启动会自动打开本仓库协议工作区。以 [launchSettings.json](../GameServer/Tools/ProtocolExport/ProtocolExport/Properties/launchSettings.json) 同一份源同时产生 `s:cs` 与 `c:cs` 输出；保留 `Outer.Cache`、`Inner.Cache` 维护稳定的协议号。

需要**实际更新两端生成物**时，在下列目录运行。仅阅读手册或检查连接无需导出：

```powershell
Push-Location GameServer/Tools/ProtocolExport/ProtocolExport
dotnet run --launch-profile ProtocolExport
Pop-Location
```

检查 [Entity 输出](../GameServer/Server/Entity/Generate/NetworkProtocol) 与 [GameProto 输出](../GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol) 来自同一批输入；不要手补单侧生成类。导出后分别编译服务端与当前 Unity 工程，最后跑一次真实的请求和响应。

## 在哪个线程运行，错误由谁解释

Scene 内业务在所属调度上下文中串行执行。`await` 让出执行权：同一用户名的第二个注册请求可以在第一次查库期间进入。项目的 [AccountManagerComponentSystem](../GameServer/Server/Hotfix/Scene/Authentication/System/AccountManagerComponentSystem.cs) 使用 `scene.CoroutineLockScheduler.Wait`，按账号键在临界区重新检查状态；跨进程还要依靠数据库唯一索引。不要把数据库 I/O 塞进 `lock`，也不要从线程池直接改 Scene 实体。

[Game 侧建房](../GameServer/Server/Hotfix/Scene/Game/Room/Handler/G2Game_CreateRoomRequestHandler.cs) 接收的是 `PeerRPC<Scene,...>`；Gate 面对客户端的是 `MessageRPC<请求,响应>`，其 `Run` 接收 `Session`。处理器写回框架提供的 response 并结束 `FTask`。判断业务结果时先区分无响应、非预期响应类型、非零错误码和成功。超时并不能说明 Game 没创建房间，先核对会话与房间状态再决定是否重试。

排查失败时先确定错误出现在哪一跳：

| 观察到的结果 | 能得出的结论 |
| --- | --- |
| 外网返回 `ROOM_PLAYER_COUNT_INVALID` 或 `ROOM_ALREADY_JOINED` | Gate 在发内网请求前拒绝了参数或会话状态。类型正确且错误码非零，不要更新成功快照。 |
| 内网返回 `ErrNotFoundPeer`，或处理器异常返回 `ErrRpcFail` | 区分目标实体查找失败与处理器异常；上游应保留可解释的错误码。它们不等同于玩家输入错误。 |
| `PeerMessenger.Call` 超时或对端断开 | 可能以异常结束，而不是返回一个非零业务码。恢复房间状态后再考虑重试；[内网调用边界](../.agents/skills/fantasy/references/inner-messaging.md)列出异常与回包的区别。 |

下面是**服务端独立示例**：调用者需要先选定 Game 并校验玩家，再传入内网请求。保留实际返回的业务码，类型不符时才映射为建房失败。

```csharp
using System;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;

public static class RoomPeerExample
{
    public static async FTask<uint> Forward(Session session, UInt128 gamePeerId,
        G2Game_CreateRoomRequest request)
    {
        var result = await session.Scene.PeerMessenger.Call(gamePeerId, request);
        if (result is G2Game_CreateRoomResponse room) return room.ErrorCode;
        return result != null && result.ErrorCode != 0
            ? result.ErrorCode : ErrorCode.ROOM_CREATE_FAILED;
    }
}
```

## Unity：NetMgr 只持有消息到回调结束，DataMgr 持有业务值

下面两个类型放在同一个**客户端独立示例**中。推送和建房回包进入同一个快照更新点。示例教学用；项目已有 [RoomNetMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/RoomNetMgr.cs)，实际接入应扩展已有订阅，避免重复通知。

```csharp
// GameLogic/NetworkMgr/
public sealed class RosterNetMgr : DataCenterModule<RosterNetMgr>
{
    public override void OnInit()
    {
        GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(OnRosterNotify);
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
        if (msg is not G2C_CreateRoomResponse room)
        {
            return;
        }

        if (room.ErrorCode != 0)
        {
            GameModule.UIModule.ShowTipsUI(room.ErrorCode);
            return;
        }

        RosterDataMgr.Instance.Copy(room.RoomInfo, room.PlayerInfos);
        GameEvent.Get<IRoomLogicEvent>().OnRoomDataChange();
    }

    private void OnRosterNotify(G2C_RoomPlayerInfoChangedNotify notice)
    {
        RosterDataMgr.Instance.Copy(notice.RoomInfo, notice.PlayerInfos);
        GameEvent.Get<IRoomLogicEvent>().OnRoomDataChange();
    }
}

// GameLogic/DataMgr/：只拷贝需要保留的字段，OnRoleLogout 时清空
public sealed class RosterDataMgr : DataCenterModule<RosterDataMgr>
{
    public int RoomId { get; private set; }

    public void Copy(CSRoomInfo room, List<CSRoomPlayerInfo> members)
    {
        // 拷贝业务字段，不直接保存 room / members 引用
    }

    public override void OnRoleLogout()
    {
        Copy(null, null);
    }
}
```

`using var response` 同时覆盖成功、异常和提前返回。不要把 `room`、`PlayerInfos` 或其中的协议对象保存到窗口里；下一次复用对象池后，看到的成员可能已经属于别的消息。网络模块的订阅跨 Session，换 Gate 后无需重挂。

| 容易从 Fantasy2.0 带进来的写法 | Fantasy-Next 分支的检查位置与做法 |
| --- | --- |
| 复制旧启动入口，依赖扫描 DLL 注册类型 | 打开 Main/Program.cs，逐一初始化三个生成类，再启动 Host。 |
| 用旧地址路由 API 或子场景描述房间 | 以 `Scene.PeerMessenger.Call` 路由到 Game 的 PeerId；从目标 Scene 取房间组件。 |
| Unity 为每条推送写一个转发 Handler | 在已激活模块的 `OnInit` 中调用 `RegisterMsgHandler<T>` 注册一次，切服/重连自动重绑，与原生 `Message<T>` 处理器可共存。 |
| 连接成功就显示登录成功，或看到 Req 就用 Call | 等对应 RPC 类型与错误码；单向 `IMessage` 用 `Send`。 |
| 修改生成代码、清空 Cache 再试 | 回到协议源和导出配置，看两端 opcode、Scene 名称与初始化器，再复现。 |

---

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [3-9 · 帧同步战斗与确定性物理 →](3-9-帧同步战斗与确定性物理.md)

