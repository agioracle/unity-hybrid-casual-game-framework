# 资源、对象池、场景与 YooAsset 指南

[English](ASSET_AND_YOOASSET_GUIDE.md)

本文档说明 HCGF 如何解析资源地址、管理资源租约（lease）与对象池、加载玩法场景，以及如何将起步工程从本地资源后端迁移到 YooAsset 2.3.x。

## 资源后端选择

游戏业务代码只依赖 `HCGF.Assets.IAssetService` 与 `HCGF.Assets.ISceneService`，不得直接调用 YooAsset API。在配置资源收集器之前，先检查 `Assets/Game/Bootstrap/GameLifetimeScope.cs` 中的 `RegisterCustomAssetBackend(IContainerBuilder, AssetSettings)`：

- **起步工程（`LocalAssets`）：** `RegisterCustomAssetBackend` 注册 `LocalAssets` 并返回 `true`。它使用序列化的 `uiFont` 构造 `UI/Startup`，并通过 `ConfigManifest.ResolveByLocation` 解析配置表 `TextAsset`。如需添加本地预制体，请参考 [FEATURE_COOKBOOK.zh-CN.md](FEATURE_COOKBOOK.zh-CN.md)。
- **示例工程（`SampleAssetService`）：** [Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) 在 `Boot.unity` 上通过序列化 `(address, prefab)` 对与 `ConfigManifest` 提供资源。直接挂在 `Boot.unity` 上的引用会将其依赖一并打入首包。
- **YooAsset 默认路径：** 返回 `false`（或移除重写）时，`AssetsInstaller` 会注册 `YooAssetService`、`YooSceneService`、`IYooInitParametersFactory` 以及 `hcgf.scenes` 停机步骤（`order = 700`）。

当 `RegisterCustomAssetBackend` 返回 `true` 时，框架仍会执行 `AssetServicesInstaller`，自动注册 `GameObjectPool`（`IGameObjectPool`）、`PreloadService`（`IPreloadService`）、`MemoryPressureService`、`AssetsBootStep`，以及 `hcgf.pool`（`800`）和 `hcgf.preload`（`850`）停机步骤，但会跳过 `YooAssetService` 和 `YooSceneService`。如果自定义后端需要加载玩法场景，必须自行注册 `ISceneService` 及对应的停机步骤。

新工程自带空的 `Assets/AssetBundleCollectorSetting.asset` 及配套的 `.meta`。请成对保留这两个文件，在主工程中配置收集器。平台副本沿用同一 GUID，在各工程中分别运行 YooAsset 场景测试也不会再创建多份不同 GUID 的配置。启动模板仍使用 `LocalAssets`。旧工程遇到 GUID 冲突时请参阅[故障排查](TROUBLESHOOTING.zh-CN.md)。

## 迁移到 YooAsset

1. **盘点全部地址：** 列出所有界面地址、`ConfigManifest` 配置表常量、场景地址与音频/特效资源。记录每个资源首次被需要的帧，并将运行时动态生成的起步视图替换为真实预制体。
2. **配置 YooAsset 2.3.x 收集器：** 包名与 `AssetSettings.packageName` 保持一致（默认为 `"DefaultPackage"`）。为直接加载的预制体、场景与配置表 `TextAsset` 分配稳定且唯一的地址；被它们引用的贴图、材质与字体通过 GUID 自动依赖收集，避免跨共享图集重复收集。
3. **切换回默认后端：** 删除 `RegisterCustomAssetBackend` 重写（或在不注册自定义 `IAssetService` 的情况下返回 `false`），保留 `InstallFrameworkModules` 中的 `InstallAssets(builder, cfg.assets)`。待所有地址和配置绑定均通过 YooAsset 正常解析后，再移除 `Boot.unity` 上废弃的直接引用。
4. **配置 `AssetSettings`：** 在 `FrameworkSettings` 预设（`Assets/Settings/FrameworkSettings_App.asset` 或 `FrameworkSettings_MiniGame.asset`）中检查 [AssetSettings.cs](../Packages/com.hcgf.framework/Runtime/Assets/AssetSettings.cs) 的字段：

