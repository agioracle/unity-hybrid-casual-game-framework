# HCGF Engineering Rules & Agent Playbook

Mandatory project context, commands, architectural boundaries, and verification rules for contributors and AI agents.
Companion entry points: [README.md](README.md) ([中文](README.zh-CN.md)) · [PROJECT_STRUCTURE.md](Docs/PROJECT_STRUCTURE.md) ([中文](Docs/PROJECT_STRUCTURE.zh-CN.md)) · [CHEATSHEET.md](Docs/CHEATSHEET.md).

## 0. Project snapshot

- **Stack & versions:** Unity **2022.3.62f3** · Package `com.hcgf.framework` **0.2.0** · Generator **2.3** · Frozen API Baseline **v1** (`Tools/verification/contracts/api-baseline.json`) · Python **3.9+**.
- **Targets:** **Android**, **iOS** (15.0+), **WeChat Mini Game** (WebGL), **Douyin Mini Game** (WebGL).
- **Wrapped dependencies (keep behind HCGF contracts):** UniTask `2.5.10`, VContainer `1.17.0`, YooAsset `2.3.18`, R3 `1.3.1`, uGUI / TextMeshPro.
- **Directory & one-way assembly layers (top → bottom, never reference upward):**
  1. `Assets/Game/Bootstrap/` (`Game.Bootstrap`) — composition root (`GameLifetimeScope`), `IGameEntry`, `SelectionInstaller`, config boot steps.
  2. `Assets/Game/Features/<Name>/` (`Game.Features`, optional `Game.Gameplay`) — vertical feature slices (`Scripts/`, `Prefabs/`); shared widgets go in `Assets/Game/Shared/`; game editor tools go in `Assets/Game/Editor/`.
  3. `Assets/Game/Core/` (`Game.Core`) — cross-feature interfaces, struct events, and generated config types (`Core/Configs/Generated/`).
  4. `Assets/Template/Modules/<Kit>/` (`HCGF.Template.*`) — optional reusable kits (`Economy`, `LiveOps`, `Monetization` + `Entitlements`, `UI`, `Debug`). Keep concrete prices, reward amounts, progression, and placement mappings in `Assets/Game/`.
  5. `Packages/com.hcgf.framework/` (`HCGF.*`) — generic `Runtime/`, package `Editor/` validators/inspectors, and `Tests/`. Must never reference `Assets/Game/` or `Assets/Template/`.
  - **Independent roots:** `Assets/Editor/` (`HCGF.Project.Editor`, zero game assembly references); `Sources/` (authoring config tables & raw art outside `Assets/`); `Tools/` (creation, module, sync, upgrade, and verification scripts); `Samples/` (standalone playable reference project); `TargetPlatforms/` (platform copies); `IsolatedProjects/` (tests, SDK QA workspaces, and `VerificationLogs/`).
- **Module IDs (`Tools/creation/game_modules.json`):**
  - **Built-in (always present; rejected by `--module`):** `core`, `platform`, `session`, `save`, `assets`, `ui`, `audio`, `network`, `utility-ai`, `rewind` (plus internal `config`).
  - **Selectable (`--module <id>` / `Manage Modules`):** `tables`, `localization` (both enabled by default for `--config json|excel`; omitted for `none`), `economy`, `checkin`, `quests`, `toast`, `flying`, `ads`, `iap` (requires `account`), `entitlements`, `account`, `cloud` (requires `account`), `remote`, `debug`.

## 1. Identify the workspace before editing

Before editing any file, inspect `git status`, workspace marker files below, `Packages/manifest.json`, affected `.asmdef` files, DI registrations, and nearest tests. Preserve unrelated edits, user saves, and local platform SDK inputs.

| Workspace | Identifying markers | Allowed edits |
|---|---|---|
| **Clean framework host** | `Tools/creation/host-seed.json` + `Assets/Editor/Creation/`; **no** `game-profile.json` | Framework package, kits, starter templates under `Tools/creation/templates/Game/`, tools, docs, framework tests. **Never initialize this root.** |
| **Reference sample** | `Samples/Packages/manifest.json` links parent `com.hcgf.framework` & `com.hcgf.template` | Playable feature demos, sample prefabs/policies/data, and sample tests. Never copy sample business logic into starter templates. |
| **Initialized main game** | `game-profile.json` + `game-platforms.json`; **no** `.hcgf-profile.json` | Shared game code, `Assets/Settings/`, `Sources/ConfigSource/`, and `Assets/Game/Editor/`. |
| **Target platform copy** | `TargetPlatforms/{GameName}_{PlatformName}/.hcgf-profile.json` (overrides `game-profile.json`) | Target-only SDK inputs (e.g. `StarkBuilderSetting.asset`) and local build outputs. Edit shared code in the main game, close target Editors, and resync. |
| **SDK QA workspace** | `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame` | Provisioned mini-game SDKs, platform verification fixtures, and framework QA exporters. |

