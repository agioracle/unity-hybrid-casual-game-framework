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

## 生命周期边界（发布前修订）

对象池销毁会取消等待者、拒绝新请求、销毁自有活跃及闲置实例，并释放晚到的 prefab lease。`Clear` 拒绝仍有活跃租用的池，跨池归还抛错；实例销毁后才释放 prefab lease。延迟归还使用 `RentAsync` / `TryRent`，捕获返回的 `GameObjectRental`；`TryReturn()` 拒绝已归还副本和过期代次，不会归还新一轮租用。裸对象 `Despawn` 保留为同步局部便捷入口，无法识别过期回调。

场景拓扑变更串行执行，拒绝重复加载仍由服务持有的 location。Additive 加载取消后先等待加载、卸载，再报告取消；卸载失败保留句柄供重试。Single 只在开始前检查取消，开始后报告实际完成结果。正常替换作用域时，先等待 `ISceneService.ShutdownAsync()` 再释放资源后端：停止新加载、排空自有场景，卸载失败可重试。Unity 不能卸载最后一个活跃场景，必要时先建立替代场景。默认 AssetsInstaller 已接入根作用域的关闭协调器；自定义后端须注册自己的步骤，单独调用同步 `Dispose` 不保证异步清理完成。

以上属于发布前 API/SPI 增补，自定义 `IGameObjectPool` / `ISceneService` 实现需要适配；兼容性基线尚未冻结。

## 自定义对象池所有权

自定义池通过 `IGameObjectRentalOwner` 签发 `GameObjectRental`。持有者必须同时核对池、实例、活跃状态和租用代次，只有第一次归还成功；同一实例不可复用代次。延迟回调保存原租约。释放后读取 `AssetLease.Asset` 会抛错，重复释放仍幂等。

运行 `python3 Tools/verification/verify_combinations.py --case custom-assets` 验证裁剪组合。先注册 `IAssetService`，按需提供 `ISceneService`，再用 `AssetServicesInstaller` 安装对象池、预加载与内存管理。完整项目继续使用 `AssetsInstaller`。
