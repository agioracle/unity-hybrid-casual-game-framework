# HCGF.Template.Monetization

English | [简体中文](README.zh-CN.md)

Pluggable Game Template kit implementing Hybrid-Casual IAA + IAP monetization policies and automatic funnel analytics.

## Key Components

- **`MonetizationModel`**: Persists `HasNoAds` (`ReadOnlyReactiveProperty<bool>`), `RewardedAdsWatched`, and `TotalPurchases`.
- **`IMonetizationService` / `MonetizationService`**:
  - `ClaimAdRewardAsync(reward, placement, ct)`: Shows a rewarded video ad, credits items via `IEconomyService`, persists immediately, and publishes `RewardedAdCompletedEvent`.
  - `PurchaseNoAdsAsync(productId, ct)`: Calls `IIapService.PurchaseAsync`, unlocks `HasNoAds`, hides banners, and tracks `iap_purchase`.
  - `TryShowInterstitialAsync(placement, ct)` & `TryShowBanner(placement)`: Automatically suppresses forced ads for `NoAds` buyers and honors the remote A/B flag `ads.interstitial_enabled`.
- **`EconomyAnalyticsBridge`**: Subscribes to `ItemChangedEvent` and automatically reports `economy_earn` / `economy_spend` funnels.
- **`MonetizationInstaller`**: Single-line installer.
