# HCGF.Purchases

[简体中文](README.zh-CN.md)

Crash-recoverable, single-owner in-app purchase processor (`HCGF.Core.IPurchaseService`) and optional server-authoritative action pipeline (`AuthoritativeOperations`). Works independently of ads, UI, or template kits.

| | |
|---|---|
| Assembly | `HCGF.Purchases` (namespace `HCGF.Purchases`) |
| Depends on | `HCGF.Core`, `HCGF.Save`, `UniTask`, `VContainer` |
| Installed by | `PurchaseInstaller` (module ID `iap` in Create Game, requires `account`), optional `AuthoritativeOperationsInstaller` |

## When to use

Install `HCGF.Purchases` for any game that sells consumables or permanent entitlements. Ad-only games omit this module.

Keep channel readiness, catalog and storage budget callbacks read-only. The service rejects nested orders during synchronous checks and rechecks the session and save epoch before writing a new intent. Ask the player to confirm again after a reset. `RecoverAsync` can still join an active transaction for the same owner and recovery remains available during a sales stop.

Recheck the original session after historical catalog lookup and before fulfillment. A recovery pass confirms each transaction at most once, even when the pending list repeats a ledger entry. A later pass can retry a lost confirmation.

## Setup

1. Install Session, Save, and [`AccountSessionInstaller`](../Cloud/README.md).
2. Register your game's `IPurchaseFulfillmentPlanner` in `ConfigureGame`.
3. Install `new PurchaseInstaller(catalog, channel, verifier, authority).Install(builder)` — registers `PurchaseService` as `IPurchaseService` and `IPurchaseReadiness`, plus a `ShutdownStep` (order `1000`). Pass `authority` (`IPurchaseAuthority`) for products using `PurchaseFulfillmentMode.Authoritative`.
4. Optionally install `new AuthoritativeOperationsInstaller(transport).Install(builder)` for server-authoritative paid spends and entitlement refreshes (`ShutdownStep` order `1010`).

### Development vs. production adapters

