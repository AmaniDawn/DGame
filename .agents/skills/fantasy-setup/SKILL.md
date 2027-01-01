---
name: fantasy-setup
description: 新建或接入 Fantasy 项目的完整流程：给 .NET 解决方案加服务器或 .NET 客户端项目，安装 NuGet 包（或源码引用），写入口和初始化程序集，生成 Fantasy.jsonc，搭建协议目录和导出脚本，最后跑通“服务器启动 + 客户端连上”。用户说“用 Fantasy 建一个游戏服务器”“把 Fantasy 接到我的项目里”“从零搭服务器和客户端”“装一下 Fantasy”“项目结构怎么搭”时使用，用户说 Fantasy、fantasy、Fantasy-Next、FantasyNext 都算。Unity 客户端的接入用 fantasy-unity；写具体功能时用 fantasy 和 fantasy-add-message。
---

# 搭建 Fantasy 项目

照这个流程把项目从零搭到“服务器能启动、客户端能连上”。框架的概念和规则见 fantasy skill，本文引用的细节文档都在 `../fantasy/references/` 下。

## 本仓库（DGame）的实际情况

本技能用于新增 .NET 工程。当前 Unity 游戏客户端已接入，业务示例见 [DGame Unity 客户端](../fantasy-unity/SKILL.md)。

- **已有 DGame 服务端已接入 Fantasy。** 新增服务端业务类库时，通过项目引用 `GameServer/Server/Entity/Entity.csproj` 获取框架（`net10.0`）；加入 `GameServer/Server/Server.sln`。只有实际由服务端加载、含协议或处理器等注册内容的程序集，才在 `GameServer/Server/Main/Program.cs` 中于 `Host.Run` 前初始化。
- **独立 .NET 客户端**（机器人、压测工具）使用 `Fantasy-Next.DotNet`。由工具自己的入口执行客户端程序集的初始化器，再连接 DGame 的 Authentication 或 Gate（KCP）；即使放在同一解决方案，也不要在服务器 Main 注册它。启动示例见 [独立客户端](../fantasy/references/startup-dotnet-client.md)。
- 已有的 `GameServer/Server/Main/Fantasy.jsonc` 不要覆盖。
- 框架和协议工具独立发版。按 `framework-v*` 核对服务端、导出器的 NuGet 引用与 Unity 源码，按 `export-v*` 核对命令行工具和桌面编辑器。双端导出后核对协议号和响应字段号，见[协议导出](../fantasy/references/protocol-export.md)。

## 0. 先弄清楚这几件事

先看项目现状，看不出来的再问用户，**不要替用户决定会长期影响项目的事**：

- 要搭什么：服务器、.NET 客户端（机器人、压测、工具、WPF/WinForms 程序），还是两者都要。Unity 客户端转去用 fantasy-unity。
- 新建项目，还是接入已有的解决方案。已有项目就不要新建、不要改名、不要覆盖已有文件（尤其是已有的 `Fantasy.jsonc`）。
- 安装方式：默认用 NuGet；只有用户要调试或修改框架源码时才用源码引用（照 `install-source.md` 做）。
- 项目和程序集叫什么。程序集名决定了初始化类的名字，后面要用到。

## 1. 确定项目类型

- 新项目沿用所在解决方案的目标框架。已有项目直接检查引用并按任务构建即可。
- 同一个项目及其依赖链上只能引用一个 Fantasy 包：服务器项目装 `Fantasy-Next.Server`，客户端项目装 `Fantasy-Next.DotNet`，不要混装。
- 业务拆成多个项目（入口 → Hotfix → Model）时，只在最底层的项目装一次包，上层通过项目引用间接获得。

## 2. 服务端：现有 DGame 或新建工程

DGame 的运行工程已经接入。其入口先初始化 `Entity`、`Hotfix`、`Main` 三个程序集，再调用 `Fantasy.Host.Run(args)`。已有工程不要重复建项目或覆盖配置。下面仅演示从零新建一个独立服务端：

```bash
dotnet new console -n MyGame.Server -f net10.0     # 已有项目就跳过
cd MyGame.Server
dotnet add package Fantasy-Next.Server
```

确认 csproj 里有 `<ImplicitUsings>enable</ImplicitUsings>`（生成的代码依赖隐式 using）。包会自动定义 `FANTASY` 符号、带上源码生成器，不用手改 csproj。

`Program.cs` 写成这样：

```csharp
using Fantasy.Generated;

// 初始化类名 = 程序集名里的 . 和 - 换成 _，再加 _AssemblyInitializer。
// 程序集名默认是 csproj 文件名；csproj 里写了 <AssemblyName> 的以它为准。MyGame.Server → MyGame_Server_AssemblyInitializer
await new MyGame_Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

**拆成多个程序集时，每个程序集都要在 `Host.Run` 之前各调用一次自己的 `Initialize()`**，入口项目要引用这些类库。漏掉的程序集里的处理器、事件、实体系统都会静默失效。

新工程会生成配置及 schema；它不代表 DGame 的拓扑。本工程对外的是 Authentication 和 Gate，均为 KCP；运行既有业务还需其配置的数据库。字段说明见 [配置](../fantasy/references/configuration.md)。

```bash
dotnet run    # 仅在新建的服务端入口目录执行；以实际配置和 Startup Complete 日志确认启动
```

## 3. .NET 客户端

```bash
dotnet new console -n MyGame.Client -f net10.0
cd MyGame.Client
dotnet add package Fantasy-Next.DotNet
```

按程序类型选启动方式，代码模板见 `startup-dotnet-client.md`：

- **控制台**（机器人、压测、工具）：所有代码写在 `Fantasy.Client.Run(async () => { ... })` 里，先 `await new MyGame_Client_AssemblyInitializer().Initialize()`，再用 `Session.Connect(authenticationEndpoint, NetworkProtocolType.KCP)` 连接配置中的 Authentication 地址；选服后携令牌连对应 Gate。这是独立进程的原生 Session。
- **WPF / WinForms**：启动时 `Fantasy.Client.Start()`，退出时 `Fantasy.Client.CloseAsync().GetAwaiter().GetResult()`，不要用 `Client.Run`（它会占住当前线程）。

连接用的协议要和服务器 Gate 的 `outer.protocol` 一致。

## 4. 协议目录与导出

DGame 已有 `GameServer/Tools/ProtocolExport/NetworkProtocol` 和双端导出配置。独立机器人需要与服务端同版的 Outer 客户端生成代码；不要引用热更 `GameLogic`、移动 Unity 的输出目录或重建缓存。确需为新工程增加独立输出目标时先明确写入范围，保留原有服务端与 Unity 目标。协议定义、双端路径和 Unity 收发示例见[新增消息](../fantasy-add-message/SKILL.md)。

## 5. 跑通

1. 两个项目都构建一次。
2. 启动服务器，等到 `Startup Complete`。
3. 运行客户端，能连上就说明链路通了。服务器日志、客户端日志都没有异常。

失败时先看：初始化类名是不是按程序集名换算的；客户端协议和地址是否与 Gate 的 `outer` 一致；`Fantasy.jsonc` 是不是被复制到了输出目录（运行时读的是输出目录里那份）。

## 6. 交付时告诉用户

- 新建和修改了哪些文件；
- 还要用户自己做的事（比如在 IDE 里设置启动项目、准备导出工具、配置数据库连接串）；
- 哪些步骤没验证（比如没装 .NET SDK、没跑起来）。

下一步：加第一条消息用 fantasy-add-message；配置多机多进程看 `configuration.md` 和 `command-line.md`。
