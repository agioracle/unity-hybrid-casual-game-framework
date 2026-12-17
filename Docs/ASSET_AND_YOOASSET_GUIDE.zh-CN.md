# 从资源地址到运行实例

[English](ASSET_AND_YOOASSET_GUIDE.md)

配置收集器前，先检查 `GameLifetimeScope.RegisterCustomAssetBackend` 选择了哪个后端。后端负责解析资源地址。注册窗口时，你只为 Presenter 指定了地址。还要检查资源服务能否从该地址加载资源。

## 选择资源路径

- [新工程 LocalAssets](../Tools/creation/templates/Game/Bootstrap/LocalAssets.cs) 用字体动态创建 `UI/Startup`，通过清单解析配置 TextAsset。增加本地预制体可参考[计分示例](FEATURE_COOKBOOK.zh-CN.md)。
- [Samples](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) 使用序列化地址与预制体配对。检查 Boot 中的地址、View 类型、子组件引用及字体。Boot 直接引用的依赖会随包进入构建。
- 注册自定义后端并返回 `true` 会保留池、预加载和内存服务，同时跳过默认 YooAsset 和场景服务。自定义后端若需要玩法场景，须自行提供 `ISceneService` 和关闭流程。

## 将游戏切换到 YooAsset

1. 列出窗口地址、表常量、场景地址和可选音频，标明每项首次使用时机。继续使用动态生成的界面时，先制作对应预制体。
2. 在游戏中配置 YooAsset 2.3.x 收集器。包名与 `AssetSettings.packageName` 一致，默认 `DefaultPackage`。为可寻址预制体、场景和表分配稳定唯一地址。依赖纹理、材质与字体通过 GUID 引用。检查共享图集等重复收集问题。
3. 使用预设的默认注册路径。移除自定义覆盖，或不注册其他后端并返回 `false`。保留 `InstallAssets` 和启动初始化。所有地址和配置绑定验证完成后再移除 Boot 中多余的直接引用。
4. 检查 [AssetSettings](../Packages/com.hcgf.framework/Runtime/Assets/AssetSettings.cs)。先测 EditorSimulate，再用真实内置资源测 Offline，或部署清单和资源包后测 Host/Web。配置 `hostServer`、`fallbackHostServer`、下载标签、并发与重试策略。新预设的 CDN 地址和启动标签为空，默认关闭启动全量下载。使用默认 Host/Web 工厂时，发布检查要求非本机 HTTPS 地址，并检查已填写的备用地址。Offline 和本地后端无需 CDN。清空测试缓存后验证目标包。
5. Build Settings 只启用 Boot。其余场景通过 `ISceneService.LoadSceneAsync` 加载。叠加场景记录地址并等待 `UnloadSceneAsync`。验证取消、卸载失败时仍在使用的依赖不会被提前释放。

## 管理资源所有权

租约的寿命须覆盖最后一次使用。下面在租约有效期内读取文本。对于跨帧显示的精灵，保留租约直到图像组件解除引用。

```csharp
using var lease = await assets.LoadAsync<UnityEngine.TextAsset>(location, ct);
string text = lease.Asset.text;
```

`InstantiateAsync` 让实例生命周期关联释放逻辑，由拥有者销毁实例。高频对象使用 `IGameObjectPool`，高峰前预热，优先选择 `RentAsync` 或 `TryRent`，租用凭据只释放一次。过期代次不能归还下一次租出的实例。复用前重置监听和状态。内存紧张时清理闲置对象。

提示下载前调用 `GetDownloadBytes`，检查 `DownloadAsync` 的布尔结果。覆盖资源缺失、拒绝联网、备用源失败和部分下载后重试。释放句柄后在切换点调用 `UnloadUnusedAsync`。大型窗口关闭缓存，测量十次开关后的真实内存。

## 美术与分发检查

原稿与音频母版放在 Assets 外。禁止 Resources。关闭纹理 Read/Write，纹理上限 2048 像素，小游戏优先 1024 像素。超过两秒的音频使用压缩格式。检查字体授权、中文缺字、后备字体和小屏安全区裁切。

运行 **HCGF → Validate Mini-Game Assets**。按[交付预算](PLATFORM_SDK_AND_RELEASE.zh-CN.md)核对最终主包与分包。在设备上检查首载、热启动、CDN 失败、缓存升级和回退。
