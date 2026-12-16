# HCGF.Save

[简体中文](README.zh-CN.md)

`SaveInstaller` installs a scoped A/B snapshot service. Register `IPlayerSession` and initialize identity before the save boot step; mini-game builds also require an `ISaveSnapshotStore` that confirms host persistence and isolates records. Native/Editor defaults use independent files under `Application.persistentDataPath/hcgf-snapshots`. Tests must override both KV and snapshot storage.

Register each `SaveableModel<TData>` with `RegisterSaveable<T>()`. Declare a stable `ModuleId`, unique `SaveKey`, `SchemaVersion` and explicit reset policy. The default reset policy is Preserve. Use `Mutate` to validate a draft, advance its revision and publish projections. Keep `MarkDirty()` for legacy consumers only. Successful persistence acknowledges only the captured revision. `OnBeforeSave` is a compatibility projection hook operating on a detached DTO during snapshot capture: no events, network calls or service mutation. New transactional models should keep their DTO authoritative. `OnLoaded` publishes projections after all transaction data is installed.

`LoadAll()` is idempotent for the current loaded session and never discards dirty data. Before load, after shutdown, on stale sessions, or during unresolved persistence, writes fail. Late registration hydrates only the added model; absent modules' entries remain in the envelope. Unsupported schemas and corrupt storage require recovery, not default data.

Use `BeginBatch()` / `batch.Edit(model)` / `Commit(batch)` inside domain coordinators for related changes. Preparing a batch is synchronous and has no live model side effects. Stale, foreign or reused drafts are rejected. Commit first merges ordinary dirty models, then applies the draft to a single complete snapshot. Results are Committed, NotCommitted or Indeterminate and carry a commit ID. Indeterminate freezes new commits; `RecoverPending()` retries identical bytes and the same commit ID. Never rerun the reward increment to recover. Notifications cannot undo a confirmed commit.

`SaveDirty()` and `SaveAll()` use the same snapshot writer and throw if persistence is not confirmed. Autosave logs a failed attempt and continues its loop. Shutdown stops new work, flushes owned state, and refuses to report a clean drain while recovery is required; Dispose always cancels and unsubscribes.

Initial legacy import reads primary and `.bak` keys without modifying them. It persists a signed Prepared record with a fixed candidate, writes that candidate, then persists the permanent Committed watermark. Missing/empty/bad primary can recover a valid backup. Ambiguous key mappings, changed sources, unreadable records or completed imports without valid snapshots require recovery. The watermark prevents old progress or rewards from being imported again after reset. Do not roll back to an old binary that writes the old format.

`ResetProgress(scope, epoch)` commits a new epoch while preserving paid/mixed wallets, deduplication, import watermarks, unknown module data and protected records. Records marked `blocksReset` reject reset before any write. `DeleteAll()` is an obsolete progress-reset alias, not account deletion or cloud erasure. Default inventory is created once; a valid empty inventory never grants initial items again.

Legacy `ICloudSaveSync` adapters that modify raw KV are rejected before initialization/network activity. `NullCloudSaveSync` remains valid. Use the [snapshot cloud coordinator](../Cloud/README.md) and transactional economy/purchase domain entry points. SaveBatch does not make custom, separated reward callbacks atomic.

A/B commits require independent records and a trustworthy host completion result. File/mini-game adapters do not guarantee safety against device loss, uninstall or manual rollback. Strict cross-device paid balances require a transactional authority. Byte budgets reject oversized candidates before writing; production performance and real-channel gates are recorded in the [release guide](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/PLATFORM_SDK_AND_RELEASE.md).

## Model guardrails

Use `Mutate(data => ...)` for ordinary local changes. The framework clones, validates and installs DTOs, advancing revision/dirty automatically. Mutation is rejected before registration/load, during commits/recovery, and after shutdown. Registered models cannot bypass snapshots using legacy `Load/Save/Reset`, or bind to two services. The default JsonUtility codec rejects dictionaries, nested collections, property-only DTOs and other known lossy shapes at registration. Custom ISerializer implementations own their round-trip guarantees. `Validate` checks data; `Migrate` edits only its supplied DTO, with no MarkDirty/events. Schema upgrades persist before models are exposed, including late registration.

`SaveBatch.NotifyAfterCommit` is only for disposable presentation/analytics notifications; exceptions never undo durable business success. Required rewards/state changes belong in the batch, never in notifications.

## Ambiguous local writes

`SaveService` uses internal indexes for keys, versions and write fences. `CommittedSnapshot` remains a detached copy. Check `CanMutate` before deferrable work such as regeneration or day rollover. The current session retries indeterminate ordinary local batches, resets and saves after 1, 2, 4, 8, 16 and 30 seconds, then every 30 seconds. Stopping the scope or changing identity ends retries. Disabling periodic autosave still allows recovery of outstanding commits.

Immediately after local PendingRecovery, call `await LocalSaveRecoveredEvent.WaitAsync(bus, result.Receipt, token)` to observe the matching confirmation. Cancelling observation leaves the write intact. Events have no replay. Read the model when reopening a window. Account, cloud, purchase records, corrupt snapshots and installation failures require their respective recovery paths. Local confirmation cannot prove external fulfillment.

## Record capacity and draft cost

A protected record can reserve a minimum byte footprint through `reservationBytes`. The journal counts the unused portion against each new signed candidate. A preflight rejection sets `SaveCommitResult.CapacityExceeded` without writing or installing state. Existing records without reservations default to zero. A host can still fail a write for other reasons. `SaveBatch.Edit` captures the model once. Submission validates the revision and detached serialized draft without recapturing superseded live data. Keep projection hooks free of side effects.

## Delayed local effects

Call `SaveService.DeferLocalCommit(prepare)` before starting an asynchronous operation whose result must still settle during orderly shutdown. Invoke the returned function after success and inspect its `OperationResult`. It builds a fresh batch under the captured owner, journal and epoch. Keep the function until settlement. A definite rejection allows another attempt. An ambiguous write is retried byte for byte. Never retain a mutable batch across an await. The function cannot replace cloud entries or edit coordination metadata. A completed drain invalidates unused functions. This optional API leaves `ISaveService` unchanged.
