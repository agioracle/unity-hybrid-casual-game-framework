# HCGF 1.0 target architecture

[简体中文](ARCHITECTURE_TARGET.zh-CN.md) · [Current architecture](ARCHITECTURE.md) · **Target architecture** · [Implementation plan](ARCHITECTURE_ROADMAP.md) · [Design rules](ARCHITECTURE_RULES.md) · [Acceptance matrix](ARCHITECTURE_ACCEPTANCE.md)

**Design proposal · baseline `aaecb25`.** 1.0 is the architectural target. The current package is 0.2.0, generator 2.3 and frozen API baseline v1. Requirements describe acceptance conditions. Treat new modules, checks and consumers as pending until evidenced. Initialized games may omit host files discussed here.

An offline merge game should need only board rules, persistence and presentation. Adding ads, an ad-removal product and cloud saves must preserve the board, historical progress and published APIs. Use this progression to test the responsibilities of each layer.

## 1. Dependencies from a developer’s perspective

Arrows show source dependencies between logical boundaries. At runtime interfaces connect callers to implementations selected by the composition root. Each box can be a set of types inside an existing assembly. Existing `Game.Features` and `HCGF.Core` each cover multiple responsibilities. An assembly graph misses violations within an assembly. Check actual symbol declarations, callers and dependency direction as well.

```mermaid
flowchart TB
  Root["Game.Bootstrap"] --> Feature["Feature / Presenter"]
  Root --> Adapter["Unity / SDK / Backend adapters"]
  Root --> Runtime["Framework runtime"]
  Feature --> UseCase["Game use case"]
  UseCase --> Rules["Gameplay rules"]
  UseCase --> Kits["Optional kits"]
  UseCase --> Ports["Capability contracts"]
  Kits --> Ports
  Adapter --> Ports
  Runtime --> Ports
  Rules --> Pure["Pure types and algorithms"]
  Ports --> Pure
```

| Current code | Target boundary and change |
|---|---|
| `Runtime/Core` references UniTask and VContainer and allows engine references | D01 Kernel. Classify every public type by responsibility and dependencies. `OperationResult.cs` and `OfflineRegenClock.cs` compile with the .NET base libraries. Scheduling, state machines, event dispatch and pools stay in runtime. Keep the commerce contract `IPurchaseService` in its original assembly and namespace |
| `game_modules.json`, `game_plan.py`, `ModuleCatalog` | D02 Modules. Creation selects content, asmdefs specify compile dependencies, installers register implementations and the catalog records declarations. Compare all four with actual resolution as described below |
| `CapabilityReadiness`, `IAdsReadiness`, `IPurchaseReadiness` | D03 Capabilities. Readiness answers whether an operation can start now. Only its outcome establishes completion |
| `Game.Features` and `Game.Core` | D04 Features. A feature owns its rules, use cases, UI and tests. Share contracts or post-commit observations across features |
| `UtilityReasoner<T>`, `RewindTimeline<TFrame>`, sample `Forager` and `ForagerNeeds` | D05 Gameplay. Pure rules consume inputs and time and return state and results. Engine adapters sample and present. Exclude commercial ledgers from rewind frames |
| `BootPipeline`, `ShutdownCoordinator`, `Presenter` | D06 Lifetimes. Root, session, run, window and operation have distinct owners. Users return resources and domain services finish transactions |
| `SaveService`, `SaveBatch`, `SnapshotJournal` | D07 Transactions. Game use cases define atomic boundaries. Save owns local commit and recovery. Remote coordinators reconcile |
| `Platform/DefaultPlatformServices.cs`, `MonetizationModule.cs`, `PurchaseService.cs` | D08 Commerce. Separate opportunity, eligibility, policy, dispatch, fulfillment and recovery. Game defines products, placements, prices and rewards |
| `RemoteConfig.cs`, `GameConfigBootStep` | D09 Configuration. Separate authoring source, runtime overrides, per-run snapshot and immediate stops. Install only selected services |
| `GMDebugOverlay`, `common/reports.py` | D10 Diagnostics. Correlate operation stages in development. Disabling observation preserves outcomes |
| `GameContracts.cs`, `ResultRewardService.cs`, `SelectionInstaller.cs.in` | D11 Developer API. Beginners call use cases, game developers compose capabilities, integrators supply adapters. See section 4 |
| `api-baseline.json`, `FixedConsumer.cs`, `upgrade_game.py` | D12 Compatibility. Rehearse upgrades with old consumers, saves and customized games. Track API, behavior, serialization, saves, modules and tooling separately |

