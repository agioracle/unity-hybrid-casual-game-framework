# HCGF Engineering Rules

This file defines mandatory rules for human contributors and AI agents working in this repository.
Start with [PROJECT_STRUCTURE.md](Docs/PROJECT_STRUCTURE.md) ([中文](Docs/PROJECT_STRUCTURE.zh-CN.md)) and [README.md](README.md) ([中文](README.zh-CN.md)).

## 1. Identify the workspace before editing

Inspect `git status`, project markers, `Packages/manifest.json`, affected `.asmdef` files, DI registrations, and nearest tests before changing any file. Preserve unrelated edits, user saves, and local platform inputs.

| Workspace | How to identify | What belongs here |
|---|---|---|
| **Clean framework host** | `Tools/creation/host-seed.json` and `Assets/Editor/Creation/` exist; no `game-profile.json` | Framework code, neutral starter templates under `Tools/creation/templates/Game/`, tools, docs, and framework tests. **Keep this root uninitialized.** |
| **Reference sample** | `Samples/Packages/manifest.json` references both parent local packages | Playable demonstrations, example prefabs, sample policies, and sample tests. Do not copy sample business logic into the starter. |
| **Initialized main game** | `game-profile.json` and `game-platforms.json` exist; no `.hcgf-profile.json` | Shared game code, settings, config sources, and game-specific editor tools. |
| **Target platform copy** | `IsolatedProjects/Profiles/<target>/.hcgf-profile.json` (takes precedence over `game-profile.json`) | Target-only SDK configuration and local build outputs. Edit shared code in the main game, then resync with targets closed. |
| **SDK QA workspace** | `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame` | Provisioned mini-game SDKs, platform verification tests, and exporters for framework QA. |

### Workspace invariants

- **Clean host state:** Keep only the camera scene `Assets/Game/Scenes/Boot.unity` and Unity metadata under `Assets/Game/`. Edit starter inputs under `Tools/creation/templates/Game/` and verify with `python3 -m unittest Tools.tests.test_host_skeleton -v`.
- **Host seed integrity:** A changed hash in `Tools/creation/host-seed.json` is a conflict to investigate. Check original hashes before editing starter files, update only intentionally changed entries, and never rebaseline a customized game to force initialization.
- **Game creation:** `HCGF → Create Game` mutates the current project in place. Only initialize a separate copy when explicitly asked.
- **Additive module installs:** In an initialized main game, read `game-profile.json` (`requestedModules`, `resolvedModules`, `configSource`, `simulations`) and actual installers before injecting optional services. Use `HCGF → Manage Modules` (or `Tools/manage_modules.py`) to add modules, preserve `Tools/creation/offline/`, preview conflicts, and verify `Boot` before syncing targets. Never rerun creation or edit `manifest.json` alone to enable modules.

## 2. Route the task

| Task | Read first | Required proof |
|---|---|---|
| Feature, UI, state, or reward | [hcgf-feature-scaffold](.agents/skills/hcgf-feature-scaffold/SKILL.md), [FEATURE_COOKBOOK.md](Docs/FEATURE_COOKBOOK.md) | Positive and rejected actions, lifecycle cleanup, reopen or restart behavior |
| Tables, localization, or generated DTOs | [hcgf-config-table](.agents/skills/hcgf-config-table/SKILL.md), [CONFIG_PIPELINE.md](Docs/CONFIG_PIPELINE.md) | Clean export, `--check --bindings`, and runtime behavior after Boot |
| Assets, pools, or scenes | [ASSET_AND_YOOASSET_GUIDE.md](Docs/ASSET_AND_YOOASSET_GUIDE.md) | Valid addresses, release on cancellation, stable memory after reuse |
| Platform SDK, WebGL, or release | [hcgf-minigame-verify](.agents/skills/hcgf-minigame-verify/SKILL.md), [PLATFORM_SDK_AND_RELEASE.md](Docs/PLATFORM_SDK_AND_RELEASE.md) | Isolated results per selected target and explicit evidence level |
| Framework contracts or composition | [ARCHITECTURE.md](Docs/ARCHITECTURE.md), [MODULES.md](Docs/MODULES.md), [CHEATSHEET.md](Docs/CHEATSHEET.md) | Frozen consumer fixtures, affected combinations, sample and creation regressions |

