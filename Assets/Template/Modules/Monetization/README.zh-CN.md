# HCGF.Template.Monetization

[English](README.md) | 简体中文

可插拔游戏模板套件，提供混合休闲 IAA + IAP 变现服务与零侵入经济漏斗埋点桥接。

## 核心组件

- **`MonetizationModel`**：持久化 `HasNoAds`（`ReadOnlyReactiveProperty<bool>`）、`RewardedAdsWatched` 与 `TotalPurchases`。
- **`IMonetizationService` / `MonetizationService`**：
  - `ClaimAdRewardAsync(reward, placement, ct)`：播放激励视频 -> 通过 `IEconomyService` 发奖 -> 立即落盘 -> 发布 `RewardedAdCompletedEvent`。
  - `PurchaseNoAdsAsync(productId, ct)`：调用 `IIapService.PurchaseAsync` 解锁免插屏权益、隐藏 Banner 并上报 `iap_purchase`。
  - `TryShowInterstitialAsync(placement, ct)` & `TryShowBanner(placement)`：自动为 `NoAds` 玩家拦截插屏与 Banner，并响应远程配置开关 `ads.interstitial_enabled`（A/B 实验）。
- **`EconomyAnalyticsBridge`**：监听 `ItemChangedEvent` 自动上报 `economy_earn` / `economy_spend` 漏斗。
- **`MonetizationInstaller`**：单行安装器。
