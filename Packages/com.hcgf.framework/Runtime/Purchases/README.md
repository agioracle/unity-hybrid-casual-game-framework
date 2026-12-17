# HCGF.Purchases

[简体中文](README.zh-CN.md)

`HCGF.Core.IPurchaseService` is the game interface for purchases. The processor requires no ads, UI or template kits. Ad-only games omit the processor. Supply production store verification and subscription renewal separately.

Create Game adds Account for IAP. The generated store runs in the Editor and development builds. Each verified `test_credit` order adds one credit in the same `SaveBatch` as the order record. The `simulation.test_credit` model is excluded from ordinary cloud sync. Select Permanent entitlements for `remove_ads`. Test recovery even when sales are disabled. Replace development adapters before release.

## Prepare a purchase

1. Install Session and Save. Register the game's `IPurchaseFulfillmentPlanner`. Install `PurchaseInstaller(catalog, channel, verifier, authority)`.
2. Check the authenticated owner, the recoverable link between the channel and owner, and the historical product-to-SKU mapping. Check the planner and durable snapshot store before dispatch.
3. Save the attempt and `Dispatching` state before calling the channel. `QueryAttemptAsync` must query the original attempt without creating another purchase. A missing attempt does not exclude a delayed charge. The reference channel atomically records a rejection to prevent a later charge.

## Verify and fulfill

Use trusted evidence to identify the original game, platform, store, environment, owner, attempt, product and version. A product ID, current login or legacy `IIapService` callback alone cannot establish ownership.

- For local fulfillment, first save an immutable link between the transaction and its owner. Commit the reward, logical entitlement and transaction ledger in one `SaveBatch`. Confirm the purchase with the channel only after that commit. Local reservations enforce uniqueness on one device only.
- For cross-device authority, provide `IPurchaseAuthority`. The server binds the owner, prevents duplicate fulfillment and grants the purchase in one transaction. Apply the complete versioned mirror on the client. Never add a second local reward or replace a newer revision with an older receipt.

An uncertain write, verification or confirmation returns `PendingRecovery`. Closing a window only ends its wait. The service retains accepted purchases. Recovery can process independent verified orders even if another order remains unresolved. A failed ledger write, owner change or inconsistent mapping stops the pass. Check the pending receipt even after partial delivery.

## Reserve storage before dispatch

The default catalog reserves 64 KiB per pending attempt in the signed snapshot. A catalog can implement `IPurchaseStorageBudget` to specify a positive byte limit for each product. Measure the largest encoded increase. Include nested JSON escaping, receipts, the authority snapshot, both ledger entries, confirmation and model changes. Allow for channel changes. Adapter limits determine the accuracy of this estimate. The check covers one record, not total quota or free device space.

The intent and reservation commit together. Insufficient capacity returns `Unavailable` with `purchase_capacity` before dispatch. Other writes must respect the remaining reservation across restarts. Fulfillment replaces the reservation with the verified attempt index, transaction evidence and granted state in one commit. `RecoverAsync` can retry an uncertain purchase write only for its original owner and coordinator.

## Reconcile authoritative actions

`AuthoritativeOperationsInstaller` installs `AuthoritativeOperations` with `IAuthoritativeTransport` and the fulfillment planner. For consumables, the server must commit the cost, business effect and result together. The reference backend and client implement this protocol. Real channels still require acceptance.

1. `ExecuteAsync` saves the immutable operation ID and body before dispatch. Keep the ID from `OperationResult.Receipt` when the outcome is uncertain.
2. Call `AuthoritativeOperations.RecoverAsync` to replay the intent. Read `GetResult(id)` afterward. Successful recovery means the queue drained. The business result can still be a rejection.
3. `RefreshAsync` applies a complete newer mirror, including revocations. Purchases and other actions share one revision watermark. Replace the entire entitlement set in that batch with `MonetizationModel.PrepareReplaceEntitlements` when using the kit. Never apply the same receipt delta twice.

## Stop sales without losing evidence

`IPurchaseReadiness` reports separate states and reasons for new purchases and recovery. Set `AcceptNewPurchases` to false to stop sales. Keep historical catalogs and recovery available. Progress reset preserves the ledger and owner reservations. Never evict them by age or remove the module with unresolved transactions. Capacity exhaustion blocks further commits.

Both paths check all registered `IPurchaseHistoryGuard` instances before channel access. The entitlement kit supplies a guard for legacy IDs. These IDs cannot prove the original owner or reconstruct discarded records.

Choose the backend and store before mapping historical orders. Reconcile authenticated history before enabling new purchases for those players. Rebuild the supported ledger and mirror before retiring old markers in the same batch. Never remove markers to bypass the check.

Public APIs follow the [frozen 1.x contract](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.md).
