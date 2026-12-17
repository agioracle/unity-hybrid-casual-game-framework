# How the game starts, commits and stops

[简体中文](ARCHITECTURE.zh-CN.md)

The composition root selects the services. Each feature receives the interfaces it needs through its constructor. See the [starter scope](../Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs) for a minimal game. See the [sample scope](../Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs) for navigation, simulations and kit registration.

The [2.3 module plan](MODULES_23.md) describes stages, compatibility and verification.

## Composition and lifetime

`MinimalFrameworkLifetimeScope` in `HCGF.Bootstrap` is the explicit composition option. `FrameworkLifetimeScope` and `FrameworkSettings` require the `HCGF.Bootstrap.Preset` assembly. The starter registers base services in `InstallFrameworkModules`. Its `ConfigureGame` override calls `InstallSelection` to register the resolved services. This includes Audio and HTTP even with an empty feature selection. Utility AI and Rewind require assembly references only. Do not infer availability from preset defaults. When trimming physically, remove preset-dependent editor, test and sample consumers too.

Override `ConfigureGame`. Register one `IGameEntry` and install the dependencies before you use each service. Use VContainer for root services, models, boot steps, states and presenters. Keep the builder and resolver in the composition root. For deferred creation, use a typed factory or registry.

Apply `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]` directly to each parameterized constructor that DI calls. If you annotate only the class, Unity can strip the constructor.

## Boot sequence

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) validates step identity, description and positive finite weight, then executes in ascending Order. Ties keep registration order. Only installed steps participate.

| Order | Responsibility |
|---|---|
| 0 | Initialize the platform. |
| 1 | Run `AdsBootStep` and `SafeAreaBootStep` in registration order when present. |
| 10 | Initialize the player session. |
| 20 | `AccountBindingBootStep` restores the saved account binding when present. |
| 100 | Initialize the selected asset backend. |
| 199, 200 | In generated games `GameConfigBootStep` binds selected local services at 199. Only tables need `LocalConfigBootStep` at 200. None skips both steps. |
| 201 | RemoteConfigBootStep runs only for an explicit required fetch. Retries apply to this step alone. |
| 300 | SaveBootStep loads the active owner's snapshot. |
| 400, 401 | In the local simulation, sign in to the test account at `BootOrder.Services` and recover test orders at the next step. |
| 1000 | Use `BootOrder.Game` for game-specific steps. |

Report incremental progress through the provided progress object. Make retries safe before enabling Retryable. `BootProgressEvent(1f, "Ready")` precedes the call to `IGameEntry.OnBootCompletedAsync`. Wait for `GameEntryCompletedEvent` or the actual window before asserting readiness. Inspect `BootFailedEvent` for the failing phase. Treat cancellation separately.

## A player action crosses three boundaries

1. **Input.** The View exposes controls. The Presenter binds permanent listeners once and creates subscriptions each time the window opens. It sends user actions to a domain service. Use game interfaces or registered states for navigation. During Enter or Exit, never wait for a transition behind the current one in the queue.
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

New save scopes ignore unscoped keys by default. For a verified one-time guest import, set `importUnscopedGuestSaves` in code on the active `SaveSettings` before the first load. This flag does not control snapshot schema upgrades or guest-to-account migration. See [import and reset](../Packages/com.hcgf.framework/Runtime/Save/README.md).

## Accounts, purchases and cloud progress

Keep accounts and data separate for native apps, WeChat and Douyin. An ad-supported native game can use an offline guest account.

Before you enable purchases, link the account on that platform. Freeze the source during import. If the destination already has progress, resolve the conflict explicitly. Save the server receipt before you switch accounts. If the import or abort result remains unknown, query the server with the original identity.

Record the purchase intent before you contact the store. Verify the transaction against the original owner. Fulfill each transaction only once. Confirm the transaction only after you store durable proof.

Continue to recover pending orders after sales stop. Save each rejection before you process the next order. Never clear transaction IDs to bypass `IPurchaseHistoryGuard`. Closing the window ends only the presentation.

Use `SyncEligible = false` for commercial mirrors. Keep ordinary progress sync revisioned and scoped. A stale acknowledgement must not clear newer changes. Preserve both sides of a CAS conflict. Reconcile lost responses by operation ID. See [the local protocol](../Tools/reference_backend/README.md).

Before unloading a scope, stop accepting work, await `ShutdownAsync()` and inspect failures before disposing resources. Keep UniTask work on the Unity PlayerLoop. The [frozen contract](../Tools/verification/contracts/api-baseline.json) is 1.0.0, separate from package 0.2.0. Preserve source consumers, adapter obligations and serialized identities. Verify changes using [QA](TROUBLESHOOTING_AND_QA.md).