## 3. Respect assembly and dependency boundaries

- **Unity & core stack:** Target Unity **2022.3.62f3**. Keep UniTask, VContainer, YooAsset 2.3.x, and R3 behind HCGF abstractions. For any dependency change, review `Packages/manifest.json`, `packages-lock.json`, NuGet config, and serialized identities together.
- **One-way layers:**
  - `Packages/com.hcgf.framework/` holds generic runtime facilities (`Runtime/`), package validation (`Editor/`), and framework tests (`Tests/`). It must never reference `Assets/Game/` or `Assets/Template/`.
  - `Assets/Template/Modules/` holds independent optional kits. Keep game-specific progression, prices, policies, ad placement mappings, and reward plans in `Assets/Game/`.
  - `Game.Bootstrap` wires `Game.Features` (and optional `Game.Gameplay`) to `Game.Core` contracts. Organize features vertically under `Assets/Game/Features/<Name>/Scripts` and `Prefabs`. Avoid peer imports and dependency cycles; communicate via `Game.Core` contracts or `IEventBus` struct events. Move reused widgets to `Assets/Game/Shared/`.
  - `HCGF.Project.Editor` (`Assets/Editor/`) must stay independent of game assemblies. Put game-specific editor tools in an Editor-only assembly under `Assets/Game/Editor/`.
- **Scenes & assets:** Keep `Assets/Game/Scenes/Boot.unity` as the sole enabled build scene with a minimal camera and root scope. Load gameplay scenes through `ISceneService`. Never add `Resources/` folders. Keep raw art, source audio, and config sources outside `Assets/`. Preserve `.meta` pairs, GUIDs, and serialized references.
- **Platform & storage boundaries:** Always program against `IAssetService`, `ISceneService`, `IPlatformService`, `IAdsService`, `IHapticsService`, `IGameRecorderService`, `ISidebarService`, and `IKeyValueStorage`. Never call YooAsset, WeChatWASM, or TTSDK directly from gameplay code. Persist game state only through scoped save models.

## 4. Build the smallest complete feature

- **Composition & DI:** Override `ConfigureGame` in the game scope and leave `Configure` sealed. Register exactly one `IGameEntry`. Preset consumers reference `HCGF.Bootstrap.Preset`; for physical trimming, inherit `MinimalFrameworkLifetimeScope`, supply every required boot step explicitly (including safe area), and remove preset-dependent consumers. Register models, services, states, presenters, and boot steps via VContainer. Keep `IContainerBuilder` and `IObjectResolver` inside composition code and dedicated installers; pass explicit factories for deferred creation.
- **IL2CPP stripping:** Apply `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]` directly on every DI-resolved parameterized constructor. Marking only the class can still strip the constructor under High stripping.
- **Domain & pooling:** Use direct service calls for routine actions. Use `CommandHistory` only for reversible undo, `AsyncCommandQueue` for serialized async presentation, and `ICommandBus` only when interceptors are needed. Pool high-frequency objects via `IGameObjectPool`, return rentals with their matching generation, and dispose `AssetLease<T>` deterministically.
- **Passive MVP UI:** Keep `ViewBase` passive. Put `Canvas`, `GraphicRaycaster`, and `CanvasGroup` on the window root and place interactive controls inside a `SafeAreaFitter`. Do not recursively inject prefab children. Register each window with `RegisterWindow` and ensure the active asset backend resolves its address. Typed presenters (`Presenter<TView, TArgs>`) require typed `OpenAsync<TPresenter, TArgs>` calls. Set `CacheOnClose = false` for heavy occasional windows.
- **Presenter & state lifecycle:** Bind UI inputs once in `OnBind` with `AddTo(Bindings)`. Scope model/event subscriptions in `OnOpenAsync` with `AddTo(OpenBindings)`. Capture `OpenToken` before the first `await` and re-check it before touching the view. Keep business/transaction recovery in domain services, never tied to window lifetime. Inside state `EnterAsync` or `ExitAsync`, call `DeferStateChange` instead of awaiting a transition directly.
- **Async & networking:** Run UniTask work with `CancellationToken` on the Unity PlayerLoop. Never spawn worker threads (`Task.Run`) or block with `.Result` / `.Wait()`. Marshal external SDK callbacks to the main thread. Use conditional framework logging, avoid per-frame allocations, and drain owned async work through awaited shutdown. Use `IHttpService` over `UnityWebRequest`; keep non-idempotent POST retries disabled (`allowRetry = false`), never forward authentication headers across origins, and retain owner + request identity when reconciling lost responses.

