# HCGF.Platform.Douyin

[English](README.md)

适配器将 `TTSDK.TT` 接入框架服务。禁止在同一工程安装抖音和微信 SDK。两者的 WebGL 模板、`.jslib` 插件和导出钩子可能冲突。

## 启用抖音适配器

1. 通过 **HCGF → Sync to Target Platforms** 打开抖音副本，或使用独立 Git 工作树。
2. 按[抖音安装指南](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk)安装 SDK。检查 UPM 包 `com.bytedance.ttsdk` 或导入的 `TTSDK.asmdef`。
3. 检查 `HCGF_DOUYIN_MINIGAME` 和 `HCGF_DOUYIN_SDK_INSTALLED`。编辑器检测到 SDK 后更新安装宏。两个宏都生效时才会编译适配器，随后 `FrameworkLifetimeScope` 自动安装 `DouyinPlatformInstaller`。

## 检查运行行为

- `DouyinStorage` 使用同步键值存储。WebGL 运行时使用 `MiniGameSyncStorage`，SDK 路径使用 `TTStorage`。
- `DouyinPlatformService` 将 `TT.GetAppLifeCycle().OnShow` 和 `OnHide` 转换为 `AppPauseEvent`，在 `Dispose()` 时移除监听。平台服务计算安全区并调用 `TT.Login`、`TT.ShareAppMessage` 和 `TT.TriggerGC`。
- `DouyinAdProvider` 为每个 `TTRewardedVideoAd` 广告位注册一次监听。服务处理取消与提供方错误，每个 `TTInterstitialAd` 实例只使用一次。
- `DouyinGameRecorderService` 通过 `TT.GetGameRecorder()` 实现 `IGameRecorderService`，支持录制与分享游戏片段。
- `DouyinSidebarService` 实现 `ISidebarService`，通过 `LaunchOptions.Scene == "021036"` 判断侧边栏回访，并调用 `TT.NavigateToScene("sidebar")` 跳转到侧边栏。
