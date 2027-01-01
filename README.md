<p align="center"><img src="Books/src/dgame-banner.png" alt="DGame" width="100%"></p>

<h1 align="center">DGame · Fantasy2.0 全栈版</h1>
<p align="center">Unity 热更客户端与 .NET 8/9 服务端 · 登录、选服与建房</p>

<p align="center">
  <a href="https://unity.com/"><img alt="Unity 2022.3.62f3" src="https://img.shields.io/badge/Unity-2022.3.62f3-29445b"></a>
  <a href="https://dotnet.microsoft.com/zh-cn/download/dotnet"><img alt=".NET 8/9" src="https://img.shields.io/badge/.NET-8%20%2F%209-67489a"></a>
  <a href="https://github.com/qq362946/Fantasy/tree/Fantasy-2.0"><img alt="Fantasy2.0" src="https://img.shields.io/badge/Fantasy2.0-KCP-147b80"></a>
  <a href="https://www.hybridclr.cn/"><img alt="HybridCLR" src="https://img.shields.io/badge/HybridCLR-热更新-24485d"></a>
  <a href="https://www.obfuz.com/"><img alt="Obfuz" src="https://img.shields.io/badge/Obfuz-混淆-24485d"></a>
  <a href="https://www.yooasset.com/"><img alt="YooAsset" src="https://img.shields.io/badge/YooAsset-资源-24485d"></a>
  <a href="https://github.com/Cysharp/UniTask"><img alt="UniTask" src="https://img.shields.io/badge/UniTask-异步-24485d"></a>
  <a href="https://www.datable.cn/"><img alt="Luban" src="https://img.shields.io/badge/Luban-双端配置-246667"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-398174"></a>
  <a href="https://github.com/AmaniDawn/DGame/commits/DGame_Fantasy/"><img alt="Last Commit" src="https://img.shields.io/github/last-commit/AmaniDawn/DGame/DGame_Fantasy"></a>
  <a href="https://github.com/AmaniDawn/DGame/issues"><img alt="Issues" src="https://img.shields.io/github/issues/AmaniDawn/DGame"></a>
  <a href="https://github.com/AmaniDawn/DGame/stargazers"><img alt="Stars" src="https://img.shields.io/github/stars/AmaniDawn/DGame"></a>
</p>

<p align="center"><a href="#quick-start">双端快速开始</a> · <a href="#modules">模块与程序集</a> · <a href="#books">13 篇开发手册</a> · <a href="#agents">AI 协作入口</a></p>

## 📖 简介与定位

