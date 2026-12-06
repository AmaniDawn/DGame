<p align="center"><img src="Books/src/dgame-banner.png" alt="DGame" width="100%"></p>

<h1 align="center">DGame</h1>
<p align="center">面向商业游戏开发的 Unity 框架 · 代码热更新、资源管理与模块化业务</p>

<p align="center">
  <a href="GameUnity/ProjectSettings/ProjectVersion.txt"><img alt="Unity 2022.3.62f3" src="https://img.shields.io/badge/Unity-2022.3.62f3-24384c"></a>
  <a href="GameUnity/Packages/manifest.json"><img alt="HybridCLR" src="https://img.shields.io/badge/HybridCLR-代码热更-284860"></a>
  <a href="GameUnity/Assets/YooAsset"><img alt="YooAsset" src="https://img.shields.io/badge/YooAsset-资源包-284860"></a>
  <a href="GameUnity/Assets/Plugins/UniTask"><img alt="UniTask" src="https://img.shields.io/badge/UniTask-异步-284860"></a>
  <a href="GameConfig/luban.conf"><img alt="Luban" src="https://img.shields.io/badge/Luban-配置-284860"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-308176"></a>
  <a href="https://github.com/AmaniDawn/DGame/commits/main/"><img alt="Last Commit" src="https://img.shields.io/github/last-commit/AmaniDawn/DGame"></a>
  <a href="https://github.com/AmaniDawn/DGame/issues"><img alt="Issues" src="https://img.shields.io/github/issues/AmaniDawn/DGame"></a>
  <a href="https://github.com/AmaniDawn/DGame/stargazers"><img alt="Stars" src="https://img.shields.io/github/stars/AmaniDawn/DGame"></a>
</p>

<p align="center"><a href="#quick-start">5 分钟快速开始</a> · <a href="#books">11 篇开发手册</a> · <a href="#modules">模块入口</a></p>

## 📖 简介与定位

