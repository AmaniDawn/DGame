# GameServer/AGENTS.md

本文件补充仓库根目录 [AGENTS.md](../AGENTS.md)，只适用于 `GameServer/` 服务端工程及其子目录。仓库级规则、用户优先级和通用编码准则继续有效。

## 工程事实

- 服务端解决方案是 `Server/Server.sln`，从仓库根目录执行命令时路径为 `GameServer/Server/Server.sln`。
- 服务端使用 .NET SDK 风格项目，`Main`、`Entity`、`Hotfix` 三个项目目标框架为 `net10.0`，需要 .NET 10 SDK 或更高版本。
- 服务端通过 NuGet 包 `Fantasy-Next.Server` 接入，由 `Server/Entity/Entity.csproj` 直接引用。
- 服务端分层为：`Server/Main` 负责启动入口，`Server/Entity` 负责 Entity、Component、共享模型和生成代码，`Server/Hotfix` 负责业务 System、Handler 和 Helper。
- 启服配置是 `Server/Main/Fantasy.jsonc`，编辑器校验用的是同目录的 `Fantasy.schema.json`（由 NuGet 包在构建时同步）。当前的 Scene 类型是 `Operations`、`Authentication`、`Address`、`Gate`、`Game`；`Authentication` 和 `Gate` 对客户端开放，协议都是 KCP。
- 日志使用框架内置的 `Log`，没有单独的日志配置文件。
- 协议源文件位于 `Tools/ProtocolExport/NetworkProtocol/Outer`、`Tools/ProtocolExport/NetworkProtocol/Inner`，漫游类型在同目录的 `RoamingType.conf`，协议号缓存在 `Outer/Outer.Cache`、`Inner/Inner.Cache`。
- 协议导出工具是 `Tools/ProtocolExport/ProtocolExport`，导出目标配置在它的 `Properties/launchSettings.json`。桌面编辑器是 `Tools/ProtocolEditor/Fantasy-Next.ProtocolEditor.exe`，两者共用同一套解析和导出逻辑；桌面编辑器包含 DGame 本地改动：启动时优先按相对路径 `..\ProtocolExport\NetworkProtocol`（依次基于 `Environment.ProcessPath` 目录与 `AppContext.BaseDirectory` 解析）自动打开本仓库协议工作区，升级重新打包时须保留该改动。
- 配置生成代码位于 `Server/Entity/Generate/Config`，协议生成代码位于 `Server/Entity/Generate/NetworkProtocol`；客户端协议输出目录由导出配置指向 `GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol`。
- 配置运行时文件位于 `GameServer/Configs/`；配置源文件仍以仓库根目录 `GameConfig/` 为准。

当服务端协议、消息签名、连接流程或导出结果影响 Unity 客户端时，还必须读取 [GameUnity/AGENTS.md](../GameUnity/AGENTS.md)，并按其中的程序集、Fantasy Unity、生成产物和验证规则处理客户端侧输出。

## 技能路由

涉及 Fantasy 服务端、实体和组件、Scene 和 `SceneLifecycle`、FTask、消息处理器、事件、定时器、协程锁、服务器间通信、Roaming、`Fantasy.jsonc`、数据库、HTTP、Session 或协议导出时，必须读取 [fantasy skill](../.agents/skills/fantasy/SKILL.md) 及对应 reference；新增协议消息时同时读取 [fantasy-add-message](../.agents/skills/fantasy-add-message/SKILL.md)。涉及客户端连接、Session、消息处理器或 Unity 协议生成时，同时读取 [GameUnity/AGENTS.md](../GameUnity/AGENTS.md) 和 [fantasy-unity](../.agents/skills/fantasy-unity/SKILL.md)。

新项目接入见 [fantasy-setup](../.agents/skills/fantasy-setup/SKILL.md)。本服务端的接入方式如下：

