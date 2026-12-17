# HCGF desk reference

[简体中文](CHEATSHEET.zh-CN.md)

Resolve game paths from the current Unity project. Run `Tools/verification` commands from the uninitialized framework root. Check [module selection](INTRODUCTION.md) before you inject optional services.

## Find the right entry

| Task | Entry | What to check |
|---|---|---|
| Initialize once | HCGF → Create Game | `game-profile.json`, `game-platforms.json` |
| Add features | HCGF → Manage Modules | Preview changes, apply, run Boot and sync closed targets. |
| Trace registrations | `Assets/Game/Bootstrap/GameLifetimeScope.cs` | `InstallFrameworkModules`, `ConfigureGame`, `SelectionInstaller.cs` in starters |
| Start gameplay | `GameEntry.OnBootCompletedAsync` | Await the first window or state. |
| Change data | HCGF → Config → Export Configs | Validate Configs, then Boot |
| Update copies | HCGF → Sync to Target Platforms → Sync All | `.hcgf/last-sync.json` per target |
| Check build inputs | HCGF → Validate Mini-Game Assets | Completed report and zero errors |

## Register once, use through contracts

The snippets use variables supplied by the caller. Register in the composition root, then inject services into the consumer.

```csharp
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
builder.RegisterSaveable<PlayerModel>();
builder.RegisterState<HomeState>();
builder.RegisterWindow<InfoPresenter>(new UIWindowConfig("UI/Info", UILayer.Screen));
```

```csharp
await ui.OpenAsync<InfoPresenter, string>("Ready", ct);
await ui.CloseAsync<InfoPresenter>(ct);
await states.ChangeStateAsync<HomeState>(ct);
```

The example assumes a typed `InfoPresenter`, a mapped asset and a registered `HomeState`. Inside EnterAsync or ExitAsync use `states.DeferStateChange<HomeState>(ct)`. Keep one GameEntry.

| Contract | Typical call | Lifetime or failure |
|---|---|---|
| `IEventBus` | `Subscribe<T>(handler)`, `Publish(evt)` | Struct events. Dispose subscriptions with the listener. |
| `IUIService` | `IsOpen<T>()`, `OpenAsync<T>(ct)` | Typed windows need the two-type overload. |
| `IConfigService` | `Get<T>()` | Requires Game tables. Read after loading and handle missing keys. |
| `ILocalizationService` | `Get(key)` | Check translation and glyph coverage. |
| `IRemoteConfigService` | `GetInt(key, fallback)` | Select Remote Config separately. Registration alone performs no fetch. |
| `IAssetService` | `LoadAsync<T>(location, ct)` | Dispose the lease after last use. |
| `ISceneService` | `LoadSceneAsync(location, cancellationToken: ct)` | Check that the game registers a scene backend. |
| `ISaveService` | `BeginBatch()` → `Edit(model)` on batch → `Commit(batch)` | Inspect Status, CommitId, CapacityExceeded. |
| `ISaveService` | `ResetProgress(scope, epoch)` | Capture the current owner and committed epoch. Check the result before reporting success. |
| `IPurchaseService` | `PurchaseAsync(productId, ct)`, `RecoverAsync(ct)` | Check `OperationResult`. Disabling new orders must leave recovery intact. |
| `IHttpService` | `PostJsonAsync(path, json, cancellationToken: ct)` | Keep `allowRetry=false` for non-idempotent writes. |

## Signals and decisions

- `BootProgressEvent` updates a progress bar. `GameEntryCompletedEvent` signals a returned game entry. `BootFailedEvent` identifies a failed step. [Boot order](ARCHITECTURE.md).
- `Bindings` lasts until presenter disposal. `OpenBindings` ends on close. Capture `OpenToken` before the first await. Keep transaction recovery in the service. [Working example](FEATURE_COOKBOOK.md).
- `Completed` shows success. `Unavailable` and `Rejected` surface the reason. `Cancelled` ends the awaiting interaction. `PendingRecovery` retains the receipt and blocks duplicate dispatch. Check owner and committed state before retry. [Recovery](TROUBLESHOOTING_AND_QA.md).
