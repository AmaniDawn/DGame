using Fantasy;
using Fantasy.Assembly;
using Fantasy.Entitas;
using Fantasy.Tasks;

// ReSharper disable InconsistentNaming

namespace Hotfix;

// Scene 创建完成、开始对外服务之前执行。每种 Scene 一个生命周期类，用 [Collectible] 指定生效的 Scene 类型。

/// <summary>
/// Operations 场景是 AuthWorld 的单例入口，用于驱动账号库迁移。
/// </summary>
[Collectible("Operations")]
public sealed class OperationsSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        await scene.AddComponent<DatabaseComponent>().MigrateAsync();
    }
}

/// <summary>
/// Address 场景是 GameWorld 的单例入口，用于驱动玩家库迁移。
/// </summary>
[Collectible("Address")]
public sealed class AddressSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        await scene.AddComponent<DatabaseComponent>().MigrateAsync();
    }
}

/// <summary>
/// Authentication 场景负责注册和登录。
/// </summary>
[Collectible("Authentication")]
public sealed class AuthenticationSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        // 账号管理组件，用于注册和登录
        scene.AddComponent<AccountManagerComponent>();
        // 账号 Jwt Token 组件，用于生成和验证 Token
        scene.AddComponent<AccountJwtComponent>();
        await FTask.CompletedTask;
    }
}

/// <summary>
/// Gate 场景负责客户端接入和账号数据管理。
/// </summary>
[Collectible("Gate")]
public sealed class GateSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        // 账号 Jwt Token 组件，用于生成和验证 Token
        scene.AddComponent<AccountJwtComponent>();
        // 账号数据管理组件
        scene.AddComponent<PlayerManagerComponent>();
        await FTask.CompletedTask;
    }
}

/// <summary>
/// Game 场景负责房间管理。
/// </summary>
[Collectible("Game")]
public sealed class GameSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        scene.AddComponent<RoomManagerComponent>();
        await FTask.CompletedTask;
    }
}
