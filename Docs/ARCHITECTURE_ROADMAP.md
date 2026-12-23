# HCGF 1.0 architecture implementation plan

[简体中文](ARCHITECTURE_ROADMAP.zh-CN.md) · [Current architecture](ARCHITECTURE.md) · [Target architecture](ARCHITECTURE_TARGET.md) · **Implementation plan** · [Design rules](ARCHITECTURE_RULES.md) · [Acceptance matrix](ARCHITECTURE_ACCEPTANCE.md)

**Engineering work implemented for phases 0–3, 4A–4C, 5A–5C and 6.** Baseline `aaecb25` uses Unity 2022.3.62f3, package 0.2.0, generator 2.3 and frozen API v1. Maintainers can use this plan to scope PRs and game teams to evaluate upgrades. Paths start at the clean host. `Runtime/` and `Tests/` refer to `Packages/com.hcgf.framework/` here. Generated games omit some sources.

**Reproduction.** See [Testing](TESTING.md). Evidence for phases 0–3, 4A–4C, 5A–5C and 6 covers repeatable desktop controls, generated games and composition tests. Devices, independent external adoption and full 1.0 acceptance require separate evidence.

## 1.0 delivery checklist

The 12 directions share 23 work packages. D IDs connect the four documents. A IDs refer to the [acceptance matrix](ARCHITECTURE_ACCEPTANCE.md). Each phase details its packages. Split them into smaller PRs by risk. Start phase 5 measurements and phase 6 compatibility checks in the first batch.

| Direction | PR order | Required delivery | Acceptance |
|---|---|---|---|
| D01 Minimal kernel | 0C → 4A | Full Core inventory, removal of an existing engine dependency, standalone build and negative controls | A01 |
| D02 Modules | 1A → 1B → 1C | Composition parity, external author distribution and incremental installation rehearsal | A02 |
| D03 Capabilities | 2A → 2C | Operation contract, two distinct providers and unavailable path | A03 |
| D04 Independent features | 4B → 4C | Independent enable/disable, no peer internals and progress after reinstall | A02, A04 |
| D05 Pure gameplay | 4A → 4C | Replay an extracted rule independently. Require merge, idle, runner and Samples combat | A01, A04 |
| D06 Lifetimes | 1A → 2B | Ownership table, cleanup, cancellation and failed drains | A06 |
| D07 Transactions | 3A → 3B → 3C | Adapter substitution and fault-boundary reconciliation | A05, A06 |
| D08 Hybrid monetization | 3D → 3E | Separate decisions from fulfillment and upgrade IAA | A05 |
| D09 Data policies | 5A → 5C | Stable run rules, provenance and fallback | A05, A09 |
| D10 Performance and diagnostics | 0A → 5B | Cost baseline, redacted correlation and diagnosis exercise | A10 |
| D11 Developer API | 4B → 6C → 6A | Three consumer tiers, failure examples and self-service tasks from a source ZIP. Report human trials separately | A07 |
| D12 Compatibility | 0B → 6B | Version pairs, conflict preview, recovery and rollback evidence | A08 |

## 1. Define improvement before changing code

“100×” expresses the ambition to eliminate repetitive work. Report each outcome separately. Keep speed, reliability and size in their own units. Agree on samples and budgets before implementation. The thresholds below are proposals.

| Task | Fixed input and successful outcome | Target and counterexample |
|---|---|---|
| New game and first feature | Use separate source ZIPs per version with identical options and warm dependencies. Create a JSON game, interact with its first screen and add a claim button that rejects duplicate taps and survives restart | Engineering requires completion and self-service recovery. Suggested human trial medians for total elapsed time are ≤ 5 minutes to first interaction and ≤ 30 minutes for the feature |
| Upgrade from IAA | Same offline save. Add account, IAP, permanent entitlements and optionally cloud. Log in, migrate, simulate buying ad removal and restore after restart | Zero existing gameplay files changed. Missing production adapters must block live sales |
| Provider replacement | Run the same settlement tests with two ad doubles with different cancellation and late callback behavior | Only adapters, composition and settings change. Zero edits to gameplay, windows or domain rules |
| New module and gameplay | Add an optional offline scoring module and use it from merge and idle consumers | Zero edits to framework core or general generator logic. No imports of feature internals. Catalog entries, module code and tests are allowed |
| Correctness and cost | Replay identical inputs, failures, saves and lifecycles in matched environments | Zero unauthorized grants, duplicate fulfillment, wrong-owner writes, lost historical data or frozen contract breaks. Compare performance in section 5 |

**Counting changes.** Start reference and candidate copies from the same game. Classify existing gameplay, business, adapter, composition, framework and generated files in advance. Count additions, edits, deletions, renames and manual steps per task. Report generated changes separately and count moves. Diff each task against its own starting point to separate the cost of upgrading the framework. A zero baseline can only be maintained, with no multiplier.

### Reproducible baseline

There are 18 runtime and 6 kit assembly definitions. They declare 35 and 16 references starting with `HCGF.` respectively. The following numbers come from `game_plan.project_plan`.

| Shared project | Resolved modules | Direct assemblies | Transitive closure including roots | Kit directories |
|---|---:|---:|---:|---:|
| none | 10 | 12 | 16 | 0 |
| JSON default | 13 | 13 | 16 | 0 |
| none + ads | 11 | 13 | 18 | 1 |
| JSON + ads + iap + cloud + entitlements | 18 | 17 | 20 | 1 |

