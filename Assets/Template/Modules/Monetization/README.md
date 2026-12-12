# HCGF.Template.Monetization

[简体中文](README.zh-CN.md)

This kit has no dependency on Economy or other feature kits. Its optional facade composes ads, persisted entitlement state and `IPurchaseService` from Core. Missing purchases return `Unavailable`; no Mock IAP is granted.

- `EntitlementInstaller` installs the independent `HCGF.Template.Entitlements` subassembly without Ads, Config or Purchases. The existing namespace and `tpl.monetization` SaveKey are retained; schema 4 preserves legacy entitlements, counters and transaction IDs.
- `MonetizationInstaller` installs that state plus the facade. `PlatformInstaller(settings, installAds: false)` omits ads; `AdsInstaller` installs the ad facade and its separate boot step when needed. Host boot no longer initializes IAP.
- `ShowRewardedAsync(placement, operationId, prepareReward, ct)` requires a stable operation ID and synchronous `Func<SaveBatch, bool>`. Prepare detached model changes only: no I/O, live grants, events or async work. Reward, counter and dedup ID commit together. A retry of an observed ad retains its original plan; an ambiguous commit requires Save recovery first. Completed IDs are retained, including across reset.
- Ad observations without provider replay credentials are session-scoped until committed. The API does not promise reward recovery after a crash in that window. Owner/session/epoch changes reject late rewards; a late successful ad can commit after UI cancellation, so capture `OpenToken` and recheck it before updating UI.
- `PurchaseProductAsync`, `PurchaseNoAdsAsync` and `RecoverPendingPurchasesAsync` return `OperationResult` and delegate to the separately installed verified processor. The catalog/planner maps custom store SKU to logical entitlement inside the same purchase batch. Direct string-list restore and arbitrary grant callbacks were removed before API freeze.
- UI and game policy subscribe to `HasNoAds` / `ObserveEntitlement`; state restoration does not depend on a purchase event. Banner suppression observes the same state. Interstitial gate/cooldown remain configurable.

IAA needs no Purchases assembly or online backend. IAP-only can install the independent state and purchase processor without the Monetization facade or ad SDK. Physical trimming combinations and authoritative refund reconciliation remain in the release acceptance plan. Never delete legacy proofs merely to reduce storage size.


`PrepareReplaceEntitlements(batch, ids)` replaces a complete verified authority projection, so missing IDs are revoked. Call it only inside the authority planner that commits the matching revision in the same batch. Offline reads keep the last committed projection until a newer authoritative result arrives. Legacy transaction IDs remain separate and block purchase processing through `IPurchaseHistoryGuard` until authenticated reconciliation; they never count as verified new-ledger receipts.

Ad claim IDs belong to the feature's durable business identity, not a window open or button click. The sample `IResultRewardService` owns result claim, coins and quest progression together. Presenters await `OperationResult` and handle `PendingRecovery`; notifications and animation are not grant mechanisms. SDKs without a queryable reward receipt cannot promise recovery after process death before a local candidate was written.

Commercial entitlements use schema 6 with `SyncEligible = false`. Schema 4 data and legacy transaction IDs are preserved, but ordinary cloud snapshots cannot restore revoked entitlements. Policy changes require an explicit schema upgrade. Unreconciled legacy purchase history blocks new purchases, replay and guest binding through `IPurchaseHistoryGuard`; retain the owning module until authoritative reconciliation completes.

## Reward retries and storage

After a successful provider callback, a definite local write failure returns `PendingRecovery` with reason `reward_not_persisted`. The service retries the original plan in the current player session with backoff up to 30 seconds, even after the window closes. If the write was ambiguous, Save retries the exact candidate first. The next rewarded request settles an earlier observation before opening another ad. An unavailable earlier plan prevents another show. Use only deterministic detached edits in the plan. Capture the offer amount before the SDK call. Recheck the claim model on open and on `RewardedAdCompletedEvent`. A pending receipt may be an operation ID, so only wait on `LocalSaveRecoveredEvent` for an actual local commit ID.

Schema 6 keeps previous IDs intact and packs new IDs ending in `/<positive decimal integer>` into 64-bit blocks by prefix. Use an immutable, unique series per run sequence, e.g. `revive/<series-guid>/71`. Gaps remain claimable. Leading zeroes and opaque IDs remain literal. Use `HasRewardedOperation` for membership. The old list alone cannot answer that question. Unbounded unique prefixes and opaque IDs still require capacity monitoring. Never drop paid transaction proofs to free space.

On orderly shutdown the built-in Save service accepts only previously captured local settlements. A failed reward drain keeps its dependencies available. Restore storage and retry `ShutdownAsync`. Abrupt process termination still requires a provider receipt for any reward with no local evidence.
