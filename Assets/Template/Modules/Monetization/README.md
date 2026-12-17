# HCGF.Template.Monetization

[简体中文](README.zh-CN.md)

The optional facade combines ads, saved entitlements and `IPurchaseService` from Core. It requires no other kit. If the purchase processor is absent, purchase requests return `Unavailable`. The facade grants no simulated purchase.

Ads use `IAdRewardHistory` for deduplication and `IAdSuppressionPolicy` for existing no-ads restrictions. `MonetizationStateInstaller` provides shared state and history protection. Permanent entitlements adds `IEntitlementWriter`. All use schema 6 of `tpl.monetization`, excluded from ordinary progress sync.

## Select the services

- `EntitlementInstaller` installs `HCGF.Template.Entitlements` without Ads, Config or Purchases. Keep the namespace and the `tpl.monetization` save key.
- `MonetizationInstaller` adds the facade to that state. `PlatformInstaller(settings, installAds: false)` omits ads. `AdsInstaller` adds the ad service and its boot step. Host startup does not initialize purchases.
- Interstitials use local policy. An optional `IRemoteConfigService` can disable them with `ads.interstitial_enabled`. A missing key defaults to true. No override bypasses no-ads ownership, the local gate or cooldown. The assembly still references the interface in `HCGF.Config`.
- Ads alone need no purchase processor or online backend. Generated IAP games add Account and can sell the simulated `test_credit` without ads or entitlements. Add Permanent entitlements for `remove_ads`. Only add Advertising if the game displays ads.

## Settle a rewarded ad

1. Use `ShowRewardedAsync(placement, operationId, prepareReward, ct)`. Capture the offer amount before the SDK call. Use one durable ID per business claim, even if the player reopens the window.
2. Supply a deterministic, synchronous `Func<SaveBatch, bool>`. Edit only detached drafts. Do not perform I/O, change live balances, publish events or start asynchronous work.
3. Commit the reward, counter and operation ID together. The sample `IResultRewardService` includes the result claim, coins and quest progress. Notifications and animations only display the outcome.
4. Await `OperationResult`. Capture `OpenToken` before the request. Check it again before updating the view. A successful callback can settle after the window closes. A change of owner, session or epoch invalidates late rewards.

### Recover an unfinished reward

A definite local write failure after provider success returns `PendingRecovery` with `reward_not_persisted`. The service retries the original plan in the current session, even after the window closes. The retry interval increases to 30 seconds. For an uncertain write, Save retries the exact candidate first.

The next rewarded request must settle the earlier observation before another ad can start. A missing plan blocks the new ad. Read the claim state on open and on `RewardedAdCompletedEvent`. A pending receipt can identify an operation. Wait for `LocalSaveRecoveredEvent` only with a local commit ID.

Without a local candidate or a receipt the provider can replay, recovery after process termination is uncertain. During orderly shutdown, Save accepts only local settlements that the service captured earlier. A failed drain retains dependencies. Restore storage access before retrying `ShutdownAsync`.

### Keep operation IDs

Schema 6 retains previous IDs across resets. It packs new IDs with a `/<positive decimal integer>` suffix into 64-bit blocks per prefix. Use a unique, immutable series such as `revive/<series-guid>/71`. Gaps remain available. IDs with leading zeros and opaque IDs remain literal. Check membership with `HasRewardedOperation` instead of the old list alone. Monitor capacity when prefixes or opaque IDs grow without a limit.

## Purchases and revocations

`PurchaseProductAsync`, `PurchaseNoAdsAsync` and `RecoverPendingPurchasesAsync` delegate to the verified processor and return `OperationResult`. The catalog and planner map a store SKU to its entitlement in the purchase batch. The current API excludes arbitrary grant callbacks and direct restoration from string lists.

Observe `HasNoAds` or `ObserveEntitlement` for UI and banner suppression. Restoration needs no purchase event. Configure interstitial eligibility and cooldown separately.

Only the authority planner can call `PrepareReplaceEntitlements(batch, ids)` with the complete verified set. Commit the corresponding revision in the same batch. Missing IDs lose their entitlements. Offline reads use the last committed set until a newer result arrives. Test refund reconciliation before release.

Schema 6 sets `SyncEligible = false` and retains schema 4 entitlements, counters and transaction IDs. Ordinary cloud saves cannot restore revoked rights. Policy changes require an explicit schema upgrade. `IPurchaseHistoryGuard` blocks purchases, replay and guest binding until authenticated reconciliation completes. Keep the owning module and legacy proofs. Old IDs alone cannot verify receipts in the new ledger.