## 2. From module author to running game

**Who selects what.** Authors supply source, metadata and fixtures. Maintainers review and ship modules. Game teams select from distributed options. Current `Manage Modules` relies on `Tools/creation/offline/` and managed hashes. It supports additions only. Dropping a folder into an existing game does not install it.

| Stage | Authoritative input | Output and failure handling |
|---|---|---|
| Distribution | Stable ID, group, assemblies, installer and dependencies in `Tools/creation/game_modules.json` plus kit folder, asmdef, GUIDs and tests | Start with explicitly registered source kits. Reject duplicate IDs, assembly names and GUID collisions before distribution |
| Selection and preview | Project request, source format, platform and dependency graph | Display explicit choices, implied dependencies, files and conflicts. Missing or cyclic hard dependencies prevent writes. Missing optional dependencies must not trigger installation |
| Generation and addition | `project_plan`, `module_scripts` and reviewed inputs | Emit static calls and references. Reject stale preview tokens after input changes. Preserve customized conflicts and preview again after recovery |
| Runtime | `RegisterModule`, final registrations and boot steps | Check hard dependencies before build. Resolve actual providers and boot in a fixture after build. Account transitions need additional save capabilities beyond `ISaveService`. Check readiness separately |
| Disable and upgrade | Module state, versions, save policy and pending work | Stop new operations while preserving recovery and historical reads. Test physical removal on copies first and retain unknown records. A universal uninstall button is unnecessary for 1.0 |

**Minimal extension.** The test-only `score` kit provides resettable run scoring independently of the game-owned Score screen in the cookbook. Test this candidate catalog row only in a separate development copy. The isolated fixture supplies a matching asmdef, parameterless installer, declarations, tests and metadata.

```json
{
  "id": "score",
  "title": "Run score",
  "group": "Game features",
  "description": "Track the current run score without persistence or network access.",
  "assemblies": ["HCGF.Template.Score"],
  "installer": "HCGF.Template.Score.ScoreInstaller"
}
```

The resolver includes `core` automatically through `Required`. Create Game and Manage Modules use `description` for tooltips. For the first version, tie support to the reviewed source archive, generator version and tested platform list. Only add version ranges and target fields to the same catalog when independent releases require them. Update CLI, Editor and old profile readers together. Ignored unknown fields cannot establish support. Custom modules must avoid new ID-specific branches in `generator.py`.

**Current limits.** `resolve_modules` checks dependencies and conflicts, without enforcing independent version ranges or platform support for new modules. Initially constrain distribution with a reviewed support table and build tests. Before promising platform restrictions for a partially supported kit, ensure creation, incremental installation and adding target platforms all reject unsupported combinations before writes. `service_checks` in `generator.py` covers listed capabilities only. Require independent registration and behavior tests for new modules. An emitted installer call alone proves neither.

## 3. Follow one settlement through the layers

**Run start and legacy data.** In Samples, `GameplayState.EnterAsync` obtains a transient ID from `BeginAttempt`. The next run preserves the preceding settlement. Stock v5 has a base grant and claim flags. The placement name `result_x3` cannot establish a rate. Show only the claim status when historical terms are missing. Leave uncertain unclaimed results pending. A fresh external result can present a new offer for consent.