| 字段 | 默认值 | 说明 |
|---|---|---|
| `packageName` | `"DefaultPackage"` | YooAsset 资源包名。 |
| `editorPlayMode` | `EditorSimulate` | Unity Editor 下的运行模式（基于 `AssetDatabase` 模拟）。 |
| `appPlayMode` | `Offline` | 原生 Android/iOS 模式（`Offline` 读 StreamingAssets，`Host` 为内置包 + CDN 热更）。 |
| `webPlayMode` | `Web` | WebGL / 小游戏模式（CDN 流式下载 + 平台缓存）。 |
| `hostServer` / `fallbackHostServer` | 生成的预设中为 `""`（类默认值为 `"http://127.0.0.1/CDN"`） | `Host` 与 `Web` 模式的主/备 CDN 基础 URL。 |
| `downloadAllOnBootForApp` | 生成的预设中为 `false`（类默认值为 `true`） | `Host` 模式下为 `true` 时，Boot 阶段下载全部有变更的包。 |
| `bootDownloadTags` | `[]` | Boot 阶段预下载的标签列表。小游戏应保持最小（仅首屏资源）。 |
| `maxConcurrentDownloads` | `8`（`FrameworkSettings_MiniGame` 中为 `6`） | 最大并发下载数。 |
| `downloadRetryCount` | `3` | 单个资源包下载失败时的重试次数。 |

5. **小游戏文件系统：** 微信或抖音小游戏需重写 `FrameworkLifetimeScope.CreateYooParametersFactory()`，返回使用 YooAsset 小游戏扩展文件系统（`WechatFileSystemCreater` / `TiktokFileSystemCreater`）的 `IYooInitParametersFactory`。详见 [YooInitParametersFactory.cs](../Packages/com.hcgf.framework/Runtime/Assets/YooAsset/YooInitParametersFactory.cs)。
6. **按顺序验证模式：** 先测 `EditorSimulate`，再测内置包的 `Offline`，最后测对接真实清单与资源包的 `Host` 或 `Web`。使用 `DefaultYooInitParametersFactory` 的 `Host` / `Web` 模式在发布校验（`SettingsChecks.Resources`）中要求 `hostServer`（以及非空的 `fallbackHostServer`）必须是非本地的 `https://` URL，且不含用户信息、查询串或片段。测试冷下载前请先清空本地缓存。

## 资源租约与按需下载

由于 WebGL 与小游戏不支持同步加载资源包，所有资源加载均为异步。

- **`LoadAsync<T>` 返回 `AssetLease<T>`：** 租约的生命周期必须长于最后一次读取。释放租约会减少引用计数；释放后访问 `lease.Asset` 会抛出 `ObjectDisposedException`。

```csharp
using var lease = await _assets.LoadAsync<UnityEngine.TextAsset>(location, ct);
string text = lease.Asset.text;
```

对于跨多帧持有的资源（例如赋给 UI `Image` 的 `Sprite`），请将 `AssetLease<Sprite>` 保存在持有者对象上，待清除引用后再释放。

- **`InstantiateAsync`：** 会自动在实例化出的 `GameObject` 上挂载 `AssetReleaseOnDestroy`，实例销毁时自动释放底层资源引用。
- **按需下载：** 弹窗提示玩家前先调用 `_assets.GetDownloadBytes(tags)` 查询待下载字节数，再检查 `_assets.DownloadAsync(tags, progress, ct)` 返回的 `bool`。妥善处理资源缺失、网络拒绝、备用源失败以及部分下载后的重试。
- **后台预加载与内存回收：** 使用 `IPreloadService` 按标签后台下载（战斗中 `Pause()`，大厅中 `Resume()`）。释放句柄后在场景切换点调用 `_assets.UnloadUnusedAsync()`。`MemoryPressureService` 会监听 `Application.lowMemory` 与 `MemoryWarningEvent` 自动修剪缓存。

