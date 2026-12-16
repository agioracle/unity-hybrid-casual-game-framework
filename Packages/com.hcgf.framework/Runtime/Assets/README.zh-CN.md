# HCGF.Assets

[English](README.md)

通过 `IAssetService` 管理资源，通过 `ISceneService` 管理场景。默认实现使用 YooAsset 2.3.x。

## 选择后端

`YooAssetService` 支持 `EditorSimulate`、从 StreamingAssets 加载的 `Offline`、通过 CDN 更新应用资源的 `Host` 和用于微信或抖音流式加载的 `Web`。为小游戏文件系统提供 `IYooInitParametersFactory` 时，重写 `FrameworkLifetimeScope.CreateYooParametersFactory()`。

完整配置使用 `AssetsInstaller`。自定义后端先注册 `IAssetService`。需要场景管理时再注册 `ISceneService`。使用 `AssetServicesInstaller` 安装对象池、预加载和内存管理。运行 `python3 Tools/verification/verify_combinations.py --case custom-assets` 验证组合。

## 管理资源生命周期

- `LoadAsync` 返回 `AssetLease<T>`。最后一次读取结束后再释放租约。局部读取可用 `using var lease = await _assets.LoadAsync<TextAsset>(loc);`。重复释放是安全的，释放后读取 `AssetLease.Asset` 会抛出异常。实例化的预制体通过 `AssetReleaseOnDestroy` 释放引用。
- `IPreloadService` 及其实现 `PreloadService` 按标签下载资源包。战斗中调用 `Pause()`，回到大厅后调用 `Resume()`。
- `IMemoryPressureService` 及其实现 `MemoryPressureService` 响应 `Application.lowMemory` 和 `MemoryWarningEvent`，包括来自 `WX.OnMemoryWarning` 的警告。释放缓存有助于降低 iOS 因内存不足终止进程的风险。

## 租用与归还对象

`GameObjectPool` 以单例方式实现 `IGameObjectPool`。`PrewarmAsync` 的每帧预算为 2.5 ms。调用 `TrimInactive` 清理闲置实例。

```csharp
// Prewarm gameplay VFX across frames (2.5ms budget)
await _pool.PrewarmAsync("VFX/HitSpark", 24, ct);

// Pause background downloads during combat, resume in lobby
_preload.Pause();
```

延迟归还时保留 `RentAsync` 或 `TryRent` 返回的 `GameObjectRental`。当前代次只有首次 `TryReturn()` 成功。过期副本不能释放后续租用的实例。`Despawn` 无法识别过期回调，仅适用于本地同步归还。

自定义池须实现 `IGameObjectRentalOwner`。在同一个原子操作中校验池、实例、活跃状态和代次。同一实例不能复用代次。存在活跃租用时 `Clear` 拒绝清空。归还到其他池会抛出异常。

释放对象池时取消等待并拒绝新请求。池销毁自己管理的活跃与闲置实例后再释放预制体租约，迟到的租约也会释放。

## 切换场景与关闭

`YooSceneService` 串行执行场景切换，拒绝重复加载已持有的地址，并通过 `UnloadUnusedAsync()` 清理资源。

- `Additive` 加载收到取消请求后，服务先等待加载结束并卸载场景，再报告取消。卸载失败时保留句柄以便重试。
- `Single` 加载在开始前检查取消。一旦开始，服务返回实际结果。卸载最后一个活跃场景前须先准备替代场景。
- 释放后端前等待 `ISceneService.ShutdownAsync()`。该调用阻止新加载并清理已持有的场景。卸载失败时重试。默认安装器会注册关闭步骤，自定义后端须自行注册。只调用同步 `Dispose` 不能保证清理完成。