**Implemented (5C).** Capture the rule by owner, epoch and outcome ID at run start. Commit policy version, multiplier and computed extra coins with the outcome and base grant. Display, dispatch and recovery honor the same terms without repricing on replay. Keep `result:` plus the outcome ID as the operation ID. Rate changes apply next run. Emergency stops block new dispatch immediately. Follow 5C in the [roadmap](ARCHITECTURE_ROADMAP.md) for missing historical data.

1. **Opportunity and eligibility.** Read the outcome, owner, tutorial state and claim history. The player opts into a rewarded ad. If disabled, unavailable or unready, keep the base reward without substituting a paid action.
2. **Decision.** Game applies current hard restrictions and run rules to select one action or skip with a reason. Honor ad-removal promises for forced ads. Distinguish opt-in rewards from interstitials. Showing an offer never places an order.
3. **Dispatch.** The service checks owner, epoch, duplicates and busy state before calling the provider once. Allow cancellation before dispatch. Closing the view afterward only ends the wait. Marshal callbacks to the main thread and recheck ownership.
4. **Commit.** For a valid reward, commit deduplication history, extra coins and quest progress together. Update the visible claim flag only if the outcome still matches. A newer result must neither erase an earned reward nor be marked claimed by the older operation. Notify presentation only after commit.
5. **Recovery.** After a definite storage rejection, retry settlement only for the original owner and epoch while the claim remains eligible. A business denial cannot trigger an automatic retry. Resolve uncertain writes using the original commit without redispatching the ad. An SDK result lost before durable recording requires external proof for confirmation across restarts. Diagnostics and analytics failures cannot change settlement.

Purchases follow a separate path. Persist intent and capacity reservation before contacting the store. Verify for the original owner, fulfill authoritatively, persist proof and then acknowledge. A sales stop blocks new purchases and retains historical catalog, rejection records, refunds and recovery. A lost response can require another acknowledgment of the same order. Deduplicate grants independently. Local fulfillment in development templates is for testing only.

| Evolution | Capabilities added | Behavior to preserve |
|---|---|---|
| Offline → IAA | `ads` and game placement policy | Native guests can play offline and finish a level without ads |
| IAA → hybrid | `iap` requires `account`. Select `entitlements` separately for permanent products | Platform-local login, explicit guest migration conflict handling and verified ad removal across restarts |
| IAP only | `iap` and required entitlements | No automatic advertising, progress sync or remote configuration |
| Hybrid → cloud and live operations | Optional `cloud` and independent `remote` | Keep App, WeChat and Douyin separate. Exclude commercial mirrors from ordinary progress sync. Experiments are optional |

## 4. Three developer entry points

| Level | Existing entry | Developer responsibility |
|---|---|---|
| L1 Game use case | Sample `IResultRewardService.ClaimAdAsync(outcomeId, ct)` | Pass a business ID and render the outcome or pending recovery without knowing storage or advertising internals |
| L2 Capability composition | `IMonetizationService.ShowRewardedAsync`, `ISaveService.BeginBatch` and `Commit` | Choose rewards, validate eligibility and define a single commit. The ad callback prepares the batch without nesting a second commit |
| L3 Implementation and composition | `IAdProvider`, `ISaveSnapshotStore`, `IBootStep`, `IInstaller` | Honor callbacks, recovery, disposal and stripping contracts. Replace implementations at the root and keep vendor types out of business signatures |

L1 belongs to each game. Follow the [cookbook](FEATURE_COOKBOOK.md) to add session scoring, use L2 to commit a claim and balance together, and inject a lost write acknowledgement through an L3 storage double. The latter two run independently of Samples in JSON and no-config games.

## 5. Completion

Each D01–D12 target needs the mandatory [design rules](ARCHITECTURE_RULES.md) and evidence in the [acceptance matrix](ARCHITECTURE_ACCEPTANCE.md). Existing assemblies, numeric ordering and lightweight tooling may remain. Independent pure execution, provider changes without gameplay edits and safe asset migration remain mandatory. Start with merge, idle, runner and existing Samples combat. Add other genres when claimed or affected. Report engineering, beginner usability, platform delivery and commercial channels separately.