### Hard workspace & coupling invariants

- **Clean host `Assets/Game/`:** Keep **only** the camera-only `Assets/Game/Scenes/Boot.unity` and `.meta` files. Edit starter code in `Tools/creation/templates/Game/` and verify with `python3 -m unittest Tools.tests.test_host_skeleton -v`.
- **Host seed & settings parity:** `Tools/creation/host-seed.json` stores SHA-256 hashes for managed host files (`Assets/Game`, `Assets/Editor`, `Assets/Template`, `Sources/ConfigSource/JSON`, `Assets/Settings/FrameworkSettings_*.asset`). Investigate unexpected hash drift; update **only** intentionally modified entries; never rebaseline a customized game to force initialization. Keep root `Assets/Settings/FrameworkSettings_{App,MiniGame}.asset` byte-identical to `Samples/Assets/Settings/FrameworkSettings_{App,MiniGame}.asset`.
- **In-place game creation:** `HCGF → Create Game` (`Tools/create_game.py`) mutates the current project in place and trims unselected kits. Initialize a separate copy only when explicitly requested.
- **Additive module installs:** In an initialized game, inspect `game-profile.json` (`requestedModules`, `resolvedModules`, `configSource`, `simulations`) and `SelectionInstaller.cs` before injecting optional services. Add modules only via `HCGF → Manage Modules` or `Tools/manage_modules.py` (keep `Tools/creation/offline/` intact), verify `Boot.unity`, then sync closed targets. Never rerun creation or edit `manifest.json` alone to enable modules.
- **Unity metadata:** Always move/commit `.meta` files with their assets and preserve existing GUIDs and serialized field names.

## 2. Route the task

| Task | Read first | Required verification proof |
|---|---|---|
| Gameplay feature, UI window, state, or reward | [hcgf-feature-scaffold](.agents/skills/hcgf-feature-scaffold/SKILL.md), [FEATURE_COOKBOOK.md](Docs/FEATURE_COOKBOOK.md) | Positive + rejected actions, lifecycle/subscription cleanup, close/reopen or restart behavior |
| Config tables, localization, or generated DTOs | [hcgf-config-table](.agents/skills/hcgf-config-table/SKILL.md), [CONFIG_PIPELINE.md](Docs/CONFIG_PIPELINE.md) | Clean export, `export_configs.py --check --bindings`, and runtime resolution after Boot |
| Asset loading, YooAsset, object pools, or scenes | [ASSET_AND_YOOASSET_GUIDE.md](Docs/ASSET_AND_YOOASSET_GUIDE.md) | Valid addresses, deterministic lease/rental release on cancel, stable memory across reuse |
| Platform sync, mini-game SDK, WebGL, or release | [hcgf-minigame-verify](.agents/skills/hcgf-minigame-verify/SKILL.md), [PLATFORM_SDK_AND_RELEASE.md](Docs/PLATFORM_SDK_AND_RELEASE.md) | Per-target isolated test/validator/export results with explicit evidence level |
| Framework contracts, DI composition, or modules | [ARCHITECTURE.md](Docs/ARCHITECTURE.md), [MODULES.md](Docs/MODULES.md), [CHEATSHEET.md](Docs/CHEATSHEET.md) | Frozen baseline & consumer fixtures pass, affected combinations/creation/sample suites pass |
| Interrupted operations or runtime failure triage | [TROUBLESHOOTING.md](Docs/TROUBLESHOOTING.md), [TESTING.md](Docs/TESTING.md) | Minimal reproduction, root cause, recovery verification, and zero skipped/partial runs |

## 3. Command playbook & execution safety

**Hard safety limits:**
- **Never** run Unity `-batchmode` against an open Editor project, the uninitialized authoring root, or checked-in `Samples/`. Always use the isolated verification scripts below (which stage disposable copies) or closed dedicated SDK workspaces.
- **Never** kill user Unity Editors, delete Unity lock files, clear global `PlayerPrefs`, install both WeChat and Douyin SDKs in one project, pass `--write-candidate` during verification, or log/commit secrets and raw credentials.

