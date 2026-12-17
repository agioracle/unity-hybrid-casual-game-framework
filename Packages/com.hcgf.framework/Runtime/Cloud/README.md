# HCGF.Cloud

[简体中文](README.zh-CN.md)

A local ad-only build needs no cloud or migration installer. Select transports explicitly. Each installer registers its shutdown step.

In Create Game, Account enables simulated login and same-platform guest migration. Purchases add Account automatically. Only Cloud save adds the sync transport and coordinator. The **Sync test progress** command also requires Debug tools. Guest migration operates on scoped snapshots independently of `SaveSettings.importUnscopedGuestSaves`.

## Authenticate the owner

1. Install `AccountSessionInstaller(IAccountAuthenticator)` for platform login and account changes. The adapter exchanges the short-lived platform code with the backend. It returns `AuthenticatedAccount` with a stable `account:` owner ID and an access token. Never use a login code as a storage namespace.
2. The shared binding step runs after local identity initialization and before Save. It restores offline ownership only. Call `LoginAsync` with fresh proof before `CaptureRequest` or other online operations. The binding does not restore tokens or authentication.
3. Use `IHttpService` with the same HTTPS origin. Only loopback tests permit HTTP. Capture a `CloudRequestContext` for each call from the authenticated owner. Keep tokens out of save records and URLs.

To switch accounts, the coordinator prepares the target snapshot without guest import. It saves the current scope and blocks old callbacks. It commits the active owner pointer before rebinding models. `RecoverSwitch` retries the original pointer if the write result is unknown. Logout creates a new empty `guest:` scope. This prevents reuse of a guest balance after import. Reserve both `guest:` and `account:` prefixes.

## Synchronize ordinary progress

Install `CloudSaveInstaller(ICloudSaveTransport)` after Save and Session. `SyncAsync` records the exact operation and body before upload. A lost response leaves this record available for identical replay. Metadata acknowledgements do not change content identity.

- `Synchronized` means the acknowledged content matches the current committed data.
- `PendingUpload` means local content changed during upload.
- `Conflict` requires `ResolveConflictAsync(KeepLocal|KeepRemote)`. The service never merges balances automatically.

Applying remote data retains absent modules and local recovery records. It rejects changes to ownership or reset policy and rejects older reset epochs.

Resolve uncertain local commits before uploading again. For an uncertain upload intent, acknowledgement or conflict decision, retry `SyncAsync` with the original valid context and coordinator. The coordinator first retries its own candidate for that generation. A confirmed acknowledgement prevents another upload. Other coordinators retain their own pending writes.

## Import an app guest once

Use `AccountMigrationInstaller(IAccountMigrationTransport)` only for explicit app guest binding. Normal WeChat or Douyin login and unrelated account switches require their own authenticated flow. Both account installers share one binding step.

1. Obtain proofs for both owners from the identity provider. Never issue test identities in production. Call `BeginAsync(sourceProof, targetContext)`. The coordinator saves the source freeze before contacting the server.
2. Keep the same migration ID, source content and target on every retry. After restart, refresh both proofs for the original owners. Call `ContinueAsync`. Results include the migration ID.
3. `Conflict` preserves both data sets. Explicit `keepRemote: true` consumes the guest source once without adding its balance to the account.
4. `Query`, `Abort` and cancellation cannot release the freeze without a durable `Aborted` receipt. If abort returns `Applied`, complete the switch.

After a successful import, the coordinator performs these steps in order.

1. Save the final source receipt.
2. Stage the target snapshot and receipt.
3. Save the active binding.
4. Change the session generation.
5. Install all target model DTOs.
6. Publish projections.

The source stays frozen after import even if the migration module disappears. Never restore a build that ignores these records. Network loss, cancellation, uncertain writes, missing query results and mismatched receipts also keep the source blocked. `PendingRecovery` retains evidence.

Refresh credentials before resuming. Restart after a schema or model installation failure. Migration metadata counts toward the snapshot budget. Oversized records prevent dispatch or leave an existing freeze intact.

## Limit commercial access

Local files and HMAC cannot prove a guest balance to the server. Ordinary progress sync cannot guarantee paid balances. Entitlement schema 6 sets `SyncEligible = false`. It retains schema 4 data and legacy transaction IDs. Progress snapshots cannot restore revoked rights. Policy changes require explicit migration.

`IPurchaseHistoryGuard` blocks purchases, replay and guest binding until the server reconciles old transactions. Keep the owning module until then. Production builds check the selected authentication, cloud and migration adapters for a target-specific `ProductionAdapter` declaration. That declaration does not prove server authentication or device acceptance.

`Tools/reference_backend/server.py` provides a local SQLite server with test identities. Its adapters omit the production declaration. Run `python3 Tools/verification/verify_cloud_protocol.py` for UnityWebRequest tests on both isolated platforms. These checks complement deterministic fault tests. Production tokens, hosting, store verification and device network tests still require separate integration.
