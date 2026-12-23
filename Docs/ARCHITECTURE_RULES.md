# HCGF 1.0 architecture rules and constraints

[简体中文](ARCHITECTURE_RULES.zh-CN.md) · [Current architecture](ARCHITECTURE.md) · [Target architecture](ARCHITECTURE_TARGET.md) · [Implementation plan](ARCHITECTURE_ROADMAP.md) · **Design rules** · [Acceptance matrix](ARCHITECTURE_ACCEPTANCE.md)

Use this document for design reviews, code reviews and migrations against `aaecb25`. See [AGENTS.md](../AGENTS.md) for current project constraints. “New” identifies checks beyond the baseline. See the [plan](ARCHITECTURE_ROADMAP.md) for implementation status. Documentation alone activates no compiler rules.

- **Must** identifies a required 1.0 outcome. Alternative implementations need equivalent evidence.
- **Should** applies only when a concrete cost or reuse need arises. Record why a recommendation is declined.
- **Optional** remains a game choice. Unselected capabilities cannot require extra login, networking or SDK initialization.

## 1. Dependencies and responsibility

| ID | Must | Reject example | Check |
|---|---|---|---|
| D01 Kernel | Inventory public Core types by responsibility and purity. Compile listed sources against the base class library alone. Remove at least one existing engine dependency and prove equivalence | Claiming success from already pure files, hiding dependencies with engine stubs or breaking assembly identity | New standalone build and forbidden references, existing frozen contracts |
| D02 Modules | Check selection, compilation, registration, initialization and runtime permission separately. Replace providers explicitly | Adding a generator special case per kit or relying on registration order alone to choose a production provider | `test_module_projects.py`, `ModuleCompositionTests` and new composition comparison |
| D03 Capabilities | Document section 2 for each public operation. Callers depend only on required capabilities | Presenter resolves a container, or registration grants purchase permission | Container inspection, failure doubles and historical consumers |
| D04 Features | Keep private rules and models local. Shared contracts belong in `Game.Core`, shared widgets in `Assets/Game/Shared/` | Shop reads private Result state or Game.Core references Game.Features | New same-assembly peer violation and assembly graph checks |
| D05 Gameplay | Supply inputs, clock, randomness and step for replayable rules. Unity adapters own scene objects | Rules read global time or undo reverses paid ownership | Independent replay of an extracted gameplay rule and PlayMode presentation tests |
| D06 Lifetimes | Assign one cleanup owner per lease, subscription, timer and operation. Separate stopping a wait from stopping work | A closed window updates a new view, or Save is disposed before transactions drain | `SessionAndShutdownTests`, `YooSceneLifecycleTests` and new window cycle counters |
| D07 Transactions | Commit linked changes together. Recover under original owner, epoch and stable ID. Notify only after commit | Awaiting a network call while preparing a batch or granting mandatory rewards in listeners | `SaveBatchTests`, `SnapshotJournalTests` and reference protocol faults |
| D08 Commerce | Check eligibility and dispatch at most once. Separate sales stops from recovery. Inspect selected production adapters | Showing fulfillment on SDK success, granting without proof or writing to a new owner after a switch | `PurchaseReliabilityTests`, `AdsReliabilityTests` and separate channel validation |
| D09 Config | One source, explicit precedence, versions and fallback. Retain decision provenance | Dual Excel and JSON authoring or recalculating a promised reward with a new multiplier | `ConfigBoundaryTests`, export bindings and `Policy_IssuedRunFreezesUntilNextAttempt` |
| D10 Observability | Switchable, bounded and redacted collection. Report unavailable metrics and drops | Logging tokens or save bodies, or collector failures preventing completion | New on/off comparison, sensitive sentinels and full-buffer tests |
| D11 Developer API | Compile each L1, L2 and L3 consumer independently with failure examples and explicit handling of all results. Complete the task and recover using the source ZIP and bundled instructions | Requiring SDK calls to claim, hiding pending recovery or inferring beginner times from automation | Fixed consumers, cookbook compilation, tier tests and A07 engineering rehearsal. Report human trials separately |
| D12 Compatibility | Preserve stable IDs, signatures, defaults, serialized identities and historical recovery | Resetting the frozen baseline, overwriting custom code or dropping recovery for former products | `verify_contracts.py`, game upgrade and old-save reload |

For D11 and D12 run `--case onboarding` and `--case upgrade` as described in [Testing](TESTING.md). A fresh game controls for composition only. Verify recovery independently after an additive install and a copy upgrade. Reject migration when the historical generator baseline is unavailable.

## 2. Contract for each capability

Use the rewarded result claim below as a model. Document new operations in their module README and tests. Describe differences without introducing a common base class.

| Dimension | Example constraint |
|---|---|
| Availability and provider | `ads` installed and an adapter available for this platform. Use `IAdProvider` and confine vendor types to adapters |
| Readiness and rejection | Query the selected service for the specific operation. A missing probe means unknown. Preserve the binding and recheck on execution. A sales stop blocks new purchases and keeps recovery available |
| Ownership | Game owns outcome ID, rewards and visible projection. The kit owns deduplication history and Save owns snapshots |
| Lifetime and cancellation | Cancel before dispatch. After dispatch the service handles terminal results. The old window token controls only that view |
| Failure and recovery | No partial writes on business rejection. Keep the receipt or original operation ID and block redispatch while pending. Record missing evidence |
| Diagnostics | Record temporary correlation ID, stage, policy version, duration, outcome and controlled reason code. Sanitize SDK errors |
| Compatibility | Never add mandatory members to a released SPI. Use a verified fallback for missing optional capabilities. Block dispatch without required ones |

