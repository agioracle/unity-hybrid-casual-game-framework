# HCGF.Template.Monetization

English | [简体中文](README.zh-CN.md)

Policy-free IAA + IAP monetization Feature Kit completely decoupled from `Template.Economy` so rewarded ads and purchases can grant any game-specific outcome (revives, rerolls, x3 coins, speed-ups, VIP passes, or NoAds).

## Key Components

- **`MonetizationModel` (`SaveableModel<MonetizationSaveDto>`)**:
  - Persists generic non-consumable `ownedEntitlements` (`ObserveEntitlement(id)`, `HasEntitlement(id)`, `HasNoAds`), `RewardedAdsWatched`, and `TotalPurchases`.
- **`IMonetizationService` / `MonetizationService`**:
  - `ShowRewardedAsync(placement, onRewarded, ct)`: Shows a rewarded video ad via `IAdsService`; on `AdResult.Rewarded`, increments lifetime counters, invokes `onRewarded`, flushes dirty saves, publishes `RewardedAdCompletedEvent`, tracks `"ad_reward_claimed"`, and optionally resets the interstitial timer (`resetInterstitialCooldownOnRewarded`).
  - `PurchaseProductAsync(productId, isEntitlement, onGranted, ct)` & `PurchaseNoAdsAsync(productId, ct)`: Executes `IIapService.PurchaseAsync`, records entitlements, hides banners on `NoAds`, publishes `EntitlementGrantedEvent`, and tracks `"iap_purchase"`.
  - `RestoreEntitlements(entitlementIds)`: Restores non-consumables on iOS / account login.
  - `TryShowInterstitialAsync(placement, ct)` & `TryShowBanner(placement)`: Suppresses ads when `HasNoAds` is owned, checks `IRemoteConfigService` (`ads.interstitial_enabled`), evaluates optional `MonetizationSettings.interstitialGate` (e.g., tutorial level grace period), and enforces clock-rollback-safe `interstitialMinIntervalSeconds`.
- **`MonetizationInstaller`**: Standalone installer requiring only Tier 1 framework contracts.
