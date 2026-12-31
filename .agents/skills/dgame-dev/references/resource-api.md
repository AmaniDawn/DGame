# 资源加载与卸载 API

> **适用场景**：`GameModule.ResourceModule`、`LoadAssetAsync`、`LoadGameObjectAsync`、`UnloadAsset`、`SetSprite`、YooAsset 多包和热更下载 | **关联文档**：[resource-patterns.md](resource-patterns.md)、[hotpatch-workflow.md](hotpatch-workflow.md)

## 核心入口

业务层统一使用：

```csharp
GameModule.ResourceModule
```

接口文件：`GameUnity/Assets/DGame/Runtime/Module/ResourceModule/IResourceModule.cs`。

不要写 `GameModule.Resource`，DGame 当前业务入口是 `GameModule.ResourceModule`。

---

## 资源加载

### 普通资源

```csharp
var textAsset = await GameModule.ResourceModule.LoadAssetAsync<TextAsset>(
    location,
    cancellationToken);

GameModule.ResourceModule.UnloadAsset(textAsset);
```

同步 API 存在，但新增业务优先异步：

```csharp
var material = GameModule.ResourceModule.LoadAsset<Material>("UIMat");
GameModule.ResourceModule.UnloadAsset(material);
```

### 非泛型（Type）重载

资源类型在运行时才确定时，用 `Type` 参数的非泛型重载，返回 `UnityEngine.Object`：

```csharp
UniTask<UnityEngine.Object> LoadAssetAsync(string location, Type assetType,
    CancellationToken cancellationToken = default, string packageName = "");

UnityEngine.Object LoadAsset(string location, Type assetType, string packageName = "");
```

同样按持有关系 `UnloadAsset`；实例化 GameObject 仍用 `LoadGameObject(Async)`。

### 回调式重载

除 `UniTask<T>` 外，`IResourceModule` 还保留回调式异步加载：

```csharp
UniTaskVoid LoadAssetAsync<T>(string location, Action<T> callback,
    string packageName = "")
    where T : UnityEngine.Object;
```

示例：

```csharp
GameModule.ResourceModule.LoadAssetAsync<Material>("UIMat", material =>
{
    if (material == null)
    {
        DLogger.Error("Load UIMat failed.");
        return;
    }

    // 使用完成后仍按持有关系 UnloadAsset。
}, packageName: "");
```

需要成功/失败/进度/userData 时使用 `LoadAssetCallbacks` 重载：

```csharp
void LoadAssetAsync(string location, int priority,
    LoadAssetCallbacks loadAssetCallbacks, object userData,
    string packageName = "");

void LoadAssetAsync(string location, Type assetType, int priority,
    LoadAssetCallbacks loadAssetCallbacks, object userData,
    string packageName = "");
```

`LoadAssetCallbacks` 委托签名：

| 回调 | 签名 |
|------|------|
| 成功 | `LoadAssetSuccessCallback(string assetName, object asset, float duration, object userData)` |
| 失败 | `LoadAssetFailureCallback(string assetName, LoadResourceStatus status, string errorMsg, object userData)` |
| 进度 | `LoadAssetUpdateCallback(string assetName, float progress, object userData)` |

新增业务仍优先使用 `UniTask<T>` + `CancellationToken`；回调式 API 主要用于兼容旧调用、需要进度回调或接入已有回调管线。

### GameObject 实例

```csharp
var go = await GameModule.ResourceModule.LoadGameObjectAsync(location, parent, cancellationToken);
var go2 = GameModule.ResourceModule.LoadGameObject(location, parent);
```

`LoadGameObject/LoadGameObjectAsync` 会实例化到场景。销毁实例时走 Unity `Destroy` 或 UI 生命周期；不要对实例调用 `UnloadAsset`。

### AssetHandle

返回 `AssetHandle` 的加载方式，适合需要精细控制加载过程的场景，四个句柄签名（同步/异步 × 泛型/非泛型）：