Even with `none`, `HCGF.Bootstrap.Preset` and `HCGF.UI` reference `HCGF.Config`. The localization binding in `UIWidgets.cs` accounts for one dependency. Measure registrations, stripped code and download size separately from this static graph. Run the read-only command at the host root.

```sh
python3 -B - <<'PY'
import json
from pathlib import Path
from Tools.creation.game_plan import project_plan
runtime = Path('Packages/com.hcgf.framework/Runtime')
for root in (runtime, Path('Assets/Template/Modules')):
    specs = [json.loads(p.read_text()) for p in root.rglob('*.asmdef')]
    print(root, len(specs), sum(r.startswith('HCGF.') for s in specs for r in s.get('references', [])))
for config, ids in [('none', []), ('json', []), ('none', ['ads']),
                    ('json', ['ads', 'iap', 'cloud', 'entitlements'])]:
    p = project_plan('com.test.arch', ids, platform='Shared', config=config)
    print(config, ids, *(len(p[k]) for k in ('resolvedModules', 'directAssemblies', 'assemblies', 'kits')))
PY
```

## 2. Target boundaries and delivery order

Retain a modular monolith, a single Boot scene, VContainer, UniTask and passive MVP. The composition root injects implementations. Observers can react to committed actions through events.

`View → Presenter → game use case → domain rules / capability contracts ← runtime services and platform adapters`

| Owner | Responsibility | Boundary |
|---|---|---|
| Game | Rules, reward amounts, ad placements, levels, UI, admission of authoritative assets | Use cases select models for a transaction. Gameplay never calls SDKs |
| Template | Optional economy, events and monetization mechanisms | Compose independently and handle missing optional capabilities explicitly |
| Framework | Sessions, commits, recovery, resources, platform contracts and implementations | No Game or kit dependencies. Each domain service owns its changes |
| Bootstrap and Tools | Selection, installation, validation and release checks | Keep static C# registration. Editor inspection must avoid SDK instantiation |

Complete phases 0 and 1 first. Phases 2 and 4 can then proceed independently. Phase 3 relies on ownership rules from phase 2. 5B uses measurements from phase 0. 5C depends on recovery semantics from 3B, the use case in 4B and validation in 5A. Phase 6 covers what actually ships. Change one behavior per PR and demonstrate the difference with a test before implementation. Release phases independently.

| Delivery | Priority and dependencies | Evidence to proceed |
|---|---|---|
| First | 0A, 0B, 0C → 1A → 1B → 1C | Reproduce and fix memory pressure wiring separately. In 1B expose the account dependency mismatch before correcting declarations. Verify module extension independently in 1C |
| Second | 2 → 3, with 4 independent | Verify a provider swap, IAA upgrade and four core A04 consumers. Migrate one caller at a time |
| Third | 5A → 5C, with 5B measurement throughout. 4B → 6C → 6A | Verify configuration consistency, diagnostics and developer tasks in all cases. Require measured costs before adding services, optimization or wizards |
| Every release | 6B and section 4 | Start compatibility checks with the first delivery. Prove cross-version writes separately |

### Phase 0 · Establish controls

**0A, verification maintainer.** Prepare isolated baseline and candidate copies with the same Unity version, lockfiles, device and SDKs. Keep the four plans above, generated scripts, Boot registrations, XML and commit SHAs. Existing `test_every_capability_combination` enumerates 14 options across three sources, covering 49,152 inputs including expected rejections. Retain this static check and compile the 12 physical combinations in `verify_combinations.py`.

**0B, game maintainer.** Use Merge, Idle, Runner, IAA and Hybrid from `Tools/tests/compositions/` plus the independent Samples project for section 1. Freeze inputs and expected balances, quest counters, transaction IDs, owners and visible state after restart. Keep read-only originals of sanitized old saves and a customized game.

**0C, runtime maintainer.** Inventory every public type under `Runtime/Core`, including nested types. Record responsibility, dependencies, callers, serialized references, rationale and tests. Reconcile the total across three groups covering types that are already pure, types with engine dependencies to remove and types deliberately retained in runtime. Preserve public type locations.

Disable default globs in a plain .NET test project. First link only the original `OperationResult.cs`, `UtilityReasoner.cs` and `RewindTimeline.cs`. Test outcome interpretation, decisions and replay bounds. Inject `UnityEngine.Time` and `VContainer.IContainerBuilder` separately and require compilation to fail at each reference. Exclude Unity DLLs, containers and engine stubs. At baseline, adding `Runtime/Core/Time/OfflineRegenClock.cs` exposed the `Mathf.Clamp` dependency. Phase 4A promotes this file to a positive control.

**Acceptance and limits.** Repeat the baseline twice. Exclude timestamps, randomized salts and temporary paths from comparisons. Plans and outcomes must match. Separate environments. Mark missing historical versions or devices unverified. Reuse `common/reports.py` before considering a metrics platform. Keep any failing control and fix or document the difference separately.

**Implementation.** `verify_architecture.py` compiles and runs `KernelProbe.cs` with an explicit source list, Unity’s bundled Roslyn and .NET base libraries. `verify_contracts.py` reuses semantic analysis to account for 75 public types in desktop Samples. After 4A the clock and its nested result move from extraction to pure. The counts are 39 pure, 0 for extraction and 36 runtime. Five allowlisted sources compile independently. Callers and potential serialized fields cover the current compilation inputs.

