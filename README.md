<p align="center"><img src="Books/src/dgame-banner.png" alt="DGame" width="100%"></p>

<h1 align="center">DGame · Fantasy-Next</h1>
<p align="center">Unity 热更客户端与 .NET 10 游戏服务端 · 从登录首屏走到房间与战斗</p>

<p align="center">
  <a href="https://unity.com/"><img alt="Unity 2022.3.62f3" src="https://img.shields.io/badge/Unity-2022.3.62f3-24384c"></a>
  <a href="https://www.hybridclr.cn/"><img alt="HybridCLR" src="https://img.shields.io/badge/HybridCLR-代码热更-284860"></a>
  <a href="https://www.yooasset.com/"><img alt="YooAsset" src="https://img.shields.io/badge/YooAsset-资源包-284860"></a>
  <a href="https://github.com/Cysharp/UniTask"><img alt="UniTask" src="https://img.shields.io/badge/UniTask-异步-284860"></a>
  <a href="https://www.datable.cn/"><img alt="Luban" src="https://img.shields.io/badge/Luban-配置-284860"></a>
  <a href="https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-5845ac"></a>
  <a href="https://github.com/qq362946/Fantasy"><img alt="Fantasy-Next" src="https://img.shields.io/badge/Fantasy--Next-KCP-146e81"></a>
  <a href="https://www.obfuz.com/"><img alt="Obfuz" src="https://img.shields.io/badge/Obfuz-代码混淆-284860"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-308176"></a>
  <a href="https://github.com/AmaniDawn/DGame/commits/DGame_Fantasy_Next/"><img alt="Last Commit" src="https://img.shields.io/github/last-commit/AmaniDawn/DGame/DGame_Fantasy_Next"></a>
  <a href="https://github.com/AmaniDawn/DGame/issues"><img alt="Issues" src="https://img.shields.io/github/issues/AmaniDawn/DGame"></a>
  <a href="https://github.com/AmaniDawn/DGame/stargazers"><img alt="Stars" src="https://img.shields.io/github/stars/AmaniDawn/DGame"></a>
</p>

<p align="center"><a href="#quick-start">5 分钟快速开始</a> · <a href="#books">13 篇全栈手册</a> · <a href="#modules">模块入口</a></p>

## 📖 简介与定位

