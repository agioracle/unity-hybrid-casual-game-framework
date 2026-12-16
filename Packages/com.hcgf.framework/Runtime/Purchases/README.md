# HCGF.Purchases

[简体中文](README.zh-CN.md)

Optional purchase processing, independent of ads, UI and template kits. `HCGF.Core.IPurchaseService` is the game contract. Install `PurchaseInstaller(catalog, channel, verifier, authority)` and register the game's `IPurchaseFulfillmentPlanner`; install Session and Save first. Nothing installs or initializes purchases in an IAA project by default.

A ready authenticated owner, recoverable channel-to-owner association, historical product/SKU mapping, fulfillment planner and durable snapshot store are required before dispatch. Persist the attempt and Dispatching state before invoking the channel. `QueryAttemptAsync` must resolve the original attempt without starting a new purchase; an absent attempt is not proof that an in-flight charge cannot still arrive. The reference channel writes an atomic rejection tombstone for that case.

Verification must establish the original game/platform/store/environment/owner/attempt/product/version from trusted evidence. A product ID or current login alone is insufficient. For local fulfillment, persist an immutable transaction-to-owner reservation first; reward, logical entitlement mapping and transaction ledger then commit in one SaveBatch. Only a committed batch permits channel confirmation. Unknown writes, verification or confirmation remain PendingRecovery. Turning `AcceptNewPurchases` off keeps recovery available. UI cancellation detaches its wait; it does not discard an accepted purchase.

Authoritative mode requires `IPurchaseAuthority`: server binding, dedup and grant share a transaction. The client applies a versioned complete mirror, never a local additive reward. Older receipts cannot overwrite a newer mirrored revision. Strictly consistent consumable spending also needs a server operation that commits cost and business effect together. The reference backend and client coordinator implement that transaction protocol; real channel acceptance remains pending.

The ledger and owner reservations survive progress reset and are never FIFO-evicted. Capacity exhaustion refuses further commits. Preserve historical catalogs and a recovery path when stopping sales; physically removing a module with unresolved transactions is not a supported migration. Local reservations only establish uniqueness on this device; cross-device uniqueness requires the server.

No production store adapter or subscription renewal support is supplied or claimed. The local reference store is Editor-test-only. Do not wrap the old `IIapService` success callback as verified evidence. Existing legacy transaction IDs cannot establish original owner or reconstruct IDs already evicted by older versions: reconcile historical orders with the selected backend before enabling legacy customers' purchases. Public APIs follow the frozen contract 1.x [compatibility policy](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.md).


## Authority and readiness

`AuthoritativeOperationsInstaller` installs `AuthoritativeOperations` with an `IAuthoritativeTransport` and the existing fulfillment planner. `ExecuteAsync` journals an immutable operation ID/body before dispatch; `RecoverAsync` replays it, and `GetResult` reads its durable result. The backend must atomically commit cost, business effect and result. `RefreshAsync` applies a complete newer authority mirror, including revocations. Purchases and business actions share the same authority revision watermark. The planner must replace the full entitlement projection (`MonetizationModel.PrepareReplaceEntitlements` in the optional kit) in that batch; never add a receipt delta twice.

`IPurchaseReadiness` reports separate new-purchase and recovery state/reason; disabling sales leaves recovery available. Optional `IPurchaseHistoryGuard` instances are all checked before either path calls a channel. The entitlement kit supplies a guard for legacy transaction IDs. Those IDs alone cannot establish original ownership or replace evicted history: a project-specific authenticated reconciliation must rebuild the supported ledger/mirror and only then retire legacy markers in the same batch. Do not clear markers to bypass the gate. No production mapping can be supplied before a backend/store is selected.

## Capacity before dispatch

The default catalog reserves 64 KiB per pending attempt in its signed snapshot. Implement the optional `IPurchaseStorageBudget` on the catalog to return a positive per-product byte bound. Measure the largest *encoded* increase, including nested JSON escaping, receipt, authority snapshot, both ledger entries, confirmation and model changes. Include margin for channel changes. A bound is only as reliable as the chosen adapter limits. This check covers one record, not free device space or total host quota.

The intent and reservation commit together. A failed capacity check returns `Unavailable` with `purchase_capacity` before dispatch. Other commits respect the remaining reservation after restart. Fulfillment replaces the reservation with the verified attempt index, full transaction evidence and granted state in one commit. Keep historical records unchanged. On an ambiguous write `RecoverAsync` can retry the matching purchase candidate for its original owner. It never retries a different coordinator's write. Stopping sales must leave recovery installed.

For an ambiguous authority intent, keep the business operation ID returned in `OperationResult.Receipt`. Use the same `AuthoritativeOperations.RecoverAsync` and then inspect `GetResult(id)`. Recovery success means the queue drained. The business result may still be a rejection.

Recovery continues past individual unresolved orders to process independently verified purchases. A failed ledger write, changed owner or inconsistent mapping stops the pass. Inspect the returned pending receipt even if some items were delivered.