### Phase 1 · Fix composition drift and check parity

**1A, memory pressure.** At `aaecb25` the `InstallFrameworkModules` override in `Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs` omitted the [preset root](../Packages/com.hcgf.framework/Runtime/Bootstrap/Preset/FrameworkLifetimeScope.cs) callback. The generated-game probe reproduced zero platform GC calls after unload. Each path now calls `RegisterMemoryResponders(builder)` once.

1. Extend `Tests/Editor/ModuleCompositionTests.cs` and the isolated generated-game PlayMode probe. Supply identical counting doubles to both paths. Show that removing a connection fails the test. Build the container and trigger `TrimMemoryAsync(1)` because registration inspection alone cannot prove a callback ran.
2. Extract one protected nonvirtual registration method on the preset and call it once from each path. Retain `TryResolve` and original ordering. Calling the full base installer could duplicate registrations or enable unselected modules. Preserve `EnableAds`, `LocalAssets`, configuration choices and the safe-area step. `MinimalFrameworkLifetimeScope.Configure` runs `InstallFrameworkModules`, `ConfigureGame` and `ValidateModules` in order. The template registers audio and network only in `InstallSelection` during `ConfigureGame`. Preserve deferred resolution via `RegisterBuildCallback`. Keep minimal composition caller-owned and free of new asset, audio or platform dependencies.
3. Use default, no-config and full generated games for composition. Since `audio` is built in, test its absence in a manually composed fixture only. Inspect custom registrations before offering existing games a targeted patch. Never rerun creation.

**1A test scope.** In `generator.py`, `write_game` adds `directAssemblies` to the generated `Game.Tests.PlayMode.asmdef`, including `HCGF.Assets`, `HCGF.Audio` and `HCGF.Platform`. Have `verify_creation.py` insert a probe into that existing test assembly in the disposable copy. No new assembly or business dependency is needed. Assert the generated references first.

**Separate wiring from resource behavior.** Starter `LocalAssets` handles only the startup screen and tables, and `UnloadUnusedAsync` completes immediately. Verify wiring on generated and preset paths with counting doubles first. Exercise real services separately with a test backend that supplies `AudioClip` and pooled objects and can suspend unloading. Two sequential trims invoke each responder twice. Reentry during unload produces one round. Active rentals remain valid, idle objects are released and each sound cache lease is released once and reloaded on the next play. Test that remaining responders run after an exception. Dispose during unload and verify that completion cannot call the old platform GC. Repeated initialization subscribes once. Events and direct calls after disposal cannot start another unload.

**1B, separate PR.** `Tools/creation/game_plan.py` owns option closure, asmdefs define compile references, `install` and `module_scripts` in `generator.py` render code and `ModuleCatalog` validates runtime declarations. Diff selected options, expected capabilities and actual providers for the four controls. Allow one-to-many mappings. For example, `ads` needs platform and kit services, while `cloud` comes through the account installer. Allow explicit platform overrides. Distinguish registration, readiness and permission to sell.

**Account control for 1B.** The temporary concrete `SaveService` requirement in 1B ended in 3C. Container construction checks the selected save for `IAccountSaveService` and singleton identity. `ValidateModules` only reads declarations. A prebuilt binding waives `ISaveSnapshotStore` and `SaveSettings` for login only. Migration still requires both.

**1C, tooling maintainer.** Register `score` in a disposable host following the [target architecture](ARCHITECTURE_TARGET.md). Check kit selection, seed hashes, preview and installation. `Assets/Editor/Creation/CreateGameWindow.cs` and `Assets/Editor/ManageModulesWindow.cs` independently read `id`, `title`, `group` and `description` with `JsonUtility`. Check both tooltips. Compare selections, implied dependencies, previews and rejection reasons with the corresponding CLI. Verify any future platform or conflict fields in both windows and the CLI. Reuse the catalog and preview results first.

Compare registrations, GUIDs and business diffs for new `none` games and offline additions to existing games. Cover stale preview inputs, duplicate capabilities, missing files, unknown generator versions and interrupted writes. Verify platform restrictions per target section 2. If a general change proves necessary, land and freeze it separately. Retest scoring and a previously unseen kit by another author. Both must require zero general code edits. Discard the copies to roll back.

**Current rehearsal.** `--case authors` republishes Economy under the unfamiliar ID `wallet` alongside `score` in a disposable distribution. It checks both Editor windows against CLI previews, unknown module rejection, installation results and runtime behavior. Separate CLI runs create and extend games with each kit alone and compare references in all three game assemblies. Both implementations come from this repository. External developer adoption remains unverified.

**Acceptance and limits.** Equivalent selections from creation and incremental installs expose the same capabilities. Test missing registrations, duplicate providers, cycles and wrong overrides. Identify the responsible module. `none` must not install local tables implicitly. Use the scoring module to expose hard-coded branches before generalizing. Prefer parity tests over a duplicate catalog, DSL or runtime discovery. Revert a noisy 1B check independently of 1A.

### Phase 2 · Clarify capability and lifetime ownership

**2A, runtime maintainer.** Preserve `CapabilityReadiness`, `IAdsReadiness` and `IPurchaseReadiness`. Table-test missing, unsupported, initializing, busy, sales disabled and recovery required. Obtain installation data from the project and module catalog and readiness from the service. Report missing probes as unknown. Keep recovery available when new sales stop. A single `IsReady` cannot represent both decisions.

