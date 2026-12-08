# 移除 Fantasy-Next 分支的 GameBattle 本地 ECS

- ID：20261208-next-remove-battle-ecs
- 负责人：Codex；分支：`DGame_Fantasy_Next`，基线：`2cf9de4e`
- 状态：源码删除和离线检查完成；当前工程的 Editor 验证待补

## 目标与验收

删除本地 ECS 的跟踪源码、Unity 元数据、专用生成器工程和导入的 DLL。核对是否有遗漏的源码、资源 GUID、解决方案项和热更产物；对其他可清理项给出依据。

## 范围与决策

1. 用户体验：保留现有房间和战斗推送订阅。本分支的客户端逐帧模拟尚未接入。
2. 开发体验：仅删除 GameBattle 的 ECS 和生成器；核查程序集边界、两端实际消费的热更类型。
3. Agent 使用体验：手册区分 GameBattle 分析器和 Fantasy-Next 的协议注册生成器。

## 授权

按本次请求切换分支并沿用本会话确认的离线删除方式。额外依赖仅核查，不改包依赖、热更清单或二进制发布产物。

## 实施与证据

- 删除前检查了未跟踪文件和本地改动。最终删除集恰为本地 ECS、文件夹元数据和专用生成器工程下的 45 个跟踪文件；已删除的 25 个 Unity GUID 在其余跟踪文本中均无引用。生成器项目 GUID、注册方法和旧路径也没有残留的有效引用。
- 从解决方案移除生成器及四条项目配置，并将独立分析器的原失效路径指回它的实际工程。`dotnet sln "Tools/Generate Tools/SourceGenerator/SourceGenerator.sln" list` 列出七项，逐一核对 .csproj 均存在。
- 剩余 GameBattle 源码仅有 BLogger、ILogger：用 PowerShell `Add-Type -Path` 将两份源码一起独立编译通过。这不替代 Unity 的程序集编译。
- `git diff --check` 通过；`python .agents/scripts/workflow.py verify --profile docs` 的结构检查和工作流单测通过。报告：`.agents/runs/20261208T090210Z-ebbe7556/report.md`。

## 剩余风险

- **可清理的引用**：GameBattle.asmdef 的 DGame.FixedPoint 原用于 World 和 UpdateContext；剩余日志源码既不需要它，也不需要已无直接使用的 GameProto。可单独清理两条引用，保留实际提供定点物理、协议的程序集。
- **日志候选**：未发现 BLogger 的剩余业务调用或 DefaultBLoggerHelper 的实例化。若不再保留战斗日志，可成组清理这两个日志类型、GameLogic/BattleSys/Log 的适配器和 DGameLogHelper 的两处文件名过滤。这样会移除 GameBattle 最后的 C# 源码；应同步处理 GameLogic.asmdef、MainPage/LoadingUI 生成脚本的 using 和热更清单。
- **包内验证**：Mono.Cecil 只读检查本分支跟踪的 GameBattle.dll.bytes：GameBattle 命名空间有 40 个顶级类型，除 BLogger、ILogger 外其余 38 个属于已删 ECS。GameLogic.dll.bytes 对它唯一的类型引用为 GameBattle.ILogger。UpdateSettings 仍加载 GameBattle.dll。真正移除包内 ECS 需为目标平台重新生成并核验热更产物，不能单删 DLL。
- **保留**：GameBattleAssemblyAnalyzer 对整个战斗程序集执行 BATTLE001 诊断。Fantasy-Next.Unity.SourceGenerator、业务和协议程序集的 csc.rsp 服务于联网注册；BattleNetMgr 的四条推送订阅和服务端房间逻辑独立于本地 ECS。
- Unity CLI 对当前 GameUnity 的 `editor status` 返回 `EDITOR_NOT_RUNNING`；本次未运行 Editor 编译、PlayMode 或热更构建。基线中的 GameBattle/Log.meta、Log/BLogger.cs.meta 和 DGame/FixedPoint.meta 已有合并标记，补验导入时需核对正确 GUID，本次没有改动。
