# HCGF.Cloud

[简体中文](README.zh-CN.md)

Account session switching, durable active-account binding, one-time app guest-to-account migration, and compare-and-swap (CAS) cloud save synchronization for ordinary progress.

| | |
|---|---|
| Assembly | `HCGF.Cloud` (namespace `HCGF.Cloud`) |
| Depends on | `HCGF.Core`, `HCGF.Save`, `HCGF.Network`, `UniTask`, `VContainer` |
| Installed by | `AccountSessionInstaller`, `AccountMigrationInstaller`, `CloudSaveInstaller` (module IDs `account` and `cloud` in Create Game; `iap` requires `account`) |

## When to use

Install `HCGF.Cloud` when your game needs authenticated accounts, account switching, one-time guest progress import, or cloud progress sync. A local ad-only build needs none of these installers.

**Custom composition.** Login and migration require `IPlayerSessionController`. Register a singleton implementing `IAccountSaveService` as `ISaveService`. Both installers use the gameplay instance and share one binding boot step. A prebuilt `ActiveAccountBinding` waives `ISaveSnapshotStore` and `SaveSettings` for login only. Migration still requires both. `ValidateModules` reads declarations. Container construction rejects missing account capability, transient saves and conflicting instances.

Guest import checks source, reset epoch, pending transactions and target data before dispatch. If the target has unsynchronized progress, sign in and reconcile that account first, preserving the guest save. After a lost response, call `ContinueAsync` with proofs for the original owners to query the same migration. On conflict explicitly keep remote or abort.

## Setup

Register only the installers you need in `ConfigureGame`, after Session and Save:

- `new AccountSessionInstaller(IAccountAuthenticator).Install(builder)` — enables login, account switch, and logout; registers `ShutdownStep` (order `960`).
- `new AccountMigrationInstaller(IAccountMigrationTransport).Install(builder)` — enables explicit app guest-to-account import; registers `ShutdownStep` (order `950`). Both account installers share one `ActiveAccountBinding` and `AccountBindingBootStep` (`BootOrder.Platform + 20`, runs between local Session and Save).
- `new CloudSaveInstaller(ICloudSaveTransport).Install(builder)` — enables `ICloudSaveCoordinator` for `SyncEligible` save models; registers `ShutdownStep` (order `900`).

`HttpCloudSaveTransport(IHttpService, baseUrl)` (`/v1/cloud`) and `HttpAccountMigrationTransport(IHttpService, baseUrl)` (`/v1/migration/{import|query|abort}`) implement Protocol v1 over HTTPS (loopback HTTP is permitted for local tests only).

### Development vs. production adapters

- **Development simulation**: Selecting `account` (and optionally `cloud`) in Create Game generates `DevelopmentAccountInstaller` (compiled under `#if UNITY_EDITOR || DEVELOPMENT_BUILD`). It runs a single-device sandbox backed by `ISaveSnapshotStore` (`account:local-test`, token `"test"`) with no network traffic.
- **Reference test server**: `Tools/reference_backend/server.py` provides a local SQLite Protocol v1 server for automated verification. Neither the sandbox nor the reference adapters declare `[ProductionAdapter]`.
- **Production**: Replace `DevelopmentAccountInstaller` with your real `IAccountAuthenticator`, `ICloudSaveTransport`, and (if used) `IAccountMigrationTransport` marked with `[ProductionAdapter("<Platform>")]`, and remove `DevelopmentAdapterGuard` before release.

## Usage

