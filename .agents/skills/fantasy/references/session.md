<!-- 上游来源：Docs/03-Networking/03-Session.md；涉及 DGame 客户端的段落已按仓库源码适配。 -->

# Session 与客户端通信

Session 代表一条网络连接，客户端和服务器之间的每条消息都经过它。两端的 Session 是**两个不同的类**：

- **服务器端 `Fantasy.Network.Session`**：客户端连上对外的 Scene（比如 Gate）时由框架创建。消息处理器的第一个参数就是它，用来回包、推送、挂组件。其他服务器连进来时，接收方同样会为那条连接创建一个服务器端 Session，这时它代表的是另一台服务器。
- **客户端 `Fantasy.Session`**：DGame Unity 由 `GameClient` 持有连接；独立 .NET 工具可以自己持有 Session。

服务器之间通信不直接用 Session，见 [服务器间通信](inner-messaging.md)。

## 1. 选择协议

DGame 的 Authentication 和 Gate 均使用 KCP。Unity 通过 `GameClient.Instance.ConnectAsync(address, port)` 连接；地址与端口取当前配置或选服结果；示例见[启动与连接](startup-unity.md)。WebGL 只能走 WebSocket，不能直接使用当前 KCP 配置。

## 2. 服务器端 Session

服务器不用主动去找 Session，消息处理器的 `Run` 会把它传进来：

```csharp
[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        // 常用成员：Scene（所属 Scene）、PeerId（唯一 Id）、RemoteEndPoint（客户端地址）、
        // LastReceiveTime（最后收到数据的时间）、IsDisposed。session.Dispose() 主动断开。
        Log.Debug($"{session.RemoteEndPoint} 登录：{request.Account}");

        // 按连接保存的状态放在 Session 的组件上，随 Session 断开自动销毁，不要自己用全局字典存。
        session.GetOrAddComponent<SessionPlayer>().Account = request.Account;

        response.PlayerId = 1; // 给 response 赋值，Run 结束后框架自动回复

        // 推送：对 Session 调用 Send。
        // 消息用 Create() 从对象池取，发送后框架自动归还，所以 Send 之后不要再读写它，每次发送都 Create 一个新的。
        // Session 已断开时 Send 直接丢弃消息，不抛异常。
        session.Send(G2C_Kick.Create());

        // Session 只能在所属 Scene 的线程上用（消息处理器、定时器、实体系统都在这条线程上），不要交给 Task.Run 等其他线程。
        await FTask.CompletedTask;
    }
}
```

同一条消息要发给多个 Session（广播）时，用 `Session.Broadcast`：消息只序列化一次，发完按 `AutoReturn` 归还一次。

```csharp
// 在这些 Session 所属的 Scene 线程调用；已断开的 Session 自动跳过，某个连接发送失败不影响其他连接。
// 只支持外网 Session；同一个 Session 在集合里出现几次就会收到几次。
Session.Broadcast(sessions, G2C_Kick.Create());
```

**DGame Gate** 的 `Session` 有 `PeerId`，但 Fantasy-Next 不会将它自动登记到 Scene 的实体表。推送时用 `scene.GetComponent<PlayerManagerComponent>().GetSessions(peerIds)` 查本地连接。`PlayerDataFlagComponent.Bind` 在登录时登记，同 Gate 顶号时转交入房地址，退房时解除旧地址。断线由标注了 `[Entity("Gate")]` 的销毁系统清理，延迟关闭的旧连接不能移除新连接。

使用漫游的项目可通过 `Terminus.SendToClient` 推送，见 [漫游与传送](roaming.md)。

> **注意**：WebSocket 连接的 `RemoteEndPoint` 依次取请求头 `X-Real-IP`、`X-Forwarded-For` 的第一个地址、`CF-Connecting-IP`，都没有才用 Socket 的对端地址。这些头客户端自己能伪造，前面没有反向代理时，不要拿它做封禁、限流等安全判断。TCP / KCP 始终是 Socket 的对端地址。

### 断线处理

服务器端 Session **没有断线事件**。连接因为任何原因结束（客户端断开、网络错误、空闲超时、收到无法解析的包、服务器调用 `Dispose()`），都会走 `Session.Dispose()`，它最先销毁 Session 上的组件。所以要在断线时做事，就给 Session 挂一个组件，在它的 `DestroySystem` 里写：

```csharp
public sealed class SessionPlayer : Entity
{
    public string Account;
}

[Entity("Gate")]
public sealed class SessionPlayerDestroySystem : DestroySystem<SessionPlayer>
{
    // Session.Dispose() 的顺序：
    //   1. 销毁 Session 上的组件，执行到这里。这时 Session.Scene、RemoteEndPoint 都还能用，但连接正在关闭，Send 会被丢弃
    //   2. 通知漫游：调用过 BindRoaming 的，按 keepAliveMs 立即关闭路由，或者保留一段时间等客户端重连
    //   3. 关闭底层连接，清空 Scene、PeerId、RemoteEndPoint
    protected override void Destroy(SessionPlayer self)
    {
        var session = self.GetHost<Session>();
        Log.Info($"{self.Account} 下线，地址 {session?.RemoteEndPoint}");
        self.Account = null; // 组件默认从对象池创建，清掉字段
    }
}
```

