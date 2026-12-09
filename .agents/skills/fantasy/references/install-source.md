<!-- 上游来源：Docs/00-Installation/02-Source.md；客户端段落已按 DGame 工程适配。 -->

# 通过源码安装

下面的克隆与项目引用示例用于明确需要源码开发的新 .NET 工程。DGame 已有服务端使用 NuGet，Unity 使用热更源码副本；现有 Unity 工程的做法见第 3 节。

## 1. 克隆仓库

```bash
git clone https://github.com/qq362946/Fantasy.git FantasyNext
```

克隆到哪里都可以。下文假设目录结构如下，`FantasyNext/` 与你的解决方案目录同级：

```text
Work/
├── FantasyNext/                  ← 克隆的框架仓库
└── MyGame/                       ← 你的解决方案
    ├── MyGame.sln
    └── MyGame.Server/
        └── MyGame.Server.csproj
```

> **注意**：下文中出现的 `..\..\FantasyNext\` 都是按上面这个结构写的，表示从 `MyGame.Server.csproj` 所在目录往上两级到 `Work/`，再进入 `FantasyNext/`。你的目录结构不同时，要改成**从你自己的 csproj 所在目录到克隆目录**的相对路径。例如仓库克隆在 `MyGame/ThirdParty/FantasyNext`，就写成 `..\ThirdParty\FantasyNext\`。

## 2. .NET 项目

框架和源码生成器在仓库中的位置：

| | 框架项目 | 源码生成器项目 |
|--|----------|----------------|
| 服务器 | `Packages\Server\Fantasy-Next.Server\Fantasy-Next.Server.csproj` | `Packages\Server\Fantasy-Next.SourceGenerator\Fantasy-Next.SourceGenerator.csproj` |
| .NET 客户端 | `Packages\Client\DotNet\DotNet\Fantasy-Next.DotNet.csproj` | `Packages\Client\DotNet\DotNet.SourceGenerator\Fantasy-Next.DotNet.SourceGenerator.csproj` |

每个直接或间接引用框架的项目（例如 Entity、Hotfix 这类类库）都这样配置。以服务器为例，客户端换成上表中客户端的两个项目：

```xml
<PropertyGroup>
  <ImplicitUsings>enable</ImplicitUsings>
  <DefineConstants>$(DefineConstants);FANTASY</DefineConstants>
  <!-- 从本 csproj 所在目录到克隆目录的相对路径，按你的目录结构修改，末尾保留 \ -->
  <FantasyNextRoot>..\..\FantasyNext\</FantasyNextRoot>
</PropertyGroup>

<ItemGroup>
  <ProjectReference Include="$(FantasyNextRoot)Packages\Server\Fantasy-Next.Server\Fantasy-Next.Server.csproj" />
  <ProjectReference Include="$(FantasyNextRoot)Packages\Server\Fantasy-Next.SourceGenerator\Fantasy-Next.SourceGenerator.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false"
                    SetTargetFramework="TargetFramework=netstandard2.0" />
</ItemGroup>
```

已通过其他项目间接引用框架的类库，可以省略第一行框架项目的引用，但 `FANTASY` 和生成器引用不能省。漏配不会报错，只是这个程序集的协议和消息处理器不会注册。Debug/Release 条件组里单独写了 `DefineConstants` 的，也要加上 `FANTASY`。

`FantasyNextRoot` 只是为了让你只改一处路径，`Packages\...` 后面的部分是仓库内的固定位置，不要改。各项目目录深度不同时，每个 csproj 的 `FantasyNextRoot` 要分别按自己的位置写。

### 服务器入口项目：配置文件

1. 把仓库里的 `Packages/Server/Config/Fantasy.jsonc` 复制到项目目录，`$schema` 改成从 `Fantasy.jsonc` 所在目录到仓库里 `Packages/Server/Config/Fantasy.schema.json` 的相对路径（按上面的目录结构是）：

   ```jsonc
   "$schema": "../../FantasyNext/Packages/Server/Config/Fantasy.schema.json",
   ```

2. 在 csproj 中让它复制到输出目录：

   ```xml
   <ItemGroup>
     <None Update="Fantasy.jsonc">
       <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
       <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
     </None>
   </ItemGroup>
   ```

构建通过，且输出目录里有 `Fantasy.jsonc`，即安装完成。

## 3. Unity 项目

DGame 已将 Unity 框架源码放在 `GameUnity/Assets/Scripts/HotFix/Fantasy-Next.Unity`，业务访问 `GameClient.Instance`，不向 `manifest.json` 添加本地包。核对 `GameProto`、`GameLogic` 的 `csc.rsp` 及热更程序集初始化，详见[DGame 启动链路](startup-unity.md)。

## 4. 升级

升级本工程的源码副本时，从上游 `Packages/Client/Unity` 直接覆盖同步即可（收发日志与推送监听均由 `GameClient` 基于原生 `Session` API 承接，框架目录无本地补丁），再验证程序集初始化、收发日志与推送重绑。上面的 .NET 源码引用方式不用于重新安装已通过 NuGet 引入的 DGame 服务端。

## 下一步

- [启动服务器](startup-server.md)：用默认配置把服务器跑起来，并理解配置为什么这样写。
- [启动 .NET 客户端](startup-dotnet-client.md) / [启动 Unity 客户端](startup-unity.md)：连上服务器。