## 5. Protect data, saves, and purchases

- **Configuration:** Author either JSON or Excel (including translations) in `Sources/ConfigSource/`. Read runtime tables through `IConfigService.Get<T>()` after config load. Extend generated partial classes outside `Generated/`. Never hand-edit generated C#, runtime JSON, or `ConfigManifest` YAML; preserve GUIDs. After any edit, run the exporter and verify with `--check`.
- **Save models & atomic batches:** Register every `SaveableModel<TData>` via `RegisterSaveable<T>()` with a non-empty unique `SaveKey` and a serializable DTO. Expose read-only R3 projections. Use `Mutate` for single-model updates and `ISaveService.BeginBatch()` + `batch.Edit(model)` for linked claims, costs, rewards, and progress with one stable business claim ID. Never put mandatory grants in event listeners, and never call legacy `Load`, `Save`, or `Reset` on registered models.
- **Result & recovery handling:** Always inspect `OperationResult` and `SaveCommitResult`. Treat `Indeterminate` and `PendingRecovery` as unresolved: keep receipts, recover under the original owner, and prevent duplicate dispatch. Never infer payment or grant success from cached storage. Preserve previous snapshot generations, unknown module records, migration markers, and reset epochs.
- **Identity & cloud sync:** Keep App, WeChat, and Douyin identities independent. Native IAA may run with a local guest, but purchases require account ownership and reconciliation. Exclude commercial mirrors from generic progress sync (`SyncEligible = false`). Change reset or sync policy only through explicit schema migration. Never resolve cloud conflicts by silently overwriting local or remote progress.
- **Commerce safety:** Check runtime readiness separately from module metadata. Preserve `IPurchaseHistoryGuard`, transaction IDs, and order recovery paths even during a sales stop. Record rejections durably before advancing recovery. Closing UI must never discard an observed ad reward or an owned purchase. Mock adapters and local HTTP tests never approve production sales.

## 6. Verify and hand off

**Hard safety limits:** Never run Unity batchmode against an open project, the authoring root, or checked-in `Samples/`. Use disposable copies or closed dedicated SDK workspaces. Never kill user editors, delete lock files, clear global `PlayerPrefs`, or install both mini-game SDKs in one project. Keep secrets and production data out of logs and fixtures.

1. **In a game copy:** Run relevant EditMode tests, PlayMode tests for UI/Boot/scenes, and `HCGF → Validate Mini-Game Assets`. Fix DI, asset, and release errors. Disable texture Read/Write, cap textures at 2048 px (prefer 1024 px for mini-games), and compress audio clips longer than 2 seconds. Keep WebGL single-threaded with `ExplicitlyThrownExceptionsOnly`. Verify a unique game salt and production providers before release.
2. **In the clean framework root:** Run `python3 Tools/verification/verify_dependencies.py` and `python3 Tools/verification/verify_sample.py` (which compiles in isolation and runs contracts). For other compiled workspaces, run `python3 Tools/verification/verify_contracts.py --project <isolated-project>` after dependency checks. Preserve the frozen API baseline, fixed consumers, adapters, and serialized fixtures. Never use baseline-writing flags during normal verification.
3. **Extended checks & docs:** Add creation, composition, protocol, and target checks per [TESTING.md](Docs/TESTING.md). Update paired English and Simplified Chinese docs, affected skills, and commands whenever conventions or APIs change. Keep the first three `csharp` blocks of both [FEATURE_COOKBOOK.md](Docs/FEATURE_COOKBOOK.md) and [FEATURE_COOKBOOK.zh-CN.md](Docs/FEATURE_COOKBOOK.zh-CN.md) byte-identical and compilable together.
4. **Handoff report:** Report files and behavior changed, exact test counts, failures, warnings, blocked targets, and evidence paths (`IsolatedProjects/VerificationLogs/`). Review [PLATFORM_SDK_AND_RELEASE.md](Docs/PLATFORM_SDK_AND_RELEASE.md) and [TESTING.md](Docs/TESTING.md) before any release claim, and distinguish local simulation, editor tests, local exports, IDE checks, device testing, and channel approval.