Preserve all five `OperationStatus` meanings. `Completed` permits displaying committed state and replay cannot grant again. `Rejected` indicates denial. `Unavailable` means the operation cannot currently run. `Cancelled` ends the wait without establishing external reversal. `PendingRecovery` requires reconciliation of the original operation. Never convert `SaveCommitStatus.Indeterminate` into success or permission to retry blindly.

**Storage and retries.** `ISaveSnapshotStore.Read` returns `null` only for proven absence and throws on read failure. `Write` reports `Committed` only after the backend confirms persistence. Inject an actual write returning `Indeterminate` followed by a retry returning `NotCommitted`. That retry cannot disprove the earlier ambiguous write. Preserve the slot, bytes and commit ID as in `SnapshotJournal.WritePending`. Never rebuild the grant or retry under another owner.

**Idempotency scope.** Count purchase initiation, asset fulfillment and store acknowledgment separately. Never dispatch before intent commit. Fulfill a verified transaction once. A lost acknowledgment permits confirming the same transaction again without another charge or grant. Retain unresolved records for unknown products or uncertain ownership.

## 3. Module, feature and data boundaries

1. **Module authors** register modules in the clean host. Preserve `.meta` and GUIDs and update only intentionally changed managed entries in `host-seed.json`. Use `requires` for hard dependencies and the resolver’s `conflicts` for exclusions. Resolve optional services at composition. Libraries may have no runtime service. For shared assemblies test file trimming separately from registration. Compare selections, descriptions, previews and rejection reasons across the CLI, Create Game and Manage Modules. Inactive metadata cannot establish support.
2. **Composition roots** register one `IGameEntry` in `ConfigureGame`. Confine containers to composition and installers. Mark every resolved constructor directly with `[Preserve]` or `[Inject]`, including parameterless ones. Check `ProviderOf` and actual registrations for declared capabilities. The catalog only records declarations. Inspect actual registrations for undeclared supporting services. Demonstrate readiness behaviorally. Never invoke factories during read-only inspection. Verify external requirements of constructors, factories and boot steps at composition. Identify the account module and missing transition capability on failure. In a separate fixture prove that binding restoration and game writes use the same save instance even with concrete and interface registrations.
3. **Feature authors** start with a use case in `Features/<Name>/Scripts/` and extract only shared contracts. `Game.Core` may contain DTOs and struct events and must avoid concrete kits. Use passive views and typed presenters. Call routine actions directly. Reserve dedicated tools for undo, serialized presentation or interception.
4. **Runtime** uses the PlayerLoop for async work. Call `DeferStateChange` during state entry and exit. Release leases and return each rental once on scene transitions. Await `ShutdownAsync` before teardown. Critical persistence cannot depend on a final async callback. Keep the clean host Boot scene untouched.
5. **Save authors** register unique `SaveKey` values and round-trippable DTOs. Schema, reset and sync policy changes require explicit migration. Retain unknown modules, A/B generations and reset epochs. Stop new requests on disable while keeping pending ledgers readable. Preserve recovery for unsettled production orders.
6. **Live configuration** applies project defaults, platform overrides and valid remote values in order. Retain source, version and fallback reason. Do not add a table source to no-config games. When experiments exist, keep assignment stable within the platform and use control rules if offline assignment is unknown. Freeze per-run policy and apply emergency stops before the next dispatch. Client settings cannot authorize real transactions.

**Offers across restart.** Separate run-start capture, durable settlement and fulfillment after ad success. Commit the outcome and base grant together. Commit the extra grant with its deduplication record only after verification. Use a version or presence flag to distinguish missing fields from valid zero. With unknown terms, offer new terms for consent only if dispatch can be ruled out. Retain dispatched or uncertain operations for reconciliation without another ad or a grant based on current config. A pre-dispatch reservation only records a possible request. Never use it to infer success after a lost callback. Preserve the new reader and existing recovery path during rollback.

## 4. Review before expanding

| Should try first | Evidence justifying expansion | Optional design |
|---|---|---|
| Existing Core and algorithm assemblies | Engine linkage still blocks independent compilation or stripping gains are measured | Pure assembly with legacy entries retained |
| One precedence check | Two independent modules cannot be ordered reliably | Dependency graph for constrained steps only |
| Game use case and pure policy function | Two genres share semantics including rejection and recovery | Optional kit or typed policy composition |
| Better sample and diagnostic | Repeated errors across tasks and fewer steps without overwrites | Previewable generator |
| Bounded diagnostic records | Local evidence cannot reproduce a problem, with explicit data boundaries and cost budget | Game-selected telemetry adapter |

**Change classification.** Mark all applicable categories in the PR. Internal refactors need equivalence tests, fixes need failing controls and capabilities need independent consumers. Behavior changes specify old and new expectations and rollout scope. Data migrations require old saves, restart and rollback evidence. Breaking changes require a separate version and migration review. Frozen contracts remain in force.

Document owner, affected paths, reproduction, compensating test, exit condition and latest review version for exceptions. Allow only individually identified legacy debt. No assembly-wide exemptions. Exceptions cannot bypass frozen contracts, asset ownership, production adapter checks or release evidence. Revert changes without benefits before expanding scope.

## 5. Existing and proposed enforcement

[Current architecture](ARCHITECTURE.md) documents `HCGF001` through `HCGF008`. Preserve IDs and semantics. `verify_contracts.py` checks API/SPI, callers and compilation. `verify_dependencies.py` checks project dependencies. Separate suites establish composition and physical trimming. Introduce checks in order, first a failing negative fixture, then passing valid cases, old consumers and CI. Examine symbol ownership and actual references. File names or line counts alone cannot establish compliance. The frozen baseline is filtered by compiled assemblies. Compare the compilations in `request.json` with an expected inventory and prove that removing a required assembly fails acceptance. Examples and test assemblies cannot substitute for actual consumers.
