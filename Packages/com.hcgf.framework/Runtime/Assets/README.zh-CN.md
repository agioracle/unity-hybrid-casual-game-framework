# HCGF.Assets

[English](README.md) | 简体中文

基于 **YooAsset 2.3.x** 封装的引用计数资源加载、场景切换、GameObject 对象池、后台预下载与低内存预警防御模块。

## 核心组件

- **`IAssetService` / `YooAssetService`**：
  - 统一支持 `EditorSimulate`、`Offline`（内置包）、`Host`（App CDN 热更）与 `Web`（微信/抖音 CDN 流式加载）。
  - 通过 RAII 句柄 `AssetLease<T>` 与 `AssetReleaseOnDestroy` 严格管理引用计数，防止小游戏内存泄漏。
- **`ISceneService` / `YooSceneService`**：支持单场景与叠加场景异步加载，切换时自动调用 `UnloadUnusedAsync()`。
- **`IGameObjectPool` / `GameObjectPool`**：以 `Lifetime.Singleton` 注册，配合 `PrewarmAsync` / `TrimInactive` 精确管理池生命周期；`PrewarmAsync` 采用 `2.5 ms/帧` 预算分帧预热，避免 WebGL 卡顿。
- **`IMemoryPressureService` / `MemoryPressureService`**：监听 `Application.lowMemory` 与 `MemoryWarningEvent`（如 `WX.OnMemoryWarning`），协调释放缓存，降低 iOS 小游戏 Jetsam 闪退率。
- **`IPreloadService` / `PreloadService`**：按 YooAsset Tag 后台静默预下载，战斗期间可调用 `Pause()` 暂停、回大厅 `Resume()` 恢复。
- **`IYooInitParametersFactory`**：可在 `FrameworkLifetimeScope.CreateYooParametersFactory()` 重写，接入 YooAsset 微信/抖音专用文件系统。