**2B, lifecycle maintainer.** Use `BootContractTests` and `SessionAndShutdownTests` to assert that platform initialization precedes its consumers, saves load before reads and required steps precede game entry. Check ascending `BootPipeline` order and descending shutdown order. Stop all producers before draining and keep dependencies alive after failed drains. Add invalid-order controls and retain numeric order initially. Consider a dependency graph only when two independent modules cannot express stable constraints.

| Owner | Lifetime | Fault test |
|---|---|---|
| Root and platform | Container creation through awaited `ShutdownAsync` | Cancellation during boot, repeated shutdown, first drain fails |
| Player session | Capture owner, scope and epoch. Stop old writes before switching | A callback arrives after B logs in. B receives no write |
| Gameplay run | Level entry to exit. Release leases, rentals and timers | Cancel load and reenter. Stale handles leave new rentals intact |
| Window | `Bindings` until disposal, `OpenBindings` and `OpenToken` until close | Open and close 100 times. Subscriptions return to baseline and old callbacks leave the new view intact |
| Dispatched operation | Service owns it through settlement or durable recovery handoff | Closing stops the wait. Settle observed rewards without redispatching the SDK |

**2C · Capability substitution.** Test the two contracts separately. Exercise `IAdProvider` with delays, cancellation, duplicate and late callbacks. Without an optional readiness probe, retain the selected provider and report unknown. Never switch to a default or simulated provider. `ISaveSnapshotStore` is synchronous. Use an in-memory double to test read and write failures and recovery without blocking the main thread. Change only adapters, installers and configuration.

**Acceptance and limits.** One success, fault and recovery per row. Extract local helpers only after observing leaks or duplicate cleanup. Reuse presenters, sessions and leases without creating five containers. Preserve existing callers. Revert abstractions that show no benefit independently.

**Implementation.** `AdsInstaller` keeps a preselected provider. Boot and display use the same instance. Rewarded and interstitial slots stay occupied until host completion. The shop labels a legacy service with no probe as unknown. Monetization rechecks the sales switch before dispatch. `BootPipeline` ignores progress from finished attempts and rechecks cancellation after the Ready event. `ShutdownCoordinator` releases the failed attempt before resuming waiters. The generated profiles log registered orders in `HCGF_BOOT`. See the operation table in [Testing](TESTING.md).

### Phase 3 · Narrow persistence and commerce dependencies one at a time

Deliver the following PRs in order. Keep `ISaveService`, existing constructors and serialized identities. Start with internal adapters or optional interfaces. Use explicit factories for unambiguous VContainer construction. Run identical behavioral tests on old and new implementations.

| PR | Code and implementation | Required proof |
|---|---|---|
| 3A Capacity | `PurchaseService` uses optional `ISaveCapacity.RemainingBytes` for default readiness and retains `IPurchaseStorageBudget` for products | Cover default, custom and unknown budgets plus actual storage exhaustion. Contact the store only after intent and reservation commit. A precheck cannot substitute for commit |
| 3B Rewarded ads | `MonetizationModule.cs` captures settlement through optional `IDeferredLocalCommit`. Legacy implementations run the same plan in `CommitCustom` | One impression, original owner and epoch, stable operation ID. Retry only settlement on storage rejection. Recover uncertain outcomes first. Duplicates, close and account switches cannot double-grant |
| 3C Accounts | Trace both installers from 1B through `AccountSessionCoordinator`, `AccountMigrationCoordinator`, `ActiveAccountBinding` and `AccountBindingBootStep`. Adapt target validation, migration staging, commit, rebind and recovery inside Save. Migrate login and boot restoration before guest import | Preserve source data on invalid targets. Reconcile lost switch or migration receipts under the original owner. Retain both CAS versions. Audit friend access in `SaveBatch.cs` separately and narrow only after the last caller moves |
| 3D Policy | Reuse `MonetizationSettings.interstitialGate`. Trace platform `TryShowInterstitialAsync`, direct display and kit paths. Record ad removal, remote switch, cooldown, readiness and denial reasons. Implement one testable post-level policy in Game first | Test tutorial protection, ad removal, recent rewarded ad, clock rollback and missing remote config. Allow at most one dispatch per eligible request and zero when denied. Preserve existing direct-call semantics |

**3C substitution criteria.** Preserve `ISaveService` and existing constructors. Isolate implementation with internal adapters and explicit factories first. Expose a separate account-transition capability as required by substitution tests. Replace the temporary concrete requirement from 1B at the same time. The default and a fully capable custom implementation must pass, the latter without registering `SaveService`. Reject interface-only account composition early. Verify that both installers share one binding boot step after session initialization and before save load. Preserve `IPurchaseHistoryGuard` and pending transaction protections. The `SaveBatch` constructor is internal. The substitution fixture can delegate batch handling through composition. Test with a non-friend consumer and keep batch internals private.

**3A through 3C implementation.** `OnlineTests.cs` runs default and custom `IAccountSaveService` providers in a trimmed non-friend assembly through lost responses, restart and A → B → A. Existing friend access in `SaveBatch.cs` remains necessary. Cloud sync still calls internal `OwnedSaveWriter` and purchases also append protected records. Account switching and guest import use no batch internals. See [testing](TESTING.md) for loopback checks.

