# Troubleshooting and Recovery

[简体中文](TROUBLESHOOTING.zh-CN.md)

Use this guide to diagnose common HCGF failures, recover interrupted workspace operations, and collect actionable bug reports. Reproduce the issue with the shortest possible steps, back up pending transaction directories before recovery, and never mark an incomplete run as passing.

## Creation and modules

| Symptom | Check first | Fix |
|---|---|---|
| **HCGF → Create Game** menu is missing | Project markers (`game-profile.json`, `.hcgf-profile.json`), Unity compile errors, and whether `Assets/Editor/Creation` exists. | Start from a fresh uninitialized framework root for a new game. Leave already-initialized profiles intact. |
| Create Game or Manage Modules preview fails | Python path (`HCGF_PYTHON`), Excel prerequisites ([CONFIG_PIPELINE.md](CONFIG_PIPELINE.md)), modified starter files against `Tools/creation/host-seed.json`, or invalid game ID. | Fix the reported input, compare modified managed files against the source revision, and preview again. |
| Manage Modules rejects a script or assembly | `InstallSelection(builder);` in `GameLifetimeScope.cs`, `DevelopmentAdapterGuard.cs`, or custom edits in generated scripts. | Restore `InstallSelection(builder);` or merge custom changes before re-running preview. |
| Creation interrupted | `.hcgf/initializing` directory exists. | Run the [creation recovery procedure](#recover-interrupted-creation). |
| Module installation interrupted | `.hcgf/adding-modules` directory exists. | Run the [module installation recovery procedure](#recover-interrupted-module-installation). |

## Sync and platform copies

| Symptom | Check first | Fix |
|---|---|---|
| One platform target fails during sync | `.hcgf/last-sync.json`, open Editor lock (`Temp/UnityLockfile`), untracked local file collision, or wrong/mixed SDK in the target copy. | Close that target Editor, resolve the named file collision or SDK mismatch, and re-run **HCGF → Sync to Target Platforms** (or `python3 Tools/sync_profiles.py`). |
| Sync conflicts on `AssetBundleCollectorSetting.asset.meta` | Older main and target projects may have generated empty collectors with different GUIDs when running the YooAsset scene test independently. | Updated sync leaves both GUIDs intact only for previously unmanaged default empty collectors with stock importers. For custom settings, back up both asset and `.meta` pairs, check GUID references and reconcile the settings in the main game before retrying. Never delete a `.meta` in isolation. |
| `Both old and new platform paths exist` | Both locations contain a copy or pending sync for the same platform. | Close the Editors and back up both copies and journals. Compare game IDs, platform markers and local SDKs. Move the unused copy and its journal outside both roots. Sync will not merge them. |
| `Sync pending` | A sync journal remains in the current or legacy directory. | Follow the [sync recovery procedure](#recover-interrupted-platform-sync). |
| `platforms/minigames.py apply-sync` says inputs changed | Files in the main repo or SDK verification workspace changed after `plan-sync`. | Re-run `plan-sync`, review the new diff, and apply the fresh plan. |
| Target copy has wrong SDK or mixed SDKs | `Assets/WX-WASM-SDK-V2`, `Packages/com.bytedance.starksdk`, and `Packages/manifest.json` in the target copy. | Keep WeChat and Douyin SDKs in separate target copies only; never install both in one project or in the main game. |

## Boot and UI

| Symptom | Check first | Fix |
|---|---|---|
| Boot reaches `Ready` but the screen is blank | `IGameEntry` completion, active `IAssetService` backend, window registration (`RegisterWindow`), asset address, `ViewBase` type, and root `Canvas` / `CanvasGroup`. | Trace the first failing `await` in startup, verify typed `OpenAsync<TPresenter, TArgs>` calls, and check prefab bindings. |
| Window opens with wrong or missing data | Whether the presenter implements `IPresenter<TArgs>` and how it is opened. | Open typed presenters with `OpenAsync<TPresenter, TArgs>(args)` (checked by `HCGF007` in [TESTING.md](TESTING.md)). |
| UI callbacks fire after window close or reopen | `OpenToken` checks before updating the view and whether subscriptions use `OpenBindings` vs `Bindings`. | Bind static UI inputs once in `OnBind` (`Bindings`), scope model/event subscriptions in `OnOpenAsync` (`OpenBindings`), and check `OpenToken` after every `await`. |
| State transition hangs or deadlocks | Calling `ChangeStateAsync` inside `EnterAsync` or `ExitAsync`. | Replace with `DeferStateChange` (checked by `HCGF005` in [TESTING.md](TESTING.md)). |

## Data and configuration

| Symptom | Check first | Fix |
|---|---|---|
| Old text or missing table at runtime | `tables` and `localization` in `game-profile.json` (`resolvedModules`), `export_configs.py --check --bindings`, and the Boot `ConfigManifest` reference. | For JSON or Excel games, add missing config services via **HCGF → Manage Modules**, re-export after source edits, and restart PlayMode. Games created with `--config none` have no local config source. |
| Exporter reports mixed or missing inputs | Files under `Sources/ConfigSource/` (JSON and Excel cannot be mixed). | Keep exactly one authoring format under `Sources/ConfigSource/` (`JSON/` or `Luban/Excels/`). |
| Config drift reported in CI | Hand-edited files under `Assets/Game/Core/Configs/Generated/`, runtime JSON, or `ConfigManifest.asset`. | Edit only `Sources/ConfigSource/`, re-run `export_configs.py`, and verify with `--check`. |

## Saves, purchases, and rewards

| Symptom | Check first | Fix |
|---|---|---|
| Missing simulated product in Debug panel | `iap`, `entitlements`, and `debug` in `game-profile.json` (`resolvedModules`). | Enable Debug tools for panel commands. `iap` provides `test_credit`; add Permanent entitlements (`entitlements`) for `remove_ads`. |
| Duplicate or missing reward | Active player owner/scope, business claim ID, pending commits (`PendingRecovery` / `Indeterminate`), and confirmed transactions. | Stop repeat requests, reconcile through the owning domain service (never in UI callbacks), and verify durable state after restart. |
| Save changes lost or not persisted | Whether the model is registered via `RegisterSaveable<T>()`, uses `Mutate` or `ISaveService.BeginBatch()`, and whether `SaveCommitResult` was checked. | Remove any legacy `Load`/`Save`/`Reset` calls on registered models and handle `SaveCommitResult` explicitly. |

## Builds and IL2CPP stripping

| Symptom | Check first | Fix |
|---|---|---|
| Player fails only after IL2CPP stripping | Active platform profile, DI constructor selection, simulated providers and SDK scripting defines. | Mark the constructor VContainer selects with `[VContainer.Inject]` or `[UnityEngine.Scripting.Preserve]`. Run **HCGF → Validate Mini-Game Assets** and rebuild with stripping enabled. |
| Editor works but the mini-game is blank with `Type does not found injectable constructor` | Check the named type. IL2CPP can strip the implicit default constructor of `StartupPresenter` in older Create Game projects. | In the main game, add `[UnityEngine.Scripting.Preserve] public StartupPresenter() { }` inside `StartupPresenter` in `Assets/Game/Features/Startup/Scripts/StartupView.cs`. Keep existing game logic. Close target Editors, run Sync All and Validate Mini-Game Assets, export again with High stripping and check startup in the simulator. |
| Release build blocked by development adapter guard | `simulations` in `game-profile.json` and `DevelopmentAdapterGuard.cs`. | Replace development/mock adapters with production providers before building a non-Development player. |
| `verify_contracts.py` fails with missing platform assembly | Whether the isolated SDK workspace was compiled with `-buildTarget WebGL`. | Compile the isolated workspace with `-buildTarget WebGL` before running `verify_contracts.py`. |

## Recover interrupted operations

Always close Unity before running any CLI recovery command, and back up the pending directory first.

### Recover interrupted creation

When `.hcgf/initializing` remains after a crash or cancelled wizard:

1. Close Unity so `Temp/UnityLockfile` is released.
2. Back up `.hcgf/initializing`.
3. Run from that project root:

```sh
python3 Tools/create_game.py --recover
```

4. Inspect the restored files and `git status` before retrying initialization.

### Recover interrupted module installation

When `.hcgf/adding-modules` remains after an interrupted install:

1. Close Unity.
2. Back up `.hcgf/adding-modules`.
3. Run from the framework or game root (pass `--project <path>` if you used `--project` originally):

```sh
python3 Tools/manage_modules.py --recover
python3 Tools/manage_modules.py --project /path/to/game --recover
```

4. Inspect `game-profile.json` and modified files before previewing again. Recovery keeps completed commits and rolls back only uncommitted changes.

### Recover interrupted platform sync

This example uses WeChat. For other platforms, replace `WeChat` in the paths and command with `Android`, `iOS` or `Douyin`.

1. Close the target platform Editor.
2. Back up `TargetPlatforms/.WeChat-sync` or, for an interrupted legacy sync, `IsolatedProjects/Profiles/.WeChat-sync`. Leave the original journal in place for recovery.
3. Run from the main game root:

```sh
python3 Tools/sync_profiles.py --recover WeChat
```

4. Retry **HCGF → Sync to Target Platforms** or `python3 Tools/sync_profiles.py`.

## How to report a failure

Include these facts when handing off or filing an issue:

1. **Workspace type** (clean host, sample, initialized main game, target copy, or SDK QA workspace) and commit SHA.
2. **Versions**: Unity version (`2022.3.62f3`), OS, Python / .NET / Node versions if relevant.
3. **Exact trigger**: CLI command with flags, or Unity menu path and selections.
4. **First error**: exact error line and stack trace, not only the final summary.
5. **Status & evidence**: report `Failed`, `Blocked`, `NotRun`, and partial runs separately, and attach the `IsolatedProjects/VerificationLogs/` folder path (`report.json`, XML, and logs).
6. **Redaction**: never include SQLite database files, credentials, tokens, or raw Unity Hub process arguments.
