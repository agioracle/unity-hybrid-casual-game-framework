# Cheatsheet

[简体中文](CHEATSHEET.zh-CN.md)

One-page lookup for HCGF Unity menus, CLI commands, VContainer registrations, common service calls, and lifecycle signals. Resolve game paths from your initialized main game; run `Tools/verification/` scripts from the clean framework root.

## Unity menus

| Menu | Workspace | Purpose / what to check |
|---|---|---|
| **HCGF → Create Game** | Clean host | Initialize the current project once; writes `game-profile.json` and `game-platforms.json`. |
| **HCGF → Manage Modules** | Main game | Preview and add optional modules; verify Boot before syncing targets. |
| **HCGF → Sync to Target Platforms** | Main game | Close all target Editors and click **Sync All**. Find copies in `TargetPlatforms/{GameName}_{PlatformName}` and per-platform results in `.hcgf/last-sync.json`. |
| **HCGF → Config → Export Configs** | Main game (tables) | Export tables and localization into runtime JSON, generated C#, and `ConfigManifest.asset`. |
| **HCGF → Config → Validate Configs** | Main game (tables) | Run `--check` validation on exported configs and manifest bindings. |
| **HCGF → Config → Open Config Source** | Main game (tables) | Open `Sources/ConfigSource/` in the OS file browser. |
| **HCGF → Validate Mini-Game Assets** | Any project | Check texture size/Read-Write, audio compression, and mini-game build budgets; aim for zero errors. |
| **HCGF → Apply \<Platform\> Profile** | Target copy | Reapply platform settings inside a synced target copy (`Android`, `iOS`, `WeChat`, `Douyin`). |

## CLI commands

Run project tools from the project root; run verification scripts from the clean framework root. See [Modules](MODULES.md) and [Testing](TESTING.md) for full options.

```sh
# Preview only. Omit --preview to initialize this copy and create TargetPlatforms/Demo_Android.
python3 Tools/create_game.py --preview --id com.demo.game --name "Demo" --config json --platform Android --module economy

# Preview or apply additive module installs in an initialized main game
python3 Tools/manage_modules.py --add quests
python3 Tools/manage_modules.py --add quests --apply <preview-token>

# Close all target Editors, then add WeChat and sync all selected platforms from the main game.
python3 Tools/sync_profiles.py --add WeChat

# Sync again without changing the selection.
python3 Tools/sync_profiles.py

# Preview upgrading a generated ad game to hybrid (simulated purchases)
python3 Tools/upgrade_game.py <source-game-dir>

# Validate exported configs in a game with tables
python3 Sources/ConfigSource/export_configs.py --check

# Framework verification (run from clean framework root)
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Tools/verification/verify_dependencies.py
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_contracts.py --project <isolated-compiled-project>
```

## VContainer registrations

Register services, models, states, windows, and `IGameEntry` inside `GameLifetimeScope.ConfigureGame(IContainerBuilder)` (in `Assets/Game/Bootstrap/GameLifetimeScope.cs`). Keep `InstallSelection(builder)` in generated starters and register exactly one `IGameEntry`.

```csharp
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
builder.RegisterSaveable<PlayerModel>();
builder.RegisterState<HomeState>();
builder.RegisterWindow<InfoPresenter>(new UIWindowConfig("UI/Info", UILayer.Screen)
{
    Fullscreen = true,
    CacheOnClose = false,
    CloseOnBack = true,
});
```

Declare the constructor VContainer resolves, even when it takes no arguments. Mark it directly with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`. A class-level `[Preserve]` protects only the default constructor.

## Common service calls

```csharp
// Open and close a typed window (use OpenAsync<TPresenter>(ct) for parameterless windows)
await ui.OpenAsync<InfoPresenter, string>("Ready", ct);
await ui.CloseAsync<InfoPresenter>(ct);

// State transitions (use DeferStateChange inside EnterAsync / ExitAsync)
await states.ChangeStateAsync<HomeState>(ct);
states.DeferStateChange<HomeState>(ct);
```

Check `game-profile.json` and active installers before injecting optional services:

| Contract | Typical call | Notes and failure handling |
|---|---|---|
| `IEventBus` | `Subscribe<T>(handler)`, `Publish(evt)` | `T` must be a `struct`. Dispose the returned `IDisposable` with the listener. |
| `IUIService` | `OpenAsync<T>(ct)`, `OpenAsync<T, TArgs>(args, ct)`, `CloseAsync<T>(ct)`, `IsOpen<T>()` | `IPresenter<TArgs>` requires the two-type overload (`HCGF007`). |
| `IGameStateMachine` | `ChangeStateAsync<TState>(ct)`, `DeferStateChange<TState>(ct)` | Never call `ChangeStateAsync` inside `EnterAsync`/`ExitAsync` (`HCGF005`). |
| `IConfigService` | `Get<T>()`, `TryGet<T>(out var table)` | Requires config tables (`json`/`excel`). Read after `LocalConfigBootStep` (order `200`). |
| `ILocalizationService` | `Get(key)`, `Format(key, args)`, `SetLanguage(code)` | Publishes `LanguageChangedEvent`. Verify glyph coverage in fonts. |
| `IRemoteConfigService` | `GetInt(key, defaultValue)`, `FetchAsync(ct)`, `ApplyOverrides(dict)` | Optional module. Registration alone performs no network fetch. |
| `IAssetService` | `LoadAsync<T>(location, ct)`, `InstantiateAsync(location, parent, ct)` | Dispose every `AssetLease<T>` after last use. |
| `ISceneService` | `LoadSceneAsync(location, mode, progress, ct)`, `UnloadSceneAsync(location)` | Requires a registered scene backend (e.g., YooAsset). |
| `ISaveService` | `BeginBatch()` → `batch.Edit(model)` → `Commit(batch)` | Always inspect `SaveCommitResult` (`Status`, `CommitId`, `CapacityExceeded`) (`HCGF004`). |
| `ISaveService` | `ResetProgress(scope, epoch)`, `RecoverPending()` | Capture current `SaveScope` and committed `epoch` before reset. |
| `IPurchaseService` | `PurchaseAsync(productId, ct)`, `RecoverAsync(ct)` | Always inspect `OperationResult` (`HCGF004`). Setting `AcceptNewPurchases = false` keeps recovery active. |
| `IHttpService` | `GetAsync(path, headers, allowRetry, ct)`, `PostJsonAsync(path, json, headers, allowRetry, ct)` | Keep `allowRetry: false` (default) on non-idempotent POST requests. |

## Lifecycle signals and statuses

- **Boot events:** `BootProgressEvent(Progress, Description)` updates loading UI (`1f, "Ready"` fires before `IGameEntry`). Wait for `GameEntryCompletedEvent` for full boot completion. `BootFailedEvent(Step, Exception)` reports a failed step or entry. See [Architecture](ARCHITECTURE.md).
- **Presenter scopes:** Wire view inputs once in `OnBind()` with `Bindings`; wire model subscriptions in `OnOpenAsync` with `OpenBindings`; capture `OpenToken` before the first `await`. See [Feature Cookbook](FEATURE_COOKBOOK.md).
- **`OperationStatus`:** `Completed` (apply presentation), `Rejected` / `Unavailable` (surface `Reason`, do not grant), `Cancelled` (stop awaiting cleanly), `PendingRecovery` (retain `Receipt`, block duplicate dispatch, recover via owning service). See [Architecture](ARCHITECTURE.md) and [Troubleshooting](TROUBLESHOOTING.md).