| Type | Purpose |
|---|---|
| `IAccountAuthenticator` / `AuthenticatedAccount` | Exchanges platform login proof with your backend; returns a stable `account:<id>` `SaveScope` and access token. |
| `AccountSessionCoordinator` | `LoginAsync`, `LogoutAsync`, `RecoverSwitch`, and `CaptureRequest()` (creates `CloudRequestContext` for online calls). |
| `ActiveAccountBinding` | Durable active-owner pointer restored during `AccountBindingBootStep` (offline ownership only—never restores tokens). |
| `ICloudSaveCoordinator` / `CloudSaveCoordinator` | `SyncAsync` and `ResolveConflictAsync(context, KeepLocal \| KeepRemote)` returning `CloudSyncResult` (`Synchronized`, `PendingUpload`, `Conflict`, `PendingRecovery`, `Cancelled`, `Unavailable`). |
| `ICloudSaveTransport` / `HttpCloudSaveTransport` | Protocol v1 `ReadAsync` and CAS `PushAsync` (`baseVersion`, `operationId`, `contentId`). |
| `AccountMigrationCoordinator` | `BeginAsync(source, target)` and `ContinueAsync(sourceProof, target, action, keepRemote)` for one-time guest binding (`AccountReady`, `GuestReady`, `Conflict`, `PendingRecovery`, `Cancelled`, `Unavailable`). |
| `IAccountMigrationTransport` / `HttpAccountMigrationTransport` | Protocol v1 `SendAsync` for `Import`, `Query`, and `Abort`. |

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;

public sealed class CloudSyncHelper
{
    private readonly AccountSessionCoordinator _accounts;
    private readonly ICloudSaveCoordinator _cloud;

    public CloudSyncHelper(AccountSessionCoordinator accounts, ICloudSaveCoordinator cloud)
    {
        _accounts = accounts;
        _cloud = cloud;
    }

    public async UniTask<CloudSyncResult> LoginAndSyncAsync(bool preferLocalOnConflict, CancellationToken ct)
    {
        var login = await _accounts.LoginAsync(ct);
        if (!login.Succeeded)
            return new CloudSyncResult(CloudSyncStatus.Unavailable);

        var ctx = _accounts.CaptureRequest();
        var result = await _cloud.SyncAsync(ctx, ct);
        if (result.Status == CloudSyncStatus.Conflict)
        {
            var choice = preferLocalOnConflict ? CloudConflictResolution.KeepLocal : CloudConflictResolution.KeepRemote;
            return await _cloud.ResolveConflictAsync(ctx, choice, ct);
        }
        return result;
    }
}
```

## Rules

- A rejected initial migration write leaves the guest writable. After preparation, use the original source and target to recover. Only explicit `keepRemote` after a conflict allows different remote content. If local edits or a newer cloud version appear during import, preserve both saves and reconcile the target before continuing the same migration. Never start a second import.
- Reserve `account:` and `guest:` prefixes for `SaveScope.OwnerId`. Never use a short-lived platform login code as an owner ID.
- Call `LoginAsync` with fresh credentials after every restart before `CaptureRequest()`; `ActiveAccountBinding` restores offline ownership only, never tokens.
- Keep access tokens out of save records, URLs, and logs; `HttpCloudSaveTransport` and `HttpAccountMigrationTransport` send them only in `Authorization: Bearer` headers over HTTPS.
- Logout always creates a fresh empty `guest:<guid>` scope so an imported or frozen guest balance can never be reopened.
- Never auto-merge conflicting cloud saves. `CloudSaveCoordinator` journals the exact `CloudPushRequest` before POSTing and replays it identically on retry; `ResolveConflictAsync` rejects stale reset epochs.
- Exclude paid entitlements and commercial mirrors from ordinary progress sync by setting `SyncEligible => false` on their `SaveableModel<T>` (see [`HCGF.Save`](../Save/README.md)).
- `AccountMigrationCoordinator` checks all registered `IPurchaseHistoryGuard` instances before starting and keeps the guest source frozen (`blocksWrites = true`) until a durable `Applied` or `Aborted` receipt is persisted. `Query` returning `NotFound` or local cancellation never unfreezes the source.

## Tests

- [AccountSessionTests.cs](../../Tests/Editor/AccountSessionTests.cs) — login, switch, logout isolation, pointer write-fault recovery, and stale-auth fencing.
- [AccountMigrationTests.cs](../../Tests/Editor/AccountMigrationTests.cs) — guest freeze across restart, `Applied`/`Aborted`/`Conflict`/`NotFound` handling, and `IPurchaseHistoryGuard` enforcement.
- [CloudSaveTests.cs](../../Tests/Editor/CloudSaveTests.cs) — metadata acknowledgement, response-loss replay, in-flight local edits (`PendingUpload`), and atomic conflict resolution.
- [ReferenceProtocolValidation.cs](../../Tests/Editor/ReferenceProtocolValidation.cs) — end-to-end Protocol v1 checks against the local reference server.