**DGame** 的 `DGame_Fantasy_Next` 分支把 [TEngine](https://github.com/ALEXTANGXIAO/TEngine) 演进而来的客户端工具链、Fantasy-Next 的 .NET 10 服务端和同源的配置、协议放在一个仓库中。打开 Unity 可以独立看到登录页；要穿过鉴权、选服进入大厅，需要可访问的 MongoDB 与本地服务端。

- **开发客户端：** 从 [GameStart](GameUnity/Assets/Scripts/HotFix/GameLogic/GameStart.cs) 跟到 MainLoginUI；登录后的 UI、网络和角色数据都有独立入口。
- **开发服务端：** 从 [启动入口](GameServer/Server/Main/Program.cs) 看三个初始化器，再沿 Gate 的外网处理器跟到 Game 的房间系统。
- **选择分支：** [main](https://github.com/AmaniDawn/DGame/tree/main) 提供客户端基线，[DGame_Fantasy](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy) 接入 Fantasy2.0；本分支使用 Fantasy-Next。三者的首屏和网络 API 不通用。

## 🏗️ 双端架构与编译边界

![Unity 客户端四层、内外网协议和五类服务端 Scene](Books/src/dgame-architecture.png)

| 程序集 / 项目 | 输出层 | 业务职责 |
| --- | --- | --- |
| [DGame.Runtime](GameUnity/Assets/DGame/Runtime) | 首包 | 根组件、模块生命周期、资源与基础服务。 |
| [DGame.Obfuz](GameUnity/Assets/Obfuz) | 首包 | 混淆代码所需的生成虚拟机。 |
| [DGame.AOT](GameUnity/Assets/DGame.AOT) | 首包 | 资源初始化、清单下载、元数据与程序集装载。 |
| [DGame.Editor](GameUnity/Assets/DGame/Editor) | 仅 Editor | Inspector、工具栏、生成与构建入口。 |
| [Fantasy-Next.Unity](GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity) | 热更 | 客户端 Scene、Session、KCP 与协议分发。 |
| [GameProto](GameUnity/Assets/Scripts/HotFix/GameProto) | 热更 | 外网协议生成物、Luban 类型及配置读取。 |
| [DGame.FixedPoint](GameUnity/Assets/DGame/FixedPoint) | 首包 | 纯逻辑定点数学。 |
| [DGame.FixedPhysics](GameUnity/Assets/DGame/FixedPhysics) | 首包 | 纯逻辑 2D/3D 确定性物理（依赖 `DGame.FixedPoint`）。 |
| [GameBattle](GameUnity/Assets/Scripts/HotFix/GameBattle) | 热更 | 纯逻辑战斗域：Entity 框架、逻辑计时器与日志封装（引用 `GameProto`、`DGame.FixedPoint`、`DGame.FixedPhysics`）。 |
| [GameLogic](GameUnity/Assets/Scripts/HotFix/GameLogic) | 热更主入口 | 网络、数据、窗口、事件、定点表现桥（`GameLogic/Utility`）及表现层。 |
| [Main](GameServer/Server/Main) | .NET 10 | 初始化生成的注册表，按配置启动各进程。 |
| [Entity](GameServer/Server/Entity) | .NET 10 | Fantasy-Next.Server、协议、配置与实体组件。 |
| [Hotfix](GameServer/Server/Hotfix) | .NET 10 | Scene 系统、消息处理器及业务辅助类。 |

这里按项目维护职责统计 **Unity 十个程序集 + 服务端三个项目**。测试、插件和 Fantasy-Next 的 Editor 配套不在十项内，DGame.Editor 也不进入 Player。[程序集关系图](Books/2-框架架构与启动流程.md)另画出直接引用与反射边界。

## 三条全栈管线

1. **协议与拓扑。** [Outer / Inner](GameServer/Tools/ProtocolExport/NetworkProtocol) 分别定义外网 ProtoBuf 和内网 MemoryPack。一次导出生成两端类型；客户端只经 KCP 连 Authentication 或 Gate，房间由 Gate 经内网交给 Game。[沿一次建房看协议](Books/3-8-Fantasy-Next服务端与双端协议.md#login)
2. **定点物理与帧同步。** 确定性逻辑依赖固定步长和种子，Unity 只消费表现。房间加载屏障和进入推送已实现；输入合帧、权威广播与客户端步进仍待接入。[区分协议、实现与联调](Books/3-9-帧同步战斗与确定性物理.md)
3. **双端配置与客户端保护。** 策划从 [配置表导航](GameConfig/配置表导航.xlsx) 查表；Luban 按 client/server 分别产出代码与字节。客户端再按目标平台处理 HybridCLR、Obfuz 与 AB，服务端直接读自己的配置。[双端表消费](Books/3-6-配置表与数据存档.md) · [热更与混淆](Books/3-1-资源管理与热更新.md#build)

## ✨ 相比 TEngine 的核心演进：从素材、译文到 Player

DGame 保留了上游的模块化和热更思路。评估差异时，可以拿同一个主菜单分别问五个问题：谁产出 Prefab？谁维护译文？业务怎么接入？程序如何发现绑定错误？最后用哪一份程序集和资源包出包？

| 一条真实工作流 | DGame 把哪些步骤接在一起 | 从这里验证 |
| --- | --- | --- |
| 本地化 | `TextDefineEditorWindow` 分别处理代码里的 `G.R("…")` 与 Prefab 静态文本；`UITextIDBinder` 可在编辑器预览七种语言，运行时监听切语；动态文字走 `G.R` 与 `ILocalizationModule`。 | [做一次文本提取与绑定](Books/3-4-多语言与本地化工具链.md#extract) |
| UI 生产 | `PSD2UGUIWindow` 生成/更新层级 → `UIComponentReplacer` 与美术交换原生动画组件 → `UIScriptGenerator` 与 `UIBindComponent` 绑定索引。按钮、图片、文本用 `UIButton/UIImage/UIText`；富文本、页签与安全区用 `RichTextItem / SwitchPageMgr / SetUISafeFitHelper`。 | [从 PSD 到可复用窗口](Books/3-3-UI框架与工业化工作流.md#authoring) |
| 美术资产与性能分析 | 序列帧导入配置、`SpineModelHelper` 提供动效资产，`AtlasConfigWindow / AtlasRefWindow / ReferenceFinder` 查合图与引用；在 Play 中观察实例池。 | [美术与性能工具](Books/3-7-实用模块与美术资产管线.md#art) |
| 编译期生成与诊断 | `DEventInterfaceGenerator` 配 `GameEventAnalyzer` 检查事件签名；`RedDotTreeGenerator` 从声明树生成路径与静态拓扑并校验命名；`UIControllerGenerator`、`DataCenterModuleGenerator`、`GameInputDefineGenerator`、`FrameSpritePoolGenerator`、`DGameEntityGenerator` 分别生成注册、映射、帧池或实体系统成员；GameBattle 的分析器检查程序集是否引入 Unity 类型。 | [七个生成器与两个分析器](Books/3-2-事件系统与源生成.md#roslyn) · [红点树](Books/3-5-红点系统与源生成.md#tree) |
| 构建与 AI 协作 | `BuildPipelineWindow` 对齐 Luban、HybridCLR/Obfuz、AB 和 Player；`Tools/BuildTools` 提供批处理。仓库、Unity、服务端三级 AGENTS、共享 skills 与 Unity CLI 将操作绑定到本工程。 | [构建顺序](Books/3-1-资源管理与热更新.md#build) · [AI 验证入口](Books/4-AI协作开发工作流.md) |

**如何选型：** 上游同样提供 UI 工具、资源管理和热更；不要用是否依赖同一套库作为判断标准。用[四维选型对照](Books/0-框架介绍与TEngine演进.md)核对团队已有代码、资产工作方式以及需要自己维护的差异。

<a id="modules"></a>

### 核心模块访问表

| 模块 | 业务入口 | 实现层 | 用途 / 手册 |
| --- | --- | --- | --- |
| 框架根 | `GameModule.RootModule` | Runtime 组件 | [运行参数与模块驱动](Books/2-框架架构与启动流程.md) |
| 资源 | `GameModule.ResourceModule` | Runtime | [包、地址、资源所有权](Books/3-1-资源管理与热更新.md#ownership) |
| 状态机 | `GameModule.FsmModule` | Runtime | [状态创建、切换与回收](Books/3-7-实用模块与美术资产管线.md#fsm) |
| 动画 | `GameModule.AnimModule` | Runtime | [管理 Playable 动画图](Books/3-7-实用模块与美术资产管线.md#fsm) |
| 音频 | `GameModule.AudioModule` | Runtime | [音乐、音效与淡出](Books/3-7-实用模块与美术资产管线.md#services) |
| 场景 | `GameModule.SceneModule` | Runtime | [Single / Additive 加载](Books/3-7-实用模块与美术资产管线.md#services) |
| 计时器 | `GameModule.GameTimerModule` | Runtime | [限次循环与显式销毁](Books/3-7-实用模块与美术资产管线.md#pools) |
| 实例池 | `GameModule.GameObjectPool` | Runtime | [预热、借出、归还与丢弃](Books/3-7-实用模块与美术资产管线.md#pools) |
| 敏感词 | `GameModule.SensitiveWordModule` | Runtime | [词库检查与替换](Books/3-7-实用模块与美术资产管线.md) |
| 输入 | `GameModule.Input` | GameLogic | 按键查询兼容新旧输入，[玩法组件、上下文与改键](Books/3-7-实用模块与美术资产管线.md#services)需 `ENABLE_INPUT_SYSTEM` |
| 本地化 | `GameModule.LocalizationModule` | GameLogic | [语言选择和通知](Books/3-4-多语言与本地化工具链.md#language) |
| UI | `GameModule.UIModule` | GameLogic | [窗口栈、Widget 与控制器](Books/3-3-UI框架与工业化工作流.md#windows) |
| 红点 | `GameModule.RedDotModule` | GameLogic | [叶子更新、父节点聚合与绑定](Books/3-5-红点系统与源生成.md#runtime) |

**不经过 GameModule 的常用入口：** [GameEvent](Books/3-2-事件系统与源生成.md) 派发事件；
[ModelConfigMgr / ClientSaveDataMgr](Books/3-6-配置表与数据存档.md) 管表与存档；
[MemoryPool](Books/3-7-实用模块与美术资产管线.md) 复用普通 C# 对象。路径和类型以 [GameModule.cs](GameUnity/Assets/Scripts/HotFix/GameLogic/GameModule.cs) 为准。

## 💡 30 秒代码风格一览

房间人数既可能来自建房回包，也可能来自之后的成员变化推送。本例让两条路径都写入业务值：即使消息对象已归池，UI 仍能读取人数。项目已有 RoomNetMgr；下面是说明接口的独立示例，不要重复注册到已有玩法。

```csharp
using Fantasy;
using Fantasy.Tasks;

namespace GameLogic
{
    public sealed class PartyCountExample : DataCenterModule<PartyCountExample>
    {
        public int Count { get; private set; }
        public override void OnInit() =>
            GameClient.Instance.RegisterMsgHandler<G2C_RoomPlayerInfoChangedNotify>(
                notice => Count = notice.PlayerCount);

        public async FTask<bool> CreateRoom(int capacity)
        {
            var request = C2G_CreateRoomRequest.Create();
            request.PlayerCount = capacity;
            using var response = await GameClient.Instance.Call(request);
            if (response is not G2C_CreateRoomResponse room || room.ErrorCode != 0)
                return false;

            Count = room.PlayerCount;
            return true;
        }

        public override void OnRoleLogout() => Count = 0;
    }
}
```

[RoomNetMgr](GameUnity/Assets/Scripts/HotFix/GameLogic/NetworkMgr/RoomNetMgr.cs) 把完整房间快照交给 RoomDataMgr。更多成员字段怎样复制、内网错误怎样返回，见[服务端与协议手册](Books/3-8-Fantasy-Next服务端与双端协议.md)。

## 🔄 从 GameStart 到房间

```mermaid
sequenceDiagram
    participant S as GameStart.unity
    participant L as AOT 流程
    participant H as GameLogic 热更入口
    participant U as 登录与大厅
    participant A as Authentication
    participant G as Gate
    participant R as Game
    S->>L: LaunchProcedure 准备 DefaultPackage
    L->>L: 按模式装载或定位四个热更程序集
    L->>H: GameStart.Entrance
    H->>H: GameClient.InitAsync
    H->>H: DataCenterSys.Active 订阅推送
    H->>U: 显示 MainLoginUI
    U->>A: KCP 账号认证
    A-->>U: JWT 与区服列表
    U->>G: SelectServerUI 选服后持 JWT 登录
    G-->>U: 玩家数据，显示 GameMainUI
    U->>G: 请求建房与战斗
    G->>R: 内网房间调用与加载确认
    R-->>G: 房间快照和进入参数
    G-->>U: 推送战斗进入
    Note over U,R: 逐帧输入与广播协议已定义，玩法收发待接入
```

四个热更 DLL 是 `Fantasy-Next.Unity / GameProto / GameBattle / GameLogic`；[UpdateSettings](GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset) 另外列出八份 AOT 元数据，主入口是 GameLogic.dll。EditorSimulateMode 走当前域，不足以验证真机的 DLL 下载与加载。

## 🖼️ 工程实景预览

![01 编辑态：GameStart 层级、RootModule 与资源驱动](Books/src/unity-editor-overview.png)

![02 运行态：启动日志、资源模式与 MainLoginUI](Books/src/unity-playmode-runtime.png)

| 其余五张实拍 | 用它核对什么 |
| --- | --- |
| [03 · 热更配置](Books/src/unity-module-inspector.png) | 查入口、四个热更 DLL 与八份 AOT 元数据。 |
| [04 · 本地化](Books/src/unity-localization-tools.png) | 将工具、隔离预览实例的 TextID 与实际译文对在一起。 |
| [05 · UI 工具](Books/src/unity-ui-tools.png) | 从 PSD 窗口读到 Prefab 的绑定索引与分部类生命周期。 |
| [06 · 红点系统](Books/src/unity-reddot-system.png) | 对照声明式红点树、编译期源生成与 RedDotItem 差量呈现。 |
| [07 · 构建与启动](Books/src/unity-pipeline-tools.png) | 区分编辑期预处理与 Player 启动时注册的 11 个流程。 |

<a id="quick-start"></a>

## 🚀 快速开始：先看首屏，再进服务端

**1. 取正确的分支。**

```bash
git clone --branch DGame_Fantasy_Next https://github.com/AmaniDawn/DGame.git
cd DGame
```

**2. 五分钟跑到登录页。** 用 Unity Hub 和 [2022.3.62f3](GameUnity/ProjectSettings/ProjectVersion.txt) 打开 `GameUnity`，等待导入与编译。打开 [GameStart.unity](GameUnity/Assets/Scenes/GameStart/GameStart.unity)，在 `GameEntry/ResourceModuleDriver` 确认 `EditorSimulateMode`，再点 Play。

Console 先出现 `Entrance GameStart`，随后 Fantasy-Next 初始化完成，屏幕显示 MainLoginUI。到达这里不需要服务端；没有进入日志时先看 [AOT 资源与程序集流程](Books/2-框架架构与启动流程.md)。退出 Play 再修改资源。

**3. 启动本地服务端。** 安装 .NET 10 SDK，准备可用的开发 MongoDB，核对 [本地拓扑](GameServer/Server/Main/Fantasy.jsonc) 中的 World、地址和端口。以下从仓库根目录执行：

```powershell
dotnet build GameServer/Server/Server.sln --nologo
Push-Location GameServer/Server/Main
try { dotnet bin/Debug/net10.0/Main.dll -m Develop } finally { Pop-Location }
```

**4. 分两跳验收登录。** 看到各进程 `Startup Complete` 后，再用测试账号注册或登录，选择区服，确认 GameMainUI 收到玩家数据。建房验证 Gate 到 Game 的内网；登录首屏本身不能验证这一步。结束后 Ctrl+C 停掉自己启动的服务。

**5. 需要验证真热更时再打包。** `DGame Tools/Build/打包工具窗口` 串联客户端导表、HybridCLR/Obfuz、AB 与整包。[快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md)列出检查顺序。

<a id="books"></a>

## 📚 文档导航：13 篇全栈手册

| 分组 | 手册 | 读完能做什么 |
| --- | --- | --- |
| 基础与架构 | [0 · 框架介绍与 TEngine 演进](Books/0-框架介绍与TEngine演进.md) | 按工程边界、内容交付和维护成本选型。 |
| 基础与架构 | [1 · 快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md) | 五分钟跑通首屏，十分钟验证一次热更侧改动；从真实菜单找到工具。 |
| 基础与架构 | [2 · 框架架构与启动流程](Books/2-框架架构与启动流程.md) | 给新功能选程序集，跟踪 11 个状态与热更交接。 |
| 核心与热更 | [3-1 · 资源管理与热更新](Books/3-1-资源管理与热更新.md) | 配对持有与释放，准备同平台的 DLL、AB 和 Player。 |
| 核心与热更 | [3-2 · 事件系统与源生成](Books/3-2-事件系统与源生成.md) | 对照事件签名、清理监听，识别七个生成器与两个分析器。 |
| 商业化管线与专题 | [3-3 · UI 框架与工业化工作流](Books/3-3-UI框架与工业化工作流.md) | 从 PSD 层级、动画协作到索引绑定、窗口与 Widget。 |
| 商业化管线与专题 | [3-4 · 多语言与本地化工具链](Books/3-4-多语言与本地化工具链.md) | 分段提取代码和静态文本，预览并验证运行时切语。 |
| 商业化管线与专题 | [3-5 · 红点系统与源生成](Books/3-5-红点系统与源生成.md) | 声明红点树、编译期生成路径与静态拓扑、帧末合批聚合未读数。 |
| 商业化管线与专题 | [3-6 · 配置表与数据存档](Books/3-6-配置表与数据存档.md) | 追踪懒加载、角色 ID 回落与本地数据迁移。 |
| 商业化管线与专题 | [3-7 · 实用模块与美术资产管线](Books/3-7-实用模块与美术资产管线.md) | 管理 FSM、计时器、池和输入；制作序列帧并查图集引用。 |
| 双端专题 | [3-8 · Fantasy-Next 服务端与双端协议](Books/3-8-Fantasy-Next服务端与双端协议.md) | 追踪登录、选服、协议导出与建房。 |
| 双端专题 | [3-9 · 帧同步战斗与确定性物理](Books/3-9-帧同步战斗与确定性物理.md) | 验证固定步长、加载屏障，识别未接线的帧广播。 |
| AI 协作 | [4 · AI 协作开发工作流](Books/4-AI协作开发工作流.md) | 选技能、绑定 Editor、填写可复核的任务记录。 |

## 📁 项目目录结构

```text
DGame/
├── AGENTS.md                    仓库规则与授权范围
├── .agents/                     共享技能、任务模板与验证脚本
├── Books/                       开发专题；src/ 存放文档图片
├── GameConfig/                  Luban 数据源、模板与导表脚本
├── Tools/                       构建工具、源生成器与 Luban 工具
├── GameServer/
│   ├── Server/                  Main、Entity、Hotfix 与本地拓扑
│   ├── Configs/                 服务端 Luban Binary
│   └── Tools/                   ProtocolEditor 与 ProtocolExport
└── GameUnity/
    ├── AGENTS.md                Unity 工程规则
    ├── Packages/                工程依赖与内嵌 Pipeline
    ├── ProjectSettings/         工程版本、平台与 Player 设置
    └── Assets/
        ├── DGame/               Runtime 框架及 Editor 工具
        ├── DGame.AOT/           GameEntry、Launcher、Procedure
        ├── Scripts/HotFix/      Fantasy-Next.Unity、GameProto、GameBattle、GameLogic
        ├── Scenes/GameStart/    启动场景
        ├── BundleAssets/        YooAsset 收集的业务资源与配置
        ├── Resources/           Unity Resources 资源
        ├── Plugins/             第三方组件
        └── YooAsset/            资源收集与构建设置
```

## 🤖 AI 协作与验证入口

先读 [AGENTS.md](AGENTS.md)；客户端看 [GameUnity/AGENTS.md](GameUnity/AGENTS.md)，服务端看 [GameServer/AGENTS.md](GameServer/AGENTS.md)。源码、配置与 Editor 分别走对应的共享技能。
[AI 协作手册](Books/4-AI协作开发工作流.md) 说明 Codex、Claude Code 与 Gemini（Antigravity）的接入方式，涵盖 MCP、CLI、授权及 CI；[验证矩阵](.agents/README.md) 定义每种 profile 的证据。

```powershell
python .agents/scripts/workflow.py doctor
python .agents/scripts/workflow.py check
python .agents/scripts/workflow.py verify --profile docs
```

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
| **Fantasy-Next** | 本分支采用的 Fantasy-Next .NET 10 服务端与 Unity 网络框架：Scene、KCP、内外网协议及源码生成。 | [GitHub](https://github.com/qq362946/Fantasy) |

## 🤝 开源协议

DGame 采用 [MIT License](LICENSE) 开源协议发布。