```csharp
// 同步句柄
AssetHandle LoadAssetSyncHandle<T>(string location, string packageName = "");
AssetHandle LoadAssetSyncHandle(string location, Type assetType, string packageName = "");

// 异步句柄
AssetHandle LoadAssetAsyncHandle<T>(string location, string packageName = "");
AssetHandle LoadAssetAsyncHandle(string location, Type assetType, string packageName = "");

// 框架内的子资源和场景句柄
SubAssetsHandle LoadSubAssetsAsyncHandle<T>(string location, string packageName = "") where T : UnityEngine.Object;
SceneHandle LoadSceneAsyncHandle(string location, LoadSceneMode sceneMode = LoadSceneMode.Single,
    bool suspendLoad = false, uint priority = 100, string packageName = "");
```

句柄有效只代表 Provider 仍存在。等待结束后还要检查操作状态和资源类型，失败结果不能进入音频缓存。

```csharp
using var syncHandle = GameModule.ResourceModule.LoadAssetSyncHandle<AudioClip>(location);
if (syncHandle?.IsValid != true || syncHandle.Status != EOperationStatus.Succeed ||
    syncHandle.AssetObject is not AudioClip clip || clip == null) return;

using var asyncHandle = GameModule.ResourceModule.LoadAssetAsyncHandle<AudioClip>(location);
if (asyncHandle?.IsValid != true) return;
await asyncHandle.Task;
if (!asyncHandle.IsValid || asyncHandle.Status != EOperationStatus.Succeed ||
    asyncHandle.AssetObject is not AudioClip other || other == null) return;
```

持有 `AssetHandle` 或 `SubAssetsHandle` 的代码负责 `Dispose`。场景句柄由 SceneModule 管理。材质缓存清理时销毁自行创建的副本，并将 `LoadAsset<Material>` 返回的原始材质交还 `UnloadAsset`。

框架内部加载失败通过 `ResourceModule.ReleaseFailedAssetHandle(HandleBase)` 归还句柄并尝试回收无引用的失败 Provider。成功加载的多余句柄仍正常释放。清空音频池或移除指定路径会同时撤销未完成的预载。

### 加载方式选择

| 资源类型 / 场景 | 推荐 API | 是否手动释放 |
|-----------------|----------|--------------|
| `TextAsset` / `Material` / 直接持有的 `Sprite` | `LoadAssetAsync<T>(location, cancellationToken)` | 是，拥有者在 `OnDestroy/Dispose` 调 `UnloadAsset(asset)` |
| 需要成功/失败/进度回调的普通资源 | `LoadAssetAsync(location, priority, LoadAssetCallbacks, userData, packageName)` | 是，成功回调拿到的资源按持有关系 `UnloadAsset` |
| 手动持有 YooAsset 句柄 | `LoadAssetAsyncHandle<T>(location, packageName)` | 是，持有者调用 `handle.Dispose()` |
| 实例化 GameObject Prefab | `LoadGameObjectAsync(location, parent, cancellationToken)` / `LoadGameObject(location, parent)` | 否，不对实例调 `UnloadAsset`，销毁实例 GameObject |
| UI `Image` / `SpriteRenderer` 设置图片 | `image.SetSprite(...)` / `spriteRenderer.SetSprite(...)` | 否，不存在 `ReleaseSprite`；传取消令牌，组件链路管理已设置资源 |
| 图集子图 | `SetSubSprite(image, atlasLocation, spriteName, ...)` | 否；组件跟踪使用记录，清空、换图或销毁后由分帧扫描归还引用 |
| UI Widget Prefab | `CreateWidgetByPath<T>` / `CreateWidgetByPathAsync<T>` | 否，走 `UIWidget.Destroy` / UI 生命周期 |
| AudioClip 播放 | AudioModule 相关播放接口 | 通常否，由 AudioModule handle 池和停止逻辑管理 |

---

## Sprite 扩展方法

文件：`GameUnity/Assets/DGame/Runtime/Module/ResourceModule/Utility/Sprite/SetSpriteExtensions.cs`。

```csharp
public static void SetSprite(this Image image, string location,
    bool setNativeSize = false,
    Action<Image> callback = null,
    CancellationToken cancellationToken = default)

public static void SetSprite(this SpriteRenderer spriteRenderer, string location,
    Action<SpriteRenderer> callback = null,
    CancellationToken cancellationToken = default)

public static void SetSubSprite(this Image image, string location, string spriteName,
    bool setNativeSize = false,
    CancellationToken cancellationToken = default)

public static void SetSubSprite(this SpriteRenderer spriteRenderer, string location, string spriteName,
    CancellationToken cancellationToken = default)
```

