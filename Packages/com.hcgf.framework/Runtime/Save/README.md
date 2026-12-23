# HCGF.Save

[简体中文](README.zh-CN.md)

Save provides crash-safe, scope-isolated snapshot persistence for `SaveableModel<TData>` models using an HMAC-signed A/B journal (`SnapshotJournal`), atomic multi-model batches (`SaveBatch`), deterministic failure recovery, and reset epochs.

| | |
|---|---|
| Assembly | `HCGF.Save` (namespace `HCGF.Save`) |
| Depends on | `HCGF.Core`, `UniTask`, `VContainer`; requires `IPlayerSession`, `ISaveSnapshotStore`, `IKeyValueStorage`, `IEventBus` |
| Installed by | `SaveInstaller(SaveSettings)` (module ID `hcgf.save`; installed automatically by `FrameworkLifetimeScope`) |

## When to use

Use `HCGF.Save` for all persistent player models (progression, inventory, settings, monetization state, recovery records). It replaces direct `PlayerPrefs` writes with confirmed A/B snapshots suitable for native apps and mini-game synchronous storage bridges.

## Setup

`SaveInstaller` installs `SaveSettings`, `JsonUtilitySerializer` (`ISerializer`), `FileSnapshotStore` (under `Application.persistentDataPath/hcgf-snapshots`, default `850 * 1024` bytes per record, on non-WebGL or Editor when no `ISaveSnapshotStore` is registered), `SaveService` (`ISaveService`), `NullCloudSaveSync`, `SaveBootStep` (`Order = BootOrder.Save`), and `ShutdownStep("hcgf.save", 650, ...)`.

1. On WebGL / mini-game targets, register a platform `ISaveSnapshotStore` whose `Capabilities` report `IndependentRecords == true` and `ConfirmsPersistence == true`.
2. Set a unique `SaveSettings.integritySalt` in `FrameworkSettings` before launch (never ship `"hcgf-change-me-per-game"`). Set `autoSaveInterval` in seconds (default `10f`; `0` disables periodic autosave).
3. Register each persistent model in `ConfigureGame`:

```csharp
builder.RegisterSaveable<PlayerProgressModel>();
```

## Usage

| Type | Purpose |
|---|---|
| `SaveableModel<TData>` | Base class for persistent models. Override `SaveKey`, optional `ModuleId` (`"game"`), `SchemaVersion` (`1`), `ResetPolicy` (`Preserve`), `SyncEligible` (`true`), `Validate`, `Migrate`, `OnLoaded`, `OnBeforeSave`. |
| `ISaveService` / `SaveService` | Loads, saves, and coordinates snapshots (`LoadAll`, `SaveDirty`, `SaveAll`, `BeginBatch`, `Commit`, `RecoverPending`, `ResetProgress`, `CommittedSnapshot`). |
| `ISaveCapacity` | Optional remaining byte estimate after reservations. |
| `IDeferredLocalCommit` | Optional. `DeferLocalCommit` captures ownership before dispatch and permits settlement during drain. |
| `IAccountSaveService` | Required for login or migration. Extends `ISaveService` with target validation, migration records and recovery, staging and session rebinding. |
| `SaveBatch` | Synchronous detached draft for atomic multi-model edits (`Edit<T>`, `NotifyAfterCommit`). |
| `SaveCommitResult` | Outcome of a commit: `Status` (`Committed`, `NotCommitted`, `Indeterminate`), `CommitId`, `CapacityExceeded`, and `ToOperationResult()`. |
| `SnapshotJournal` | Two-slot A/B storage journal (`hcgf.snapshot.<storageId>.0` / `.1`) with HMAC signing and `reservationBytes` capacity checks. |
| `LocalSaveRecoveredEvent` | Published when an `Indeterminate` local write is confirmed; await with `LocalSaveRecoveredEvent.WaitAsync(bus, commitId, ct)`. |
| `FileSnapshotStore` / `IntegritySerializer` | Default file-per-record snapshot store and HMAC-SHA256 serializer decorator. |

### Routine change vs atomic batch

Use `Mutate(data => ...)` for single-model updates. Use `BeginBatch()` + `batch.Edit(model)` + `Commit(batch)` when related changes (such as spending currency and granting an item) must commit together:

```csharp
// Single-model mutation inside a SaveableModel<PlayerData>
public void AddScore(int delta)
{
    if (!CanMutate) return;
    Mutate(d => d.score += delta);
}

// Atomic multi-model batch inside a domain service
var batch = _save.BeginBatch();
var wallet = batch.Edit(_walletModel);
var progress = batch.Edit(_progressModel);
wallet.coins += 100;
progress.clearedLevel++;
batch.NotifyAfterCommit(() => _bus.Publish(new LevelClearedEvent(progress.clearedLevel)));

var result = _save.Commit(batch);
if (result.Status == SaveCommitStatus.Indeterminate)
{
    // Do not repeat the reward; wait for automatic local recovery or call _save.RecoverPending().
    await LocalSaveRecoveredEvent.WaitAsync(_bus, result.CommitId, ct);
}
```

