<!-- 上游来源：Docs/03-Networking/02-ProtocolExport.md；涉及 DGame 客户端的段落已按仓库源码适配。 -->

# 协议导出工具

写好的 `.proto` 协议（写法见 [网络协议定义](protocol.md)）要导出成 C# 代码，分别放进客户端和服务器工程。导出有两种方式，用的是同一套解析、校验和生成逻辑，结果完全一致：

- **ProtocolExport**：命令行工具，适合写进脚本或 CI。
- **ProtocolEditor**：桌面编辑器，带语法高亮、补全和实时校验，点一下就能导出。

生成的代码编译时再交给框架的源码生成器，完成协议注册和序列化，运行时没有反射。

## 1. 命令行导出

DGame 的 ProtocolExport 是 .NET 10 控制台程序。从仓库根执行：

```powershell
Set-Location GameServer/Tools/ProtocolExport/ProtocolExport
dotnet run
```

导出工程的 `Properties/launchSettings.json` 已配置协议根 `../NetworkProtocol` 及两个输出：服务端 `GameServer/Server/Entity/Generate/NetworkProtocol` 和客户端 `GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol`。生成会写入这些目录和协议缓存，勿手改产物。

## 2. 生成的文件

| 文件 | 客户端 | 服务器 | 内容 |
|------|:------:|:------:|------|
| `OuterOpcode.cs`、`OuterEnum.cs`、`OuterMessage.cs` | ✅ | ✅ | Outer 的 OpCode 常量、枚举、消息类 |
| `OuterMessageHelper.cs` | ✅ | | 每条能发给服务器的协议一个 `Session` 扩展方法 |
| `InnerOpcode.cs`、`InnerEnum.cs`、`InnerMessage.cs` | | ✅ | Inner 的 OpCode 常量、枚举、消息类 |
| `RoamingType.cs` | | ✅ | 漫游类型常量，如 `RoamingType.MapRoamingType` |

所有生成代码都在 `namespace Fantasy` 下。输出目录里是普通的 `.cs` 文件，放在工程目录下就会被编译。通过 NuGet 安装框架时什么都不用做；通过源码安装时，项目要单独引用源码生成器，见 [通过源码安装](install-source.md#2-net-项目)。

## 3. OpCode 与缓存文件

导出工具给每条带接口的消息分配一个唯一的编号 OpCode，网络上按 OpCode 识别是哪条消息。分配结果保存在协议目录的 `Outer/Outer.Cache` 和 `Inner/Inner.Cache` 里，保证多次导出时编号不变：

- 缓存里已有的消息**沿用原来的 OpCode**，新消息取一个没被占用的值。删掉的消息会从缓存移除，它的 OpCode 之后可能分给新消息。
- 缓存**按消息名对应**：重命名等于删一条、加一条，会得到新的 OpCode。
- **`.Cache` 要和 `.proto` 一起提交到版本库**。删掉缓存重新导出，OpCode 可能全部变化，客户端和服务器要同时更新。客户端和服务器的 OpCode 对不上，就是两边用的不是同一次导出的结果。

> **注意**：缓存只看名字，不看接口类型。把一条消息从 `IMessage` 改成 `IRequest`，或改成 `IRoamingMessage` 后，它还会沿用旧 OpCode，而 OpCode 里记录的还是旧类型，运行时会按旧类型分发，消息处理错乱。改接口时要先从 `.Cache` 里删掉这条消息（或者给消息改名），再重新导出，两端一起更新。

## 4. 使用生成的代码

- **DGame Unity**：生成类是协议数据，不是业务网络入口。例如创建房间：`C2G_CreateRoomRequest.Create()` → 设置 `PlayerCount` → `using var response = await GameClient.Instance.Call(request);` → 匹配 `G2C_CreateRoomResponse`、检查 `ErrorCode`、拷贝房间数据。单向发送用 `GameClient.Instance.Send(message)`，推送用 `RegisterMsgHandler<T>`。
- **独立 .NET 客户端**：`OuterMessageHelper.cs` 是给持有原生 Session 的代码使用的可选扩展。模板按发送方前缀排除推送（如 `G2C_`、`S2C_`），不为响应和纯数据类生成发送方法。
- **服务器**：Gate 收到 Outer 请求后可通过 `session.Scene.PeerMessenger.Call` 调用 Game，检查 Inner 响应并映射为 Outer 响应。协议、Gate 转发和 Unity 订阅的完整示例见[新增消息](../../fantasy-add-message/SKILL.md)。

## 5. ProtocolEditor

`GameServer/Tools/ProtocolEditor` 是一个桌面编辑器，直接引用 ProtocolExport 工程，导出结果和命令行完全一致。比命令行多的是：

- `.proto` 语法高亮、接口补全、查找替换；
- 实时检查，包括导出工具不查的问题：响应名是否存在、RoamingType 是否定义、Outer 和 Inner 是否重名；
- 用表格编辑 `RoamingType.conf`，在界面里配置多个导出目标，设置保存在工作区的 `ProtocolEditor.json`。

```bash
dotnet run --project GameServer/Tools/ProtocolEditor/ProtocolEditor.csproj   # 需要 .NET 10 SDK
```

启动后打开协议根目录作为工作区，比如 `GameServer/Tools/ProtocolExport/NetworkProtocol`，缺少 `Outer`、`Inner`、`RoamingType.conf` 时可以一键创建。保存 `Ctrl+S`，导出 `F5`。

要发给团队成员，可以执行 `GameServer/Tools/ProtocolEditor/build-app.sh [平台]` 打包。产物在 `GameServer/Tools/ProtocolEditor/bin/Release/app/`，macOS 生成 `.app`，目标机器要装 .NET 运行时。

## 相关文档

- [网络协议定义](protocol.md)
- [Session 与客户端通信](session.md)
- [消息处理器](message-handler.md)
- [服务器间通信（PeerMessenger）](inner-messaging.md)
- [对象池与内存](object-pool.md)