注意：

- `Image.SetSprite` 的 callback 是 `Action<Image>`，不是 `Action<Sprite>`。
- `SpriteRenderer.SetSprite` 的 callback 是 `Action<SpriteRenderer>`。
- `SetSubSprite` 当前没有 callback 参数。
- `SetSubSprite` 支持 `.spriteatlas/.spriteatlasv2` 和纹理切片。同路径的不同地址共享句柄，克隆按名称复用。等待者取消时分帧检查，最后一个等待者离开且没有持有者时释放句柄。
- `SubSpriteReference.Reference(location)` 独立保留已请求的图集，传空地址或销毁持有者后归还。它不会替换 Image、SpriteRenderer 的显示引用。
- `SetSprite` 与 `SetSubSprite` 共用目标组件的请求顺序和分帧取消检查。新请求替换旧请求，失败或取消保留当前图片。最后一个散图目标退出后取消该组等待，其他消费者的加载不受影响。直接清空 `sprite` 不会取消尚未完成的加载。
- 隐藏或禁用目标但仍持有图片时保留资源；清空、替换或销毁目标后由既有分帧扫描回收，扩展组件销毁时清理全部句柄与克隆。
- UI 中传入 `gameObject.GetCancellationTokenOnDestroy()`，避免窗口销毁后继续设置 Sprite。

---

## 资源查询 API

DGame 不使用 `HasAsset`。查询资源存在性使用 `ContainsAsset`：

```csharp
bool valid = GameModule.ResourceModule.CheckLocationValid(location, packageName);
CheckAssetStatus status = GameModule.ResourceModule.ContainsAsset(location, packageName);
AssetInfo assetInfo = GameModule.ResourceModule.GetAssetInfo(location, packageName);
AssetInfo[] tagAssets = GameModule.ResourceModule.GetAssetInfos(Constant.AssetTags.PRELOAD, packageName);
AssetInfo[] multiTagAssets = GameModule.ResourceModule.GetAssetInfos(new[] { "UI", Constant.AssetTags.PRELOAD }, packageName);
```

`ContainsAsset` 返回 `CheckAssetStatus`：

| 值 | 含义 |
|----|------|
| `NotExist` | 资源不存在 |
| `AssetOnline` | 资源需要从远端下载 |
| `AssetOnDisk` | 资源在磁盘缓存 |
| `AssetOnFileSystem` | 资源在文件系统 |
| `BinaryOnDisk` | 二进制资源在磁盘缓存 |
| `BinaryOnFileSystem` | 二进制资源在文件系统 |
| `Invalid` | 无效资源地址 |

---

## 多包加载

```csharp
var status = GameModule.ResourceModule.ContainsAsset(location, "DLC_Chapter2");
var asset = await GameModule.ResourceModule.LoadAssetAsync<TextAsset>(
    location,
    packageName: "DLC_Chapter2");
```

默认包名由 `ResourceModuleDriver.PackageName` 和 `Settings.UpdateSettings.PackageName` 控制，当前默认 `DefaultPackage`。

---

## 热更下载 API

资源热更仍通过 `GameModule.ResourceModule` 进入 YooAsset：

```csharp
var requestVersionOp = GameModule.ResourceModule.RequestPackageVersionAsync(
    appendTimeTicks: false,
    timeout: 60,
    customPackageName: "");

await requestVersionOp;
if (requestVersionOp.Status != EOperationStatus.Succeed) return;

var updateManifestOp = await GameModule.ResourceModule.UpdatePackageManifestAsync(
    requestVersionOp.PackageVersion,
    timeout: 60,
    customPackageName: "");
if (updateManifestOp == null || updateManifestOp.Status != EOperationStatus.Succeed) return;

var downloader = GameModule.ResourceModule.CreateResourceDownloader(customPackageName: "");
```

`UpdatePackageManifestAsync` 统一处理首次安装、同版检查和换版，返回 `UniTask<UpdatePackageManifestOperation>`。只需 `await` 一次。包不可用、存在操作冲突、换版时仍有引用或旧包清理失败会返回 `null`。返回操作时，检查 `Status`，失败原因见 `Error`。首次安装前不能调用 `GetPackageVersion()`。