## 3. 心跳与空闲超时

心跳由**客户端发送**、**服务器检测**。任何数据（不只是心跳）都会刷新“最后收到时间”，所以一直在通信的连接不发心跳也不会断。

```text
客户端 ──每 heartbeatInterval 发一次 Ping──▶ 服务器（自动回复）
服务器：每 idleInterval 检查一次，超过 idleTimeout 没收到任何数据的连接直接断开
客户端：超过 heartbeatTimeout 没收到服务器任何数据，以 HeartbeatTimeout 原因断开
```

```jsonc
// 服务器：Fantasy.jsonc 顶层，不写时用默认值。只对外网连接生效，服务器之间的连接不检测。
// 任一项 ≤ 0 时不检测。因为按间隔检查，实际断开时间在 idleTimeout 到 idleTimeout + idleInterval 之间。
"session": { "idleTimeout": 8000, "idleInterval": 5000 }
```

```csharp
// 独立 .NET 工具示例：endpoint 取目标对外地址；时间单位毫秒。Unity 业务由 GameClient 配置心跳。
var session = await Session.Connect(
    endpoint, NetworkProtocolType.KCP,
    connectTimeout: 5000,
    heartbeatInterval: 2000,  // ≤ 0 时不发心跳。必须明显小于服务器的 idleTimeout，否则空闲的客户端会被断开
    heartbeatTimeout: 8000);  // ≤ 0 时不检测
```

默认值已经满足这个关系。调小服务器的 `idleTimeout` 时，记得同步调小客户端的心跳间隔；客户端连上几秒就被断开，一般就是这个原因。

## 4. 独立 .NET 客户端 Session

本节适用于机器人、压测和桌面工具。按[独立客户端入口](startup-dotnet-client.md)在本进程初始化，使用 `Session.Connect(endpoint, NetworkProtocolType.KCP)`。要测试房间业务，先完成 Authentication 认证和 Gate 登录，再通过 Gate 会话发送 Outer 请求。

独立工具可使用生成的 Session 扩展或原生 `session.Call(request)`，响应由调用方释放。服务器推送用原生无参 `[Message]`（`Message<T>`）或 `session.On<T>` 监听，回调在 Session 线程执行，交给其他线程前拷贝字段，见 [客户端接收服务器推送](client-message.md)。DGame Unity 的业务入口见下一节。

### 断线与关闭

```csharp
// 断开时触发一次，这时 Session 已经释放（IsDisposed 为 true）。
// 回调在调用 Session.Connect 时的同步上下文上执行，没有同步上下文时在 Client 线程上执行。
// 触发后订阅列表清空，断开之后才订阅不会再收到；回调里的异常只记日志。
session.Disconnected += (s, reason) =>
{
    if (reason != SessionDisconnectReason.Local)
    {
        // 不是自己断开的，可以重连：重新 Session.Connect 得到一个新的 Session。
        // 旧 Session 上订阅的事件、session.On 注册的监听、等待中的 Call 不会转移过去，要重新订阅。
    }
};

session.Dispose();           // 断开一个。.NET 客户端是异步投递的，返回时 IsDisposed 可能还是 false，要确认就等 Disconnected
await Session.CloseAll();    // 断开所有
```

| `SessionDisconnectReason` | 含义 |
|------|------|
| `Local` | 自己断开：调用了 `Dispose`、`CloseAll`，或者关闭了 `Client` |
| `RemoteClosed` | 服务器关闭了连接 |
| `NetworkError` | 网络错误：连接被重置、收发失败等 |
| `ProtocolError` | 收到无法解析或处理的数据，本地强制断开 |
| `HeartbeatTimeout` | 超过 `heartbeatTimeout` 没收到服务器的任何数据 |

服务器因空闲超时断开客户端时，客户端看到的一般是 `RemoteClosed` 或 `NetworkError`，取决于协议和断开方式。

## 5. DGame Unity 客户端

- `GameClient` 在 Unity 主线程管理连接、心跳和重连。单向消息用 `GameClient.Instance.Send(message)`；RPC 在 `XxxNetMgr` 中写成无返回值的 `async FTask XxxRequest` + `void OnXxxResponse` 处理响应，检查返回类型与 `ErrorCode`、写入 `XxxDataMgr` 后经 `GameEvent` 分发，不通过 `FTask<T>` 直接返回消息。
- 网络模块 `XxxNetMgr` 在 `OnInit` 调用 `GameClient.Instance.RegisterMsgHandler<T>(回调)`，回调把需要保留的数据写入 `XxxDataMgr`。切服/重连由 `GameClient` 自动重绑到新 Session；推送在回调返回后按 `AutoReturn` 回收，数据模块不能保留池化对象。
- 例如房间推送与建房 RPC 都可能携带池化玩家列表。复制每个玩家的 `RoleId` 到自己拥有的列表，不要保存协议列表本身。

## 相关文档

- [协议导出工具](protocol-export.md)：生成的扩展方法
- [消息处理器](message-handler.md)：服务器端的处理器
- [客户端接收服务器推送](client-message.md)：`Message<T>`、`session.On/Off` 与 `Session.MessageSending/MessageReceived`
- [Entity 实体与组件](entity.md)：Session 组件
- [漫游与传送](roaming.md)
- [HTTP 服务](http.md)
