# HCGF.Platform

[English](README.md) | 简体中文

跨平台统一能力契约与原生 App / Unity Editor 默认实现（覆盖 iOS、Android、WebGL、微信小游戏、抖音小游戏）。

## 核心接口

| 接口 | 职责 |
|---|---|
| `IPlatformService` | 宿主初始化、`GetSafeArea()`、`LoginAsync`、`ShareAsync`、`TriggerGC()`、目标帧率与常亮屏幕。 |
| `IAdsService` / `IAdProvider` | 业务侧广告外观（`AdsService`：自动处理音频中断、插屏冷却与埋点）与可替换 SDK 提供者（`MockAdProvider` / MAX / WX / TT）。 |
| `IIapService` | 商店内购与恢复购买抽象（StoreKit、Google Play、米大师、抖音支付）。 |
| `IHapticsService` | 触觉震动反馈（`Light / Medium / Heavy / Success / Warning / Failure`）。 |
| `IAnalyticsService` | 埋点事件与用户属性上报接口。 |
| `IGameRecorderService` | 玩法录屏与分享（抖音小游戏启用，其余平台为空实现）。 |
| `ISidebarService` | 小游戏复访入口（抖音侧边栏复访 / 快捷方式）。 |

`PlatformSettings` 支持按逻辑广告位覆盖独立 `adUnitId`（`rewardedPlacements` / `interstitialPlacements`），未配置时自动回退至默认广告位 ID。

激励广告展示后，取消观察不会释放正在使用的广告位。宿主返回终态后才能开始下一次展示。可用 `PlatformSettings.mockRewardedResult` 和 `mockAdDelaySeconds` 测试模拟结果。
