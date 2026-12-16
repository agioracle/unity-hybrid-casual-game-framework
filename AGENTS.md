# HCGF engineering instructions

These rules apply to humans and agents working in this checkout. Follow them for source changes, reviews, examples and verification. Keep the framework reusable across games. Start with [workspace ownership](Docs/PROJECT_STRUCTURE.md) ([中文](Docs/PROJECT_STRUCTURE.zh-CN.md)) and the [task index](README.md) ([中文](README.zh-CN.md)).

## 1. Identify the workspace before writing

1. Inspect the working tree and local changes. Determine which project the request concerns. Read its `Packages/manifest.json`, affected asmdefs, registrations and nearest tests. Preserve unrelated edits, user saves and platform inputs.
2. A target marker `.hcgf-profile.json` takes precedence over `game-profile.json`. The sync tool creates target copies at `IsolatedProjects/Profiles/<target>`. Edit shared source in the main game and resync with the target closed. Keep target-only SDK configuration local.
3. An initialized main game has `game-profile.json`. Read requested and resolved modules, configSource, simulations and `game-platforms.json`. Check actual installers before injecting optional services. Use **HCGF → Manage Modules** for additive installs. Preview conflicts, preserve `Tools/creation/offline/` and verify Boot before syncing. Do not rerun creation or change the manifest alone to enable behavior.
4. The checked-in `Samples/` folder is a separate Unity project referencing two local packages. Keep it in place. Author demonstrations, real example prefabs and their tests there. Exercise them using disposable copies. Do not import sample business logic into the starter or create a collection of alternate sample templates.
5. The clean host has the wizard and no game profile. Keep only the camera Boot scene and metadata under Assets/Game. Edit starter inputs in Tools/creation/templates/Game and verify with `python3 -m unittest Tools.tests.test_host_skeleton -v`. **Preserve this state for framework work.** Create Game changes the current project. Only initialize a designated game copy when requested. Use [Quickstart](Docs/QUICKSTART.md) and [module selection](Docs/INTRODUCTION.md). A changed host seed is a conflict to investigate. Before you change the starter, check the original hashes. Review only the affected entries in `Tools/creation/host-seed.json`. Never rebaseline a customized game to force initialization.

## 2. Route the task

| Work | First references | Expected proof |
|---|---|---|
| Feature, UI, state, reward | [feature skill](.agents/skills/hcgf-feature-scaffold/SKILL.md), [worked feature](Docs/FEATURE_COOKBOOK.md) | Positive and rejected actions, lifecycle, reopening or restart |
| Tables, translations, generated contracts | [config skill](.agents/skills/hcgf-config-table/SKILL.md), [pipeline](Docs/CONFIG_PIPELINE.md) | Export, clean check, bindings and behavior after Boot |
| Resources, pools or scenes | [asset guide](Docs/ASSET_AND_YOOASSET_GUIDE.md) | Correct address, release on cancellation, memory after reuse |
| SDK, WebGL or release | [verification skill](.agents/skills/hcgf-minigame-verify/SKILL.md), [platform guide](Docs/PLATFORM_SDK_AND_RELEASE.md) | Isolated results for each selected platform and explicit evidence level |
| Framework contracts or composition | [architecture](Docs/ARCHITECTURE.md), [API reference](Docs/CHEATSHEET.md) | Frozen consumer fixtures, affected combinations, sample and creation regression |

## 3. Respect the dependency graph

- Use Unity **2022.3.62f3**. Keep UniTask, VContainer, YooAsset 2.3.x and R3 behind the existing abstractions. Review manifest, lock, NuGet and serialized identities together for any dependency change.
- `Packages/com.hcgf.framework/` contains generic facilities. It cannot reference `Assets/Game` or `Assets/Template`. Package editor validation belongs under its Editor folder. Keep kit assemblies independent in `Assets/Template/Modules/`. Place game-specific progression, prices, policies, placement mappings and reward plans in the game layer.
- `Game.Bootstrap` wires `Game.Features` and optional `Game.Gameplay` to `Game.Core` contracts. Keep features vertically organized in `Features/<Name>/Scripts` and `Prefabs`. Avoid peer imports and dependency cycles. Communicate through narrow shared contracts or `IEventBus` struct events. Put shared assets in `Shared/` when reused. Keep project-wide Editor tools in `HCGF.Project.Editor` independent of game assemblies. Game editors belong in an Editor-only assembly.
- `Assets/Game/Scenes/Boot.unity` is the sole enabled build scene. Keep its camera and root scope minimal. Load gameplay scenes via a registered `ISceneService`. No Resources folders. Keep raw art, source audio and spreadsheets outside Assets. Preserve Unity .meta pairs, GUIDs and serialized references.
- Use `IAssetService`, `ISceneService`, `IPlatformService`, `IAdsService`, `IHapticsService`, `IGameRecorderService`, `ISidebarService` and `IKeyValueStorage` at the appropriate boundary. No direct YooAsset, WeChatWASM or TTSDK use in gameplay. Persist game data through scoped models.

## 4. Build the smallest complete feature

