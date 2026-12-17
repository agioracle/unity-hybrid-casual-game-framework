# HCGF.Save

[简体中文](README.zh-CN.md)

`SaveInstaller` installs a snapshot service for each save scope. The journal alternates between two independent records, A and B. Each write requires a reliable completion result from the host.

## Prepare storage and models

1. Register `IPlayerSession`. Initialize the identity before the save step. Mini-games require an `ISaveSnapshotStore` that isolates records and confirms persistence. Native players and the Editor use separate files under `Application.persistentDataPath/hcgf-snapshots` by default. Override both key-value and snapshot storage in tests.
2. Register each `SaveableModel<TData>` with `RegisterSaveable<T>()`. Specify a stable `ModuleId`, a unique `SaveKey`, a `SchemaVersion` and a reset policy. The default policy is `Preserve`. A model can belong to only one service.
3. Keep the data transfer object (DTO) authoritative. The default `JsonUtility` codec rejects dictionaries, nested collections, property-only DTOs and other known lossy formats at registration. A custom `ISerializer` must preserve data across serialization and deserialization.

`LoadAll()` preserves dirty data on repeated calls in the same session. Late registration loads only the added model. The snapshot retains entries for absent modules. Recover corrupt storage or unsupported schemas before use. Never substitute default data for a failed load.

## Change a model

- Use `Mutate(data => ...)` for ordinary changes. The framework clones and validates a draft, installs it, advances the revision and marks it dirty. Keep `MarkDirty()` for legacy callers only. Check `CanMutate` before deferrable changes such as regeneration or a daily reset.
- Mutation requires registration, a completed load and the current session. It fails during a commit, unresolved recovery or after shutdown. Registered models cannot bypass snapshots with `Load`, `Save` or `Reset`.
- `Validate` checks data. `Migrate` may change only its input DTO. It must not mark data dirty or publish events. Save the upgraded schema before exposing the model, including during late registration.
- `OnBeforeSave` operates on a detached DTO during capture for compatibility. Do not publish events, call the network or mutate services there. `OnLoaded` publishes projections after all transaction data is available. A successful write acknowledges only the captured revision.

## Commit related changes

1. Call `BeginBatch()` in the domain service. Use `batch.Edit(model)` for each related change, including required rewards. Prepare drafts synchronously without changing live models. Never keep a mutable batch across an await.
2. Call `Commit(batch)` once. The service rejects stale, foreign or reused drafts. It merges dirty models before applying the draft to one complete snapshot. `SaveBatch.Edit` captures each model once. Submission checks the revision and the serialized draft without recapturing superseded data.
3. Inspect the commit ID and status. `Committed` confirms the write. `NotCommitted` means the candidate did not commit. `Indeterminate` blocks new commits. `RecoverPending()` retries the same bytes with the same ID. Never repeat a reward increment to recover.
4. Use `SaveBatch.NotifyAfterCommit` only for optional presentation or analytics. Notification failures cannot reverse a confirmed commit. `CommittedSnapshot` returns a detached copy.

## Recover local writes

`SaveDirty()` and `SaveAll()` use the same writer. Both throw if storage cannot confirm persistence. Autosave logs a failed attempt and continues. The service uses internal indexes for keys, versions and write protection.

For uncertain local batches, resets or saves, the session retries after 1, 2, 4, 8, 16 and 30 seconds. It then retries every 30 seconds. Disabling periodic autosave does not stop recovery. A scope stop or identity change ends these retries.

For local `PendingRecovery` with a commit ID, immediately call `await LocalSaveRecoveredEvent.WaitAsync(bus, result.Receipt, token)`. Cancellation ends observation only. Events do not replay. Read the model again when the window reopens. Account, cloud and purchase coordinators handle their own writes. Corruption and installation failures require separate recovery. Local confirmation cannot prove remote fulfillment.

## Import and reset

1. New saves ignore unscoped keys by default. Only for a verified one-time migration, set `SaveSettings.importUnscopedGuestSaves = true` in code before the first guest load. The flag is not serialized and never enables account imports. Migration reads the primary and `.bak` keys without modifying them. If the primary is missing, empty or corrupt, the importer can use a valid backup.
2. The importer saves a signed `Prepared` record with a fixed candidate. It writes the candidate before recording the permanent `Committed` marker. This marker prevents a second import after reset. Never restore a binary that writes the old format.
3. Require recovery for ambiguous keys, changed sources, unreadable records or a completed import without a valid snapshot.

`ResetProgress(scope, epoch)` advances the reset epoch. It preserves paid and mixed wallets, deduplication records, import markers, unknown modules and protected data. A record with `blocksReset` prevents any reset write. `DeleteAll()` is an obsolete alias for progress reset. It does not delete accounts or cloud data. A valid empty inventory never triggers another initial grant.

## Capacity, cloud and shutdown

`reservationBytes` reserves space for a protected record. The journal counts unused reservations against each signed candidate. Older records default to zero. An oversized candidate sets `SaveCommitResult.CapacityExceeded` before writing or installing state. Other storage errors remain possible.

Use the [snapshot coordinator](../Cloud/README.md) and transactional domain services. The framework rejects `ICloudSaveSync` adapters that change raw key-value data before initialization or network access. `NullCloudSaveSync` remains valid. Local files cannot protect against uninstall, device loss or manual rollback. Consistent paid balances across devices require a transactional server. See [release requirements](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.md).

For delayed work that must settle during shutdown, call `SaveService.DeferLocalCommit(prepare)` before starting the work. Retain the function until settlement. Call it on success and inspect `OperationResult`. It creates a fresh batch for the original owner, journal and epoch. A definite rejection permits another attempt. An uncertain write requires an identical retry.

The function cannot replace cloud entries or change coordination metadata. Completed shutdown invalidates unused functions. This optional API leaves `ISaveService` unchanged. Shutdown blocks new work and saves pending state. Unresolved recovery prevents a successful shutdown. `Dispose` always cancels work and ends subscriptions.