- **Development simulation**: Selecting `iap` in Create Game generates `DevelopmentStoreInstaller` (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`). It implements `IPurchaseCatalog`, `IPurchaseChannel`, `IPurchaseVerifier`, and `IPurchaseFulfillmentPlanner` locally (`StoreId = "simulation"`, `Environment = "development"`), granting `test_credit` into `TestCreditModel` (`SyncEligible => false`) and optionally `remove_ads` when `entitlements` is selected.
- **Production**: Replace `DevelopmentStoreInstaller` with real store channel integration (StoreKit, Google Play, Midas, Douyin Pay), backend receipt verification (`IPurchaseVerifier`), and cross-device authority (`IPurchaseAuthority`) where needed. Remove `DevelopmentAdapterGuard` only after all development adapters are replaced.

## Usage

| Type | Purpose |
|---|---|
| `PurchaseService` | Implements `HCGF.Core.IPurchaseService` (`PurchaseAsync`, `RecoverAsync`, `AcceptNewPurchases`) and `IPurchaseReadiness` (`NewPurchaseReadiness`, `RecoveryReadiness`). |
| `OperationResult` / `OperationStatus` | Defined in `HCGF.Core`: `Completed`, `Rejected`, `PendingRecovery`, `Unavailable`, `Cancelled`, plus `Reason` and `Receipt`. |
| `IPurchaseCatalog` / `IPurchaseStorageBudget` | Maps product IDs to `PurchaseProduct` (`FindCurrent`, `FindHistorical`). Optional `IPurchaseStorageBudget` overrides the default 64 KiB per-attempt snapshot reservation. |
| `ISaveCapacity` | Optional. Default-budget sales consult `RemainingBytes` for readiness. Unknown capacity and custom product budgets rely on the actual commit. Dispatch requires a committed intent with its reservation. Recovery bypasses the estimate. |
| `IPurchaseChannel` / `IPurchaseVerifier` | Store dispatch, attempt/pending queries, confirmation (`ConfirmAsync`), and trusted verification (`VerifyAsync`) returning `VerifiedPurchase`. |
| `IPurchaseFulfillmentPlanner` | Synchronous detached `SaveBatch` edits: `PrepareLocal` for local products, `PrepareAuthoritativeMirror` for server-authoritative snapshots. |
| `IPurchaseAuthority` / `PurchaseAuthorityReceipt` | Server-side atomic owner binding, deduplication, and grant returning a versioned mirror (`revision`, `snapshot`). |
| `IPurchaseHistoryGuard` | Defined in `HCGF.Core`: blocks dispatch and replay while legacy commercial history is unreconciled (e.g. `MonetizationModel` legacy `processedTransactionIds`). |
| `AuthoritativeOperations` | `ExecuteAsync`, `RecoverAsync`, `RefreshAsync`, and `GetResult(operationId)` over `IAuthoritativeTransport`, sharing one revision watermark with purchases. |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;

public sealed class ShopPurchaseHelper
{
    private readonly IPurchaseService _purchases;
    private readonly IPurchaseReadiness _readiness;

    public ShopPurchaseHelper(IPurchaseService purchases, IPurchaseReadiness readiness)
    {
        _purchases = purchases;
        _readiness = readiness;
    }

    public async UniTask<OperationResult> BuyOrRecoverAsync(string productId, CancellationToken ct)
    {
        if (!_readiness.NewPurchaseReadiness.IsReady)
            return await _purchases.RecoverAsync(ct);

        var result = await _purchases.PurchaseAsync(productId, ct);
        if (result.Status == OperationStatus.PendingRecovery)
            return await _purchases.RecoverAsync(ct);

        return result;
    }
}
```

## Rules

- Recover each attempt under its original owner, store and environment. A pending item cannot replace a saved receipt before verification. If a grant notification changes the session, return to the original account and run `RecoverAsync` to finish confirmation.
- Persist the `Dispatching` intent and storage reservation before calling `IPurchaseChannel.DispatchAsync`; insufficient snapshot space returns `Unavailable` (`purchase_capacity`) before any store call.
- Commit reward, entitlement, and transaction ledger (`hcgf.purchase.transaction`) in one `SaveBatch` before calling `IPurchaseChannel.ConfirmAsync`. Inside `PrepareLocal` and `PrepareAuthoritativeMirror`, only edit the detached `SaveBatch`—never perform I/O, fire events, or confirm with the store.
- Treat `OperationStatus.PendingRecovery` as unresolved. Recover under the original authenticated owner with `RecoverAsync` instead of repeating `PurchaseAsync`. Canceling a UI `CancellationToken` returns `PendingRecovery` (`ui_wait_cancelled`) while the service finishes the owned operation.
- Keep `IPurchaseCatalog.FindHistorical` valid for all past catalog versions and keep `RecoverAsync` running even when sales are stopped (`AcceptNewPurchases = false`). Never evict the transaction ledger or owner reservations by age or progress reset.
- Never remove or bypass an `IPurchaseHistoryGuard` (such as legacy transaction IDs in `MonetizationModel`); reconcile authenticated history first, then retire legacy markers in the same `SaveBatch`.
- For `AuthoritativeOperations`, keep `OperationResult.Receipt` on uncertain outcomes, replay via `RecoverAsync`, inspect `GetResult(id)`, and use `RefreshAsync` to apply complete versioned mirrors (including revocations). Never apply a receipt delta twice.

## Tests

- [PurchaseReliabilityTests.cs](../../Tests/Editor/PurchaseReliabilityTests.cs) — intent-before-dispatch, grant-before-confirm, write faults, owner-change fencing, UI cancellation, local owner reservation, 100+ order dedup across resets, and `AuthoritativeOperations` recovery.
- [ReferencePurchaseProtocolValidation.cs](../../Tests/Editor/ReferencePurchaseProtocolValidation.cs) — end-to-end purchase and authoritative operation protocol checks against the reference backend.

Public contracts follow the [frozen 1.x API contract](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/ARCHITECTURE.md).
