# 红点系统

> **适用场景**：RedDotModule、RedDotNode、RedDotItem、RedDotTreeSchema、RedDotPathDefine、红点 UI 绑定 | **关联文档**：[ui-lifecycle.md](ui-lifecycle.md)、[ui-patterns.md](ui-patterns.md)

## 核心类与真源

| 文件 / 类 | 职责 |
|----|------|
| `RedDotTreeSchema.cs` | **红点树唯一真源**（声明式嵌套类 + `[RedDotTree]` / `[RedDotNode]`），直接编辑代码保存即可生效 |
| `RedDotTreeGenerator.dll` | Roslyn `IIncrementalGenerator`（源码位于 `Tools/Generate Tools/SourceGenerator/RedDotTreeGenerator`），编译期自动生成 `RedDotPathDefine` 嵌套常量、静态扁平拓扑表与 `RedDotModule` partial 接入，并对重名/保留名冲突直接报编译错误（`RDD001`/`RDD002`） |
| `RedDotModule` | `Singleton<RedDotModule>, ILateUpdate`：扁平静态数组 `O(1)` 寻址 + 溢出动态节点字典 + 帧末脏标记合批 + `Reset()` 原地复用 0 GC |
| `RedDotNode` | 静态子节点切片 + `Sum`/`Or`/`Max` 增量聚合 + 零 GC 单槽/懒列表监听 |
| `RedDotItem` | UIWidget 红点控件：差量刷新零多余 `SetActive`（消除 Canvas Rebuild）+ `0..99`/`99+` 静态字符串缓存 |

## 新增或修改红点节点

直接编辑 `GameUnity/Assets/Scripts/HotFix/GameLogic/Module/RedDotModule/RedDotTreeSchema.cs` 并保存：
- 分支节点声明为 `public static class Xxx`，叶子节点声明为 `public const int Xxx = 0;`，并标注 `[RedDotNode("描述", RedDotType.X, RedDotAggregateStrategy.Y)]`。
- Roslyn Source Generator 会在编译期自动生成 `RedDotPathDefine`。

## 初始化与帧末合批

`RedDotModule.OnInit()` 调用由 Source Generator 实现的 `RegisterAllStaticNodes()`，基于编译期静态表直建扁平数组（零字符串拼接）；后续调用 `Reset()` 会原地重置复用静态节点数组（0 GC）。

业务访问：

```csharp
GameModule.RedDotModule.SetValue(RedDotPathDefine.Main.Mail.System, 1);
GameModule.RedDotModule.ClearNodeValue(RedDotPathDefine.Main.Mail.System);
```

- `RedDotPathDefine` 提供嵌套静态类 + `const int`，例如 `RedDotPathDefine.Main.Mail.System`、`RedDotPathDefine.Main.Bag.Item`、`RedDotPathDefine.Main.Mail.Id`。
- **写后即读一致**：同一帧 `SetValue` 后立刻调用 `GetValue` / `IsShow` 会立即返回最新聚合值。
- **帧末合批通知**：UI / 节点监听回调默认在帧末 `RedDotModule.OnLateUpdate()` 统一合并派发（同一帧修改多个叶子节点，祖先节点仅回调一次；帧内变回原值时跳过无意义回调）。极端场景需要同帧立即触发回调时可显式调用 `GameModule.RedDotModule.FlushDirty()`。

## UI 绑定

`CreateRedDot` 和 `CreateRedDotAsync` 是 `UIBase` 方法，`UIWindow` / `UIWidget` 内可直接调用；它们内部用 `CreateWidgetByType<RedDotItem>` / `CreateWidgetByTypeAsync<RedDotItem>` 创建控件并调用 `RedDotItem.Init(redDotNodeID)`。

```csharp
var redDot = CreateRedDot(RedDotPathDefine.Main.Mail.System, parent);
var redDot = await CreateRedDotAsync(RedDotPathDefine.Main.Bag.Item, parent);
```

`RedDotItem.Init(int redDotNodeID)` 会监听节点变化，并在 `OnDestroy` 移除监听。

## 节点类型与聚合策略

- 节点类型：`RedDotType.Dot`（普通红点）、`RedDotType.Number`（数字红点，超过 99 显示 `99+`）、`RedDotType.New`（NEW 标签）、`RedDotType.Custom`（枚举值 `100`）。
- 聚合策略（`RedDotAggregateStrategy`）：
  - `Sum`：子节点值求和（`O(1)` 差值增量维护）。
  - `Or`：任一子节点大于 0 则父节点为 1（`O(1)` 非零计数维护）。
  - `Max`：取子节点最大值（上升 `O(1)`，最大值下降按深度结算）。

## 常见错误

| 错误 | 正确做法 |
|------|----------|
| UI 手动监听节点后忘记移除 | 使用 `CreateRedDot` 创建 `RedDotItem` |
| 业务代码散落字符串路径 | 优先使用 `RedDotPathDefine` ID |
| 对非叶子节点直接 `SetValue` | 只设置叶子节点，父节点由聚合策略计算 |
| 测试中 `SetValue` 后未等帧末就断言回调已触发 | EditMode 或同步测试中显式调用 `GameModule.RedDotModule.FlushDirty()` 或 `OnLateUpdate()` |
