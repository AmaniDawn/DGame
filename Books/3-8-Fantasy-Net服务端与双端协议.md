# Fantasy2.0 服务端与双端协议

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [3-9 · 帧同步战斗与确定性物理 →](3-9-帧同步战斗与确定性物理.md)

登录时实际连接两次：Authentication 验证账号并返回可选服务器，Gate 用令牌建立角色会话。看到登录窗只证明 Unity 创建了客户端 Scene；看到大厅，才表示 Gate 成功回包并驱动了业务事件。下面从三项目的入口一直追到这两次连接。

## 启动：谁装载，谁持有，谁处理

| 项目 | 责任 | 首先打开 |
| --- | --- | --- |
| Main | 可执行入口；直接引用 Entity 和 Hotfix。三项目均以 `net8.0;net9.0` 为目标。 | [Main.csproj](../GameServer/Server/Main/Main.csproj) · [Program.cs](../GameServer/Server/Main/Program.cs) |
| Entity | 通过 NuGet 包 `Fantasy-Net` 引入 [Fantasy2.0](https://github.com/qq362946/Fantasy/tree/Fantasy-2.0)；保存实体、协议类型、表模型、拓扑和日志适配器。 | [Entity.csproj](../GameServer/Server/Entity/Entity.csproj) · [AssemblyHelper](../GameServer/Server/Entity/AssemblyHelper.cs) · [NLog](../GameServer/Server/Entity/NLog.cs) |
| Hotfix | 依赖 Entity；按场景分发外网 RPC、内网地址消息和业务系统。 | [Hotfix.csproj](../GameServer/Server/Hotfix/Hotfix.csproj) · [Scene](../GameServer/Server/Hotfix/Scene) |

`AssemblyHelper.Initialize()` 先触发 Entity 的 `EnsureLoaded()`，再从应用基目录读取 `Hotfix.dll` 与 `Hotfix.pdb`、载入可卸载的上下文并触发注册。随后创建 `new Fantasy.NLog("Server")`，等待 `Fantasy.Platform.Net.Entry.Start(logger)`。只有入口完成注册，框架才能发现业务处理器；只引用项目不等于已注册。

**服务端 C# 示例**（作为入口调用一次；不要在已运行的进程里再启动第二个实例）：

```csharp
using System.Threading.Tasks;
using Fantasy;

public static class LocalServerEntry
{
    public static async Task StartAsync()
    {
        AssemblyHelper.Initialize();
        var logger = new Fantasy.NLog("Server");
        await Fantasy.Platform.Net.Entry.Start(logger);
    }
}
```

`Task` 是这个独立调用者的 .NET 入口包装；Fantasy 消息处理器的异步签名使用 `Fantasy.Async.FTask`。配置模式见 [Fantasy.xsd](../GameServer/Server/Entity/Fantasy.xsd)，日志分类及控制台、文件目标见 [NLog.config](../GameServer/Server/Entity/NLog.config)。部署时把日志配置放到入口可发现的位置；不能因为构建输出里有 NLog.dll 就认定配置也被复制。

## 对照 XML 画出一次请求的路线

[Fantasy.config](../GameServer/Server/Entity/Fantasy.config) 按 machine → process → scene 映射。内部网络为 `inner="TCP"`；`idleTimeout="8000"`、`idleInterval="5000"` 单位均为毫秒。下表的数量是 XML 中的实例数，不是五个独立进程。

| Scene 类型 | 数量 / 所属 World | 外网 / 内网端口 |
| --- | --- | --- |
| Operations | 1 / AuthWorld | 无外网；11000 |
| Authentication | 4 / AuthWorld | KCP 20001–20004；11001–11004 |
| Address | 1 / GameWorld | KCP 20100；11100 |
| Gate | 8 / GameWorld | KCP 20051–20058；11051–11058 |
| Game | 4 / GameWorld | 无外网；12001–12004 |

三个 MongoDB World 的名称和数据库名分别是 `AuthWorld / fantasy_auth`、`GameWorld / fantasy_game`、`LogWorld / fantasy_log`。XML 声明了 LogWorld，但没有将上述 Scene 指到它；NLog 的日志文件也不等于 Mongo 日志库。端口与 World 要同时看 `processConfigId` 和 `worldConfigId`；客户端只需使用配置中的鉴权端点和回包提供的 Gate，不直连 Game。

<a id="login"></a>

## 登录：同一个客户端，两段 KCP 会话

```mermaid
sequenceDiagram
    participant U as MainLoginUI
    participant N as LoginNetMgr 和 GameClient
    participant A as Authentication
    participant D as LoginDataMgr
    participant G as Gate
    participant H as CommonUIController
    U->>N: LoginAuthRequest
    N->>A: ConnectAsync 后发 C2A_LoginRequest
    A-->>N: A2C_LoginResponse
    N->>N: Disconnect 结束鉴权会话
    N->>D: UpdateServerInfos 保存令牌及区服
    N-->>U: OnLoginAuthSuccess 刷新区服显示
    opt 玩家需要选择区服
        U->>D: SelectServerUI 读取最近与全部区服
    end
    U->>N: 点击进入，LoginGateRequest
    N->>G: ConnectAsync 后发 C2G_LoginRequest
    G-->>N: G2C_LoginResponse 含 PlayerData
    N->>N: StartHeartbeat 并设置 StatusEnter
    N->>H: SetCurPlayerData 后派发 OnLoginGateSuccess
    H-->>U: 显示 GameMainUI，登录窗关闭
```

实际派发 `OnLoginAuthSuccess` 的是 [LoginNetMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/LoginNetMgr.cs)，它先更新 [LoginDataMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataMgr/LoginDataMgr.cs)；[MainLoginUI](../GameUnity/Assets/Scripts/HotFix/GameLogic/UI/Login/MainLoginUI.cs) 收到事件后收起账号面板并重画区服。[CommonUIController](../GameUnity/Assets/Scripts/HotFix/GameLogic/UI/UIController/CommonUIController.cs) 响应 Gate 成功事件打开大厅。[GameClient](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataCenter/GameClient.cs) 在连接、登录和已进入状态间区分允许发送的消息；业务不应绕过这个门面直接取 Session。

[GameStart](../GameUnity/Assets/Scripts/HotFix/GameLogic/GameStart.cs) 里的启动顺序是 `await GameClient.Instance.InitAsync(m_hotfixAssembly)` → `GameModule.UIModule.ShowWindowAsync<MainLoginUI>()`。InitAsync 逐个 `EnsureLoaded`，等待 `Fantasy.Platform.Unity.Entry.Initialize()`，再 `Scene.Create(SceneRuntimeMode.MainThread)`。这里还没有连到服务器。Unity 的资源与 UI 操作多用 UniTask，Fantasy 的异步网络请求返回 FTask。

## 定义一次，导出两端

```mermaid
flowchart LR
    O["Outer：客户端与服务器"] --> X["ProtocolExportTool"]
    I["Inner：服务器之间"] --> X
    K["OpCode.Cache 和类型配置"] --> X
    S["ExporterSettings.json"] --> X
    X --> C["GameProto 的 NetworkProtocol：外网协议"]
    X --> E["Entity 的 NetworkProtocol：外网和内网"]
    C --> U["Unity 的 NetworkMgr 与 DataMgr"]
    E --> G["Gate 外网 MessageRPC"]
    G --> R["Game 内网 AddressRPC"]
```

1. 从 [NetworkProtocol](../GameServer/Tools/NetworkProtocol) 的 [Outer](../GameServer/Tools/NetworkProtocol/Outer) 或 [Inner](../GameServer/Tools/NetworkProtocol/Inner) 修改协议定义。`IRequest,响应类型` 和 `IAddressRequest,响应类型` 明确不同派发边界；仅凭 C2 开头或文件名不能推出响应。
2. 同目录 [OpCode.Cache](../GameServer/Tools/NetworkProtocol/OpCode.Cache) 维护协议号，[RoamingType.Config](../GameServer/Tools/NetworkProtocol/RoamingType.Config) 与 [RouteType.Config](../GameServer/Tools/NetworkProtocol/RouteType.Config) 管类型编号。保留缓存，不手工给导出的 C# 改号。
3. [ExporterSettings.json](../GameServer/Tools/ProtocolExportTool/ExporterSettings.json) 里三组相对路径给出输入、[服务端输出](../GameServer/Server/Entity/Generate/NetworkProtocol) 和 [Unity 输出](../GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol)。工作目录切到 [ProtocolExportTool](../GameServer/Tools/ProtocolExportTool)，[Run.bat](../GameServer/Tools/ProtocolExportTool/Run.bat) / [Run.sh](../GameServer/Tools/ProtocolExportTool/Run.sh) 调用 `Fantasy.ProtocolExportTool.dll export --silent`。工具面向 .NET 8；导出会写两端，不是只读校验。
4. 编译两端后跟踪 [Gate 建房 Handler](../GameServer/Server/Hotfix/Scene/Gate/Handler/C2G_CreateRoomRequestHandler.cs) 与 [Game 建房 Handler](../GameServer/Server/Hotfix/Scene/Game/Room/Handler/G2Game_CreateRoomRequestHandler.cs)。前者取当前角色和 Game Scene 地址，后者创建房间并填响应；[RoomNetMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/RoomNetMgr.cs) 先验响应类型及错误码，再把值交给 [RoomDataMgr](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataMgr/RoomDataMgr.cs)。

**客户端 C# 示例：** 只在 Gate 登录后提供建房入口，网络失败原样返回给界面。

```csharp
using Fantasy.Async;
using GameLogic;

public static class RoomLobby
{
    public static async FTask<bool> CreateForTwo()
    {
        if (!GameClient.Instance.IsStatusEnter) return false;
        return await RoomNetMgr.Instance.CreateRoomRequest(2);
    }
}
```

## ECS、SubScene 与通信方式

[RoomManagerComponentSystem](../GameServer/Server/Hotfix/Scene/Game/Room/System/RoomManagerComponentSystem.cs) 用按 RoomId 的协程锁防止重复创建，持锁后再次检查字典。`Scene.CreateSubScene(scene, SceneType.Game, …)` 回调里添加 `RoomComponent`、`FrameSyncComponent`，房间与成员状态分开于 Gate 的连接。Entity/Component 存状态，System 操作状态；让异步工作归属于所在 Scene 的生命周期。

| 需要解决的问题 | 选择与本分支证据 |
| --- | --- |
| 已知道目标 Game Scene，要求一次响应 | **Address**。Gate 使用 `session.Scene.Call(gameSceneConfig.Address, …)`；Game 用 `AddressRPC<Scene, …>` 接收。不要把配置中的 Address Scene 和每次 RPC 的目标地址当成同一概念。 |
| 同一角色会话需要随服务端实体迁移 | **Roaming** 是框架机制；本分支的 RoamingType.Config 仅含保留区说明，没有为建房定义游走类型。[项目技能](../.agents/skills/fantasy-net/references/server/roaming/index.md) 解释适用时机。 |
| 一次事件需要通知订阅它的其他 Scene | **SphereEvent** 面向跨场景发布订阅；[机制说明](../.agents/skills/fantasy-net/references/server/sphere-event/index.md)。现有房间成员通知使用内网地址消息再推外网，不能从技能中的例子推断已接入跨服事件。 |

## 避坑清单

- 看得到登录框但连不上：先区分鉴权端点、Gate 端点和数据库；不在截图、日志或工单里放令牌和密码。
- 端口能连但 RPC 没回：对照请求关联的响应类型、`OpCode.Cache`、两端产物和 Handler 基类；不要拿另一分支的生成器处理本分支消息。
- 进程启动即退出：确认入口基目录有 Hotfix DLL/PDB、指定的 XML 和 NLog 配置，数据库可达。服务端表由 [ConfigSystem](../GameServer/Server/Entity/Generate/ConfigSystem.cs) 按相对基目录找 `GameServer/Configs/Binary`；随意移动 exe 会破坏这个相对布局。
- 已能建房仍没有战斗帧：建房成功只建立 SubScene 和数据，下一章区分服务端加载屏障与尚未接通的帧循环。

[← 3-7 · 实用模块与美术资产管线](3-7-实用模块与美术资产管线.md) · [手册目录](../README.md#books) · [3-9 · 帧同步战斗与确定性物理 →](3-9-帧同步战斗与确定性物理.md)