- 入口 `Server/Main/Program.cs` 依次初始化 `Entity`、`Hotfix`、`Main` 三个程序集，再调用 `Fantasy.Host.Run(args)`。
- 框架以 NuGet 包引用，不在 `Server/` 目录下，不要额外添加框架项目或修改安装方式。
- 房间是挂在 Game Scene 上的 `RoomComponent` 实体，不是子场景（当前框架没有子场景）。
- Game 通知 Gate 时，内网消息发给 Gate Scene 本身（`Peer<Scene, T>`），由 Gate 再转发给各客户端会话。

涉及 Luban 表结构、配置源、导表或生成配置时，同时读取 [luban-dev skill](../.agents/skills/luban-dev/SKILL.md)；运行时消费链路再按需要读取 `dgame-dev`。

## 目录与修改约束

1. `Server/Main` 只保留启动和进程入口逻辑：初始化各程序集后由 `Fantasy.Host.Run(args)` 启动框架。新增引用了框架的程序集时，要在 `Program.cs` 中补充它的初始化。
2. Entity 数据与业务逻辑分离：Entity、Component 和共享模型放 `Server/Entity`，System、Handler、Helper 放 `Server/Hotfix`；不要把业务逻辑塞入生成文件或启动入口。
3. Fantasy 异步代码使用 `FTask` 及其相关 API（命名空间 `Fantasy.Tasks`）；不要在服务端新增 `Task` 工作流替代 Fantasy 生命周期和调度机制。
4. Source Generator 生成的 `Server/Entity/Generate/**`、协议导出产物和配置导出产物不得手改；应修改协议、配置源或模板后重新生成。
5. `Fantasy.jsonc` 的 machine、process、world、scene、端口和数据库关系必须与实际部署拓扑一致；修改前先核对 fantasy skill 的 `references/configuration.md` 以及当前源码调用点。Scene 的 `id` 和 `type` 被消息处理器和实体 Id 依赖，上线后不要改。
6. 协议修改必须同时核对 Outer/Inner 归属、服务端 Handler、客户端输出目录和导出结果；不要只改单侧生成代码。协议文件的 `option (NetworkProtocol)`、处理器的 `[Message("X")]` 必须与 `Fantasy.jsonc` 里的 Scene `type` 完全一致。
7. 内网协议（`Inner/`）默认使用 MemoryPack，现有内网 DTO 保持独立结构；确需嵌入外网（`Outer/`）类型时导出器会自动生成 `[MemoryPackAllowSerialize]` 与格式化器注册，须确保无循环引用、池化所有权清晰。
8. 敏感信息、数据库连接字符串、运行时鉴权信息不得写入日志、报告或提交内容；`Fantasy.jsonc` 里的连接串写成 `${环境变量名}`。

## 验证入口

从仓库根目录执行：

```powershell
dotnet build GameServer/Server/Server.sln --nologo
```

启动验证在 `GameServer/Server/Main` 目录执行 `dotnet bin/Debug/net10.0/Main.dll -m Develop`（先用 `dotnet build` 生成输出），日志中出现每个进程的 `Startup Complete` 表示启动成功。它需要连接 `Fantasy.jsonc` 里配置的 MongoDB。

协议变更先修改 `Tools/ProtocolExport/NetworkProtocol` 下的协议源文件，再在 `Tools/ProtocolExport/ProtocolExport` 目录执行 `dotnet run`（参数取自 `launchSettings.json`），一次导出服务端和客户端两份代码，并检查两边的产物。配置变更按 `luban-dev` 的 validate/preview/apply 流程执行；生产导表和真实部署需要明确授权。

无法连接数据库、缺少 .NET SDK、协议导出工具或测试没有可运行用例时，应记录实际阻塞原因，不使用其他工程或旧结果替代。

## 冲突与文档维护

reference 与当前 Fantasy 源码 API、配置节点、协议签名或目录不一致时，先用 `rg` 核对实际实现和调用点，优先信任当前源码，并在回复中记录冲突位置、正确事实和修正建议。