- Override `ConfigureGame` in the game scope. Keep `Configure` sealed. Register one `IGameEntry`. Preset consumers reference `HCGF.Bootstrap.Preset`. For physical trimming use `MinimalFrameworkLifetimeScope` and remove dependent preset, sample, editor and test consumers. Supply each required boot step explicitly, including safe area where needed.
- Register models, services, states, presenters and steps with VContainer. Restrict `IContainerBuilder` and `IObjectResolver` to composition code. Put installers in dedicated files. Pass explicit factories for deferred creation. Preserve each DI-resolved parameterized constructor directly using `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`. High stripping can remove constructors marked only on the class.
- Use direct service calls for routine actions. Use an undo history only for reversible rules, an async command queue for serialized effects and a command bus only when you need interceptors. Use plain objects or pooled entities for high-frequency work. Return the matching rental generation and release leases deterministically.
- Keep `ViewBase` passive. Attach Canvas, GraphicRaycaster and CanvasGroup to the root and place controls in a safe area. No recursive injection into prefab children. Register a window and provide its address in the active loader. Typed presenters require typed opens. Set `CacheOnClose = false` for heavy occasional windows.
- Bind inputs once in `OnBind` with `Bindings`. Scope model subscriptions to `OpenBindings` in `OnOpenAsync`. Capture `OpenToken` before the first await and check it again before touching the view. Keep business recovery independent of window lifetime. Inside state entry or exit use `DeferStateChange` to avoid self-wait.
- Use UniTask and cancellation on the Unity PlayerLoop. No worker threads, `Task.Run`, blocking `.Result` or `.Wait()`. Marshal external callbacks to the main thread. Use conditional framework logging, avoid per-frame allocations, and drain owned work through awaited shutdown.
- Use `IHttpService` over UnityWebRequest. Keep non-idempotent POST retries disabled. Do not forward authentication across origins. Retain the original owner and request identity when reconciling a lost response.

## 5. Protect data and purchases

- Author either JSON or Excel including translations. Use `IConfigService.Get<T>()` after configuration load. Extend generated partial types outside Generated. Never hand-edit generated C#, runtime JSON or ConfigManifest YAML. Preserve existing GUIDs. Run the exporter and then `--check` with the same target.
- Register each `SaveableModel<TData>` with `RegisterSaveable`, a nonempty unique SaveKey and a serializable DTO. Expose read-only R3 projections. Use `Mutate` for ordinary changes and detached `SaveBatch` drafts for related claims, costs, rewards and progress. Keep one stable business claim ID. No mandatory grants in listeners and no direct Load, Save or Reset of registered models.
- Inspect `OperationResult` and `SaveCommitResult`. Treat `Indeterminate` or `PendingRecovery` as unresolved. Preserve receipts, recover under the original owner and prevent duplicate dispatch. Never infer payment success from cached storage. Protect previous generations, unknown module records, migration evidence and reset epochs.
- Keep App, WeChat and Douyin identities independent. Native IAA may run with a local guest. Require account ownership and reconciliation for purchases. Exclude commercial mirrors from generic progress sync using `SyncEligible = false`. Change reset or sync policy only through explicit schema migration. Resolve conflicts without silently replacing local or remote progress.
- Check runtime readiness separately from module metadata. Preserve `IPurchaseHistoryGuard`, transaction IDs and recovery paths even during a sales stop. Record rejections durably before advancing recovery. A window closing cannot discard an observed ad reward or an owned purchase. Mock integrations and local HTTP tests cannot approve production sales.

## 6. Verify and hand off

Never run Unity batchmode against an open project, the authoring root or checked-in Samples. Use disposable projects or dedicated closed SDK workspaces. Never kill user editors, remove locks, clear global PlayerPrefs or copy both mini-game SDKs into one project. Keep secrets and production data out of logs and fixtures.

1. For game changes run relevant EditMode tests, PlayMode for UI, Boot or scenes, and **HCGF → Validate Mini-Game Assets**. Fix DI, asset and release errors. Disable texture Read/Write, cap textures at 2048 px (prefer 1024 for mini-games) and compress clips longer than two seconds. Keep WebGL single-threaded with ExplicitlyThrownExceptionsOnly. Verify a unique game salt and real providers before release.
2. In the clean framework run `python3 Tools/verification/verify_dependencies.py` and `python3 Tools/verification/verify_sample.py`. The latter compiles in isolation and runs contracts. For other compiled workspaces run `python3 Tools/verification/verify_contracts.py --project <isolated-project>` after dependency checks. Preserve the frozen API, fixed consumer, adapters and serialized fixtures. Never use baseline-writing options for normal verification.
3. Add creation, composition, protocol and target checks according to [QA](Docs/TROUBLESHOOTING_AND_QA.md). Update paired English and Simplified Chinese docs, affected skills and workflow commands when conventions or APIs change. Keep the first three C# blocks of both cookbooks compilable together.
4. Report files and behavior changed, actual test counts, failures, warnings, blocked targets and evidence locations. Read [release gates](Docs/PLATFORM_SDK_AND_RELEASE.md) and [QA requirements](Docs/TROUBLESHOOTING_AND_QA.md) before any release claim. Distinguish local simulation, editor tests, exports, IDE interaction, device testing and channel approval.
