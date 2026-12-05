# Fantasy-Next 客户端框架更新注意事项

## Fantasy 框架更新后需要手动合并的内容

### 1. Client.cs - 注册和清理推送回调

**文件位置**: `Assets/Scripts/HotFix/Fantasy-Next.Unity/Runtime/Core/Client.cs`

**修改内容**: 在 `Fantasy.Client` 中增加按消息类型注册回调的能力，供业务入口 `GameClient.RegisterMsgHandler<T>` 调用。订阅属于客户端，切服或重连时继续有效。

#### 1.1 添加订阅表和注册方法

在 `Client` 类中添加以下成员，文件需引用 `System.Collections.Generic` 和 `Fantasy.Network`。同一类型可注册多个回调；在每个回调内捕获异常，避免一个回调报错后跳过后续订阅者。

```csharp
private static readonly Dictionary<Type, Action<IMessage>> PushHandlers = new();

public static void RegisterMsgHandler<T>(Action<T> handler) where T : IMessage
{
    CheckMainThread();
    if (handler == null)
    {
        return;
    }

    PushHandlers.TryGetValue(typeof(T), out var handlers);
    PushHandlers[typeof(T)] = handlers + Invoke;

    void Invoke(IMessage message)
    {
        try
        {
            handler((T)message);
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
    }
}

internal static bool TryGetPushHandlers(Type messageType, out Action<IMessage> handlers) =>
    PushHandlers.TryGetValue(messageType, out handlers);

public static void ClearMsgHandlers()
{
    CheckMainThread();
    PushHandlers.Clear();
}
```

#### 1.2 在客户端关闭时清理

在 `Client.Close()` 的 `Session.CloseAll()` 后调用 `ClearMsgHandlers()`。业务入口 `GameClient.OnDestroy()` 也要清理订阅；单条 Session 断开时不要清理。

---

### 2. MessageDispatcher.cs - 优先分发给业务订阅者

**文件位置**: `Assets/Scripts/HotFix/Fantasy-Next.Unity/Runtime/Core/Network/Message/Dispatcher/MessageDispatcher.cs`

**修改内容**: 在 `MessageHandler` 开头保留原有的 `protocolCode` 取值，紧接着插入以下订阅分支。原生 Handler 的查找仍放在此分支之后：

```csharp
var known = _opCodeDictionary.TryGetValue(protocolCode, out var type);

if (known && Client.TryGetPushHandlers(type, out var subscribers))
{
    var message = session.ProtoBufSerialize.Deserialize(type, packStream);
    try
    {
        MessageLogger.RaiseReceive(session, message);
        subscribers(message);
    }
    finally
    {
        if (message.AutoReturn)
        {
            message.Dispose();
        }
    }
    return;
}
```

命中订阅后直接返回，避免同一条推送被处理两次。未命中时保留原生 Handler。将方法末尾原本的第二次类型查找改为 `if (known)`：没有 Handler 的已知推送仍报 `Found Unhandled Message` 并断开连接，未知协议仍忽略。RPC 响应按 `RpcId` 返回给原请求。

**业务用法**: 在模块的 `OnInit` 中注册一次，不用再写 `[Message]` 转发类。回调只读取所需字段，不要保存会被回收的消息对象。

```csharp
GameClient.Instance.RegisterMsgHandler<G2C_FuncOpenNotify>(OnFuncOpenNotify);
```

`GameStart` 在打开登录界面前调用 `DataCenterSys.Instance.Active()`，确保首次连接前完成订阅。四条尚未接入玩法的战斗推送在 `Assets/Scripts/HotFix/GameLogic/NetworkMgr/BattleNetMgr.cs` 中注册；实现玩法时替换对应的空回调即可。

---

### 3. MessageLogger.cs - 添加协议收发日志

**文件位置**: `Assets/Scripts/HotFix/Fantasy-Next.Unity/Runtime/Core/Network/Message/MessageLogger.cs`

**修改内容**: 保留本仓库新增的 `Fantasy.Network.MessageLogger`。对业务层公开两个事件，由框架内部在消息对象仍有效时触发：

```csharp
public static event Action<Session, IMessage> OnSendMessage;
public static event Action<Session, IMessage> OnReceiveMessage;
```

`RaiseSend` 和 `RaiseReceive` 通过私有方法 `Raise` 调用对应事件。日志监听器的异常只记入 `Log.Error`，不影响收发。