### Commit statuses, recovery, and deferred local commits

- `Committed`: snapshot is durable, drafted models are installed, dirty flags for captured revisions are cleared, and `NotifyAfterCommit` callbacks run.
- `NotCommitted`: snapshot was not written (for example, `CapacityExceeded == true` when serialized bytes plus unused `ProtectedSaveRecord.reservationBytes` exceed `MaxRecordBytes`). Live models remain unchanged.
- `Indeterminate`: persistence outcome is unknown. New commits are blocked (`RecoveryRequired == true`) until `RecoverPending()` confirms the exact same bytes and `CommitId`. For local batches, resets, and saves, `SaveService` retries automatically after 1, 2, 4, 8, 16, and 30 s (then every 30 s) even if periodic autosave is disabled, publishing `LocalSaveRecoveredEvent` on confirmation.
- `SaveService.DeferLocalCommit(Func<SaveBatch, bool> prepare)`: capture before an async provider call (such as a rewarded ad) so settlement builds a fresh batch for the original owner, journal, and epoch — including during orderly shutdown drain. Returns `OperationResult`; a definite rejection allows retry, while `PendingRecovery` requires retrying the original commit.

### Reset epochs and legacy guest import

- `ResetProgress(scope, epoch)` increments the snapshot `epoch` and resets only models with `SaveResetPolicy.ResetProgress`. Models with `SaveResetPolicy.Preserve` (default), unknown module entries, import markers, and protected records are kept. Any record with `blocksReset == true` prevents reset. `DeleteAll()` is an obsolete alias for `ResetProgress` and never deletes accounts, orders, or cloud data.
- `SaveSettings.importUnscopedGuestSaves` (non-serialized, default `false`): set in code before the first guest load only for a verified one-time migration from legacy unscoped `IKeyValueStorage` keys (`SaveKey` and `SaveKey.bak`). The importer writes a signed `Prepared` watermark (`hcgf.format-import.<storageId>`) before committing slot `0`, then marks it `Committed` permanently so resets never reimport legacy keys. Account scopes never import unscoped keys.

## Rules

- **Keep DTOs `JsonUtility`-compatible.** The default codec validates schemas at registration and rejects dictionaries, nested arrays/lists, property-only DTOs, `decimal`, `DateTime`, `UnityEngine.Object`, and `[SerializeReference]` fields. Install a custom `ISerializer` if you need other types.
- **Never call `Load`, `Save`, or `Reset` on a registered model.** Registered models throw if you bypass `ISaveService`.
- **Never hold a `SaveBatch` across an `await`.** Prepare drafts synchronously without side effects, and call `Commit(batch)` once. Never repeat an economic increment after `Indeterminate`; recover the pending candidate instead.
- **Never change `SyncEligible` or `ResetPolicy` without bumping `SchemaVersion`.** Loading rejects policy drift without a schema migration. `Migrate(data)` may only transform its input DTO.
- **Never replace a corrupt or unreadable save with defaults.** Resolve corruption or unsupported schema versions through explicit recovery.
- **Do not use legacy `ICloudSaveSync` adapters.** `SaveService` rejects any non-`NullCloudSaveSync` implementation because raw key-value cloud writes break snapshot integrity. Use [HCGF.Cloud](../Cloud/README.md) instead.
- **Do not rely on local snapshots alone for cross-device paid balances.** Local files cannot prevent uninstall or device rollback; use an authoritative server. See [Platform SDK and Release](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.md).

## Tests

- [SaveBatchTests.cs](../../Tests/Editor/SaveBatchTests.cs) — atomic batches, `DeferLocalCommit`, `Indeterminate` recovery, `LocalSaveRecoveredEvent`, `NotifyAfterCommit`.
- [SaveServiceSnapshotTests.cs](../../Tests/Editor/SaveServiceSnapshotTests.cs) — `SaveableModel` schema checks, `Mutate`, late registration, reset epochs, shutdown drain.
- [SnapshotJournalTests.cs](../../Tests/Editor/SnapshotJournalTests.cs) — A/B slot alternation, corruption handling, and `reservationBytes` capacity budgeting.
- [FormatImportTests.cs](../../Tests/Editor/FormatImportTests.cs) — one-way legacy guest import, `.bak` fallback, and permanent watermark.