## 对象池（`IGameObjectPool`）

高频生成与销毁的玩法对象（子弹、特效、金币）请使用 `IGameObjectPool`。池化对象不走 VContainer 注入，请通过组件方法或实现 `IPoolable` 显式初始化。

- **预热：** 突发生成前调用 `await _pool.PrewarmAsync(location, count, ct)`，框架会自动按每帧 2.5 ms 预算分帧创建。
- **租借与归还：** 优先使用 `RentAsync` 或（预热后的同步）`TryRent`，并对返回的 `GameObjectRental` 仅释放一次。每个租借凭证带有单调递增的代数（generation），过期回调不会误还后续借用者的实例。仅在同步本地归还时使用 `Despawn(instance)`。
- **清理：** 归还时重置组件状态与事件监听。内存紧张时调用 `TrimInactive()` 销毁闲置实例并释放空闲池的预制体租约。仅在确认某地址无活跃实例时调用 `Clear(location)`。

自定义 `IGameObjectRentalOwner` 的契约规则见 [HCGF.Assets 说明](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md)。

## 场景加载（`ISceneService`）

Unity 的 Build Settings 中**仅启用** `Assets/Game/Scenes/Boot.unity`。其他玩法场景一律通过 `ISceneService` 加载：

```csharp
await _scenes.LoadSceneAsync("Scenes/Level01", LoadSceneMode.Additive, progress, ct);
// 稍后卸载：
await _scenes.UnloadSceneAsync("Scenes/Level01");
```

- `YooSceneService` 会串行化场景切换，并拒绝重复加载同一活跃地址。
- `LoadSceneMode.Additive` 模式下若取消加载，服务会等加载完成后立即卸载该场景再抛出取消异常；卸载失败时会保留句柄以便重试。
- `LoadSceneMode.Single` 模式下仅在开始前检查取消；一旦进入加载则报告实际结果。
- 应用退出时会先等待 `ISceneService.ShutdownAsync()` 完成，再释放资源后端。自定义资源后端需注册等价的 `ShutdownStep`。

## 美术预算与资源校验

每次构建前运行 **HCGF → Validate Mini-Game Assets**（`MiniGameAssetValidator`）。`HcgfBuildPreprocessor` 在正式打包前也会自动执行同样的检查：

| 检查项 | 规则 | 结果级别 |
|---|---|---|
| `Assets/**/Resources/` | 项目自有资产严禁放入 `Resources/`；第三方 SDK 的 `Resources/` 保持最小。 | 错误（项目资产）/ 警告（第三方） |
| Build Settings 场景 | 仅启用 `Boot.unity`；不得包含 `/Features/` 场景。 | 错误 |
| 贴图 Read/Write | 除非 CPU 必须读取，否则关闭 `Read/Write`。 | 警告 |
| 贴图最大尺寸 | 上限 `<= 2048` px（小游戏建议 `<= 1024` px）。 | 警告 |
| 音频压缩 | 超过 2 秒的 `AudioClip` 必须压缩（SFX 用 ADPCM，BGM 用 Vorbis，避免 PCM）。 | 警告 |

## 规则

- **原始美术工程、PSD 与母带音频放在 `Assets/` 之外**，防止被 Unity 导入或打包。
- **游戏代码严禁使用 `Resources/` 目录**，因为 Unity 会将所有 `Resources/` 内容无条件打入首包，破坏小游戏 `< 4 MB` 首包预算。
- **重型低频窗口不要缓存：** 在 `UIWindowConfig` 上设置 `CacheOnClose = false`，并验证连续开关 10 次后内存保持平稳。
- **在最小目标机型上检查字形与安全区：** 确认中文字体与回退字形完整、字体授权合规以及 `SafeAreaFitter` 无裁切。
- **在真机上验证交付链路：** 对照 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](PLATFORM_SDK_AND_RELEASE.zh-CN.md) 中的预算，实测冷启动首屏、热启动、CDN 失败回退、缓存升级与回滚。
