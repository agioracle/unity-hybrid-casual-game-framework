# Monetization kit (HCGF.Template.Monetization & HCGF.Template.Entitlements)

[简体中文](README.zh-CN.md)

Policy-free IAA/IAP facade, rewarded-ad deduplication, interstitial gating and durable permanent entitlements. Split into two assemblies so games can install permanent entitlements (`Entitlements/`) without pulling in ads or config.

| | |
|---|---|
| Assemblies | `HCGF.Template.Monetization` and `HCGF.Template.Entitlements` (both namespace `HCGF.Template.Monetization`) |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.md), [HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.md), [HCGF.Config](../../../../Packages/com.hcgf.framework/Runtime/Config/README.md) (facade only), [HCGF.Platform](../../../../Packages/com.hcgf.framework/Runtime/Platform/README.md) (facade only), UniTask, VContainer, R3.Unity |
| Installed by | `MonetizationInstaller` (module ID `ads`) and/or `EntitlementInstaller` (module ID `entitlements`) in **HCGF → Create Game** |

## When to use

- Select `ads` (`MonetizationInstaller`) for rewarded ads, interstitials and banners; it installs `MonetizationStateInstaller` automatically and requires no purchase backend or login.
- Select `entitlements` (`EntitlementInstaller`) for permanent ownership such as Remove Ads (`IEntitlementWriter`) without requiring ads; combine with `iap` ([HCGF.Purchases](../../../../Packages/com.hcgf.framework/Runtime/Purchases/README.md), which requires `account`) to sell permanent products.
- `iap` alone can sell consumables without installing either assembly here; `MonetizationService` delegates purchase calls to optional `IPurchaseService` and returns `OperationStatus.Unavailable` (`"purchases_not_installed"`) when absent.

## Setup

Register `MonetizationInstaller` and/or `EntitlementInstaller` in `ConfigureGame`:

```csharp
new MonetizationInstaller(new MonetizationSettings
{
    noAdsEntitlementId = "remove_ads",
    interstitialRemoteConfigKey = "ads.interstitial_enabled",
    interstitialMinIntervalSeconds = 45f,
    resetInterstitialCooldownOnRewarded = true,
    interstitialGate = placement => true,
}).Install(builder);

// Add only when the game grants permanent entitlements (e.g. Remove Ads):
new EntitlementInstaller(new EntitlementSettings { noAdsEntitlementId = "remove_ads" }).Install(builder);
```

Both installers share `MonetizationStateInstaller`, which registers `MonetizationModel` under save key `tpl.monetization` (schema `6`, `SyncEligible = false`) and exposes `IAdRewardHistory`, `IAdSuppressionPolicy` and `IPurchaseHistoryGuard`. `MonetizationInstaller` also registers a `ShutdownStep` (`"hcgf.monetization"`, order `1020`) to drain in-flight rewarded settlements. Use `PlatformInstaller(settings, installAds: false)` to omit ads and `AdsInstaller` to add them explicitly.

## Usage

| Type | Purpose |
|---|---|
| `IMonetizationService` | `IsRewardedReady`, `ShowRewardedAsync`, `TryShowInterstitialAsync`, `ResetInterstitialCooldown`, `TryShowBanner`, `PurchaseProductAsync`, `PurchaseNoAdsAsync`, `RecoverPendingPurchasesAsync`. |
| `MonetizationModel` | Persistent state (`tpl.monetization`): `HasNoAds`, `RewardedAdsWatched`, `TotalPurchases`, `HasEntitlement`, `ObserveEntitlement`, `HasRewardedOperation`, `PrepareReplaceEntitlements`. |
| `IAdRewardHistory` | Rewarded-ad deduplication ledger (`RewardedAdsWatched`, `HasRewardedOperation`, `PrepareRewarded`). |
| `IAdSuppressionPolicy` | Exposes `ReadOnlyReactiveProperty<bool> HasNoAds`; automatically hides banners when owned. |
| `IEntitlementWriter` | Registered only by `EntitlementInstaller`: `PrepareEntitlement(batch, id)` and `PreparePurchaseCounter(batch)`. |
| `RewardedAdCompletedEvent` | Published on `IEventBus` after a rewarded-ad batch commits (`Placement`). |
| `EntitlementGrantedEvent` | Event struct carrying `EntitlementId` for game-level entitlement notifications. |

Settle a rewarded ad with a stable business operation ID and a synchronous detached batch planner:

```csharp
var token = OpenToken;
var result = await _monetization.ShowRewardedAsync(
    placement: "result_double",
    operationId: $"result_double/{seriesGuid}/{runIndex}",
    prepareReward: batch =>
    {
        _economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, rewardAmount) }, "rewarded_ad");
        return true;
    },
    ct: token);
if (token.IsCancellationRequested) return;
```

## Rules

- Pass a stable, unique `operationId` per business claim (up to 256 chars). Suffixing with `/<positive decimal integer>` (no leading zeros, e.g. `revive/<guid>/71`) packs membership into 64-bit `RewardBlock` bitmasks; always check with `HasRewardedOperation`.
- Keep `prepareReward` pure and synchronous: edit only the supplied `SaveBatch` draft; never perform I/O, mutate live state or start async work inside it.
- Capture `OpenToken` before awaiting `ShowRewardedAsync` and check it before touching the view; an observed ad reward continues settling in the service even if the window closes, and retries with exponential backoff up to 30 seconds on `PendingRecovery`.
- Never use `MonetizationSettings.noAdsEntitlementId` values that conflict between `MonetizationInstaller` and `EntitlementInstaller`; container build throws on mismatch.
- Never allow `IRemoteConfigService` to bypass `HasNoAds`, `interstitialGate` or cooldown; remote config (`ads.interstitial_enabled`, default `true`) can only restrict interstitials.
- Only a verified authority planner may call `PrepareReplaceEntitlements(batch, ids)` (committing its authority revision in the same batch). Because `SyncEligible` is `false`, ordinary cloud saves cannot restore revoked entitlements.
- Preserve `IPurchaseHistoryGuard` (`HistoryReadiness` returns `RecoveryRequired` if legacy `processedTransactionIds` are non-empty) until authenticated reconciliation completes.

## Tests

EditMode coverage lives in `Assets/Template/Tests/Editor/MonetizationReliabilityTests.cs` (reward commit faults, shutdown drain, owner changes, UI cancellation, sparse `RewardBlock` bitmasks, entitlement revocation, legacy transaction guard and remote switch restriction), `Assets/Template/Tests/Editor/TemplateEditModeTests.cs` and `Samples/Assets/Game/Tests/Editor/ResultRewardTests.cs`.