### Target platform projects

- **Naming** — Step 1 of **HCGF → Create Game** uses **Game Name** (CLI `--name`, stored as `displayName` in `game-profile.json`). Use that value for `{GameName}` in `TargetPlatforms/{GameName}_{PlatformName}`. Preserve spaces, underscores and Unicode. The platform suffix is `Android`, `iOS`, `WeChat` or `Douyin`. Keep `gameId` stable for saves.
- **Location** — With no platforms selected, creation initializes only the main game. Add targets later via **HCGF → Sync to Target Platforms**. Reserve `IsolatedProjects/` for isolated tests, SDK verification and logs. Keep both directories out of version control.
- **Sync** — Close all target Editors. **Sync All** and `--add` refresh all selected and detected copies. Check each result in `.hcgf/last-sync.json` because one platform can fail while others succeed. Use **Reveal** or **Open** to locate a synced project.
- **Profile checks** — Verify ARM64 and IL2CPP for Android, the iOS deployment minimum, and the matching WebGL symbol in each closed target immediately after sync. Opening Unity can mask a sync regression by reapplying the profile. Keep `Assets/AssetBundleCollectorSetting.asset` and its `.meta` together in the main game. All new copies must inherit the same collector GUID.
- **Migration** — Sync checks the platform marker and game ID before moving a closed legacy copy from `IsolatedProjects/Profiles/<Target>` to its new location with local SDK files intact. If both locations contain a project or pending sync for the same target, back up and compare both before resolving the conflict. Never rerun **Create Game** to migrate copies.
- **Recovery** — For `Sync pending`, back up `TargetPlatforms/.<Target>-sync` or the legacy `IsolatedProjects/Profiles/.<Target>-sync`. Leave the original journal in place. From the main game run `python3 Tools/sync_profiles.py --recover <Target>`, then retry **Sync All**. See [Troubleshooting](Docs/TROUBLESHOOTING.md#recover-interrupted-platform-sync).

### Game lifecycle & config CLI

Run step 1 in a fresh game copy with Unity closed, steps 2–4 in the initialized main game with target Editors closed, and step 5 in a clean framework checkout.

```sh
# 1. Initialize a fresh game copy (preview first, then execute without --preview; --recover rolls back interrupted init)
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module economy --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module economy

# 2. Add modules after initialization (preview returns PREVIEW_TOKEN; --recover repairs interrupted add)
python3 Tools/manage_modules.py --add quests --add toast
python3 Tools/manage_modules.py --add quests --add toast --apply <PREVIEW_TOKEN>

# 3. Export & validate config tables/localization (append --sample when checking Samples/ from framework root)
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check --bindings

# 4. Add WeChat and sync all targets. For Orbit, open TargetPlatforms/Orbit_WeChat after sync.
python3 Tools/sync_profiles.py --add WeChat
# Subsequent syncs reuse the saved selection.
python3 Tools/sync_profiles.py

# 5. Preview or create an upgraded IAA -> Hybrid copy (run from clean framework root of matching generator version)
python3 Tools/upgrade_game.py ../MyAdGame --compatibility --cloud
python3 Tools/upgrade_game.py ../MyAdGame --cloud
python3 Tools/upgrade_game.py ../MyAdGame --cloud --output ../MyHybridGame
```

### Framework verification CLI (run from the clean uninitialized framework root)

```sh
# Fast source & protocol checks (no Unity process required)
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js

# Isolated Unity checks (evidence written to IsolatedProjects/VerificationLogs/)
python3 Tools/verification/verify_sample.py
# On an idle Mac with a trusted, separate baseline. Exit 2 requires reviewing the measurements.
python3 Tools/verification/verify_performance.py --baseline /path/to/pre-change-framework
python3 Tools/verification/verify_cloud_protocol.py --desktop  # Disposable Samples copy with loopback HTTP and SQLite
python3 Tools/verification/verify_creation.py --case host --case standard
python3 Tools/verification/verify_creation.py --case authors --case score  # Test-only kits and save retention in disposable copies
python3 Tools/verification/verify_creation.py --release-zip /path/to/candidate.zip --case onboarding --case upgrade
python3 Tools/verification/verify_four_platforms.py --release-zip /path/to/candidate.zip
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_contracts.py --project <compiled-isolated-project>
```

## 4. Code, architecture & static contract rules

`Tools/verification/contracts/ContractCheck.cs` fails builds on these Roslyn diagnostics across game and template assemblies:

| ID | Enforced rule | Required pattern |
|---|---|---|
| `HCGF001` | No `.Result`, `.Wait()`, `Task.Run`, or worker threads | Run async work via `UniTask` + `CancellationToken` on the Unity PlayerLoop; marshal SDK callbacks to main thread |
| `HCGF002` | No direct `YooAssets`, `WeChatWASM`, or `TTSDK` calls in gameplay/kits | Program against `IAssetService`, `ISceneService`, `IPlatformService`, `IAdsService`, `IHapticsService`, `IGameRecorderService`, `ISidebarService`, `IKeyValueStorage` |
| `HCGF003` | No direct `PlayerPrefs` or raw file writes for game state | Persist state exclusively through registered `SaveableModel<TData>` instances |
| `HCGF004` | Never discard `OperationResult` or `SaveCommitResult` | Inspect returned status (`Committed`/`Completed` vs `Indeterminate`/`PendingRecovery`) before updating UI or granting |
| `HCGF005` | Never `await ChangeStateAsync` inside state `EnterAsync`/`ExitAsync` | Call `DeferStateChange<TState>(ct)` inside lifecycle hooks to avoid queue self-deadlock |
| `HCGF006` | Never use legacy `IIapService` callbacks for real ownership | Use `IPurchaseService` (`PurchaseAsync`, `RecoverAsync`) with verified fulfillment and durable ledger |
| `HCGF007` | Never open `Presenter<TView, TArgs>` without arguments | Call `IUIService.OpenAsync<TPresenter, TArgs>(args, ct)` matching the presenter's generic signature |
| `HCGF008` | No direct references to a peer feature’s implementation in or across checked game assemblies or upward references from Game.Core | Put shared contracts in `Game.Core`, connect features in Bootstrap and use committed events for notifications |

Additional implementation conventions:
- **Composition & DI:** Override `ConfigureGame` (leave `Configure` sealed) and register exactly one `IGameEntry`. Use `MinimalFrameworkLifetimeScope` only for physically trimmed builds (supplying all required boot steps including `SafeAreaBootStep` and removing preset consumers). Keep `IContainerBuilder`/`IObjectResolver` inside composition roots and installers; inject explicit factories for deferred creation.
- **IL2CPP High stripping:** Declare the constructor VContainer resolves, even when it takes no arguments. Mark it directly with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`. A class-level `[Preserve]` protects only the default constructor. Verify the startup screen in both mini-game IDEs after a fresh export.
- **Scenes, assets & pools:** Keep `Assets/Game/Scenes/Boot.unity` as the sole enabled build scene; load gameplay scenes via `ISceneService`. Never add `Resources/` folders. Dispose `AssetLease<T>` deterministically; rent high-frequency objects via `IGameObjectPool` and dispose rentals once (generational handles reject stale returns).
- **Feature isolation & commands:** Avoid peer imports across `Assets/Game/Features/<Name>/`; communicate via `Game.Core` interfaces or `IEventBus` `struct` events. Prefer direct domain service calls; use `CommandHistory` only for undo, `AsyncCommandQueue` for serialized presentation, and `ICommandBus` only when interceptors are needed.
- **Passive MVP UI:** Keep `ViewBase` passive (`Canvas`, `GraphicRaycaster`, `CanvasGroup` on window root; interactive controls inside `SafeAreaFitter`; never recursively DI-inject prefab children). Register every window via `RegisterWindow` with a valid address; set `CacheOnClose = false` for heavy occasional screens. Bind controls once in `OnBind` (`.AddTo(Bindings)`), bind model/event streams in `OnOpenAsync` (`.AddTo(OpenBindings)`), capture `OpenToken` before the first `await` and re-check it before touching `View`. Keep transaction recovery in domain services, never tied to window lifetime.
- **HTTP & shutdown:** Use `IHttpService` over raw `UnityWebRequest`; disable retries on non-idempotent POSTs (`allowRetry = false`), never forward credential headers (`Authorization`, `Cookie`, `X-API-Key`) across origins, and reconcile lost responses by owner + operation ID. Drain async work via awaited `ShutdownAsync()` and avoid per-frame allocations.

## 5. Data, save & commerce invariants

- **Config pipeline:** Use a single config format per project (`json` or `excel`) under `Sources/ConfigSource/`. Read tables via `IConfigService.Get<T>()` after config boot. Extend generated partial classes outside `Generated/`; never hand-edit generated C#, runtime table JSON, or `ConfigManifest` YAML. Always re-export and check with `export_configs.py --check --bindings`.
- **Scoped saves & atomic batches:** Register every `SaveableModel<TData>` with `RegisterSaveable<T>()`, a unique non-empty `SaveKey`, and a `JsonUtility`-compatible serializable DTO (no dictionaries, nested lists/arrays, `decimal`, `DateTime`, or property-only fields unless a custom `ISerializer` is registered). Expose read-only R3 projections. Use `Mutate` for single-model updates and `ISaveService.BeginBatch()` → `batch.Edit(model)` → `Commit(batch)` with a stable claim ID for linked costs, claims, quest progress, and rewards. Never grant required rewards in event listeners or call legacy `Load`/`Save`/`Reset` on registered models.
- **Save adapters:** Keep `ISaveService` compatible. Probe `ISaveCapacity` and `IDeferredLocalCommit` on the selected save. Login and guest import require the same singleton to implement `IAccountSaveService`. Use the `online` and `hybrid` combinations to verify replacement without friend access.
- **Recovery & snapshots:** Treat `SaveCommitStatus.Indeterminate` and `OperationStatus.PendingRecovery` as unresolved: keep receipts, block duplicate dispatch, and recover under the original owner. Never infer payment or grant success from cached memory/storage. Preserve A/B snapshot generations, unknown module records, migration markers, and reset epochs.
- **Identity, cloud & commerce:** Keep App, WeChat, and Douyin identities independent. Native IAA supports guest sessions; IAP and cloud sync require account ownership and reconciliation. Set `SyncEligible = false` on commercial/entitlement mirrors, change reset/sync policies only via explicit schema migration, and never silently overwrite local or remote data on cloud CAS conflicts. Check runtime readiness separately from module metadata; keep `IPurchaseHistoryGuard`, transaction IDs, and pending order recovery active even during a sales stop; persist rejections before advancing recovery; closing UI must never drop an observed ad reward or owned purchase.
- **Release gates:** Mock/development adapters must never approve production sales. Before release, verify a unique save integrity salt, production providers, non-local HTTPS CDN (when using Host/Web YooAsset), `HCGF → Validate Mini-Game Assets` (textures Read/Write off, ≤ 2048 px and ≤ 1024 px preferred for mini-games; audio > 2 s compressed), and single-threaded WebGL with `ExplicitlyThrownExceptionsOnly`.

## 6. Documentation & handoff rules

- **Bilingual parity:** Update English (`.md`) and Simplified Chinese (`.zh-CN.md`) twins together across root `README`, `Docs/`, `Packages/com.hcgf.framework/`, `Assets/Template/Modules/`, `Samples/`, and `Tools/reference_backend/`. Keep `.agents/skills/*/SKILL.md` YAML frontmatter (`name` matching folder + `description`) accurate when commands or workflows change.
- **CI-enforced link scopes:**
  - `Docs/*`, root `README*`, `AGENTS.md`, and `.agents/skills/*` must **never** link relatively to paths trimmed in `--config none` games (`Assets/Template/Modules/`, `Assets/Game/`, `Assets/Editor/Creation/`, `Sources/`, `Tools/creation/templates/`); write those paths as inline code instead.
  - `Packages/com.hcgf.framework/**` READMEs may use relative links **only** to files inside `Packages/com.hcgf.framework/`.
  - `Assets/Template/Modules/<Kit>/**` READMEs may use relative links **only** within `<Kit>` or into `Packages/com.hcgf.framework/`.
- **Compiled cookbook blocks:** Keep the first three `csharp` fenced code blocks in [FEATURE_COOKBOOK.md](Docs/FEATURE_COOKBOOK.md) and [FEATURE_COOKBOOK.zh-CN.md](Docs/FEATURE_COOKBOOK.zh-CN.md) byte-identical and compilable against `Game.Features`.
- **Handoff report:** Report modified files and behavior, exact test counts (passed / failed / skipped), warnings, blocked or unrun targets, and `IsolatedProjects/VerificationLogs/` evidence paths. Explicitly distinguish local simulation, Editor tests, local exports, platform IDE checks, real-device tests, and channel approval.