**3D implementation.** The sample’s `GameFeatureInstaller` binds `ResultRewardService.AllowsInterstitial` to the existing gate. The result window ignores repeated taps while waiting. Remove that binding to restore the kit’s original policy without changing saves, providers or generated games. See [post-level interstitials](TESTING.md#post-level-interstitials) for all three paths and denial reasons.

**3E · Complete commercial decision.** Game maintainer collects read-only input at level completion and returns action, reason and policy version. Exclude forced ads covered by ad-removal entitlements. Apply per-action stops, then check eligibility, frequency and readiness. Game rules select skip, interstitial, opt-in reward entry or an offer. Recheck identity and stops before presentation. Test eligibility separately from SDK calls. Use existing opt-in ad and purchase flows after player confirmation. Never substitute another paid action on rejection. Try a second genre before extracting a kit. Preserve transaction services and historical receipts on policy rollback.

**3E implementation.** `IResultDecisions.ForResult` captures owner, epoch and outcome per opening. `ResultDecision` handles only rules. The window calls existing services after player actions. Idle mining uses the same pure source with produced ore and claim history, without the level UI. Entry points, promises and grants differ between genres, so the policy stays in Game. To roll back, revert the 3E presenter wiring, service registration and `captureAdGuard` binding together. Keep the 3D gate and transaction recovery. See [result decisions](TESTING.md#result-decisions).

**Failure boundaries.** `_observed` lives in memory. Committed history deduplicates across restarts. A process kill between SDK success and the first durable write can lose that observation. Inject failure before callback, after callback before persistence, after commit with lost response and on replay after restart. Cross-crash guarantees require a verifiable receipt or queryable server record. Without evidence keep the operation pending or report uncertainty. Never infer a grant.

**Acceptance and limits.** Compare `PurchaseReliabilityTests`, `AdsReliabilityTests`, `AccountSessionTests`, `AccountMigrationTests`, `CloudSaveTests`, `SnapshotJournalTests` and Samples `ResultRewardTests`. Drop connections after commit using the local reference backend. Keep legacy behavior, block simulated production sales and maintain `SyncEligible = false` for commercial mirrors. Preserve the save format. Avoid a universal transaction bus. Switch one adapter per change and restore the prior binding on regression while retaining pending operations.

### Phase 4 · Test gameplay and use cases independently

**4A, gameplay and runtime maintainers.** Capture original `OfflineRegenClock.Evaluate` outputs for full capacity, uninitialized anchors, clock rollback, an exact interval and multiple intervals. Use the base class library for integer clamping. Compare amount, anchor, countdown and change flag. Recompile the same source in the 0C project and preserve the original entry point.

Then extract the effects of eating on food, hunger and cooldown from `Forager.cs` in Samples. Call the same implementation from the game. Keep `Transform` sampling, movement and presentation in Unity. Fix input, clock, steps and any random seeds. Compare continuous execution with checkpoint resume in .NET. Assert no decrement without food and no repeat eating during cooldown. Require exact comparisons only where determinism is promised.

**4A implementation.** `ForagerNeeds.cs` holds the local state. Both the game and the standalone probe use `Tick` and `TryEat`. The probe checkpoints during cooldown after three 0.25 s steps and compares all fields through step 12. It excludes AI scheduling, movement and physics.

**4B, game maintainer.** Keep `ClaimAdAsync` in `Samples/Assets/Game/Features/Progression/Scripts/ResultRewardService.cs` as the example use case. Presenters request operations, handle outcomes and refresh. Commit the claim flag, coins and quest together. Replace only rules and data for a second game. Start with negative peer-import fixtures. Add semantic checks in `ContractCheck.cs` if warranted, excluding composition, generated code, tests and public contracts.

**4B implementation.** `ResultRewardService` and `ResultDecisions` share the claim ID. A superseded window ignores late completions. Idle mining and runner revival vary the operation ID, eligibility and draft while retaining the rewarded delivery service. Contract checks add `HCGF008`. See [four consumer checks](TESTING.md#feature-boundaries-and-reward-use-cases). Preserve operation IDs, saves and settlement on rollback.

**4C, game maintainer.** Put the score consumer in a separate feature. Keep the kit limited to run score. Exercise persistence with an optional game-owned progress model. Remove UI, disable the feature, physically trim and restore the same version in an isolated copy. Verify other features work and the old key remains readable. Share A04 boot and reload helpers. Promote only demonstrated reuse into kits. Remove added references on rollback and retain save records and assembly names.

**4C implementation.** Run `python3 Tools/verification/verify_creation.py --case score` from the clean host. Merge and idle independently consume `RunScore`. The game's `Score` feature owns the window and optional `score.best` progress. The rehearsal reuses the startup test, transfers one test store between processes and compares files, GUIDs, wiring and history after offline reinstallation. See [the six expected states](TESTING.md#disabling-and-reinstalling-scoring). The kit is published only in temporary copies. Manage Modules remains additive.

**Acceptance and limits.** Test success, rejection, replay, exit and reentry in merge, idle, runner and Samples combat. Test closure on paths with windows. Use PlayMode for Unity physics and visuals. Keep one complete Samples project. Add lightweight fixtures for other genres under the A04 triggers. Split asmdefs only for measured compilation costs or boundary violations. Skip `HCGF.Kernel` when standalone tests already work.

### Phase 5 · Let measurements guide configuration, diagnostics and performance

**5A, live configuration.** The default provider in `Runtime/Config/RemoteConfig.cs` keeps overrides in memory. Start in Game with type, range and version checks for one ad policy. Read defaults from the project's chosen JSON or Excel source, or code for `none`. Apply defaults, platform values and valid remote overrides in order. Capture an immutable snapshot per run. Fall back to the last valid or default value on invalid or expired input. Apply emergency shutdown and new-sales restrictions immediately while continuing order recovery. Test offline boot, updates during play, next-run activation and rollback. Wait for a second use case before sharing a resolver. Defer an experimentation platform.

**5A implementation.** Samples resolves the rewarded result multiplier in `BeginAttempt` using `ResultAdPolicy`. A successful settlement associates that in-memory value with the outcome for display, eligibility and credit. Clear `result_ad_multiplier` to restore local rules next run. Emergency controls and order recovery keep their existing paths. See [configuration checks](TESTING.md#run-start-ad-policy).

**5B, diagnostics and performance.** Reuse `BootPipeline`, `GMDebugOverlay`, `SaveServiceSnapshotTests` and `Tools/verification/common/reports.py`. Add switchable development timings for first interaction, batch preparation, snapshot copying, encoding, writes, recovery and notification. Use run-local correlation IDs. Exclude raw accounts, credentials, receipts and save bodies. Blind-test a dropped response and time how long it takes to identify module, stage and recovery state. Measure steady-state costs again with collection disabled.

**5B implementation.** See [Testing](TESTING.md). Skip one JSON round trip only for flat serializable DTOs containing only integers, enums, booleans or strings using the default JsonUtility codec without save projections or serialization callbacks. Custom serializers, inherited hooks, floating point fields and nested data retain the original path. Resolve storage capacity and reservations before writing so installation never queries an adapter after confirmation. The persistent format stays unchanged. Revert only this optimization if repeat measurements show no stable benefit.

Historical local file `IsolatedProjects/VerificationLogs/sample-1797929156195011000/EditMode.xml` reports 100 observations per group. File P95 was 7.760 / 25.054 ms for 64 / 256 KiB. Memory P95 was 24.124 ms at 256 KiB. Allocation data was unavailable. Use this only to select investigation points. Rerun the control. Compare shared costs before reducing repeated snapshot reads. Preserve defensive copies, A/B generations, unknown records, integrity checks and atomicity. Keep confirmation inside the measured commit interval.

**5C, config and save maintainers. Implemented in Samples.** Progression advances from v5 to v6. Capture stays in memory until settlement publishes the committed terms. Reproduce lost prices and unsafe legacy replay on the original implementation before migrating. See [reproduction steps](TESTING.md#5c-settlement-and-recovery).

1. Capture multiplier, version and source by owner, epoch and `outcomeId` at run start. Record fallback reasons. At settlement, `CompleteLevel` in `ProgressionFeature.cs` commits the outcome, base grant, version, multiplier and final extra coins `checked(baseCoins * (multiplier - 1L))` in the same `SaveBatch` as `PrepareLevelResult`. Check display total overflow too. Never infer a rate for external outcomes lacking a valid snapshot. For invalid amounts or overflow preserve valid base settlement, disable the bonus and record why.
2. After commit, UI and domain service read the same terms by original ID. Replays preserve terms and conflicting payloads still fail. Grant extra coins via 3B only after ad success. Capture amount and ownership at dispatch so a newer outcome cannot change them. Emergency stops block only new dispatch. Recover dispatched operations under their original IDs. The model retains only the latest outcome. To promise crash recovery, ensure dispatched terms and fulfillment evidence can be retrieved by original operation ID from durable records or an authoritative service before a new outcome replaces it. Report memory-only channels under the phase 3 failure limits.
3. Rehearse migration with v5 and older `ProgressionSaveDto` fixtures before advancing the schema. Distinguish missing values from valid zero. Deduplicate claimed results first. For unclaimed results prefer a trustworthy stored extra amount, then checked computation from historical base and rate, then a recoverable original policy version. Never infer 3× or the latest config from missing fields. The base amount and claim flags in v5 alone establish neither the rate nor absence of dispatch.
4. With unknown terms and proof of no prior dispatch, present a new offer. Require player consent and durable binding before dispatch. For dispatched, observed or uncertain operations reconcile against the original receipt or authoritative record. Keep unresolved cases pending without replay, repricing or speculative grants. On rollback disable new overrides and retain readers and fulfillment for outstanding commitments.

**Acceptance and limits.** Check next-frame impact, memory, commit latency and tracing cost under section 5. Optimize one measured bottleneck at a time. Revert changes without repeatable gains and keep the benchmark. Only split localization bindings if actual delivery budgets benefit. Audit preset configuration references, prefab GUIDs, public types and no-config combinations together.

### Phase 6 · Validate developer experience and upgrades

**Engineering tasks implemented.** Reproduce the source ZIP exercises in [Testing](TESTING.md). Isolated tests replay manual wiring without adding a game generation command. The historical control uses a 2.3 game and guest save from `aaecb25`. The read-only report rejects a missing generator baseline. Human trials, cross-generator writes and downgrade compatibility remain separate gates.

**6C · Tiered entry points.** API maintainer adds caller examples for all five outcomes of `IResultRewardService`. Exercise L2 from a local claim use case in a generated game without Samples and install a test L3 storage provider. Compile examples as independent consumers and preserve the first three C# blocks in the cookbook. Check whether failure messages guide recovery. Revert tooling that adds steps or silently rewrites files. Keep manual instructions and tests.

**6A, tooling maintainer.** Start from a fresh source ZIP and the score screen in the [cookbook](FEATURE_COOKBOOK.md). Add a durable claim button following 6C. Document model registration, stable claim ID, atomic grant, commit handling and restart checks in the bundle. Omit a registration deliberately and recover using diagnostics and bundled instructions. Improve errors and examples first. Add previewable generation only if two tasks repeat wiring and measured benefits justify it. Game teams own output files. Report conflicts on reruns. Keep Samples business logic out of the starter. Retest cancellation, retries, incremental installs after customization and no-config games.

**6B, release maintainer.** `Tools/upgrade_game.py` requires the current generator and creates an upgraded offline ad game copy. Use Manage Modules for ordinary additions. For cross-generator upgrades, start with a read-only three-way comparison of old templates, user edits and new templates. Produce a separate copy only for supported version pairs. Retain the original. Stop automated merging on business, settings or GUID conflicts or missing baselines. Keep rejecting versions without fixtures.

**Acceptance and limits.** Separate same-version module additions from cross-version migration. Compare three branches with matching guest project options, direct creation of the end state, incremental installation via `manage_modules.py` and an `upgrade_game.py --cloud` copy. Compare modules, effective registrations and boot behavior. A fresh game controls for structure only and receives no player data. For the other two paths separately compare source business files, tables, `gameId`, salt, GUIDs, historical saves and pending orders. Report sensitive values only as equality checks.

**6B baseline failure.** With `aaecb25` and these docs in a disposable host, initialize in place with `--config none --module ads` and create a separate copy via `upgrade_game.py` with `--cloud --output`. The source retains documentation. The copy retains the README but omits `Docs/`, `AGENTS.md` and `.agents/skills/`, breaking relative links. Comparing module and installer output alone misses this failure.

**Same-version regression controls.** Explicitly stage the three inputs in the disposable project for `Tools/tests/test_profile_workflow.py`. They are absent from `SHARED`. Limit changes to `roots`, preflight and copying in `upgrade_game.py`. Preserve both README languages, `Docs/`, `AGENTS.md` and `.agents/skills/` verbatim when present in the source. Check every path component and reject symlinks and copies outside the root. Keep platform sync unchanged and avoid copying all of `.agents/`.

Compare repository-relative links in READMEs, Docs, AGENTS and project skills at preview using the planned file set and again before delivery. Report pre-existing broken links. Block delivery before `publish` on newly broken links and identify source and missing target. Cover stock docs, custom docs, a custom README with no links to intentionally removed framework docs, existing breaks and new breaks. Leave deleted docs absent and the source project intact.

**Version boundary.** Current tooling renders both templates with one generator and cannot supply the old version baseline. `TargetPlatforms/` and `.hcgf/` are outside the copy list. Inventory omitted paths in preview and recover pending operations first. Retain original copies and local SDKs. Test resync and SDK restoration only in isolated targets. Block downgrade until old clients can read new saves. Reconcile before a forward fix. Never undo fulfillment by restoring a save.

## 3. Limit complexity

| Proposed complexity | First attempt | When to proceed |
|---|---|---|
| New public interface or base assembly | Internal helper, existing service or explicit adapter | Second independent implementation, real replacement need or measured stripping benefit. Compile old consumers |
| Runtime scheduler | Precedence tests and current Order | Reproducible ordering conflict and working legacy compositions after migration |
| Generic reward API or policy engine | One game use case and simple conditions | Two genres reuse the rules without moving products, prices or levels into the framework |
| New wizard or automatic repair | Actionable diagnostic and preview | Controlled tasks show repeatable time or error reductions without silent rewrites |
| Remove a compatibility path | Measure both paths and publish migration instructions | All supported versions covered, deprecation completed and migration independently reviewed |

Classify changes per [rules](ARCHITECTURE_RULES.md) section 4. State the failure, minimal change, rejected alternatives, verification and rollback. Compare public symbol counts, assembly dependency edges, required beginner concepts, mandatory options, manually edited game files, wiring steps and general files changed per added module for the same task. Explain additions and evaluate trends with elapsed time and errors. Avoid aggregate scores and universal caps. Retain explicit zero-edit requirements in section 1. Stop if the only gain is tidier folders or more interfaces. Dynamic modules, wholesale ECS, global service locators and full event sourcing remain out of scope.

## 4. Verification sequence and commands

These commands are for implementation PRs. Add the new probes and fault cases in their designated PRs. Run from a clean host. Use isolated scripts or closed, dedicated SDK workspaces for Unity. Never run Unity batch mode directly on the host or checked-in Samples. Prepare dependencies and separate SDKs per [Testing](TESTING.md) and [Platform release](PLATFORM_SDK_AND_RELEASE.md).

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check --bindings
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js

python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_creation.py --case host --case standard --case no-config --case full
python3 Tools/verification/verify_creation.py --case ads-only --case hybrid --case authors --case score
python3 Tools/verification/verify_creation.py --case modules --case remote-only --case workflow
python3 Tools/verification/verify_creation.py --case xlsx --case config-menu
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_combinations.py
python3 Tools/verification/verify_architecture.py --combinations "${COMBINATIONS:?Set the full matrix evidence path}" --sample "${SAMPLE:?Set the desktop sample evidence path}"
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --release-zip "${SOURCE_ZIP:?Set the trusted source ZIP path}"
python3 Tools/verification/verify_four_platforms.py --release-zip "${SOURCE_ZIP:?Set the trusted source ZIP path}"
```

**Contract recheck.** The default desktop `verify_sample.py` already runs contracts and cleans up the temporary project. To rerun separately, use `python3 Tools/verification/verify_sample.py --keep-project` instead. Only after success set `COMPILED_PROJECT` to the directory printed after `Retained workspace:` with `/Samples` appended. Confirm it is this candidate’s isolated copy with `Library/Bee/artifacts/*/HCGF.Tests.rsp` present. Cookbook compilation also needs `Game.Tests.rsp` or compiled `Game.Features`. Resolve missing compilation inputs first. Trimmed combination projects cannot stand in for a full project.

```sh
python3 Tools/verification/verify_contracts.py --project "${COMPILED_PROJECT:?Set the retained Samples project path}"
```

The frozen baseline is filtered by compiled assemblies. Compare the expected set with the compilation entries in `request.json`. Keep the original baseline and fixed consumers. Check both mini-game SDKs separately. Use a trusted source archive for `SOURCE_ZIP` and record SHA-256. Check the candidate before release and independently download and retest after release.

| When | Minimum evidence |
|---|---|
| Every change | Existing source CI, failing control and passing fix. For templates or composition use `verify_creation.py --case` for `host`, `standard`, `no-config`, `full` and `modules`. For config add `xlsx`, `config-menu` and exported binding checks |
| Framework, kits or composition | Contracts, consumers, affected physical combinations, creation and Samples. Check shutdown and scene cancellation in phase 2. Use `verify_combinations.py --case` for `iaa`, `iap`, `online` and `hybrid` in phase 3 plus loopback protocol tests. Phase 4 uses `merge`, `hybrid` (idle), `iaa` (runner) and `simulation` plus Samples and standalone logic. `--list` only lists combinations |
| Phase exit | All 12 physical combinations and relevant creation matrix. Report pass, fail, skipped, unrun, warnings and evidence paths against control. Partial results cannot close the entire phase |
| Release candidate | Run manual `.github/workflows/unity-candidate.yml` plus four-target sync and actual ZIP verification. Inspect closed target settings. Verify Android and iOS builds, fresh WeChat and Douyin exports, IDE startup, device restart recovery and low memory. Report store sandbox and channel acceptance separately |

Source CI cannot establish Unity behavior. Four-target sync cannot prove release readiness. Check constructor preservation under high IL2CPP stripping, first interaction and save restoration after restart. Limit conclusions to verified devices, SDKs and channels.

## 5. Decide whether improvement holds

1. **Behavior.** Retain a failing control for each input, such as disconnecting a memory responder, dispatching twice or supplying a stale owner. Repair the test first if it misses the fault. Compare visible results, durable data, side-effect counts and recovered state. A safety or compatibility regression blocks merge.
2. **Performance.** Fix the lowest supported device per platform, OS, build mode, frame target, temperature range, network and cache state. Separate warm and cold starts. Alternate baseline and candidate for at least five paired rounds, each with 100 commits per matching size and backend, at least 1,000 steady gameplay frames and 100 window cycles. Measure cold starts separately at least ten times and report median and range. Record time to interaction, main-thread frame time, GC allocation, peak and retained memory, initial download bytes and commit P50/P95/P99. Treat unavailable allocations as unknown.
3. **Decision.** Pair within each device, build mode and load. Estimate noise using the median of absolute differences divided by the first value within each same-build pair. Stabilize the environment above 5%. For lower-is-better metrics such as latency, allocations or bytes, compute `(baseline - candidate) / baseline` per pair and take the median. Preselect one primary metric per optimization. Aim for ≥ 10% improvement with at least 80% of pairs agreeing. Pause and retest on secondary regressions above 5% or budget violations. At zero baseline use absolute differences. Target 0 B/frame in steady framework hot paths. Missing allocations cannot establish a pass.
4. **Developer experience.** A07 requires three consumer builds, end-to-end tasks and self-service recovery. For a separate study, recruit at least six developers with only basic Unity experience and balance version and equivalent task order. Separate active time and waits per the [acceptance matrix](ARCHITECTURE_ACCEPTANCE.md). Track help, failures and manual edits. Beginner usability remains unverified without human trials.
5. **Closeout.** Keep separate reports per run in `IsolatedProjects/VerificationLogs/`. Include both SHAs, archive digest, environment, inputs, raw results, differences, limitations and rollback record. Never combine passing subsets across commits. Report a multiplier only for reproducible comparisons on the same task and metric with a nonzero baseline.

### Acceptance record per PR

| Item | Baseline | Candidate | Difference and evidence |
|---|---|---|---|
| Task, version and environment | Pending | Pending | Source, build and device identifiers |
| Success, fault and recovery | Pending | Pending | Passed / failed / skipped / unrun |
| Change categories and complexity | Pending | Pending | Section 3 deltas and reasons, file lists and timings |
| Frames, memory, saves and size | Pending | Pending | Raw samples and variability |
| Compatibility and rollback rehearsal | Pending | Pending | Old consumers, saves and pending transactions |
| Conclusions | — | Pending review | Separate engineering, beginner usability, platform delivery and commercial channels. Record missing evidence and whether to merge, narrow or revert |