DGame 从 [TEngine](https://github.com/ALEXTANGXIAO/TEngine) 演进而来。[DGame_Fantasy](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy) 把 Unity 热更客户端、[Fantasy2.0](https://github.com/qq362946/Fantasy/tree/Fantasy-2.0) 服务端、协议定义和两端策划表放在同一个仓库中。只看登录首屏不需要数据库；通过鉴权和 Gate 进入大厅则需要正在运行的服务端与 MongoDB。独立客户端基线见 [main](https://github.com/AmaniDawn/DGame/tree/main)，使用 Fantasy-Next 的全栈版见 [DGame_Fantasy_Next](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy_Next)。

<a id="modules"></a>

## 双端架构

![Unity 四层、协议导出桥与 Fantasy2.0 的五类 Scene、三个 World](Books/src/dgame-architecture.png)

| 程序集 / 项目 | 所在层 | 开发时从这里开始 |
| --- | --- | --- |
| [DGame.Runtime](GameUnity/Assets/DGame/Runtime) | 客户端框架 | 模块、资源、事件、计时与内存池。 |
| [DGame.AOT](GameUnity/Assets/DGame.AOT) | 客户端首包 | GameEntry、资源准备、AOT 补元数据、热更反射入口。 |
| [DGame.FixedPoint](GameUnity/Assets/DGame/FixedPoint) | 客户端数值 | 64 位定点数学、3D 碰撞与独立物理上下文。 |
| [DGame.Obfuz](GameUnity/Assets/Obfuz) | 客户端基础设施 | 混淆使用的生成虚拟机；保留反射入口名称。 |
| [DGame.Editor](GameUnity/Assets/DGame/Editor) | 创作工具 | Inspector、图集、Hotfix 设置与构建菜单，仅编辑器使用。 |
| [Fantasy.Unity](GameUnity/Assets/Scripts/HotFix/Fantasy.Unity) | 热更网络 | 客户端 Scene、Session、KCP、注册与消息分发。 |
| [GameProto](GameUnity/Assets/Scripts/HotFix/GameProto) | 热更数据 | Luban 表与工具导出的 Outer 协议。 |
| [GameBattle](GameUnity/Assets/Scripts/HotFix/GameBattle) | 热更逻辑 | 提供战斗日志接口；程序集分析器检查 Unity 引擎依赖。 |
| [GameLogic](GameUnity/Assets/Scripts/HotFix/GameLogic) | 热更主业务 | 游戏入口、网络与数据管理、登录、选服、大厅和房间。 |
| [Main](GameServer/Server/Main) | .NET 8/9 入口 | 加载 Entity/Hotfix，初始化 NLog，启动 Fantasy2.0 服务端。 |
| [Entity](GameServer/Server/Entity) | .NET 8/9 数据 | 实体与组件、XML 拓扑、内外网协议及服务器配置表。 |
| [Hotfix](GameServer/Server/Hotfix) | .NET 8/9 业务 | Authentication、Gate、Game 的处理器与房间系统。 |

上表列九个 Unity 具名工程单元，不等于九个热更 DLL。[UpdateSettings](GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset) 单独指定主入口 `GameLogic.dll`，五项热更清单为 `Fantasy.Unity.dll`、`GameProto.dll`、`GameBattle.dll`、`GameLogic.dll`、`Assembly-CSharp.dll`；另列七项 AOT 元数据。模拟模式能验证当前域的代码，不能代替设备上的补元数据与下载验证。

## 30 秒读懂代码风格

登录窗只展示交互，管理器负责发请求并更新数据，窗口无需构造协议包。下面的独立示例既能检查首屏，也能在 Gate 登录成功后建一个双人房间；只在玩家真正点击建房时调用后者。

```csharp
using Fantasy.Async;
using GameLogic;

public static class LobbyActions
{
    public static bool LoginVisible =>
        GameModule.UIModule.GetWindow<MainLoginUI>()?.IsVisible == true;

    public static async FTask<bool> CreateRoom()
    {
        if (!GameClient.Instance.IsStatusEnter) return false;
        return await RoomNetMgr.Instance.CreateRoomRequest(2);
    }
}
```

[RoomNetMgr](GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/RoomNetMgr.cs) 验消息类型和 ErrorCode，成功后才让 [RoomDataMgr](GameUnity/Assets/Scripts/HotFix/GameLogic/DataMgr/RoomDataMgr.cs) 复制房间和成员。UI 的监听随窗口生命周期退订，成员变化可独立于界面到达。

## 从按下 Play 到进入大厅

```mermaid
sequenceDiagram
    participant E as GameEntry 与 AOT 流程
    participant R as YooAsset 与程序集加载器
    participant H as GameStart
    participant C as GameClient
    participant U as 登录与选服
    participant A as Authentication
    participant G as Gate
    E->>R: 建立资源包，准备版本与清单
    R->>H: 反射 GameStart.Entrance
    H->>C: InitAsync 传入热更程序集
    C->>C: EnsureLoaded，初始化 Fantasy，创建主线程 Scene
    H->>U: ShowWindowAsync MainLoginUI
    U->>A: LoginNetMgr 经 KCP 发 C2A_LoginRequest
    A-->>U: 令牌及候选区服，结束鉴权会话
    U->>G: 选服后用新连接发 C2G_LoginRequest
    G-->>U: 返回角色数据
    U->>C: 启动心跳，标记已进入并通知控制器
    U->>U: 显示 GameMainUI，关闭登录窗
```

![01 启动场景、RootModule 和资源驱动](Books/src/unity-editor-overview.png)

![02 同一次运行的入口、Fantasy 初始化与登录表单](Books/src/unity-playmode-runtime.png)

![03 主入口、5 个热更 DLL 和 7 个 AOT 元数据 DLL](Books/src/unity-module-inspector.png)

<a id="quick-start"></a>

## 双端快速开始

1. **克隆并打开 Unity。**

   ```shell
   git clone --branch DGame_Fantasy https://github.com/AmaniDawn/DGame.git
   cd DGame
   ```

   在 Unity Hub 以 **2022.3.62f3** 打开 `GameUnity`，运行 [GameStart.unity](GameUnity/Assets/Scenes/GameStart/GameStart.unity)。选中 `GameEntry/ResourceModuleDriver` 确认 `EditorSimulateMode`。登录表单出现表示首屏完成；若启用 `ENABLE_DGAME_LOG`，Console 还会出现 `Entrance GameStart` 与 `Fantasy 初始化完成!`。未启用日志宏时不要仅凭没有日志判定启动失败。

2. **运行本地服务端。** 准备 .NET 9 SDK 和目标框架支持、相应运行时及开发用 MongoDB。先看 [Entity/Fantasy.config](GameServer/Server/Entity/Fantasy.config) 的 machine、world 与端口，确认本机能连接数据库。以下命令从仓库根运行；复制仅作用于本地调试输出。

   ```powershell
   dotnet build GameServer/Server/Server.sln --nologo
   $out = "GameServer/Server/Main/bin/Debug/net9.0"
   Copy-Item GameServer/Server/Entity/Fantasy.config,GameServer/Server/Entity/Fantasy.xsd,GameServer/Server/Entity/NLog.config -Destination $out
   Push-Location $out
   try { dotnet Main.dll -m Develop } finally { Pop-Location }
   ```

3. **用开发账号联调。** 在登录页注册或鉴权，选服后进入大厅，试建房、入房和离房。Authentication 监听 KCP 20001–20004；Gate 返回的是另一组端口。协议源在 [NetworkProtocol](GameServer/Tools/NetworkProtocol)，两端生成目录由 [ExporterSettings.json](GameServer/Tools/ProtocolExportTool/ExporterSettings.json) 指定。默认首屏、联机大厅、逐帧战斗分别验收。

<a id="books"></a>

## 13 篇开发手册

| 手册 | 读完能做什么 |
| --- | --- |
| [0 · 框架介绍与 TEngine 演进](Books/0-框架介绍与TEngine演进.md) | 确定功能应落在哪一层。 |
| [1 · 快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md) | 运行登录页，区分只读菜单与生产操作。 |
| [2 · 框架架构与启动流程](Books/2-框架架构与启动流程.md) | 追踪 11 个流程与热更交接。 |
| [3-1 · 资源管理与热更新](Books/3-1-资源管理与热更新.md) | 分清资源所有权、五个热更 DLL 和七项元数据。 |
| [3-2 · 事件系统与源生成](Books/3-2-事件系统与源生成.md) | 找到接口事件的注册处，区分六个生成器和两个分析器。 |
| [3-3 · UI 框架与工业化工作流](Books/3-3-UI框架与工业化工作流.md) | 从 PSD 到绑定索引，维护登录、选服和大厅。 |
| [3-4 · 多语言与本地化工具链](Books/3-4-多语言与本地化工具链.md) | 跟踪文本 ID、翻译表、Binder 与预览。 |
| [3-5 · 红点系统与源生成](Books/3-5-红点系统与源生成.md) | 声明红点树、编译期生成路径与静态拓扑、帧末合批聚合未读数。 |
| [3-6 · 配置表与数据存档](Books/3-6-配置表与数据存档.md) | 定位双端模板、Binary、运行时数据与本地存档。 |
| [3-7 · 实用模块与美术资产管线](Books/3-7-实用模块与美术资产管线.md) | 管理池、定时器、图集与引用。游戏可通过 `GameModule.Input` 查询新旧输入系统的按键，[玩法组件、上下文与改键](Books/3-7-实用模块与美术资产管线.md#services)需启用 `ENABLE_INPUT_SYSTEM`。 |
| [3-8 · Fantasy2.0 服务端与双端协议](Books/3-8-Fantasy-Net服务端与双端协议.md) | 读 XML、跟踪双会话登录、沿 Address RPC 建房。 |
| [3-9 · 帧同步战斗与确定性物理](Books/3-9-帧同步战斗与确定性物理.md) | 对照已实现的加载屏障与尚未接通的逐帧链路。 |
| [4 · AI 协作开发工作流](Books/4-AI协作开发工作流.md) | 从授权、源码定位到双端可复核的证据。 |

```text
DGame/
├── GameUnity/
│   ├── Assets/DGame/           Runtime、Editor、FixedPoint
│   ├── Assets/DGame.AOT/       首包流程
│   ├── Assets/Scripts/HotFix/  Fantasy.Unity、GameProto、GameBattle、GameLogic
│   └── Assets/BundleAssets/    UI、原画、字体及配置 Binary
├── GameServer/
│   ├── Server/                Main、Entity、Hotfix 及 Server.sln
│   ├── Tools/                 NetworkProtocol、ProtocolExportTool
│   └── Configs/               服务端 Luban 数据
├── GameConfig/                Excel、配置表导航、双端模板及导表脚本
├── Tools/                     Roslyn 工具及构建辅助
├── Books/                     开发手册和实拍图
└── .agents/                   共享技能、验证脚本与任务模板
```

<a id="agents"></a>

## 🤖 AI 协作

Codex、Claude Code、Gemini Antigravity 共用[根规则](AGENTS.md)；Claude 的[入口](CLAUDE.md)导入同一份规则。修改 Unity 或服务端时再读 [GameUnity/AGENTS.md](GameUnity/AGENTS.md) 或 [GameServer/AGENTS.md](GameServer/AGENTS.md)，协议跨端则两份都读。[五个共享技能](.agents/skills)分别是 `dgame-dev`、`fantasy-net`、`luban-dev`、`skill-creator`、`unity-cli`。先读当前签名，再决定运行文档检查、Unity 编译还是服务端构建。

## 🙏 致谢

| 项目 | 描述 | 链接 |
| --- | --- | --- |
| **TEngine** | 提供模块化与商业化框架演进基础的 Unity 框架解决方案 | [GitHub](https://github.com/ALEXTANGXIAO/TEngine) |
| **YooAsset** | 商业级经历百万 DAU 游戏验证的 Unity 资源管理系统 | [GitHub](https://github.com/tuyoogame/YooAsset) |
| **HybridCLR** | 特性完整、零成本、高性能、低内存的 Unity 全平台原生 C# 热更方案 | [GitHub](https://github.com/focus-creative-games/hybridclr) |
| **Obfuz** | 面向 Unity 与 HybridCLR 的代码混淆与加固方案 | [GitHub](https://github.com/focus-creative-games/obfuz) |
| **UniTask** | 为 Unity 提供高效、零分配异步编排支持的 async/await 集成库 | [GitHub](https://github.com/Cysharp/UniTask) |
| **Luban** | 支持多格式、强校验与懒加载的游戏配置表解决方案 | [GitHub](https://github.com/focus-creative-games/luban) |
| **ParticleEffectForUGUI** | 无需额外 Camera 与 RenderTexture 的 UGUI 粒子渲染组件 | [GitHub](https://github.com/mob-sakai/ParticleEffectForUGUI) |
| **Fantasy2.0** | 本分支采用的 Fantasy2.0 .NET 服务端与 Unity 网络框架：Scene、ECS、KCP、消息与内网路由 | [GitHub](https://github.com/qq362946/Fantasy/tree/Fantasy-2.0) |

## 🤝 开源协议

DGame 采用 [MIT License](LICENSE) 开源协议发布。
