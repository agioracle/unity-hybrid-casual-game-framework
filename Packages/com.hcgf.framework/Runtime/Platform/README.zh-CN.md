# HCGF.Platform

[English](README.md)

编辑器、Android、iOS、WebGL、微信和抖音的游戏代码均通过以下接口访问平台功能。平台安装器选择实现。测试渠道功能前请检查实际启用的提供方。

## 选择接口

- `IPlatformService` 负责生命周期事件、`GetSafeArea()`、`LoginAsync`、`ShareAsync`、`TriggerGC()`、帧率和屏幕常亮。
- 游戏通过 `IAdsService` 使用广告。`AdsService` 管理音频中断、插屏冷却与统计。`IAdProvider` 将 `MockAdProvider` 等模拟实现与 MAX、WX 或 TT 等 SDK 接入分离。
- `IIapService` 抽象 StoreKit、Google Play、Midas 和抖音支付等渠道的购买与恢复回调。验单履约使用 `IPurchaseService`。仅凭回调不能证明交易归属。
- `IHapticsService` 提供 `Light`、`Medium`、`Heavy`、`Success`、`Warning` 和 `Failure` 触感反馈。`IAnalyticsService` 记录事件与用户属性。
- `IGameRecorderService` 在抖音录制游戏画面。其他平台的默认实现不执行录制。`ISidebarService` 支持侧边栏回访和快捷入口。

## 配置广告位

在 `PlatformSettings` 中设置 `rewardedPlacements` 和 `interstitialPlacements`，为指定广告位覆盖默认广告单元 ID。其他广告位沿用默认 ID。

派发后取消等待不会释放激励广告位。在宿主返回最终结果前，广告位仍处于占用状态。开发测试可设置 `PlatformSettings.mockRewardedResult` 和 `mockAdDelaySeconds`。
