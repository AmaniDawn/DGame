# 启动 DGame Unity 客户端

## 1. 启动顺序

1. 启动流程 准备热更程序集，再进入 `GameStart.Entrance`。
2. `GameStart` 等待 `GameClient.Instance.InitAsync(m_hotfixAssembly)`。`GameClient` 从已加载的热更程序集按命名规则发现 `*_AssemblyInitializer` 并等待初始化完成，再调用 `Client.Start(new DGameFantasyLog())`；Editor 列表为空时使用 `UpdateSettings.HotUpdateAssemblies` 查找。当前 `GameProto`、`GameLogic` 通过各自的 `csc.rsp` 启用生成器，无需 `FantasySettings.asset` 或额外的注册名单。
3. `DataCenterSys.Instance.Active()` 触发模块初始化，各网络模块在 `OnInit` 中订阅推送，然后显示 `MainLoginUI`。

业务不重新启动框架。示例：`address`、`port` 来自认证配置或选服结果，两个对外场景都是 KCP。

```csharp
// 位于业务异步方法；连接失败时不发送后续请求。
if (!await GameClient.Instance.ConnectAsync(address, port))
    return;
```

登录先连接 Authentication 取得认证结果和可用服务器，再连接所选 Gate。心跳、断开事件与重连属于 GameClient。

## 2. 收发与排查

- 单向发送用 `GameClient.Instance.Send(message)`；RPC 用 `using var response = await GameClient.Instance.Call(request);`。完整的类型匹配、错误处理与数据拷贝见[业务示例](../../fantasy-unity/SKILL.md)。
- 网络模块在首次连接前用 `RegisterMsgHandler<T>` 订阅一次，切服或重连自动重绑；已知推送既无订阅也无原生处理器时仅记警告并丢弃，不断开连接。
- 连不上先检查 Authentication/Gate 地址和传输协议；能连上但收不到推送，再查协议是否已双端导出、热更程序集是否初始化、订阅是否早于收包。按任务选择回环或实际登录验证。

[程序集与端口约定](../../../../GameUnity/AGENTS.md) · [客户端接收推送](client-message.md) · [协议导出](protocol-export.md) · [独立 .NET 客户端](startup-dotnet-client.md)
