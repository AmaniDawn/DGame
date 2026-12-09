<!-- 上游来源：Docs/00-Installation/01-Package.md；客户端段落已按 DGame 工程适配。 -->

# 通过包管理器安装

Fantasy-Next 按运行端分成三个包，按你的项目选一个装上即可。需要调试或修改框架源码时，看 [通过源码安装](install-source.md)。

## 包一览

下表列出上游分发形式。DGame 的 Unity 客户端使用已接入的热更源码副本；独立 .NET 工具与服务端才使用对应的 NuGet 包。

| 包 | 用途 | 要求 | 安装 |
|----|------|------|------|
| `Fantasy-Next.Server` | 服务器 | .NET 10 / 11（`net10.0`、`net11.0`） | NuGet |
| `Fantasy-Next.DotNet` | .NET 客户端：机器人、压测、工具 | .NET 10 / 11（`net10.0`、`net11.0`） | NuGet |
| `com.fantasy.next.unity` | Unity 客户端 | Unity 2022.3.62f1+ | OpenUPM |
| `com.fantasy.next.unity.entitas` | Unity 客户端的实体系统（可选），依赖 `com.fantasy.next.unity` | Unity 2022.3.62f1+ | OpenUPM |

> **注意**：前三个包同一个项目及其依赖链上只能引用一个。`com.fantasy.next.unity.entitas` 是 Unity 客户端的附加包，和 `com.fantasy.next.unity` 一起装。

## 服务器与 .NET 客户端

两个包都发布在 [nuget.org](https://www.nuget.org/)，服务器项目装 `Fantasy-Next.Server`，客户端项目装 `Fantasy-Next.DotNet`。任选一种方式：

### 方式一：Rider

1. 在 **Solution Explorer** 中右键要安装的项目，选择 **Manage NuGet Packages**。
2. 在 NuGet 窗口的搜索框输入 `Fantasy-Next.Server`（客户端输入 `Fantasy-Next.DotNet`）。
3. 选中搜索结果，在右侧选择版本（默认最新版）。
4. 点击项目名旁边的 **+** 按钮安装，在手动编译一下工程或解决方案。

### 方式二：Visual Studio

1. 在 **解决方案资源管理器** 中右键要安装的项目，选择 **管理 NuGet 程序包**。
2. 切换到 **浏览** 选项卡，搜索 `Fantasy-Next.Server`（客户端搜索 `Fantasy-Next.DotNet`）。
3. 选中搜索结果，在右侧选择版本，点击 **安装**，再手动编译一下工程或解决方案。

### 方式三：VS Code

需要安装 **C# Dev Kit** 扩展。

1. 按 `Ctrl+Shift+P`（macOS 为 `Cmd+Shift+P`），输入并选择 **NuGet: Add NuGet Package...**。
2. 输入 `Fantasy-Next.Server`（客户端输入 `Fantasy-Next.DotNet`），回车搜索。
3. 选中包，再选择版本，按提示选择要安装到的项目，再手动编译一下工程或解决方案。

### 方式四：命令行

在项目目录下执行：

```bash
dotnet add package Fantasy-Next.Server    # 服务器项目
dotnet add package Fantasy-Next.DotNet    # 客户端项目
```

### 安装后

项目需要开启 `<ImplicitUsings>enable</ImplicitUsings>`，生成的代码依赖隐式 using。业务拆成多个项目（入口 → Hotfix → Entity）时，只在最底层项目安装一次，上层通过项目引用间接获得。

包会自动完成以下配置，不需要改 csproj：

- 定义 `FANTASY` 编译符号，并把源码生成器带给直接和间接引用的项目。
- 再手动编译一下工程或解决方案，包会创建 `Fantasy.jsonc` 并同步 `Fantasy.schema.json`。已有的 `Fantasy.jsonc` 会保留，并随构建和发布复制到输出目录。

如果要在编译前编辑配置，安装并还原包后，在服务器入口项目目录执行 `dotnet msbuild -t:FantasyInitConfig` 即可生成这两个文件。多目标项目请指定其中一个框架，例如追加 `-p:TargetFramework=net11.0`。

## Unity 客户端

DGame 的 Unity 框架源码已在 `GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity`，不需要在 Package Manager 再装一份。热更程序集由 `GameClient.InitAsync` 初始化，不要求在编辑器菜单登记；示例见[启动流程](startup-unity.md)。

## 升级

服务端 NuGet 包与独立协议导出工具的版本应一起核对；Unity 源码副本保持上游原版无本地补丁，升级时直接覆盖同步并核对 `GameClient.cs` 集成点与热更程序集注册。先确认任务授权的目标版本及影响范围，不把普通业务任务当作升级授权。

## 下一步

- [启动服务器](startup-server.md)：用默认配置把服务器跑起来，并理解配置为什么这样写。
- [启动 .NET 客户端](startup-dotnet-client.md) / [启动 Unity 客户端](startup-unity.md)：连上服务器。
