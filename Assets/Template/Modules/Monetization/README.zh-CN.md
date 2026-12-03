# HCGF.Template.Monetization

[English](README.md) | 简体中文

无策略耦合的 IAA（广告）+ IAP（内购）变现套件，与 `Template.Economy` 完全解耦，支持在回调中发放任意游戏效果（复活、技能重随、三倍结算、建造加速、通行证或免广告权益）。

## 核心组件

- **`MonetizationModel`（`SaveableModel<MonetizationSaveDto>`）**：
  - 持久化通用非消耗型权益集合 `ownedEntitlements`（`ObserveEntitlement(id)`、`HasEntitlement(id)`、`HasNoAds`）、累计激励广告次数 `RewardedAdsWatched` 与内购次数 `TotalPurchases`。
- **`IMonetizationService` / `MonetizationService`**：
  - `ShowRewardedAsync(placement, onRewarded, ct)`：调用 `IAdsService` 播放激励视频；完整看完后累加计数、执行 `onRewarded` 回调、立即落盘脏数据、发布 `RewardedAdCompletedEvent`、上报 `"ad_reward_claimed"`，并按配置重置插屏冷却（`resetInterstitialCooldownOnRewarded`）。
  - `PurchaseProductAsync(productId, isEntitlement, onGranted, ct)` 与 `PurchaseNoAdsAsync(productId, ct)`：统一封装消耗品与非消耗权益购买，自动隐藏 Banner、发布 `EntitlementGrantedEvent` 并上报 `"iap_purchase"`。
  - `RestoreEntitlements(entitlementIds)`：支持 iOS 恢复购买或账号重登同步权益。
  - `TryShowInterstitialAsync(placement, ct)` 与 `TryShowBanner(placement)`：依次校验 `HasNoAds` 权益、远程配置开关（`ads.interstitial_enabled`）、自定义业务门禁委托 `MonetizationSettings.interstitialGate`（如新手前 N 关免插屏）以及带时钟回拨保护的 `interstitialMinIntervalSeconds` 最小间隔。
- **`MonetizationInstaller`**：独立安装器，仅依赖 L1 框架层契约。
