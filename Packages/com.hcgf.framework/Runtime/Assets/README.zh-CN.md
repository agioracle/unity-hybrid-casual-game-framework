# HCGF.Assets

[English](README.md)

提供与后端解耦的异步资源加载、引用计数租约（`AssetLease<T>`）、串行场景管理、`GameObject` 对象池、后台分包预下载与低内存防御。默认后端基于 YooAsset 2.3.x，业务代码不直接依赖 YooAsset 类型。

| | |
|---|---|
| 程序集 | `HCGF.Assets`（命名空间 `HCGF.Assets`） |
| 依赖 | `HCGF.Core`、`UniTask`、`VContainer`、`YooAsset` |
| 安装方式 | `AssetsInstaller`（完整 YooAsset 栈）或 `AssetServicesInstaller`（仅辅助服务）；Create Game 必选模块 `assets`；`FrameworkLifetimeScope.InstallAssets` |

## 适用场景

所有运行时 Prefab、配置表、音频与场景都应通过 `HCGF.Assets` 加载。由于 WebGL 与小游戏只能异步流式加载分包，禁止使用同步 `Resources` 加载。

## 配置与安装

`FrameworkLifetimeScope.InstallAssets(builder, cfg.assets)` 会自动安装整套服务：

1. 若 `RegisterCustomAssetBackend` 返回 `false`（默认），`AssetsInstaller` 注册 `IYooInitParametersFactory`、`YooAssetService`（`IAssetService`）和 `YooSceneService`（`ISceneService`，停机步骤 `hcgf.scenes`，顺序 `700`）。
2. `AssetServicesInstaller` 注册 `AssetSettings`、`GameObjectPool`（`IGameObjectPool`，停机顺序 `800`）、`MemoryPressureService`（`IMemoryPressureService`）、`PreloadService`（`IPreloadService`，停机顺序 `850`）以及 `AssetsBootStep`（`BootOrder.Assets` = `100`）。
3. `FrameworkLifetimeScope` 会自动将 `GameObjectPool.TrimInactive()`、`IAudioService.ReleaseSfxCache()` 和 `IPlatformService.TriggerGC` 接入低内存响应。

若需在原型或测试中替换自定义 `IAssetService`，可重写 `RegisterCustomAssetBackend` 返回 `true`，或在注册自定义 `IAssetService`（及可选 `ISceneService`）后直接安装 `AssetServicesInstaller`。

`AssetSettings` 按运行平台解析 `AssetPlayMode`：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `editorPlayMode` | `EditorSimulate` | Unity Editor 下的 AssetDatabase 模拟模式，无需打 Bundle。 |
| `appPlayMode` | `Offline` | `Offline`（随包 StreamingAssets）或 `Host`（内置包 + CDN 热更新）。 |
| `webPlayMode` | `Web` | 面向 WebGL、微信与抖音小游戏的 CDN 流式加载模式。 |
| `packageName` | `"DefaultPackage"` | YooAsset 资源包名称。 |
| `downloadAllOnBootForApp` | `true` | `Host` 模式下启动时下载全部变更分包。 |
| `bootDownloadTags` | `[]` | 启动阶段预下载的标签列表（小游戏应仅保留首屏资源）。 |

微信或抖音小游戏需重写 `FrameworkLifetimeScope.CreateYooParametersFactory()`，返回使用 YooAsset MiniGame 文件系统的 `IYooInitParametersFactory`。详见[资源与 YooAsset 指南](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md)。

## 用法

| 类型 | 用途 |
|---|---|
| `IAssetService` / `YooAssetService` | 异步 `LoadAsync<T>`、`InstantiateAsync`、`IsLocationValid`、`GetDownloadBytes`、`DownloadAsync` 与 `UnloadUnusedAsync`。 |
| `AssetLease<T>` | `LoadAsync<T>` 返回的引用计数 RAII 句柄，使用完毕后必须释放以归还资源引用。 |
| `AssetReleaseOnDestroy` | `InstantiateAsync` 自动挂载的组件，在实例销毁时释放 Prefab 租约。 |
| `ISceneService` / `YooSceneService` | 串行 `LoadSceneAsync`（`Single` / `Additive`）、`UnloadSceneAsync` 与 `ShutdownAsync`，并负责卸载未使用资源。 |
| `IGameObjectPool` / `GameObjectPool` | Prefab 对象池，支持每帧 2.5 ms 预算的 `PrewarmAsync`、预热后同步 `TrySpawn`/`TryRent`、`TrimInactive` 与 `IPoolable` 回调。 |
| `GameObjectRental` / `IGameObjectRentalOwner` | `RentAsync`/`TryRent` 返回的带代次（generation）值类型凭据，防止过期回调误还已被再次借出的实例。 |
| `IPreloadService` / `PreloadService` | 后台按标签预下载分包（`EnqueueTags`、`Pause`、`Resume`）。 |
| `IMemoryPressureService` / `IMemoryReleasable` | 监听 `Application.lowMemory` 与 `MemoryWarningEvent`，依次通知清理回调、卸载未使用资源并触发 GC。 |

```csharp
// 作用域内加载资源：即使抛异常也会释放租约
using (var lease = await _assets.LoadAsync<TextAsset>("Config/levels", ct))
{
    Parse(lease.Asset.text);
}

// 按每帧 2.5 ms 预算分帧预热，使用带代次的 Rental 借还，并在战斗中暂停后台预下载
await _pool.PrewarmAsync("VFX/HitSpark", 24, ct);
var rental = await _pool.RentAsync("VFX/HitSpark", pos, Quaternion.identity, cancellationToken: ct);
rental.TryReturn(); // 即使实例已被再次借出也不会误还

_preload.Pause(); // 战斗中暂停；回到大厅后调用 _preload.Resume()
```

## 规则

- 必须释放 `LoadAsync<T>` 返回的每个 `AssetLease<T>`，否则会钉住资源包导致内存泄漏。重复 `Dispose()` 安全，但释放后访问 `Asset` 会抛出 `ObjectDisposedException`。
- 延迟或异步归还对象池实例时，必须使用 `RentAsync`/`TryRent` 并通过 `GameObjectRental.TryReturn()`（或 `Dispose()`）归还；仅在同步局部路径使用 `Despawn`，因为它无法识别过期回调。
- 存在活跃实例时禁止调用 `Clear` 或 `ClearAll`（会抛出 `InvalidOperationException`），也禁止将实例归还给非所属对象池。
- 禁止对高频池化实体执行 DI 注入；通过 `IPoolable` 或显式初始化方法重置状态。
- 自定义 `IGameObjectRentalOwner` 必须原子校验所属池、活跃状态与代次，且同一实例绝不复用代次。
- 禁止在未卸载前重复加载同一场景地址。`Additive` 加载被取消时会先完成加载并卸载再抛取消异常；`Single` 加载仅在启动前检查取消，开始后无法回滚已提交的场景切换。
- 释放资源后端前必须等待 `ISceneService.ShutdownAsync()`（`AssetsInstaller` 会自动注册停机步骤；自定义场景服务需自行注册）。

## 测试

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs)：对象池复用、`PreloadService` 重试与去重、`MemoryPressureService` 卸载与 GC 顺序。
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs)：场景串行化/取消/停机、`GameObjectRental` 代次保护、加载期间销毁或清空对象池。
- [YooSceneLifecycleTests.cs](../../Tests/PlayMode/YooSceneLifecycleTests.cs)：PlayMode 下取消场景加载后的卸载、重载与停机。
