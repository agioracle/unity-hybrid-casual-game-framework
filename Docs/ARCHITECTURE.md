# Architecture

[简体中文](ARCHITECTURE.zh-CN.md)

HCGF 1.0 evolution (phases 0–3, 4A–4C, 5A–5C and 6 implemented) · [Target](ARCHITECTURE_TARGET.md) · [Plan](ARCHITECTURE_ROADMAP.md) · [Rules](ARCHITECTURE_RULES.md) · [Acceptance](ARCHITECTURE_ACCEPTANCE.md)

This guide explains how an HCGF game composes services, boots, handles player actions, persists data, recovers purchases, and shuts down. Read it before adding features, custom boot steps, save models, or commerce flows.

## Composition root and DI

HCGF uses VContainer as its dependency injection (DI) container. A single root `LifetimeScope` lives in `Assets/Game/Scenes/Boot.unity` (the only enabled build scene) and persists across gameplay scenes via `DontDestroyOnLoad`.

**Memory pressure patch for existing games.** After updating the framework package, inspect `GameLifetimeScope.InstallFrameworkModules`. If the override skips the base installer and has no equivalent wiring, add `RegisterMemoryResponders(builder);` once at the end. Avoid duplicate registration when calling the base or keeping a custom callback. This connects installed pools, the audio cache and platform GC after container construction. Do not rerun creation. In older games without tables that still rely on an implicit constructor, declare `[UnityEngine.Scripting.Preserve] public StartupMessage() { }` in `StartupMessage` and repeat asset validation.

Two base scopes are available:

| Base scope | Assembly | When to use |
|---|---|---|
| `FrameworkLifetimeScope` | `HCGF.Bootstrap.Preset` | Standard games. Loads a `FrameworkSettings` asset (with optional `PlatformSettingsOverride`) and installs default framework modules. |
| `MinimalFrameworkLifetimeScope` | `HCGF.Bootstrap` | Minimal or physically trimmed builds. Installs only `CoreInstaller` and `BootPipeline`; the game explicitly registers every optional module. |

`MinimalFrameworkLifetimeScope.Configure(IContainerBuilder)` is `sealed` and runs in a fixed order:

1. Installs `CoreInstaller` and registers `BootConfiguration`.
2. Calls `InstallFrameworkModules(builder)` (base framework services).
3. Calls `ConfigureGame(builder)` (game-specific services, models, states, windows, and `IGameEntry`).
4. Runs `builder.ValidateModules()` and verifies that an `IGameEntry` is registered.
5. Registers `BootPipeline` as the VContainer `IAsyncStartable` entry point and adds the `"hcgf.boot"` shutdown step (order `1100`).

In a generated starter (`Assets/Game/Bootstrap/GameLifetimeScope.cs`, created from `Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs`), `InstallFrameworkModules` registers Platform, Session, Save, Assets, UI, and `SafeAreaBootStep`. `ConfigureGame` calls `InstallSelection(builder)` to install resolved modules from `game-profile.json`—including `AudioInstaller` and `NetworkInstaller`, which are always included even when no optional feature modules are selected. See the sample scope (`Samples/Assets/Game/Bootstrap/GameLifetimeScope.cs`) for a full game wiring kits, states, and simulations, and [Modules](MODULES.md) for the module catalog.

### Composition rules

`ValidateModules` reads declarations and checks cycles without running factories. During container construction the account installers check that the selected `ISaveService` singleton implements `IAccountSaveService`. Additional account save or concrete registrations must resolve to that instance. A custom implementation can register solely as `ISaveService`. Existing constructors and default installers remain supported.

