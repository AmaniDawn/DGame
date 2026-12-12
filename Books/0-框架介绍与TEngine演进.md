# 框架介绍与 TEngine 演进

[← 首页](../README.md) · [手册目录](../README.md#books) · [1-快速开始与编辑器工具 →](1-快速开始与编辑器工具.md)

DGame 面向需要同时维护首包、可更新客户端逻辑和策划表的 Unity 项目。判断代码应该放在哪里，可以先问两个问题：**它必须在资源包就绪前运行吗？谁负责在它不用时释放它？** 前一个决定程序集边界，后一个决定模块接口。

## 用切换语言读懂一次完整协作

在首页选择另一种语言时，[MainWindow](../GameUnity/Assets/Scripts/HotFix/GameLogic/UI/Main/MainWindow.cs) 调用 `GameModule.LocalizationModule.SetLanguage`。语言模块发出带整型语言索引的接口事件，窗口刷新文案，从 `TextDefine` 对应的 Luban 配置取得新文本。配置、事件和显示各有自己的负责人；语言模块不必知道窗口是否打开。

```mermaid
flowchart LR
    A["MainWindow 下拉框"] --> B["ILocalizationModule"]
    B --> C["ILocalization.OnLanguageChanged"]
    C --> D["MainWindow.RefreshUI"]
    D --> E["G.R 与 TextConfigMgr"]
    E --> F["TbTextConfig"]
```

```csharp
using GameLogic;
using GameProto;

public static class LanguageChoice
{
    public static bool SelectEnglish() =>
        GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
}
```

## 从 TEngine 到 DGame：同一件事，现在怎样做

[TEngine](https://github.com/ALEXTANGXIAO/TEngine) 提供了模块化、资源、热更和流程的基础。下表比较两套工程的实现与使用方式，不把上游已有的接口、绑定工具或第三方库算作 DGame 首创。项目维护者称新增功能在商业化游戏及百万 DAU 项目中得到过验证；这描述的是项目经验，不是本仓库附带的负载测试结果。

| 主题 | TEngine 的对应实现 | DGame 当前的取舍与调用后果 |
| --- | --- | --- |
| 计时 | `ITimerModule.AddTimer` 返回整型 ID | [IGameTimerModule](../GameUnity/Assets/DGame/Runtime/Module/GameTimer/IGameTimerModule.cs) 返回 `GameTimer`；可控制暂停、重置、有限次数循环与非缩放时间。所有者负责取消尚在运行的计时器。 |
| 本地化 | Runtime 已有 `ILocalizationModule` / `LocalizationModule` | DGame 的[接口与实现](../GameUnity/Assets/Scripts/HotFix/GameLogic/Module/LocalizationModule)在 **GameLogic**。语言选择、生成的 `LocalAreaType`、接口事件和表文本一起工作。 |
| 托管对象复用 | `MemoryPool` / `MemoryCollection` | [MemoryPool](../GameUnity/Assets/DGame/Runtime/Core/MemoryPool) 用 `Spawn` / `Release` 表达所有权；按类型由 `MemoryCollector` 维护队列和统计，可批量归还。 |
| 跨模块事件 | `GameEventMgr` 管理游戏事件 | [EventMgr](../GameUnity/Assets/DGame/Runtime/Core/GameEvent/EventMgr.cs) 管接口代理，`EventDispatcher` 管回调分发；热更业务用生成的强类型代理。 |
| 帧驱动 | `IUpdateDriver` / `UpdateDriver` | [IMonoDriver](../GameUnity/Assets/DGame/Runtime/Module/MonoDriver/IMonoDriver.cs) 收口 Unity 生命周期回调；普通逐帧模块由 `ModuleSystem` 更新。 |
| 日志 | `Log` / `GameFrameworkLog` | [DLogger](../GameUnity/Assets/DGame/Runtime/Core/DGameLog/DLogger.cs) 是调用入口；Editor 的日志菜单可调整分级输出。排查启动时应同时检查日志级别。 |
| UI 节点 | 上游也有 `UIBindComponent` | DGame 的[绑定组件](../GameUnity/Assets/Scripts/HotFix/GameLogic/Module/UIModule/AutoBindComponent)配合分部类、索引和扩展控件；主窗口的生成文件负责取节点，手写文件负责业务。 |

## 选型参考：TEngine vs DGame

对照[上游能力说明](https://github.com/ALEXTANGXIAO/TEngine)，用同一个需求比较实际接入成本。上游已有 UI 生成、资源缓存、Luban、HybridCLR 和 AI 工作流；未在表里列出并不表示它不支持。

| 维度 | TEngine 的评估点 | DGame 的评估点 |
| --- | --- | --- |
| 接入已有工程 | 按上游模块接口、启动示例和资源缓存策略试接一个已有功能。 | 六个核心 asmdef 与反射入口设定热更边界；先检查调用方是否依赖旧签名。 |
| 策划与美术交付 | 检验上游 UI 生成和配置工具是否契合团队现有切图与翻译流程。 | 用同一面板走 PSD 导入、原生组件做动画、索引绑定、文本提取和编辑器预览。 |
| 玩法协作 | 现有代码已依赖上游事件接口时，保留它可以少改调用点。 | 在红点树配置一条邮件路径，业务写叶子，窗口绑定父节点，检验自己的聚合需求。 |
| 构建与多人维护 | 按上游的安装器、打 DLL、构建 AB 和 AI 技能执行一轮。 | 用统一窗口分开准备 DLL、AB、Player；两级 AGENTS 与项目技能提供本仓库的约束和验证。 |

### 项目内的商业化生产工具

| 交付方 | 输入 → 工具 → 可检验的结果 |
| --- | --- |
| 客户端与翻译 | [文本处理窗口](3-4-多语言与本地化工具链.md#extract)将代码与 Prefab 静态字分段提取；导表后用 `UITextIDBinder` 预览七语，在主菜单验证切语。 |
| UI 美术与开发 | [UI 生产流程](3-3-UI框架与工业化工作流.md#authoring)连接 PSD、组件往返、自动绑定和生成的 partial 类。 |
| 玩法与技术美术 | [红点树](3-5-红点系统与源生成.md#tree)在编译期生成路径与静态拓扑表；[序列帧、Spine、图集与引用分析](3-7-实用模块与美术资产管线.md#art)处理动效素材、合图和查引用。 |
| 框架开发 | [六个生成器与一个分析器](3-2-事件系统与源生成.md#roslyn)：`DEventInterfaceGenerator`、`UIControllerGenerator`、`DataCenterModuleGenerator`、`GameInputDefineGenerator`、`FrameSpritePoolGenerator`、`RedDotTreeGenerator` 提供生成代码；`GameEventAnalyzer` 检查监听签名。 |
| 构建与自动化 | [打包窗口与批处理](3-1-资源管理与热更新.md#build)串接 Luban、HybridCLR/Obfuz、YooAsset；[AI 协作](4-AI协作开发工作流.md)记录目标、授权、工程身份与证据。 |

## 模块分布：先选层，再选工具

| 位置 | 适合放什么 | 代表实现 |
| --- | --- | --- |
| [Runtime](../GameUnity/Assets/DGame/Runtime) | 首包稳定、可跨玩法复用的能力 | 资源引用回收、通用对象池与 GameObject 池、GameTimer、Fsm、基于 Playables 的动画、音频与场景 |
| [AOT](../GameUnity/Assets/DGame.AOT) | 热更代码尚未可用时就要执行的工作 | 启动 UI、资源模式判断、版本和清单、下载、AOT 元数据及热更装载 |
| [GameLogic](../GameUnity/Assets/Scripts/HotFix/GameLogic) | 可随业务更新的模块与界面 | 数据中心、客户端存档、输入、红点树、序列帧、GM、引导、文本、UI 扩展和滚动列表的使用 |
| [Editor](../GameUnity/Assets/DGame/Editor) | 作者操作与资源生产，不进入 Player | 工具栏、图集、Spine 辅助、Luban 入口、HybridCLR 和构建窗口 |
| [源生成器](../Tools/Generate%20Tools/SourceGenerator) | 把声明变为可编译的注册代码 | 事件代理、UI 控制器、数据中心模块、输入定义、序列帧及红点树相关生成器 |

`GameModule` 是热更侧门面，不是所有系统的容器：计时走 `GameModule.GameTimerModule`，配置走 `ModelConfigMgr.Instance` 等管理器，托管内存复用走静态 `MemoryPool`。模块地址和 API 以[架构专题](2-框架架构与启动流程.md)为索引。

## 与服务器怎样分工

默认 `main` 可以独立演示客户端首屏。[GameClient](../GameUnity/Assets/Scripts/HotFix/GameLogic/DataCenter/GameClient.cs) 里保留了连接、消息和 RPC 的接口位置，若干方法体为空，不能据此宣称已接通服务器。需要前后端联调时，Fantasy 接入对应两条分支：[DGame_Fantasy](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy)（Fantasy2.0）以及新版 [DGame_Fantasy_Next](https://github.com/AmaniDawn/DGame/tree/DGame_Fantasy_Next)（Fantasy-Next）；联调时按服务端版本选用对应分支，对齐协议与生成物，并与 [Fantasy](https://github.com/qq362946/Fantasy) 对齐。维护者将 TEngine 的 Fantasy 接入定位为较精简的基线，DGame 的对应线侧重项目细节和实用工具；两条线的工程结构不要互套。

| 容易误判 | 阅读或验证办法 |
| --- | --- |
| 把所有业务模块放进 Runtime | 问它是否必须在热更 DLL 加载前使用；界面、表消费和玩法优先选 HotFix。 |
| 把生成器当成运行时反射扫描 | 阅读生成器的 `AddSource` 和业务入口调用；改声明或生成器，不改编译产物。 |
| 把编辑器体验等同于上线验证 | 模拟、远程清单、目标平台 AOT 各自验证；[快速开始](1-快速开始与编辑器工具.md)只要求本地首屏。 |

---

[← 首页](../README.md) · [手册目录](../README.md#books) · [1-快速开始与编辑器工具 →](1-快速开始与编辑器工具.md)