**修改位置**: 以下文件均位于 `Assets/Scripts/HotFix/Fantasy-Next.Unity/Runtime/Core/Network/`。

1. `Session/Session.cs`：在 `_network.Send` 前触发发送日志。`Send` 使用 `MessageLogger.RaiseSend(this, message)`，`Call` 使用 `MessageLogger.RaiseSend(this, request)`。
2. `Message/Dispatcher/ClientMessageScheduler.cs`：RPC 响应反序列化成功后、回调返回前，调用 `MessageLogger.RaiseReceive(_session, aResponse)`。
3. `Message/Dispatcher/Interface/IMessageHandler.cs`：原生 `Message<T>.Handle` 确认消息类型后，在 `Run` 前调用 `MessageLogger.RaiseReceive(session, messageObject)`。
4. `Message/Dispatcher/MessageDispatcher.cs`：业务订阅走第 2 节的 `RaiseReceive`，不再进入原生 Handler。

**检查方式**: 在编辑器或开发包中开启 `GameClient.EnableLogMessage`，一次业务发送或接收应只打印一条消息内容日志；心跳和握手不打印。

---

## DGame 项目接入检查

### 4. DGameFantasyLog.cs - 将框架日志交给 DLogger

**文件位置**: `Assets/Scripts/HotFix/GameLogic/DataCenter/DGameFantasyLog.cs`

**检查内容**: `DGameFantasyLog` 实现 Fantasy 的 `ILog`，将框架日志转交给 `DLogger`。升级后如 `ILog` 签名有变化，在适配器中补齐；启动时由 `GameClient.InitAsync` 传入：

```csharp
Client.Start(new DGameFantasyLog());
```

协议消息内容使用第 3 节的事件：`GameClient.OnInit` 订阅，`OnDestroy` 取消订阅。

---

### 5. GameClient.cs 和 csc.rsp - 核对热更程序集注册

**文件位置**:

- `Assets/Scripts/HotFix/GameLogic/DataCenter/GameClient.cs`
- `Assets/Scripts/HotFix/GameProto/csc.rsp`
- `Assets/Scripts/HotFix/GameLogic/csc.rsp`

**检查步骤**:

1. `GameProto` 和 `GameLogic` 各自的 `csc.rsp` 均包含 `-define:FANTASY`，用于启用 Fantasy 源码生成器。
2. `GameClient.FantasyAssemblyNames` 包含这两个程序集。新增使用 Fantasy 的热更程序集时，同时更新此名单和新程序集的 `csc.rsp`。
3. 热更 DLL 加载后，`GameClient.InitAsync` 逐个等待 `RegisterAssembly` 执行对应的 `*_AssemblyInitializer.Initialize()`，再启动 `Client`。本工程不依赖 `FantasySettings.asset` 自动登记这两个程序集。

---

### 6. HybridCLR、Obfuz 和热更 DLL 列表 - 核对程序集名称

**检查内容**: 以 `Assets/Scripts/HotFix/Fantasy-Next.Unity/Fantasy-Next.Unity.asmdef` 的 `name` 为准。当前名称是 `Fantasy-Next.Unity`，三个配置中的写法如下：

- `ProjectSettings/HybridCLRSettings.asset`：`hotUpdateAssemblies` 包含 `Fantasy-Next.Unity`。
- `ProjectSettings/Obfuz.asset`：`nonObfuscatedButReferencingObfuscatedAssemblies` 包含 `Fantasy-Next.Unity`。
- `Assets/DGame/Runtime/Setting/UpdateSettings.asset`：`HotUpdateAssemblies` 包含 `Fantasy-Next.Unity.dll`（带扩展名）。

---

## 检查清单

更新 Fantasy 框架后，请确认：

- [ ] 切服、重连不会清空或重复注册推送回调；完整关闭客户端后订阅已清理。
- [ ] 一条推送只走业务订阅或原生 Handler 其中之一；登录 RPC 仍返回给原请求。
- [ ] 业务消息每次收发只打印一次；框架日志通过 `DGameFantasyLog` 输出。
- [ ] 两个热更程序集均生成并执行初始化器，三个配置中的框架程序集名称一致。
- [ ] Unity 脚本编译无错误；PlayMode 用例 `DGame.Tests.FantasyPushTests.PushAcrossReconnectAndLoginRpc` 通过。
- [ ] 连接实际业务服，确认能登录并收到服务器推送。