- **Override `ConfigureGame`; keep `Configure` sealed.** Register exactly one `IGameEntry`.
- **Keep `IContainerBuilder` and `IObjectResolver` inside the composition root.** Use typed factories or registries for deferred creation.
- Declare the constructor VContainer resolves, even when it takes no arguments. Mark it directly with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`. A class-level `[Preserve]` protects only the default constructor.
- **Do not assume preset defaults exist.** Check actual installers before injecting optional services. When physically trimming `HCGF.Bootstrap.Preset`, remove preset-dependent editor, test, and sample consumers too.

## Boot pipeline

[BootPipeline](../Packages/com.hcgf.framework/Runtime/Bootstrap/BootPipeline.cs) validates every registered `IBootStep` (non-empty `Description`, no duplicate instances, finite positive `Weight` without total overflow) and executes them sequentially in ascending `Order`. Steps with equal `Order` run in registration order. Only installed steps participate.

| Order | Anchor | Step | Responsibility |
|---:|---|---|---|
| `0` | `BootOrder.Platform` | `PlatformBootStep` | Initializes the active `IPlatformService`. |
| `1` | `BootOrder.Platform + 1` | `AdsBootStep`, `SafeAreaBootStep` | Initializes ads and binds platform safe area (in registration order when installed). |
| `10` | `BootOrder.Platform + 10` | `SessionBootStep` | Initializes the player session (`IPlayerSession`). |
| `20` | `BootOrder.Platform + 20` | `AccountBindingBootStep` | Restores saved account binding when account migration is installed. |
| `100` | `BootOrder.Assets` | `AssetsBootStep` | Initializes the active `IAssetService` backend. |
| `199` | `BootOrder.Config - 1` | `GameConfigBootStep` | Registers game tables into `IConfigService` and translations into `ILocalizationService` (generated games with tables/localization). |
| `200` | `BootOrder.Config` | `LocalConfigBootStep` / `ConfigBootStep` | Loads registered local config tables. Skipped when config mode is `none`. |
| `201` | `BootOrder.Config + 1` | `RemoteConfigBootStep` | Opt-in required remote config fetch (`Retryable = true`). |
| `300` | `BootOrder.Save` | `SaveBootStep` | Loads the active owner's save snapshot. |
| `400` | `BootOrder.Services` | `DevelopmentLogin` | Signs into the local test account (development simulation only). |
| `401` | `BootOrder.Services + 1` | `StoreRecovery` | Recovers pending test orders (development simulation only). |
| `1000` | `BootOrder.Game` | Game steps | Anchor for game-specific boot steps. |

### Retries, progress and completion

- Steps report incremental `0..1` progress through the supplied `IProgress<float>`, which `BootPipeline` maps into weighted `BootProgressEvent(progress, description)` publications.
- Only steps with `Retryable == true` are retried, using linear backoff (`RetryDelaySeconds * attempt`) up to `BootSettings.MaxStepRetries` (defaults: `2` retries, `1f` second delay). Make a step idempotent before setting `Retryable = true`.
- `BootProgressEvent(1f, "Ready")` is published **before** `IGameEntry.OnBootCompletedAsync(ct)` runs. Wait for `GameEntryCompletedEvent`—or the opened first window—before asserting the game is ready.
- If a step exhausts retries or `IGameEntry` throws, `BootPipeline` publishes `BootFailedEvent(step, exception)` and rethrows. `OperationCanceledException` is rethrown directly without publishing `BootFailedEvent`.

## Player action flow

Every player action crosses four boundaries: **Input → Decision → Commit → Observation**.

1. **Input (UI & states).** `ViewBase` is passive: it exposes UI controls and render methods, with no business logic or recursive DI injection into prefab children. `Presenter<TView>` (or `Presenter<TView, TArgs>` for typed arguments) binds view inputs once in `OnBind()` via `Bindings` (disposed with the presenter) and subscribes to model projections in `OnOpenAsync` via `OpenBindings` (cleared on close). Always capture `var token = OpenToken` before the first `await` and check it before touching `View`. For macro flow, use `IGameStateMachine` (`IState`, `IPayloadState<TPayload>`, `ITickableState`); inside `EnterAsync` or `ExitAsync`, call `DeferStateChange` instead of `ChangeStateAsync` to avoid self-deadlock.
2. **Decision.** Domain services validate the active owner, loaded state, config, and a stable business operation ID. Use direct service calls for routine actions. Use `CommandHistory` only for reversible undo, `AsyncCommandQueue` for serialized presentation effects, and `ICommandBus` only when you need interceptors.
3. **Commit.** Call `SaveableModel<TData>.Mutate` for ordinary single-model local changes. For linked changes (e.g., spending currency, marking a claim, updating quest progress, and granting a reward), open a synchronous detached draft with `ISaveService.BeginBatch()`, edit each model via `batch.Edit(model)`, and commit atomically with `ISaveService.Commit(batch)`. Never `await` or perform external side effects while preparing a batch; discard the batch on validation failure.
4. **Observation.** Publish zero-allocation `struct` events via `IEventBus` and update read-only R3 projections **after** the commit succeeds. Keep mandatory grants out of event listeners—a subscriber or animation failure must never undo or drop a committed grant.

## Persistence and commit results

A **save scope** (`SaveScope`) uniquely namespaces storage by game ID, platform ID, and owner identity. [SnapshotJournal](../Packages/com.hcgf.framework/Runtime/Save/SnapshotJournal.cs) persists HMAC-signed A/B snapshots (`hcgf.snapshot.<storageId>.0` and `.1`) per scope.

Each persistent model inherits `SaveableModel<TData>` (`TData : class, new()`):

- Give it a globally unique, non-empty `SaveKey` and a `[Serializable]` DTO compatible with `JsonUtilitySerializer` (or your custom `ISerializer`). Keep mutable collections private.
- Register it via `builder.RegisterSaveable<TModel>()` in the composition root. Never call legacy `Load`, `Save`, or `Reset` on registered models.
- Configure `ModuleId` (default `"game"`), `SchemaVersion` (default `1`), `ResetPolicy` (default `SaveResetPolicy.Preserve`), and `SyncEligible` (default `true`).

Always inspect every `SaveCommitResult` and `OperationResult`—never discard them:

| `SaveCommitStatus` | `OperationStatus` | Required handling |
|---|---|---|
| `Committed` | `Completed` | Present the committed outcome once and proceed. |
| `NotCommitted` | `Rejected` | Do not grant. Inspect `CapacityExceeded`, validation errors, and storage state. |
| `Indeterminate` | `PendingRecovery` | Retain `CommitId` / `Receipt`, block duplicate dispatch, and recover through the owning service. For local saves, check `ISaveService.RecoveryRequired`, call `ISaveService.RecoverPending()`, or await `LocalSaveRecoveredEvent.WaitAsync(bus, commitId, ct)`. |
| — | `Unavailable` | Service is not ready or is disabled (e.g., sales stopped); surface `Reason`. |
| — | `Cancelled` | End the awaiting UI interaction without retrying or granting. |

### Save lifecycle rules

- Dirty models flush periodically (`SaveSettings.autoSaveInterval`, default `10f` seconds) and on `AppPauseEvent` / `AppQuitEvent`. Never rely on a final asynchronous OS callback to finish a critical write.
- Unknown module records are preserved across module removal and reinstall. Change schema, reset policy, or sync policy only through explicit migration.
- Pass the captured `SaveScope` and committed `epoch` to `ISaveService.ResetProgress(scope, epoch)`. Progress resets always preserve purchase ledgers, migration records, and authority evidence.
- New save scopes ignore legacy unscoped keys by default. For a verified one-time guest import, set `SaveSettings.importUnscopedGuestSaves = true` in code before the first load. See [Save README](../Packages/com.hcgf.framework/Runtime/Save/README.md).

## Accounts, purchases and cloud progress

- **Platform isolation.** Keep accounts and storage separate across native apps, WeChat, and Douyin. Native ad-supported (IAA) games may run with an offline guest; in-app purchases require linked platform account ownership and reconciliation.
- **Account migration.** Freeze the source scope during import. Resolve destination conflicts explicitly rather than silently overwriting local or remote progress. Persist the server receipt before switching accounts. If an import or abort response is lost, query the server with the original identity.
- **Purchases (`IPurchaseService`).** Record purchase intent before contacting the store. Verify transactions against the original owner, fulfill each transaction at most once, and confirm with the store only after durable proof is saved.
- **Sales stop and recovery.** Setting `IPurchaseService.AcceptNewPurchases = false` stops new orders while keeping `RecoverAsync`, historical catalogs (`IPurchaseCatalog.FindHistorical`), and `IPurchaseHistoryGuard` checks active. Record rejections durably before advancing recovery. Never clear transaction IDs to bypass `IPurchaseHistoryGuard`. Closing a window ends presentation only—it never discards an observed ad reward or owned purchase.
- **Cloud progress sync.** Set `SyncEligible = false` on commercial mirrors. Keep ordinary progress sync scoped and revisioned: stale acknowledgements must not clear newer local changes, CAS conflicts must preserve both sides, and lost responses reconcile by operation ID. See the [reference backend](../Tools/reference_backend/README.md).

## Shutdown and threading

`IShutdownCoordinator` runs registered `ShutdownStep`s in two phases ordered by descending `Order` (e.g., `hcgf.boot` `1100` → `hcgf.ads` `1030` → `hcgf.authority` `1010` → `hcgf.purchases` / `hcgf.fsm` `1000` → `hcgf.account-session` `960` → `hcgf.popups` / `hcgf.account-migration` `950` → `hcgf.ui` / `hcgf.cloud` `900` → `hcgf.audio` `875` → `hcgf.preload` `850` → `hcgf.pool` `800` → `hcgf.scenes` `700` → `hcgf.save` `650` → `hcgf.session` `600`):

1. **Stop:** calls `Stop()` on every step so no producer accepts new work.
2. **Drain:** awaits `Drain()` in descending order. If a consumer fails to drain, lower-order dependencies stay alive for retry rather than being disposed underneath it.

Before destroying or replacing a root scope, await `scope.ShutdownAsync(ct)` and inspect any errors before disposing resources.

Keep all async work on the Unity PlayerLoop using `UniTask` and `CancellationToken`. Never spawn worker threads (`System.Threading.Thread`, `Task.Run`) or block the main thread (`.Wait()`, `.Result`, `.GetAwaiter().GetResult()`). Marshal external SDK callbacks to the main thread before touching Unity or framework state.

## Frozen API contract and static rules

Package `Packages/com.hcgf.framework` is version `0.2.0`, while its [frozen API baseline](../Tools/verification/contracts/api-baseline.json) is `version: 1` (`status: frozen`, contract `1.0.0`). Contract verification protects public/protected APIs, interface SPIs, fixed source consumers, and serialized identities independently of package version.

[ContractCheck.cs](../Tools/verification/contracts/ContractCheck.cs) enforces eight Roslyn semantic rules during contract verification:

| Rule | Scope | Enforced constraint |
|---|---|---|
| `HCGF001` | All checked assemblies | No `System.Threading.Thread`, `Task.Run`, `Task.Wait*`, `Task.Result`, or `*.GetAwaiter().GetResult()`. |
| `HCGF002` | `Game.*`, `HCGF.Template.*` | No direct `YooAsset`, `WeChatWASM`, or `TTSDK` usage; go through HCGF contracts. |
| `HCGF003` | `Game.*`, `HCGF.Template.*` | No direct `UnityEngine.PlayerPrefs`; use scoped `SaveableModel<TData>`. |
| `HCGF004` | All checked assemblies | Never discard `OperationResult`, `SaveCommitResult`, or `UniTask` wrapping them (including `_ = ...` or `.Forget()`). |
| `HCGF005` | All checked assemblies | Never call `IGameStateMachine.ChangeStateAsync` inside `EnterAsync` or `ExitAsync`; use `DeferStateChange`. |
| `HCGF006` | `Game.*`, `HCGF.Template.*` | Never call legacy `HCGF.Platform.IIapService`; use `IPurchaseService`. |
| `HCGF007` | All checked assemblies | Never open an `IPresenter<TArgs>` with single-type `OpenAsync<TPresenter>`; use `OpenAsync<TPresenter, TArgs>`. |
| `HCGF008` | Game features and Game.Core | Keep implementations private to each feature across all checked game assemblies. Put shared contracts in `Game.Core` and wire them in Bootstrap. Game.Core must not depend on features, bootstrap or template implementations. |

See [Testing](TESTING.md) for how to run dependency, sample, and contract verification.