WebGL 在首次安装后由启动流程等待 `PreloadWebGLAssetsAsync()`。启用常驻后，换版会自动重新预载。清单失败时按旧清单恢复，新清单已生效但常驻资源尚未全部就绪时返回 `null`，再次请求同版可补载。预载成功前不应同步读表。

从旧的直接返回操作的签名迁移时，外部调用方和旧热更 DLL 需要与当前运行时配套重新编译。

缓存清理和远端地址：

```csharp
GameModule.ResourceModule.ClearCacheFilesAsync(EFileClearMode.ClearUnusedBundleFiles);
GameModule.ResourceModule.ClearAllBundleFiles();
GameModule.ResourceModule.SetRemoteServerURL(defaultRemoteServerURL, fallbackHostServerURL);
```

方法名是 `SetRemoteServerURL`，不是 `SetRemoteServicesUrl`。

---

## 资源清理

```csharp
GameModule.ResourceModule.UnloadUnusedAssets();
GameModule.ResourceModule.ForceUnloadUnusedAssets(true);
GameModule.ResourceModule.ForceUnloadAllAssets();
```

`ResourceModuleDriver` 会根据时间间隔、强制标记和低内存回调触发清理。

`ForceUnloadAllAssets()` 会撤销现有资源句柄，强卸期间加载资源与获取句柄会返回空值。切换清单期间仅阻止对应包的加载。默认包失效时，静态材质和音频缓存通过 `DefaultPackageInvalidated` 释放，缓存所有者需在销毁时解除订阅。

`ForceUnloadUnusedAssets` 在驱动更新时执行。退出或重启无法依赖下一帧时，先归还引用，再用 `UnloadUnusedUnityAssets()` 立即发起 Unity 异步清理。用 `rg -n 'YooAssets\.Load|Resources\.UnloadUnusedAssets' GameUnity/Assets/DGame/Runtime GameUnity/Assets/Scripts` 检查调用是否集中在 ResourceModule。

---

## 路径与地址

- 资源文件落位在 `GameUnity/Assets/BundleAssets/...`。
- `UpdateSettings.AssemblyTextAssetPath` 当前是 `BundleAssets/DLL`。
- location 通常由 YooAsset 收集器地址决定。当前项目启用 Addressable 时，DLL 加载地址可直接是 `GameLogic.dll`；未启用时会拼为 `Assets/BundleAssets/DLL/GameLogic.dll.bytes`。
- 热更资源统一放 `Assets/BundleAssets/...`（经 YooAsset 收集，走 `ResourceModule` 加载）。
- 非热更资源放 `Assets/AssetArt/...`，按资源类型划分子目录（如 `Atlas`）。

---

## 常见错误

| 错误 | 正确做法 |
|------|---------|
| 新增业务使用 `Resources.Load` | 使用 `GameModule.ResourceModule` |
| 写 `GameModule.Resource` | 写 `GameModule.ResourceModule` |
| 写 `HasAsset(location)` | 写 `ContainsAsset(location)` 并处理 `CheckAssetStatus` |
| `LoadAssetAsync<T>` 后长期持有不释放 | 在拥有者 `OnDestroy/Dispose` 中 `UnloadAsset` |
| 对实例化 GameObject 调 `UnloadAsset` | 销毁实例 GameObject |
| 写 `SetSpriteAsync(...)` | DGame 只有 `SetSprite(...)` / `SetSubSprite(...)` 扩展方法 |
| 写 `ReleaseSprite(...)` | DGame 不存在该 API；直接加载的 `Sprite` 用 `UnloadAsset`，`SetSprite` 链路不手动释放 |
| UI 异步加载不传取消令牌 | 使用 `gameObject.GetCancellationTokenOnDestroy()` |
| 热更下载和加载传不同包名 | 检查、下载、加载传同一个 `packageName` |

## 交叉引用

| 关联主题 | 文档 | 说明 |
|---------|------|------|
| 加载/释放模式 | resource-patterns.md | 生命周期归属、场景切换、并发预加载、CancellationToken |
| 热更资源包 | hotpatch-workflow.md | 包版本、下载器、缓存清理 |
| 构建打包 | build-pipeline.md | AB 构建与 `BundleAssets` 资源落位 |
