# 启动 DGame Fantasy 服务端

## 1. 入口代码

由服务器入口注册本进程使用的程序集，然后启动 Host。示例：

```csharp
using Fantasy.Generated;

await new Entity_AssemblyInitializer().Initialize();
await new Hotfix_AssemblyInitializer().Initialize();
await new Main_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

### 初始化类的名字

生成器用程序集名生成 `<程序集名>_AssemblyInitializer`，其中的点和短横线替换为下划线。例如 `Example.Game` 对应 `Example_Game_AssemblyInitializer`。

### 多个程序集

每个含协议、处理器或系统的服务端程序集都要在 `Host.Run` 之前完成初始化。独立机器人在自己的进程初始化客户端程序集；Unity 游戏启动与收发见[客户端示例](../../fantasy-unity/SKILL.md)。

## 2. 部署配置与入口

DGame 的业务配置包含 Operations、Authentication、Address、Gate 和 Game。Unity 先通过 KCP 连 Authentication，取得认证和选服信息后再连接所选 Gate；Game 由 Gate 从内网调用。地址、端口和数据库依部署配置提供，不要把其他项目的模板配置覆盖到现有工程。

## 3. 启动

在具备开发数据库和本工程运行配置的环境中，从仓库根目录执行：

```powershell
Set-Location GameServer/Server/Main
dotnet run --no-launch-profile -- -m Develop
```

Develop 在同一系统进程中运行配置的逻辑进程。`Startup Complete` 证明对应进程启动，不等同于认证、进房或推送已经成功；业务改动用相应的调用验收。直接运行 dll 时使用输出目录中的配置。

## 4. 部署时的启动方式

Release 使用 `-m Release -p <进程 ID>` 启动指定的逻辑进程。启动参数、配置字段及服务间通信分别见[命令行](command-line.md)、[配置](configuration.md)与[服务器间通信](inner-messaging.md)。
