# How the game starts, commits and stops

[简体中文](ARCHITECTURE.zh-CN.md)

The composition root decides which services exist. A feature receives explicit contracts through its constructor. Use [the starter scope](../Assets/Game/Bootstrap/GameLifetimeScope.cs) for the smallest wizard game and [the sample scope](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) for navigation, simulation and kit wiring.

## Composition and lifetime

`MinimalFrameworkLifetimeScope` in `HCGF.Bootstrap` is the explicit composition option. `FrameworkLifetimeScope` and `FrameworkSettings` require the `HCGF.Bootstrap.Preset` assembly. The starter overrides `InstallFrameworkModules` and installs selected services through `InstallSelection`. Do not infer availability from preset defaults. When trimming physically, remove preset-dependent editor, test and sample consumers too.

Override `ConfigureGame`. Register one `IGameEntry` and install service dependencies before use. Reserve VContainer for root services, models, steps, states and presenters. Keep builder and resolver in composition code. Use a typed factory or registry for deferred creation. Preserve each parameterized DI constructor directly with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`. A class annotation alone leaves parameterized constructors vulnerable to stripping.

## Boot sequence

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) validates step identity, description and positive finite weight, then executes in ascending Order. Ties keep registration order. Only installed steps participate.

| Order | Responsibility |
|---|---|
| 0, 1, 10 | Platform, UI safe area when installed, then player session. |
| 100 | Initialize the selected asset backend. |
| 199, 200 | GameConfigBootStep registers manifest bindings, then ConfigBootStep loads tables. |
| 300 | SaveBootStep loads the active owner's snapshot. |
| 400, 1000 | Services and Game are ordering anchors for further steps. |

Report incremental progress through the provided progress object. Make retries safe before enabling Retryable. `BootProgressEvent(1f, "Ready")` precedes the call to `IGameEntry.OnBootCompletedAsync`. Wait for `GameEntryCompletedEvent` or the actual window before asserting readiness. Inspect `BootFailedEvent` for the failing phase. Treat cancellation separately.

## A player action crosses three boundaries

1. **Input.** The View exposes controls. A Presenter binds permanent listeners once and scopes subscriptions to each open. It sends the intent to a domain service. Navigation goes through game contracts or registered states. Never await a transition that is queued behind the current Enter or Exit.
2. **Decision.** Validate owner, loaded state, configuration and a stable operation ID. For ordinary local changes call `Mutate`. For linked changes use `ISaveService.BeginBatch()` and `batch.Edit(model)` to edit detached drafts. Prepare all costs, claims, quest progress and grants before a single `Commit(batch)`. Discard the draft on validation failure.
3. **Observation.** Publish struct events and update read-only R3 projections after commitment. An animation or subscriber failure cannot undo a grant. Keep required grants out of listeners. Use direct service calls for ordinary actions, CommandHistory for actual undo and AsyncCommandQueue for serial presentation.

## Durability and recovery

Give each `SaveableModel<TData>` a globally unique non-empty SaveKey and a serializable DTO. Register through `RegisterSaveable<TModel>()`. DTOs own state. The default JsonUtility serializer needs supported fields and serializable nested types. Keep mutable collections private. Do not call legacy Load, Save or Reset on registered models.

[SnapshotJournal](../Packages/com.hcgf.framework/Runtime/Save/SnapshotJournal.cs) uses A/B snapshots. Read the result of every save and operation. Preserve the commit ID when durability is uncertain.

| SaveCommitStatus | OperationStatus | Decision |
|---|---|---|
| Committed | Completed | Show the committed outcome once. |
| NotCommitted | Rejected | Do not grant. Check CapacityExceeded, validation and storage. |
| Indeterminate | PendingRecovery | Retain evidence, block duplicate dispatch and recover via the owning service. For local saves inspect `RecoveryRequired` and `RecoverPending()`. |

Dirty saves run periodically and on pause/quit. Never rely on a last asynchronous OS callback. Keep unknown module records across removal and reinstall. Migrate schema, reset and sync policy explicitly. Pass the captured scope and epoch to `ResetProgress`. A progress reset must preserve purchase, migration and authority evidence.

## Accounts, purchases and cloud progress

Keep App, WeChat and Douyin identities separate. Native ad play can use an offline guest. Before adding purchases, bind the platform account, freeze the source during import, reconcile an existing destination explicitly and persist the remote receipt before switching. An uncertain import or abort needs a lookup with the original identity.

Record intent before store dispatch. Verify the transaction with its original owner, fulfill idempotently and confirm only after durable evidence. Recover pending orders even when new sales stop. A rejected attempt must be persisted before moving on. Never clear transaction IDs to bypass IPurchaseHistoryGuard. A closed window only ends presentation.

Use `SyncEligible = false` for commercial mirrors. Keep ordinary progress sync revisioned and scoped. A stale acknowledgement must not clear newer changes. Preserve both sides of a CAS conflict. Reconcile lost responses by operation ID. See [the local protocol](../Tools/reference_backend/README.md).

Before unloading a scope, stop accepting work, await `ShutdownAsync()` and inspect failures before disposing resources. Keep UniTask work on the Unity PlayerLoop. The [frozen contract](../Tools/verification/contracts/api-baseline.json) is 1.0.0, separate from package 0.2.0. Preserve source consumers, adapter obligations and serialized identities. Verify changes using [QA](TROUBLESHOOTING_AND_QA.md).