DGame 在 [TEngine](https://github.com/ALEXTANGXIAO/TEngine) 的基础上深度优化演进，把商业游戏常用的红点、引导、存档、输入和 UI 绑定放进同一套客户端工程。
其中的新增功能已在多个商业化游戏及百万 DAU 项目中验证。

- **客户端：** 主包负责准备资源与代码；热更入口接手后，业务用 `GameModule` 访问模块，用强类型接口事件协作。
- **服务器：** 默认 `main` 可独立运行首屏；与 [Fantasy](https://github.com/qq362946/Fantasy) 联调请看 [DGame_Fantasy](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy)（Fantasy2.0）和新版 [DGame_Fantasy_Next](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy_Next)（Fantasy-Next）分支。不要假设 `main` 的网络接口已接通服务端。
- **开发工具：** Editor 内有资源与构建工具。Codex、Claude Code 与 Gemini（Antigravity）共享 [AGENTS.md](AGENTS.md)（Claude Code 经 [CLAUDE.md](CLAUDE.md) 导入）和[仓库技能](.agents/skills)，用当前工程的源码与验证结果协作。

## 🏗️ 架构总览

![从 HotFix 到基础设施的四层架构](Books/src/dgame-architecture.png)

| 程序集 | 所在层 | 职责 |
| --- | --- | --- |
| [DGame.Runtime](GameUnity/Assets/DGame/Runtime) | 框架 / 首包 | 模块生命周期、异步资源、状态机、音频、计时与对象池。 |
| [DGame.Editor](GameUnity/Assets/DGame/Editor) | 编辑器 | 提供 Inspector、工具栏、生成与构建入口，不进入 Player。 |
| [DGame.AOT](GameUnity/Assets/DGame.AOT) | AOT / 首包 | 初始化资源包、获取清单、下载与装载热更程序集。 |
| [GameProto](GameUnity/Assets/Scripts/HotFix/GameProto) | HotFix | Luban 数据类型、Tables 与按需读表的 ConfigSystem。 |
| [GameBattle](GameUnity/Assets/Scripts/HotFix/GameBattle) | HotFix | 战斗域程序集，当前包含战斗日志接口与实现。 |
| [GameLogic](GameUnity/Assets/Scripts/HotFix/GameLogic) | HotFix | 主热更入口、窗口、事件、数据及玩法模块。 |

四层图表达运行职责；真实编译依赖与反射边界见[程序集关系图](Books/2-框架架构与启动流程.md)。AOT 能先于业务启动，因为它按名称反射查找入口，无需静态引用 GameLogic。

## ✨ 相比 TEngine 的核心演进：从素材、译文到 Player

DGame 保留了上游的模块化和热更思路。评估差异时，可以拿同一个主菜单分别问五个问题：谁产出 Prefab？谁维护译文？业务怎么接入？程序如何发现绑定错误？最后用哪一份程序集和资源包出包？

| 一条真实工作流 | DGame 把哪些步骤接在一起 | 从这里验证 |
| --- | --- | --- |
| 本地化 | `TextDefineEditorWindow` 分别处理代码里的 `G.R("…")` 与 Prefab 静态文本；`UITextIDBinder` 可在编辑器预览七种语言，运行时监听切语；动态文字走 `G.R` 与 `ILocalizationModule`。 | [做一次文本提取与绑定](Books/3-4-多语言与本地化工具链.md#extract) |
| UI 生产 | `PSD2UGUIWindow` 生成/更新层级 → `UIComponentReplacer` 与美术交换原生动画组件 → `UIScriptGenerator` 与 `UIBindComponent` 绑定索引。按钮、图片、文本用 `UIButton/UIImage/UIText`；富文本、页签与安全区用 `RichTextItem / SwitchPageMgr / SetUISafeFitHelper`。 | [从 PSD 到可复用窗口](Books/3-3-UI框架与工业化工作流.md#authoring) |
| 可视化配置与分析 | `RedDotTreeEditorWindow` 生成路径常量；序列帧导入配置、`SpineModelHelper` 提供动效资产，`AtlasConfigWindow / AtlasRefWindow / ReferenceFinder` 查合图与引用；在 Play 中观察实例池。 | [红点树](Books/3-5-红点系统与可视化编辑器.md#tree) · [美术与性能工具](Books/3-7-实用模块与美术资产管线.md#art) |
| 编译期生成与诊断 | `DEventInterfaceGenerator` 配 `GameEventAnalyzer` 检查事件签名；`UIControllerGenerator`、`DataCenterModuleGenerator`、`GameInputDefineGenerator`、`FrameSpritePoolGenerator` 分别生成注册、映射或帧池成员。 | [五个生成器与一个分析器](Books/3-2-事件系统与源生成.md#roslyn) |
| 构建与 AI 协作 | `BuildPipelineWindow` 对齐 Luban、HybridCLR/Obfuz、AB 和 Player；`Tools/BuildTools` 提供批处理。两级 AGENTS、共享 skills 与 Unity CLI 将操作绑定到本工程。 | [构建顺序](Books/3-1-资源管理与热更新.md#build) · [AI 验证入口](Books/4-AI协作开发工作流.md) |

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
| 输入 | `GameModule.Input` | GameLogic | [输入组件、上下文与改键](Books/3-7-实用模块与美术资产管线.md#services)；需 `ENABLE_INPUT_SYSTEM` |
| 本地化 | `GameModule.LocalizationModule` | GameLogic | [语言选择和通知](Books/3-4-多语言与本地化工具链.md#language) |
| UI | `GameModule.UIModule` | GameLogic | [窗口栈、Widget 与控制器](Books/3-3-UI框架与工业化工作流.md#windows) |
| 红点 | `GameModule.RedDotModule` | GameLogic | [叶子更新、父节点聚合与绑定](Books/3-5-红点系统与可视化编辑器.md#runtime) |

**不经过 GameModule 的常用入口：** [GameEvent](Books/3-2-事件系统与源生成.md) 派发事件；
[ModelConfigMgr / ClientSaveDataMgr](Books/3-6-配置表与数据存档.md) 管表与存档；
[MemoryPool](Books/3-7-实用模块与美术资产管线.md) 复用普通 C# 对象。路径和类型以 [GameModule.cs](GameUnity/Assets/Scripts/HotFix/GameLogic/GameModule.cs) 为准。

## 💡 30 秒代码风格一览

这个小窗口借用已有 `MainWindow` 的 Prefab 和标题索引，展示如何按窗口生命周期监听切语，并将已有系统邮件红点绑定到一个挂点。示例挂在标题上便于观察；正式界面应在 Prefab 里留独立挂点。业务只写叶子值，徽标负责订阅与解绑。

```csharp
using GameLogic;
using UnityEngine.UI;

public sealed class LocalizedMenu : UIWindow
{
    public override string AssetLocation => "MainWindow";
    private Text title;
    protected override void ScriptGenerator() =>
        title = gameObject.GetComponent<UIBindComponent>().GetComponent<Text>(0);
    protected override void RegisterEvent() =>
        AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ => Draw());
    protected override void OnCreate() => CreateRedDot(RedDotPathDefine.Main.Mail.Id, title.transform);
    protected override void OnRefresh() => Draw();
    private void Draw() => title.text = G.R(TextDefine.ID_LABEL_START_GAME);
    public void OnMailRead() => GameModule.RedDotModule.ClearNodeValue(RedDotPathDefine.Main.Mail.System);
}
```

## 🔄 启动与热更核心时序

```mermaid
sequenceDiagram
    participant S as GameStart.unity
    participant P as AOT 流程
    participant R as YooAsset 资源包
    participant L as LoadAssemblyProcedure
    participant H as GameStart
    participant U as 热更窗口
    S->>P: GameEntry.Awake，启动 LaunchProcedure
    P->>P: SplashProcedure → InitPackageProcedure
    P->>R: 初始化 DefaultPackage
    P->>P: InitResourceProcedure
    P->>R: 请求版本，更新 Manifest
    opt HostPlayMode 且不边玩边下
        P->>R: CreateDownloaderProcedure 检查待下载量
        opt 存在补丁且用户确认下载
            P->>R: DownloadFileProcedure 下载资源
        end
        R-->>P: DownloadOverProcedure 记录版本
    end
    P->>P: PreloadProcedure
    P->>L: 等待代码与元数据准备完成
    alt EditorSimulateMode 或未启用热更
        L->>L: 查找当前 AppDomain 中的业务程序集
    else 启用热更且从包运行
        L->>R: 读 HotFix DLL；非 Editor 另加载 AOT 元数据
        R-->>L: TextAsset，补元数据并加载程序集
    end
    L->>P: 切换 StartGameProcedure，隐藏启动 UI
    L->>H: 反射 GameStart.Entrance
    H->>H: GameEventLauncher.Init()，初始化语言
    H->>U: GameModule.UIModule.ShowWindow（MainWindow）
```

关键的两处源码是 [LoadAssemblyProcedure](GameUnity/Assets/DGame.AOT/Procedure/LoadAssemblyProcedure.cs) 和 [GameStart](GameUnity/Assets/Scripts/HotFix/GameLogic/GameStart.cs)。
最后一个 AOT 状态关闭启动 UI；真正反射调用业务方法的是加载器。`GameModule.UIModule.ShowWindow<MainWindow>()` 则在热更侧执行。

## 🖼️ 工程实景预览

![Edit Mode 下的 GameStart 层级与模块 Inspector](Books/src/unity-editor-overview.png)

*编辑态：从 GameEntry 看 RootModule；从它的 ResourceModuleDriver 子对象看模拟模式与 DefaultPackage。*

![Play Mode 下的真实首屏、Console 和模拟模式](Books/src/unity-playmode-runtime.png)

*运行态：同一次 Play 的竖屏主菜单与 `Entrance GameStart` 日志。语言下拉框是可以直接验证的 UI 交互。*

![文本处理工具：代码文本、Prefab 绑定与运行时对照](Books/src/unity-localization-tools.png)

*内容生产：同一份译文，开始按钮由业务刷新，退出按钮靠 Binder 刷新。窗口里输出的是交给策划的文本文件；翻译数据经 Luban 导出后才能在游戏中读到。*

<a id="quick-start"></a>

## 🚀 5 分钟快速开始

| 环境 | 要求 / 用途 |
| --- | --- |
| Unity | [2022.3.62f3](GameUnity/ProjectSettings/ProjectVersion.txt)，用 Unity Hub 打开工程。 |
| C# | .NET Standard 2.1 API 兼容级别；.NET SDK 用于解决方案构建和 Luban 工具。 |
| 平台 | 本地以 Editor 模拟运行；Windows、Android、iOS 有对应构建入口。 |
| IDE | Visual Studio 或 JetBrains Rider，使用 Unity 生成的工程文件。 |

**1. 克隆仓库**

```bash
git clone https://github.com/AmaniDawn/DGame.git
cd DGame
```

**2. 打开 Unity 工程**

在 Unity Hub 添加克隆目录下的 `GameUnity`。第一次等待包恢复与资源导入，确认 Console 没有编译错误。

**3. 运行启动场景**

打开 [Assets/Scenes/GameStart/GameStart.unity](GameUnity/Assets/Scenes/GameStart/GameStart.unity)。
确认资源模式为 `EditorSimulateMode`，点击 Play。看到主菜单、Console 出现 `Entrance GameStart` 即可；再次点击 Play 退出。

**4. 需要验证热更时再打包**

从 [UpdateSettings.asset](GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset) 查程序集和资源地址。
编辑器的 `DGame Tools/Build/打包工具窗口` 是构建入口。[快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md) 列出安装器、DLL 复制、AB 与整包的顺序。

> 本地模拟不要求预先构建补丁。要验证线上更新链路，应在匹配的 Player 中测试远端清单、下载和程序集装载。

第一次修改可以从[主窗口手写逻辑](GameUnity/Assets/Scripts/HotFix/GameLogic/UI/Main/MainWindow.cs)开始：切换语言时，窗口收到事件后重新读取按钮文案。这条路径能同时观察 UI、事件和配置消费。

<a id="books"></a>

## 📚 文档导航：11 篇工程手册

| 分组 | 手册 | 读完能做什么 |
| --- | --- | --- |
| 基础与架构 | [0 · 框架介绍与 TEngine 演进](Books/0-框架介绍与TEngine演进.md) | 按工程边界、内容交付和维护成本选型。 |
| 基础与架构 | [1 · 快速开始与编辑器工具](Books/1-快速开始与编辑器工具.md) | 五分钟跑通首屏，十分钟验证一次热更侧改动；从真实菜单找到工具。 |
| 基础与架构 | [2 · 框架架构与启动流程](Books/2-框架架构与启动流程.md) | 给新功能选程序集，跟踪 11 个状态与热更交接。 |
| 核心与热更 | [3-1 · 资源管理与热更新](Books/3-1-资源管理与热更新.md) | 配对持有与释放，准备同平台的 DLL、AB 和 Player。 |
| 核心与热更 | [3-2 · 事件系统与源生成](Books/3-2-事件系统与源生成.md) | 对照事件签名、清理监听，识别五个生成器与一个分析器。 |
| 商业化管线与专题 | [3-3 · UI 框架与工业化工作流](Books/3-3-UI框架与工业化工作流.md) | 从 PSD 层级、动画协作到索引绑定、窗口与 Widget。 |
| 商业化管线与专题 | [3-4 · 多语言与本地化工具链](Books/3-4-多语言与本地化工具链.md) | 分段提取代码和静态文本，预览并验证运行时切语。 |
| 商业化管线与专题 | [3-5 · 红点系统与可视化编辑器](Books/3-5-红点系统与可视化编辑器.md) | 配置树、产出路径、让父节点聚合叶子的未读数。 |
| 商业化管线与专题 | [3-6 · 配置表与数据存档](Books/3-6-配置表与数据存档.md) | 追踪懒加载、角色 ID 回落与本地数据迁移。 |
| 商业化管线与专题 | [3-7 · 实用模块与美术资产管线](Books/3-7-实用模块与美术资产管线.md) | 管理 FSM、计时器、池和输入；制作序列帧并查图集引用。 |
| AI 协作 | [4 · AI 协作开发工作流](Books/4-AI协作开发工作流.md) | 选技能、绑定 Editor、填写可复核的任务记录。 |

## 📁 项目目录结构

```text
DGame/
├── AGENTS.md                    仓库规则与授权范围
├── .agents/                     共享技能、任务模板与验证脚本
├── Books/                       开发专题；src/ 存放文档图片
├── GameConfig/                  Luban 数据源、模板与导表脚本
├── Tools/                       构建工具、源生成器与 Luban 工具
└── GameUnity/
    ├── AGENTS.md                Unity 工程规则
    ├── Packages/                工程依赖与内嵌 Pipeline
    ├── ProjectSettings/         工程版本、平台与 Player 设置
    └── Assets/
        ├── DGame/               Runtime 框架及 Editor 工具
        ├── DGame.AOT/           GameEntry、Launcher、Procedure
        ├── Scripts/HotFix/      GameProto、GameBattle、GameLogic
        ├── Scenes/GameStart/    启动场景
        ├── BundleAssets/        YooAsset 收集的业务资源与配置
        ├── Resources/           Unity Resources 资源
        ├── Plugins/             第三方组件
        └── YooAsset/            资源收集与构建设置
```

## 🤖 AI 协作与验证入口

先读 [AGENTS.md](AGENTS.md)；操作 Unity 工程再读 [GameUnity/AGENTS.md](GameUnity/AGENTS.md)。源码、配置与 Editor 分别走对应的共享技能。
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
| **Fantasy** | 源于 ETServer 但极为简洁、易于上手的商业级 C# 服务器框架（`DGame_Fantasy` 接入 Fantasy2.0 / 新版 `DGame_Fantasy_Next` 接入 Fantasy-Next） | [GitHub](https://github.com/qq362946/Fantasy) |

## 🤝 开源协议

DGame采用 [MIT License](LICENSE) 开源协议发布。
