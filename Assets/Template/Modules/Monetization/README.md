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

Check the loaded save scope against the current owner before reading claims or showing an ad. Reward settlement uses `IDeferredLocalCommit` on the selected save when available. Legacy implementations run the same plan through `BeginBatch` and `Commit`. Implement deferred commits for settlement during shutdown. After definite rejection retry settlement under the original operation ID. Resolve uncertain commits first. If the process ends before a successful callback is persisted, reconcile with provider evidence.

For settlement only, cast the selected facade to `IObservedRewardRecovery` and call `RetryObservedReward(operationId)`. It retries the original owner's plan or confirms an already committed receipt without displaying an ad. Missing evidence stays `PendingRecovery`. Release a game-side reservation only after definite non-dispatch or a confirmed no-reward outcome. A provider reporting `Failed` still yields `Rejected` from `ShowRewardedAsync`, with reason `ad_failed`. This does not authorize replay.

- Pass a stable, unique `operationId` per business claim (up to 256 chars). Suffixing with `/<positive decimal integer>` (no leading zeros, e.g. `revive/<guid>/71`) packs membership into 64-bit `RewardBlock` bitmasks; always check with `HasRewardedOperation`.
- Keep `prepareReward` pure and synchronous: edit only the supplied `SaveBatch` draft; never perform I/O, mutate live state or start async work inside it.
- Capture `OpenToken` before awaiting `ShowRewardedAsync` and check it before touching the view; an observed ad reward continues settling in the service even if the window closes, and retries with exponential backoff up to 30 seconds on `PendingRecovery`.
- Never use `MonetizationSettings.noAdsEntitlementId` values that conflict between `MonetizationInstaller` and `EntitlementInstaller`; container build throws on mismatch.
- Never allow `IRemoteConfigService` to bypass `HasNoAds`, `interstitialGate` or cooldown; remote config (`ads.interstitial_enabled`, default `true`) can only restrict interstitials.
- Cancellation before dispatch prevents an interstitial. After dispatch it ends only the caller’s wait. The service still records cooldown on a successful close. The sales switch is rechecked before a new purchase and leaves recovery available.
- Only a verified authority planner may call `PrepareReplaceEntitlements(batch, ids)` (committing its authority revision in the same batch). Because `SyncEligible` is `false`, ordinary cloud saves cannot restore revoked entitlements.
- Preserve `IPurchaseHistoryGuard` (`HistoryReadiness` returns `RecoveryRequired` if legacy `processedTransactionIds` are non-empty) until authenticated reconciliation completes.

Call `IMonetizationService.TryShowInterstitialAsync` once after a level. The kit calls `IAdsService.ShowInterstitialAsync` for platform readiness without stacking cooldowns. `Dismissed` can also mean a skip and must never trigger a fallback ad. The tutorial range belongs to the game.

The kit reserves the slot before invoking the game gate. Reentrant interstitials or requests during a reward operation return `Failed`. After approval it rechecks shutdown, ad removal and the remote switch. By default, a watched reward starts cooldown even if the write fails. A successful commit restarts the timer.

Optionally inspect the selected service as `IInterstitialReadiness` for contention, ad removal, the remote switch, kit cooldown and platform readiness. Inspection never evaluates the game gate or shows an ad. Clock rollback still normalizes the cooldown anchor. Missing platform probes report `readiness_unknown`.

To handle eligibility changes during synchronous callbacks, set `MonetizationSettings.captureAdGuard`. Capture the owner, save epoch and result per request and return a synchronous read-only check. Return null for unrelated placements. Avoid probing readiness inside the check. The default platform checks immediately before provider dispatch. Legacy facades can only be checked at handoff. A stop cannot revoke an observed reward.

The kit captures eligibility for a new request before settling an earlier observed reward. Settlement notifications cannot redirect the request to another round. A recorded operation ID can return completion without a second show. Readiness probes block nested shows. When the entitlement source confirms ad removal, `PurchaseNoAdsAsync` rejects repeat sales (`already_owned`). Use `RecoverPendingPurchasesAsync` to reconcile the original transaction.

If the reward preparation callback throws `OverflowException` (for example, the wallet filled during playback), the kit discards the draft and returns `PendingRecovery` with the operation ID. It retries the same plan in memory without showing another ad. Keep preparation limited to draft edits. Explicitly returning false still rejects the plan. An uncommitted observation alone cannot survive process loss.

## Tests

EditMode coverage lives in `Assets/Template/Tests/Editor/MonetizationReliabilityTests.cs` (reward commit faults, shutdown drain, owner changes, UI cancellation, sparse `RewardBlock` bitmasks, entitlement revocation, legacy transaction guard and remote switch restriction), `Assets/Template/Tests/Editor/TemplateEditModeTests.cs` and `Samples/Assets/Game/Tests/Editor/ResultRewardTests.cs`.
