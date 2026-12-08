# HCGF Production Foundation Revision and Implementation Plan

Current implementation and evidence: [status](RELIABILITY_IMPLEMENTATION_STATUS.md), [S01–S70 index](RELIABILITY_ACCEPTANCE_MATRIX.md). Phase definitions and acceptance requirements below remain in force; local regression does not close real-channel/device gates.
English | [简体中文](RELIABILITY_REPAIR_PLAN.zh-CN.md)

Date: 2026-12-07. Revision: r5 (merged persistence steps, bounded abstractions/checks, and actual implementation dependencies). Review baseline: `8c4280b`. Status: **proposed design, not implemented**. This document does not imply completed Unity tests or platform acceptance.

## 1. Goals, scope, and constraints

Deliver a first stable production foundation: complete relevant hardening before release, keep subsequent compatible upgrades transparent to game code, support IAA-to-hybrid progression, and allow optional module composition. Retain all six reliability repairs (saves, rewards, IAP, assets, states, cloud), while designing API contracts, identity migration, and module boundaries first and implementing them throughout delivery. User/AI-agent misuse prevention is also a release condition enforced through APIs, runtime, builds, and tooling.

Retain the three tiers, UniTask, VContainer, YooAsset, R3, direct domain-service calls, and passive views. Preserve parameterized DI constructors. Game policy stays in Game, with no new dependencies between template kits.

Transparent upgrades mean existing game source, configuration assets, saves, and supported extension adapters continue to work under their declared contracts. New login/payment channels or products still need adapters/configuration, without rewriting existing gameplay calls. Complete necessary 0.2.x-to-stable changes together with migration guidance; do not preserve unsafe semantics through misleading compatibility wrappers.

Native IAA apps need no online login and use stable local guest identities; hybrid releases introduce account login and recoverable binding. WeChat/Douyin use platform identities with within-platform consistency; the three platforms remain independent. Session identity, save ownership, guest import, first cloud creation, login/payment/cloud extension contracts, and coordinator implementations are in scope. Game production deployment, credentials, and product configuration are integration-specific, but advertised adapters/platforms require real acceptance and cannot use this boundary to defer framework implementation.

Initial modularity covers build-time/startup composition and explicit capability pause/resume, not arbitrary runtime hot unloading. A general database, cross-platform identity federation, event sourcing, and distributed transaction engine are out of scope.

Use the smallest implementation satisfying the invariants below. Reuse small storage primitives and existing Installer/BootStep mechanisms; add durable states only for actual failure windows, without a general operation registry, module scheduler, or rule platform. A/B snapshots, SaveBatch, three commit outcomes, protected records, import watermarks, sync content IDs, and migration terminal states have distinct responsibilities; retain these mechanisms and all acceptance scenarios.

Required invariants:

1. A claim marker and its reward belong to the same recovered commit.
2. A valid order applies its reward at most once within the supported data scope; store confirmation follows confirmed durable fulfillment.
3. A write exception means neither automatic success nor proof that nothing was written.
4. Every lease, instance, and scene operation has a cleanup owner; disposed services cannot recreate owned objects.
5. Failed state entry cleans acquired resources and never starts ticking the failed state.
6. Sync failure or process restart cannot erase unacknowledged sync intent.
7. Migration retry cannot import assets twice; old-session callbacks cannot mutate a new account or redirect order ownership.
8. Absent/disabled optional modules do not initialize, tick, or perform network work; missing required dependencies fail composition explicitly.
9. Published contracts, serialized assets, and historical saves have repeatable compatibility evidence; new features preserve existing success/failure/cancellation semantics.
10. Reject predictable invalid inputs, missing prerequisites, and wrong ownership before side effects. Effects already applied or uncertain enter queryable recovery, never an ordinary failure that appears safe to repeat.
11. Docs, skills, generators, and compilable examples describe the same supported path. Validation cannot report unexecuted, environment-blocked, or mock-only checks as a release pass.
12. Persist purchase intent/original ownership before store dispatch. Progress reset retains transaction deduplication, entitlement ownership, and consumed migration evidence. Sync acknowledgement is not a business mutation; only a durable terminal outcome releases uncertain migration freezes.

## 2. D0: Stable APIs and compatibility boundaries (release prerequisite)

### Contract layers

| Layer | Fix before the first stable release | Evolution rule |
|---|---|---|
| Game-facing API | Domain services, read-only state, typed results, events and cancellation | Preserve signatures/behavior in compatible releases; extend through small interfaces/overloads |
| Adapter SPI | Login/storage/payment/cloud capabilities, initialization, recovery, shutdown | Avoid new mandatory members on published interfaces; declare capability versions and adaptation paths |
| Model extension points | Registration, capture, install, acknowledgement, schema migration | Test necessary hooks as SPI; keep algorithms/queues/slot implementation internal |
| Data and Unity assets | Module IDs, SaveKeys, schemas, fields, enum values, script GUIDs | Explicit migration; serialized rename compatibility; do not reuse old values/GUIDs for new meaning |
| Internals | Caches, scheduling, retry, storage algorithms | Replace within contracts/performance budgets; keep games off concrete implementation types |

P0 produces the API/SPI inventory, capability/error model, and behavior tests. P6 freezes the stable baseline after integration; P7 releases. Do not remove supported interfaces or silently change defaults within a stable major version. Future breaking changes require a major version, migration tooling, and a public support window. P0 defines that window; retain first-stable game/adapter/data fixtures before release and then cover every declared supported version. Declare ABI support separately for binary plugins; source compilation is not binary compatibility.

Freeze three regression fixture groups: unedited old game source, custom adapters/model subclasses, and historical saves/Prefabs/Scenes/FrameworkSettings. CI checks API diffs, named parameters, defaults, event order, synchronous/asynchronous completion, cancellation side effects, and missing modules. Maintain a Unity/IL2CPP/WebGL/dependency support matrix and pin release dependencies/lockfiles rather than floating Git branches.

### Stable business operations for economy and persistence

Reads and high-frequency level logic remain synchronous. Purchases, claims, upgrades, and similar operations that may need persistence or remote authority use `UniTask<...Result>` from the first stable release; local implementations may complete immediately. Distinguish completed, business rejection, unavailable/not-ready, processing/recovery-required, and cancellation, with optional recovery evidence in public results. Require durable operation IDs/receipts only for restart recovery, uncertain-outcome queries, or remote idempotency; precondition rejections before acceptance/submission create no transaction record; accepted remote idempotent requests still retain outcomes as required by their protocol. Local claims reuse claim keys and necessary commitId recovery rather than a second general operation ledger. Recovery-required results must have a recovery path under the original owner; a false result cannot conceal a committed debit awaiting confirmation.

Explicitly local synchronous convenience APIs may remain. Callers requiring later transparent backend substitution use the stable business entry points from the start. Remote implementations cannot return provisional success from synchronous TrySpend and debit later. Domain services/game coordinators compose business transactions without per-button Command/Handler boilerplate.

SaveBatch is a mechanism for local implementations and advanced module integration, not a normal Presenter dependency or server transaction. When paid consumables need strict cross-device consistency, the authoritative operation commits both debit and business outcome (such as hero level); clients apply retrievable result mirrors. Fix that adapter contract and idempotent operation ID in the first release. Pure IAA and assets not needing this guarantee may use local implementations.

## 3. D7: Module composition and monetization capabilities (release prerequisite)

### Validate compilation, startup, and runtime separately

Retain a small kernel and the required technology stack. Modules may have declared hard dependencies; modularity is not zero dependency. Shared contracts may remain in a build, while unselected implementations/SDKs can be removed. Avoid reflective discovery, a heavy plugin manager, or mandatory one-module-per-UPM packaging.

Retain explicit Installers and existing BootSteps. Installers record stable moduleId, capabilities, and required/optional dependencies during actual registration; composition validates missing dependencies, cycles, and conflicts, with explicit provider selection. Installed BootSteps declare and validate ordering/failure policy without automatic discovery or a general dependency scheduler. Declare data keys, migrations, and resetPolicy only at save registration; module capability records reference them by ID instead of duplicating data policy. Protected records survive absence of their owning module.

Separate minimal Bootstrap from the full preset. The basic runner executes installed steps without UI/payment references; safe-area binding belongs to a UI boot step. Full FrameworkSettings stays convenient but its concrete module settings cannot be minimal Bootstrap dependencies. Use small contract assemblies, not an aggregate contract assembly referencing every module. Removing an optional module also removes its build callbacks, settings, boot steps, ticks, shutdown work, and build validation requirements.

Make CommandBus opt-in and retain Undo/Redo/AsyncCommandQueue. Move red-dot/UI-path dependencies out of LiveOps into a Game presentation coordinator and remove the HCGF.UI assembly reference. Install ads, purchases, and entitlements separately; a full monetization facade is optional composition. IAA needs no payment SDK; IAP-only needs no ad SDK. Lightweight fallbacks are appropriate for optional analytics/remote config; missing correctness dependencies such as storage/fulfillment must reject affected operations, not report success.

### Three independent dimensions

| Dimension | Examples | Rule |
|---|---|---|
| Build capability | Ads, Purchases, Entitlements, Cloud installed | Configuration cannot enable an SDK absent from the build |
| Product policy | IAA, Hybrid, IAP-only; accepting new orders | Disabling new purchases preserves pending recovery and entitlements |
| Runtime readiness | Disabled, Initializing, Ready, Unavailable plus reason | Diagnose identity/migration/SDK readiness separately; capability status is not operation outcome |

ReleaseMockPolicy governs substitutes, not product modes. Register platform, ads, and payment initialization separately. Optional online failures normally restrict that capability while ready local gameplay continues. Uncertain saves/ownership/authoritative assets pause affected mutations; not every failure permits offline continuation. Declare critical/degraded behavior per capability and reject incomplete build configuration early.

Disabling purchases stops new intake while existing verification/fulfillment/confirmation and entitlement reconciliation continue. Do not remove recovery or historical product mapping while orders remain unresolved. Before physically removing payment, drain or retain a compatibility recovery component. Module Dispose cannot erase durable pending state. Only services owning unfinished operations or asynchronous cleanup use a small explicit shutdown coordinator: stop intake, drain/persist recovery, then release in reverse dependency order. Other services use ordinary Dispose without a mandatory module lifecycle state machine. Normal transitions await required cleanup; process termination relies on durable recovery.

### Data and release profiles

Entries carry stable moduleId, SaveKey, and schemaVersion, separate from envelope format, commit generation, and session generation. Preserve absent-module payloads and migrate on reinstallation. Explicit first-initialization markers prevent repeated starter grants. Enablement is not deletion; deletion commits tombstones. An installed module unable to write a newer schema blocks affected writes rather than replacing it with defaults.

Build validation inspects the actually selected modules/adapters/profile, not merely the existence of a production type. Validate actual registration, target platform, dependencies, production capability, and configuration. IAA requires ads and the capabilities it uses; Hybrid requires its identity/migration/payment/fulfillment/recovery chain. Uninstalled modules must not be blocked by unrelated settings.

## 4. D8: Player sessions, save ownership, and IAA-to-Hybrid migration

### Separate identity from storage

| Concept | Responsibility |
|---|---|
| `IPlayerSession` | Identity/authentication/readiness/session generation; local guest implementation needs no network |
| `SaveScope` | Logical save for gameId, platformId, and stable ownerId; never use a login code as durable identity |
| Storage namespace | Adapter declares host-provided user/game isolation and adds only missing isolation, avoiding duplicate prefixes and cross-user caches |
| Migration coordinator | Persist migrationId, source snapshot, destination account, stage, and receipt; recover and switch safely |

Persist native guest identity once and retain it across upgrades. Actual WeChat/Douyin auth integration resolves stable identities; auth codes are not player IDs. Session generation rejects stale requests, SaveScope identifies durable ownership, reset epoch identifies logical reset, and save generation orders commits; do not conflate them.

Boot dependencies are platform available, establish local/account ownership, recover local save, negotiate cloud/migration if enabled, then enable affected online operations. Local IAA does not wait for online auth. Guest play may remain available during migration, but freeze captured assets or drain first; do not import one snapshot while continuing to increment the same wallet. Resume writes to the original scope only after confirming no remote import occurred and the migration is terminated. Timeouts, lost responses, and uncertain outcomes retain the freeze and recovery record, preventing consumption of already imported guest assets. New purchases require ready identity, ownership, and required migration.

On account switch, stop new operations, save/drain the old scope, advance session generation, and rebind models/subscriptions. Async results validate scope, session generation, and reset epoch. D3 purchase intents bind and persist original ownership before SDK invocation, not after a successful callback. Old-account orders remain pending or continue in their own handler, never mutate the new account. Gameplay reset epochs fence old gameplay writes without invalidating confirm-only recovery or protected ledgers; those operations still validate immutable purchase ownership and transaction state.

### Recoverable migration protocol

The normal client path is `GuestReady -> Prepared -> Importing/Conflict -> Applied -> AccountReady`; the safe exit path is `Prepared/Importing/Conflict -> AbortRequested -> Aborted -> GuestReady`. Prepared records migrationId, source scope/commitId/hash, destination, and policy version; retain the guest snapshot. The backend persists source ownership and import results and deduplicates migration IDs. A client boolean alone cannot prevent duplicate imports.

For a migrationId, server Applied and Aborted are mutually exclusive, irreversible durable outcomes. Import atomically commits one-time source consumption, destination data, and the Applied receipt. Abort atomically records that this import will never execute. Abort arriving before Import creates an Aborted record even for a previously absent ID rather than returning NotFound alone. Late/retried imports honor that outcome; mismatched source/destination/payload hashes reject. Retain terminal records under an explicit safe replay boundary, not arbitrary client-timeout expiry.

If Import wins, Abort returns Applied with the original receipt; finish destination commit/switching without unfreezing the source. If Abort wins, Import returns Aborted without granting destination assets. The client validates and persists the Aborted receipt before unfreezing. Query NotFound, network timeout, canceled waiting, and generic errors are not termination proof. A lost Abort response keeps the source frozen while querying/retrying the same ID. Aborted does not consume source assets; a later migration after resumed guest writes captures a fresh source version and uses a new migrationId, while the old terminal record still blocks old requests.

| Scenario | Default behavior |
|---|---|
| Account has no cloud save | Conditional create/import; lost responses query/retry the same migrationId without adding balances twice |
| Account already has a cloud save | Retain both and enter conflict; no automatic balance sum; game selects an explicit policy |
| Exit after remote import but before local switch | Fetch the same receipt, apply destination snapshot, finish switching without reimport |
| User cancels migration or outcome is uncertain | Abort/query; only persisted Aborted permits guest writes; Applied finishes switching; NotFound never unfreezes |
| Same guest source targets multiple accounts | Backend validates the bound destination and rejects duplicate asset import; forged sources after reinstall are outside client trust guarantees |
| Legacy IAA joins authoritative economy | Game/backend defines acceptance, validation, and conversion of historic balances; local HMAC does not confer authority |
| Mini-game first enables cloud | Idempotent create/conflict flow under stable platform identity, not a repeated native guest-binding flow |

Confirm the remote receipt, commit destination local data/completion record, then switch active scope. Cross-scope switching has its own recoverable record; do not assume two scope files update atomically. Archive the source after success and retain one-time import evidence. Existing-account selection UI/merge policy belongs to Game; the framework retains both versions, prevents ambiguous overwrite, and recovers safely.

Format upgrade, guest binding, and economy-authority transition are separate versioned migrations. Disabling new purchases reverses none of them. Operational rollback uses a compatible build that understands the new format and historical orders, not an unaware old IAA binary. Rollout flags retain supported IAA paths for unmigrated users and account/order recovery for migrated users.

## 5. D1: Unified persistence and recovery

### 5.1 Decision: versioned full snapshots in two independent slots

Within a storage scope, persist a complete snapshot containing `formatVersion`, `scopeId`, `epoch`, `generation`, `commitId`, model entries (stable `moduleId`, existing `SaveKey`, `schemaVersion`, resetPolicy, and payload), protected recovery records, optional sync metadata, and integrity validation. Registration remains per model; the persistence unit is the snapshot. Generation stays monotonic across gameplay resets within a scope. P2 defines retention and sync metadata rather than changing foundational persistence contracts in P4/P5.

Write only the noncurrent A/B slot, retaining the previous valid snapshot. On startup validate both and select the highest valid generation. Avoid an additional current-slot pointer requiring atomic coordination. Preserve entries for unregistered/optional/late models. An empty inventory must remain distinct from a new inventory and must not reissue initial rewards.

Full snapshots avoid per-key partial commits and a generic WAL replay system. Serialize only changed models, reuse unchanged payloads, and write the complete envelope. P0 must measure representative large saves, peak memory, and write cost against real platform per-key and total quotas. Reject an unsupported backend/size rather than truncate. Do not preemptively implement sharding.

### 5.2 Explicit storage capability contract

Add a small `ISaveSnapshotStore` for slot reads and candidate writes. Keep `IKeyValueStorage` for ordinary settings and legacy import. SaveService remains SDK-independent.

Native apps use two independent files with write, flush/close, and read validation. WeChat and Douyin adapters use their installed SDK's synchronous storage with two keys and accurately propagate SDK failures. Browser WebGL needs separate validation; it must not inherit a mini-game durability assumption. Each adapter must identify a verifiable persistence completion point.

Unity documents that PlayerPrefs.Save saves modified preferences and may cause a hiccup; it does not supply the cross-key transaction protocol required here. Consequently two PlayerPrefs writes are not treated as a transaction guarantee. [Unity 2022.3 reference](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/PlayerPrefs.Save.html)

The A/B guarantee requires candidate writes not to damage the committed slot and adapters to report persistence correctly. It does not guarantee consumable integrity after device corruption, uninstall, manual rollback, or tampering. Strict cross-device paid consumables require an authoritative backend ledger; this repair does not manufacture that guarantee.

### 5.3 Three commit outcomes

| Result | Meaning | Action |
|---|---|---|
| `Committed` | Adapter confirms candidate persistence | Advance committed state, acknowledge matching dirty revisions, allow store confirmation |
| `NotCommitted` | Candidate is known not to have become a valid persisted result | Retain previous state/dirty changes; preparation can retry |
| `Indeterminate` | A write/flush failure leaves the outcome uncertain | Retain candidate commitId, block related mutations and confirmation, recover/retry |

Cached read-back is not proof of durability. Resolve an uncertain write by retrying the identical candidate or checking a persistence view supported by the adapter, never by applying reward increments again. Enter `RecoveryRequired` until resolved; do not overwrite a potentially committed outcome with a different snapshot.

Split model saving into capture and acknowledgement. `Capture` leaves dirty state intact; `Acknowledge(revision)` clears it only after durable success and a matching revision. SaveDirty/SaveAll use this same path. An autosave failure must not terminate the loop. Dispose must cancel and unsubscribe in finally even if the final save fails.

Build candidates by capturing all ordinary dirty models before overlaying batch drafts; starting only from disk must not discard unsaved live progress. SaveService serializes commits. If installing live state fails after persistence, enter RecoveryRequired and reload the committed snapshot; never roll back disk or reapply the reward. Deprecate direct model `Save(storage, serializer)` calls that bypass the protocol.

Proposed core contracts keep business actions on one persistence path. Batch operations are local module-integration SPI; game callers use D0 domain operations without depending on the commit algorithm:

| Contract | Responsibility |
|---|---|
| `ISaveSnapshotStore` | Read slots, persist candidates, report capabilities/outcomes; no reward semantics |
| `ISaveService.BeginBatch()` | Create drafts for the current scope and revisions |
| `ISaveService.Commit(batch)` | Validate, serialize, persist, install data; return outcome and commitId |
| SaveableModel capture/install/acknowledge hooks | Capture without side effects, install authoritative data, acknowledge successful revisions |
| `IPurchaseFulfillmentPlanner` | Prepare product changes without network, store confirmation, or external rewards |
| Optional cloud coordinator | Transfer committed snapshots, maintain acknowledgement/retry/conflict state |

P2 must disable legacy cloud adapters' direct KV reads/writes when the new format activates. Null remains supported; custom 0.2.x adapters must explicitly upgrade or fail enablement, with migration instructions. Do not wait until P4 to discover that an old Pull can overwrite data; P4 adds the full coordinator behavior. Adapter evolution after the first stable release follows D0 compatibility commitments.

### 5.4 Legacy data and reset

On initial import, missing/empty/corrupt primary entries fall back to validated `.bak` entries. Freeze legacy writers and retain validated sources. Persist a dedicated Prepared `FormatImportRecord` before writing the new-format candidate. Record importId, source-key mapping/content hash, target format, and candidate commitId/hash. Use a separate recovery-metadata namespace with D1's validated durability, not a generic WAL. Do not enable new-format business writes before intent and candidate are confirmed.

The candidate carries the same importId. After confirmed durable validity, persist the import record as Committed, then enable business writes. A crash between these steps validates the matching new snapshot and completes Committed without reimport. A valid Prepared record plus a truncated initial candidate and matching source hash resumes the same import and reconstructs/retries the same candidate, without repeating starter grants. Changed sources, damaged records, or uncertain stages retain evidence and enter RecoveryRequired rather than guessing a new player.

Protect the Committed import watermark across progress resets. Once complete, damaged new-format slots cannot trigger stale legacy reimport. A new-format footprint alone no longer prohibits resuming a verified Prepared import. Archive/clean sources only after completion acknowledgement; cleanup failure cannot undo migration. Interrupted first import and prohibited post-completion reimport are separate paths.

Except for the verified Prepared initial-import recovery path above, corrupt slots, failed migration, or a newer unsupported format report recovery failure and preserve evidence rather than silently initialize defaults. Defaults are for genuinely new saves. Falling back to an older generation is degraded recovery; paid consumables require authoritative reconciliation rather than a claim that all purchases survived.

Progress reset constructs retained records and default gameplay data according to the table below, then atomically commits a new-epoch reset snapshot/tombstone, fences old gameplay callbacks, and cleans obsolete legacy keys. Calling Reset on every model is not a retention policy. Cloud-enabled resets sync the tombstone; account deletion requires a backend protocol rather than indiscriminate local DeleteAll. Migration is read-compatible in one direction, without legacy dual writes. A binary unaware of the new format is not a safe rollback target.

| Data category | Progress-reset policy |
|---|---|
| Ordinary gameplay progress and level state | Reset under explicit game declarations; validate undeclared categories rather than guessing they are deletable |
| Fulfillment deduplication, purchase intents, pending orders and original owner | Preserve; transaction identity excludes gameplay epoch; Fulfilled pending confirmation retries confirmation only |
| Paid entitlements and paid/authoritative assets | Preserve or reconcile by default; local reset cannot erase authoritative balances; retain a mixed-origin wallet if it cannot be safely separated |
| Committed format-import watermark, consumed guest sources, binding/migration receipts | Preserve; reset cannot reenable old-source imports or undo Applied/Aborted outcomes |
| Sync metadata and reset tombstone | Atomically establish new pending-sync content while retaining the conditional remote-write baseline; never pretend it is uploaded |
| Unknown data from absent modules | Retain recorded policies/originals; default to Preserve without reliable policy rather than delete commercial evidence |

Protected-record retention is an infrastructure invariant that ordinary module settings cannot disable. Unfulfilled/uncertain orders or ongoing migrations block progress reset with Busy/RecoveryRequired until resolved under their original protocols. Fulfilled orders awaiting confirmation permit reset while retaining proof. Reset preserves ownerScope; confirmation retains original ownership. Recovery cannot cross a known valid reset watermark. If retained-record integrity is uncertain, recover/reconcile instead of blindly loading old gameplay state. Backend account deletion separately declares transaction/receipt retention and termination rules without reauthorizing old grants or imports.

## 6. D2: Synchronous staged reward commits

Introduce a lightweight `SaveBatch` with candidate model data and base revisions. Domain services validate and mutate drafts only; preparation cannot modify live models, publish events, write storage, or call the network. No await, nested commits, or reentrant mutations are allowed inside the batch. A stale revision returns a conflict and requires fresh preparation.

Proposed responsibilities:

- SaveService creates batches, commits, recovers, and reports outcomes without game reward policy.
- CheckIn/Quest prepare claims in a batch and return the claimed day/quest identity, removing internal standalone SaveDirty calls.
- Economy prepares grants/spends/bundles in that same batch. GameLiveOpsCoordinator computes rewards and commits the complete action.
- Include consequential derived state, such as quest progress requiring exact persistence, in the batch. EventBus reports committed facts and is not a required reward-delivery channel.

After success, install all participating model data, then refresh R3 projections, publish domain notifications, and run presentation. Transaction participants use DTO/internal business state as authority and R3 as a read-only projection, avoiding a second authority copied into DTOs only at save time. Individual reactive notifications are not simultaneous; business validation reads installed data, and UI observers must not cause reentrant domain mutations.

No live mutation before commit means no rollback through OnLoaded side effects. Notification/analytics failure cannot turn a committed operation into a failure or trigger another grant. Notifications have no crash-safe exactly-once delivery guarantee; essential business effects must already be committed.

Keep ordinary domain-service methods as the default entry point; use batches for related-state consistency. D0's asynchronous typed business results wrap a synchronous local preparation/commit critical section. A local SaveBatch does not provide server atomicity in remote mode. Deprecate separated claim APIs and migrate all repository callers. Any transition wrapper must require the complete reward plan, not silently preserve claim-only persistence. P0 drafts the types; P6 freezes them after integration.

## 7. D3: One IAP fulfillment path

### Fix ownership before invoking the store

Validate catalog, fulfillment capability, identity, and save readiness, then commit `PurchaseIntent` already in Dispatching state once: attemptId, ownerScope, game/platform/store/environment, product/SKU, catalog version, and channel correlation information. The default path does not save intent and update state separately. Add intermediate states and acceptance only when a channel has an external preorder step requiring recovery. A UI-independent handler invokes the SDK only after confirmed persistence; failed/uncertain writes make no SDK call, and UI cancellation retains the record. A crash after persistence but before SDK invocation still recovers as possibly dispatched, without automatic repurchase.

Channel SPI declares how recoverable channel correlation or backend order binding resolves attemptId/ownerScope and establishes immutable transactionId ownership. Product ID, the most recent request, current login, or session generation alone cannot prove ownership. Cross-device recovery cannot depend only on local intents; it needs verifiable channel/backend records. P0 defines this capability. Without reliable correlation, automatic cross-account recovery is not stable support, and release profiles promising it must be blocked.

Recovery verifies ownership before fulfillment. If A pays, exits before callback, and B logs in before discovering the order, recover only under A's ownership. Unprovable ownership enters OwnershipUnresolved, retaining evidence without granting or confirming. The transaction key includes game/platform/store/environment/transactionId, not gameplay reset epoch. Select one ownership authority for the fulfillment mode rather than stacking two authoritative indexes.

Local fulfillment: after verification, persist a write-once transaction-key → ownerScope binding spanning local player scopes, reusing an existing valid binding. Reject mismatches and pause on uncertain writes. Binding is not fulfillment proof and has no cross-file atomicity with the player snapshot: crashes after reservation resume under the same owner; crashes after the player commit use its ledger for confirm-only recovery. Bindings survive progress reset. P2 reuses recovery-metadata storage primitives and P5 integrates orders; a single-device index cannot guarantee cross-device uniqueness. Player-side mapping, rewards, and deduplication share one commit.

Server-authoritative fulfillment: one server transaction establishes or checks immutable transaction ownership and commits deduplication, grants, and a receipt. Reuse verified bindings and reject conflicting owners. Clients retain purchase intents, receipts, and versioned mirrors without a mandatory local cross-owner reservation or separate remote Reserve request. Query the original transaction after a lost response and persist its receipt before store confirmation; do not also grant through the local path.

### Unified fulfillment and confirmation

Use `Pending -> Prepared -> Fulfilled -> Confirmed`. Prepared is disposable draft state. Fulfilled means the authoritative grant result is known and local recovery evidence is committed. Failed confirmation remains Fulfilled and retries confirmation only. The batch steps below describe local fulfillment; server-authoritative mode uses the receipt path below without applying two reward increments.

1. New purchases and pending recovery enter one handler. Identify orders by store/platform scope plus transactionId and validate the bound SKU. Missing reliable IDs, mismatched SKUs, or unverifiable orders are neither granted nor confirmed.
2. Coalesce concurrent calls per transaction. Query/verification awaits occur outside the batch; re-read state and revisions afterward.
3. Locally fulfilled consumables require a product fulfillment planner registered at the composition root. Missing handlers for the selected fulfillment mode and unknown SKUs remain Pending. Planners prepare SaveBatch changes rather than granting external rewards inside asynchronous callbacks.
4. SKU-to-entitlement mapping, including custom NoAds aliases, belongs in the same commit, not a follow-up mutation after store confirmation.
5. Commit rewards, purchase counters, and the order record together. Confirm only after Committed. Report confirmation failure as fulfilled-but-awaiting-confirmation, not a generic failed purchase.
6. Closing UI cancels waiting only; the handler owns the operation from intent acceptance, including the pre-callback window. Restart uses persisted intents, verifiable ownership, and channel queries. An empty pending query does not prove that deferred approval can never arrive. Deferred/uncertain Dispatching operations cannot be treated as drained for recovery-module removal on one empty query.

Remove unconditional eviction from the 100-entry FIFO ledger. Never evict unconfirmed entries. Compact confirmed entries only under an authoritative safe replay boundary supplied by the store/backend. Local-only mode retains compact evidence; at a measured capacity ceiling, stop automatic fulfillment and expose pending state rather than silently lose idempotency. This guarantee does not survive uninstall, rollback, or a different device.

Keep Release Mock fail-closed behavior. Real adapter verification, pending queries, and idempotent confirmation are commercial prerequisites; substitutes cannot replace store sandbox acceptance.

Paid consumables requiring strict cross-device consistency use server authority: verify the purchase owner and store order, then atomically commit deduplication, the grant, and a queryable receipt. After a lost response, query the same transaction. Persist the receipt and versioned authoritative mirror before store confirmation; do not also invoke a local planner to increment balances. Late receipts cannot replace newer authoritative state. Spending and the resulting game state share D0's authoritative operation, with game policy implemented by Game/backend adapters. Pure IAA does not require a payment backend merely because this contract exists.

Public purchase results distinguish store acceptance/approval pending, processing, fulfilled-awaiting-confirmation, confirmed, definite rejection, and recovery pending. Canceling a wait does not cancel an accepted transaction. Separate logical productId, store SKU, and entitlementId, retaining historical mappings. Configuration declares product semantics; a client boolean alone cannot establish order validity.

Entitlements expose independently queryable read-only state, purchase restoration, authoritative refund/revocation reconciliation, and protection against out-of-order results. Game policy defines offline validity and behavior after expiry. Declare supported product categories explicitly; unimplemented or unverified subscription renewal is not stable support. Disabling new purchases retains order recovery and entitlement reconciliation; physical removal follows D7. IAA-to-Hybrid migration preserves ad cooldowns, reward records, NoAds rights, and existing economic progress.

## 8. D4: Resource and UI lifetime

GameObjectPool gains its own lifetime and disposed guard. Shared loading stays independent of an individual waiter's cancellation. Disposal rejects new requests, settles waiters, releases late leases, and prevents Root recreation. Use pool-instance generations to handle Clear/Trim racing with yielded prewarm work. Do not release prefab leases while active instances remain: reject/defer Clear and explicitly clean owned instances on Dispose.

YooSceneService records handles at dispatch, tracks Loading/Loaded/Unloading, and serializes scene topology operations. Duplicate locations must explicitly reuse the logical scene or be rejected, never overwrite a handle.

- Additive cancellation retains ownership through completion/unload, then completes cancellation. Failed unload keeps a retryable record.
- Single loading checks cancellation before dispatch. Once dispatched it is non-reversible for this API; finish and report the actual outcome. Game navigation then chooses a safe state.
- Normal shutdown drains cleanup before disposing backend dependencies. Cleanup has its own lifetime, independent of the canceled requester. Process termination cannot promise completed asynchronous cleanup.

The installed YooAsset 2.3.18 SceneHandle releases its reference on completed UnloadAsync. Dropping a canceled waiter is not unloading a scene.

Fix adjacent UI boundaries: dispose created presenters/instances on initialization failure; cancel OpenToken at the start of close while using a separate hide-animation token; reject creation after disposal and destroy late instances. Preserve shared window creation for multiple waiters.

## 9. D5: Failed state transition cleanup

Define Enter as acquiring resources and Exit as safe after partial entry and repeated calls. FSM invokes cleanup on failed entry using a token independent of the canceled request. Cleanup attempts all acquired resources despite individual errors and retains both original and cleanup errors.

Resolve the target before exiting the current state so missing registrations do not unnecessarily destroy current state. Activate/tick only after successful entry. After cleanup and completion of the failed request, GameFlowNavigator schedules one Home recovery; never await another transition inside Enter/Exit. If Home also fails, retain an explicit error state rather than retry indefinitely.

GameplayState uses a few explicit ownership flags for preload pause, music, recording, HUD, and pooled resources. A generic Saga is unnecessary. Failed/timed-out outgoing cleanup puts FSM into Faulted and rejects normal transitions until explicit recovery, preventing overlap with unfinished cleanup. A timeout does not prove the underlying operation stopped; its owner still tracks late completion.

## 10. D6: Durable cloud retry and conflict boundaries

Extract an optional cloud coordinator from SaveService. Exchange immutable synchronized business snapshots, scope/epoch, syncContentId, source commitId, and remote versions. Pull must not arbitrarily mutate IKeyValueStorage. P2 defines envelope sync metadata; P4 implements coordination without a separate sync database.

`syncContentId` identifies immutable synchronized business content, separately from physical snapshot commitId/generation. Sync metadata includes at least the current content ID, last acknowledged/applied content ID, and corresponding remote version. Only synchronized business changes, including reset tombstones and schema migrations that alter synchronized data, create a new content ID. Cursor, local-only field, and recovery-bookkeeping commits may advance physical generation without creating pending content. Upload payloads exclude that local metadata; one content ID must always identify the same payload. Without the cloud module, create no sync jobs or network dependencies.

Pending work means the current content ID differs from the durable acknowledged baseline. Push returns Success/RetryableFailure/Conflict/Unavailable; legacy false results and exceptions cannot acknowledge work. Retry on startup, foreground resume, and bounded backoff, with one request at a time. Acknowledging B goes through the same serialized SaveService, changing only sync metadata in the current snapshot, never replacing later C with captured B. The baseline becomes B while C remains pending. Check scope/epoch and the expected prior baseline before applying acknowledgements; stale responses cannot regress newer baselines. Failed acknowledgement persistence is not success; resolve uncertain outcomes through D1 and retry idempotently when needed.

The server deduplicates scope/epoch/syncContentId and supports conditional remote-version writes. Reject changed payloads under one ID; retries of successful requests return the original receipt without writing again. Source commitId is diagnostic; client generations do not order different devices. Pull produces a candidate. Unsynced local changes or remote conflicts enter Conflict and retain both versions; do not choose by device time or maximum balance. Game/backend policy resolves conflicts; the default pauses overwrite and exposes recovery state.

Validate and prepare accepted remote snapshots, then commit business data, current content ID, acknowledged content ID, and remote version in one local snapshot. Never persist data first and the cursor afterward. Every interruption recovers either old data with its baseline or new data with its baseline; pure downloads produce no upload echo. If local schema migration changes synchronized content, the same commit assigns a new current content ID while retaining the original remote content ID/version as the acknowledged baseline, explicitly leaving pending work. Downloads and acknowledgements both obey D1 uncertain-commit recovery.

Ignore callbacks after scope shutdown/change. Old uploads/downloads cannot resurrect reset epochs. NullCloudSaveSync retains a zero-request path. Tests with a substitute validate coordinator logic, not production cross-device synchronization.

Start cloud coordination only after D8 establishes ownership. Account-migration receipts, order receipts, and ordinary save synchronization have separate responsibilities; full-snapshot replacement cannot substitute for transaction reconciliation. Models declare local/synchronized/authoritative-mirror write policies. Ordinary cloud saves cannot overwrite authoritative ledgers, and restoring an older snapshot cannot roll back confirmed orders or authoritative asset versions.

## 11. D9: User and AI-agent misuse prevention

D9 integrates safeguards into D0–D8 without creating another business framework. Prefer small type contracts and safe defaults, then composition/runtime/build checks; documentation explains rather than solely enforces rules. Retain existing SaveKey, IGameEntry, DI stripping, Resources, and POST no-retry defaults.

Programming errors receive actionable development diagnostics with rule IDs. Business rejection, unavailable capabilities, and recoverable failures use D0 typed results. Production retains data/payment/ownership protection and restricts affected operations rather than crashing the whole game merely to report misuse. Diagnostics omit tokens, receipts, and full player saves. Expensive tracing/stacks may be development-only; avoid per-frame reflection. Resource/currency string IDs remain extensible rather than becoming fixed framework enums.

### G01: Validate complete economy/config inputs first (D2, P3)

Cover zero-valued duplicate entries and integer overflow in [InventoryModel](../Assets/Template/Modules/Economy/InventoryModel.cs), and negative prices in [ShopService](../Assets/Game/Features/Shop/Scripts/ShopService.cs). Grant/Spend/Bundle validate blank IDs, negatives, limits, and checked arithmetic consistently. Normalize zeros and aggregate duplicates before checking all balances/capacities, then commit once. Rejection changes no balances, dirty flags, events, or storage; never truncate amounts or grant partially. Explicit configuration permits free offers; negative prices are not free.

Config export/loading checks unique IDs, cross-references, numeric ranges, and NaN/Infinity for applicable float fields, beyond JSON syntax. Reward/pricing policy remains in Game with generic validation hooks in the framework. Freeze validated configuration or expose read-only access. Validate and replace remote configuration by complete version, without exposing partial updates.

### G02: Require complete purchase fulfillment contracts (D3, P5)

Replace production entry points in [MonetizationModule](../Assets/Template/Modules/Monetization/MonetizationModule.cs) that accept caller-selected product types and nullable grant callbacks. A validated catalog determines SKU/type/rights/fulfillment mode. Missing handlers reject new purchases before calling the store; unknown historical orders remain recoverable. Fulfillment is mandatory; presentation callbacks are optional. Confirmation accepts only internal evidence of durably fulfilled orders; game code cannot manufacture fulfillment proof. Retain adapter SPI while restricting direct confirmation from business code.

Persistent rewarded-ad grants also use explicit reward plans and operationIds, commit through D2, then notify. Immediate in-level effects such as revive declare session scope rather than crash-safe exactly-once delivery. Restart reward recovery is promised only where adapters provide queryable evidence. Test UI cancellation, duplicate SDK callbacks, preparation failure, and throwing presentation separately; arbitrary Actions are not recoverable fulfillment protocols.

### G03: Save timing, infrastructure access, and reset boundaries (D1/D8, P2)

[SaveService](../Packages/com.hcgf.framework/Runtime/Save/SaveService.cs) has explicit Unloaded/Loading/Ready/RecoveryRequired/Disposed states. Coalesce initialization within a scope and make it idempotent; repeated LoadAll cannot overwrite unsaved live changes. Explicit reload handles dirty state and unresolved commits rather than silently discarding them. Late registration loads only that model, validating scope/schema. Mutations require readiness; reject new writes after disposal.

Constrain model Load/Save/Reset to infrastructure SPI, preventing ordinary business callers from bypassing commits. Before legacy import, detect physical collisions between a model key and another model's key.bak. Preserve ambiguous originals and require an explicit migration mapping rather than resolving by load order. Separate new physical slot names from logical SaveKeys. Reset requests bind scope, epoch, and intent, retain D1 data categories, and check unresolved operations; distinguish local progress reset from backend account-data deletion. Use D1 tombstones, never equate client DeleteAll with completed cloud deletion.

### G04: DTO capabilities and change tracking (D1/D2, P2)

Validate DTOs against the selected serializer at registration/build: Serializable metadata, intended persistent fields, supported containers/references, and schema migration. Default JsonUtility property/Dictionary limitations cannot silently drop data. Custom serializers declare capabilities backed by contract tests; do not ban Dictionary globally. [Unity 2022.3 serialization](https://docs.unity3d.com/cn/2022.3/Manual/script-Serialization.html)

Model templates include serialization/reload checks using non-default data. Controlled mutation/draft commits advance revisions, mark dirty, and refresh read-only projections together, without requiring callers to remember a separate MarkDirty. Analyzers can flag recognizable bypasses, not prove arbitrary custom dirty tracking. Recovery, installation, and initialization do not count as new business mutations.

### G05: Validate the actual composition and release profile (D7, P1/P7)

[MiniGameAssetValidator](../Packages/com.hcgf.framework/Editor/MiniGameAssetValidator.cs) inspects the actual Boot entry and selected configuration, validating registrations rather than production-type existence or arbitrary assets. Explicit defaults are allowed for development/tests. Production builds reject missing configuration, provider conflicts, wrong SDK/platform, and missing required capabilities for selected features. Unselected modules and unrelated test settings cannot block valid profiles.

Installation metadata and runtime composition share one declaration source, with integration tests proving agreement; do not maintain a separate drifting approval manifest. Production profiles reject mock ads/payments. Explicit internal-test profiles may use substitutes, but artifacts identify their purpose and fail production gates. ReleaseMockPolicy still does not encode IAA/Hybrid product policy.

### G06: Unique registration and typed arguments (D0/D4/D7, P1/P3)

UIRegistry, GameStateRegistry, and ConfigService reject duplicate types/logical keys by default and identify both registration sources. Legitimate overrides use explicit Replace. Freeze each registry after its own registration phase: UI/states after composition, configuration after registration boot steps and before initial loading, without prematurely blocking GameConfigBootStep. Late save registration uses G03's dedicated path rather than being broken by a general freeze. Parse/validate configuration into temporary collections and publish it atomically; failure preserves the previous complete valid version, independent of concurrent completion order.

Separate parameterless Presenters from those requiring TArgs. Omitted arguments should fail compilation where possible; dynamic calls reject before instance loading instead of silently passing default. Registration/build checks validate layers, addresses, and Prefab/View types. Validate against declared asset/catalog versions rather than assuming an undownloaded remote asset is absent; retain runtime load-failure results.

### G07: Resource rental ownership (D4, P3)

[Pool<T>](../Packages/com.hcgf.framework/Runtime/Core/Pooling/Pool.cs) and [GameObjectPool](../Packages/com.hcgf.framework/Runtime/Assets/GameObjectPool.cs) verify owner, rental state, and generation. Duplicate, foreign, or stale returns cannot reenter stacks or change counts; the wrong pool cannot silently destroy unknown objects. Clear rejects or defers prefab-lease release while instances remain active. Callback exceptions retain consistent ownership and cleanup paths.

Async/delayed returns carry captured rental evidence so a callback from an earlier rental cannot release an object already rented again. If raw-object synchronous conveniences remain, document their local-scope limitation; reference comparison alone cannot distinguish stale rentals. Avoid heavy per-rental allocations on hot paths. Development diagnostics track outstanding/disposed leases; production retains correctness checks.

### G08: Closed lifecycle defaults and FSM self-wait (D4/D5, P3)

An unopened/closed Presenter supplies a canceled operation context instead of CancellationToken.None. Each operation captures its window generation, token, and required session ownership and validates after awaits. Old work cannot adopt a reopened window's token. Cleanup has an independent token, while D3 session owners retain transactions.

Provide explicit deferred navigation rather than awaiting a transition queued behind the current Enter/Exit. Compile-time rules catch provable self-waits; runtime rejects identifiable lifecycle-context misuse, with timeout/fault recovery for indirect paths. A global processing flag must not reject legitimate external queues. Development builds assert thread affinity at public main-thread boundaries; SDK adapters marshal callbacks to PlayerLoop. Do not introduce locks or a background-thread architecture.

### G09: Fixed request identity, destination, and retry semantics (D6/D8, P4)

Sensitive defaults in [HttpService](../Packages/com.hcgf.framework/Runtime/Network/HttpService.cs) bind to explicit origins (scheme/host/port). Absolute foreign URLs do not inherit Authorization or other credentials. Redirects obey the same restriction; reject credential-bearing cross-origin redirects where the backend cannot guarantee it. Unauthenticated public requests remain available through separate configuration.

Capture target, payload, headers, operationId, scope, and session when a request starts. Retries do not reread another account's mutable defaults. Account switching cancels/isolates old work; already-applied effects recover under the original owner. allowRetry=true cannot make non-idempotent requests safe: retry only endpoints with declared, tested server idempotency, reusing the same operationId/business payload. A header alone is not server support. Distinguish definite rejection, canceled waiting, and unknown outcomes.

### G10: Agent guidance, generators, semantic checks, and isolated tools (D0/D7, P0–P7)

Align [AGENTS.md](../AGENTS.md), the [config skill](../.agents/skills/hcgf-config-table/SKILL.md), the [feature skill](../.agents/skills/hcgf-feature-scaffold/SKILL.md), and compilable examples. The original baseline only copied JSON. P1-config now implements the minimal Python-standard-library/schema.json pipeline in [export_configs.py](../Sources/ConfigSource/export_configs.py); see implementation status for evidence. Implement deterministic schema/manifest generation with a non-writing check mode. Source definitions are authoritative; generated files record provenance. CI regenerates and compares outputs while preserving Unity GUIDs. P0 chooses the smallest suitable toolchain rather than presupposing a large generation system.

P0 assigns a primary enforcement layer to each rule: type signatures/compiler for required arguments, asmdefs for assembly dependencies, registration checks for duplicate keys/actual providers, existing build checks for assets/DI, and generation check mode for drift. Roslyn fills gaps such as forbidden threading/blocking, direct SDK/storage access not covered by existing boundaries, and discarded explicitly marked critical async results; do not reimplement rules already fully enforced by the compiler or existing checks. Semantic checks cover aliases/fully qualified names, with scoped test/adapter exemptions rather than blanket Forget bans. [Unity 2022.3 analyzer integration](https://docs.unity3d.com/2022.3/Documentation/Manual/roslyn-analyzers.html)

FSM self-wait and mutation bypass get only directly provable local checks; runtime boundaries and fault tests cover the rest without arbitrary interprocedural proofs. Use fixed rule code and a shared diagnostic format rather than a rule plugin platform. CI aggregates existing results; necessary dynamic data/ownership checks remain active at runtime.

Each rule has a stable ID, severity, source location, reason, and repair guidance, with human-readable and versioned JSON reports. High-confidence violations block; uncertain cases warn and rely on runtime protection. Local suppressions name the rule, scope, and reason rather than globally disabling validation. CI checks rule enablement and keeps positive/negative/legal-usage fixtures. These checks cannot prevent an authorized actor from deliberately modifying the checker itself.

Deliver the validation-runner skeleton in P0 and basic integration in P1, adding rules in owning phases and accepting the complete path in P6. Automatically check Unity version, target directory, Editor locks, and SDK isolation; never remove locks or kill the user's Editor. Tests inject isolated storage namespaces/temporary stores instead of unscoped PlayerPrefs.DeleteAll. Worktree isolation is not storage isolation. Before synchronization, validate canonical target paths, overwrite scope, and unexpected changes; reject when needed with dry-run differences rather than silently overwriting independent work.

Reports distinguish Passed/Failed/Blocked/NotRun/NotApplicable. Missing required directories, unstarted tests, missing result files, or incomplete matrices cannot yield overall success. NotApplicable needs explicit profile evidence. Environment blockers retain their status and recovery instructions while completed checks remain reportable. Do not silently substitute mocks or destructive main-workspace execution. Validate safeguards using safe fixtures such as simulated locked targets and isolated stores rather than damaging real user environments.

## 12. Implementation sequence

P0 tooling and P3-life pool/UI/FSM/scene repairs have progressed. P1-config has local generation and both-platform compile/boot evidence; no whole phase is closed. See [implementation status](RELIABILITY_IMPLEMENTATION_STATUS.md). The user confirmed on 2026-12-07 that backend and payment providers are not selected; P4/P5 will first deliver reference protocols and implementations, with real-channel acceptance remaining a release prerequisite. Sizes are relative, not calendar estimates. Each stage should be independently reviewable; interfaces or foundational persistence alone do not complete commercial hardening. D0/D7/D8 are upfront designs and D9 spans all stages. Retain existing design/test identifiers for traceability. Stage numbers identify delivery ownership rather than a fully serial schedule; use the dependencies below. Main and safeguard tables jointly define acceptance. Completed units can unblock dependents, but a phase closes only when all its units finish; every promised deliverable remains required before release.

| User requirement | Design and delivery | Key acceptance |
|---|---|---|
| Harden before release; preserve compatibility | D0 governs every phase; P6 freezes the baseline and P7 releases | S22–S24, S36, S40 |
| Graceful IAA-to-Hybrid migration | D8 ownership/migration, D1/D6 persistence/sync, D3 fulfillment/rights | S30–S39 |
| Install features as needed | D7 compile/startup composition, retained absent-module data, independent readiness | S25–S29, S37, S40 |
| Prevent user and AI-agent misuse | D9 G01–G10 combine type/runtime/build/tool safeguards | S41–S60 |

| Stage | Design | Deliverable / principal scope | Depends on | Size | Exit criteria |
|---|---|---|---|---|---|
| P0 | D0/D7/D8/D9 and existing faults | API/SPI behavior draft, module dependency graph, identity/migration protocol, initial support matrix, compatibility fixtures, fault substitutes; define the five protocols below, purchase-ownership capabilities, and server Abort contract; baseline and platform durability/quota/performance budgets | None | L | Original requirements map to design/tests/delivery; original faults reproduced; five protocols specify fields/states/persistence order, with clear external adapter/acceptance ownership |
| P1 | D0/D7/D8 foundation | P1-core: separate minimal Bootstrap/full preset and settings assemblies; retain explicit Installers/BootSteps and actual capability registration; local guest session, stable identity/scope contracts, necessary shutdown coordination and composition validation. P1-config: independent minimal generation and guidance corrections | P0 | L | P1-core: minimal/full boot, S26/S29, physically removable unselected implementations. P1-config follows safeguard acceptance without blocking unrelated units |
| P2 | D1/D2 foundation, D7/D8 data | SaveableModel/SaveService/SaveInstaller, scoped snapshot stores, SaveBatch; dirty, FormatImportRecord, category-aware reset, uncertain outcomes; module schemas/unknown entries, protected recovery records and storage primitives needed for local ownership binding, sync content IDs/baseline metadata; isolate legacy cloud access | P1-core | L | S01–S06, S25, S65–S66; unit coverage for retention and atomic metadata commits; full S63–S64 integration joins in P5; unsupported persistence blocks enablement; no cross-scope writes |
| P3 | D0/D2/D4/D5 | Stable business entry points/local batches for Economy, LiveOps, GameLiveOpsCoordinator and upgrades; pool/scene/UI/FSM/GameFlowNavigator lifecycle repairs | P3-domain: P2; P3-life: P0, composition integration needs P1-core | L | S07–S08, S13–S17; immediate local completion and asynchronous waits both correct; real YooAsset minimal scene passes |
| P4 | D6/D8 | Optional cloud coordinator, atomic business-data/baseline application and metadata-only acknowledgement; login/scope switching, guest import/first cloud save/conflict/cross-scope switch records, mutually exclusive Applied/Aborted outcomes; reference backend implementation and actual adapters | P1-core, P2 | L | S18–S21, S30–S35, S67–S70; server idempotency, Import/Abort races, and interruption recovery have integration evidence beyond client flags |
| P5 | D0/D3/D7/D8 | P5-orders: split Ads/Purchases/Entitlements, one intent/Dispatching commit, original-owner verification; local binding or atomic server ownership/fulfillment; shared recovery and rights reconciliation. P5-hybrid: authoritative business adapters, post-migration purchasing, new-order disablement and compatible rollback | Kernel: P1-core/P2; business fulfillment: P3-domain; Hybrid also needs P4 | L | S09–S12, S27–S28, S36–S39, S61–S64; pre-callback exit/account switch and reset/migration-evidence integration; IAA/Hybrid/IAP-only integration; consistent spending and business outcomes |
| P6 | D0/D9 and integration | Fixed consumer/adapter/serialized-asset regressions; composition, recovery and migration integration; remove unsafe transitional APIs; bilingual docs/API baseline and RC | All P1–P5 units, including P1-config | L | Applicable logic/integration cases S01–S39 and S41–S70 complete; freeze API/SPI and rules after integration; P7 consolidates platform evidence |
| P7 | All | Isolated-platform, store sandbox and actual-backend acceptance; channel ownership/deferred approval, sync interruption and Import/Abort race validation; minimum-device performance/package data; migration and compatible rollback drills; publish support matrix/evidence | P6 | L | S40 and every promised release configuration pass, including applicable S61–S70 actual-adapter evidence; missing required capabilities block stable release; completion criteria met |

P3-domain owns domain entry points/local batches; P3-life owns resource/UI/FSM lifetimes and can start local fixes/tests without waiting for persistence redesign. P4 session/cloud/migration work follows P1-core and P2 rather than all of P3. P5-orders can validate its kernel on P2; business fulfillment integration waits for P3-domain. P5-hybrid also integrates actual P4 identity/migration before accepting new purchases from migrating users. P1-config proceeds independently after the P0 toolchain decision and passes before the first changes to its configuration/schema, without blocking unrelated save/lifecycle work. Each unit delivers its safeguards and tests; P6 joins every unit before freezing the baseline. Start platform validation in owning units and consolidate evidence in P7; record design/test IDs, interface/data effects, and rollback instructions for each implementation.

Deliver the five protocol additions below rather than adding test names while deferring foundational contracts. P0 drafts every contract, P2 establishes versioned data layouts, and P6 freezes public baselines after integration.

| Protocol boundary | Design constraint | Owning phases and prerequisites | Acceptance |
|---|---|---|---|
| Original purchase owner | D3: one intent/Dispatching commit; bind before local grants, or bind/grant in one server transaction | P0 channel capabilities; P2 recovery-record storage; P5 order integration | S61–S62 |
| Progress-reset retention | D1/D3/D8: retain commerce/migration evidence; unresolved operations block reset | P2 category retention and default Preserve; P5 combined order/migration validation | S63–S64 |
| First format import | D1: resume Prepared; Committed prohibits reimport | P2 independent import record, source hash, candidate and completion watermark | S65–S66 |
| Cloud sync baseline | D1/D6: commit data and baseline together; acknowledgement does not change business content ID | P2 envelope metadata; P4 coordinator/backend idempotency | S67–S68 |
| Migration termination | D8: exclusive Applied/Aborted outcomes; early Abort persists a tombstone | P0 backend contract; P4 client recovery and actual backend integration | S69–S70 |

| Stage | Required safeguards and principal files | Additional exit criteria |
|---|---|---|
| P0 | G01–G10 rule/error inventory; confidence/severity boundaries; schema toolchain choice; validation-runner skeleton and isolated-test design; misuse/legal-usage fixtures | Every G rule maps to implementation layer, stage, and tests; planned checks are not described as active protection; runtime/editor budgets fixed |
| P1 | P1-core: G05/G06 actual profile/provider checks, explicit replacement/freeze, G10 basic runner/diagnostics. P1-config: minimal schema/manifest generation, check mode and skill corrections | Core accepts S49/S50 and basic runner; config accepts basic S59 generation/check. Block only dependent changes; no unrelated minimal-profile blockers; missing configuration/wrong providers cannot ship; unexecuted checks report Blocked/NotRun |
| P2 | G03/G04: SaveService/SaveableModel/SaveInstaller; lifecycle, reload, key-collision import, scoped reset, serializer capabilities and mutation templates | S45–S48; invalid calls have no side effects; custom serializers and late registration remain supported |
| P3 | G01/G06/G07/G08: InventoryModel/EconomyService, Game shop/config validation, ConfigService, UI/Presenter, Pool, FSM; corresponding rules and legal/illegal fixtures | S41–S42, S51–S55; reject invalid debits/returns/self-waits; preserve explicit free offers, shared waits and external navigation queues |
| P4 | G09: HttpService and identity/cloud adapters; origin/redirect policy, immutable request context, idempotent endpoint contracts | S56–S57; no cross-origin credential forwarding or cross-account retries; unknown results recover under the original owner |
| P5 | G02: product catalog, Monetization entry points, internal confirmation contracts, ad-reward plans/scopes | S43–S44; zero store calls without fulfillment prerequisites; accepted historical orders remain recoverable |
| P6 | G10: semantic analyzers, Sources/ConfigSource generators, Tools runner, relevant Skills/AGENTS/bilingual examples; integration of prior-phase rules | S58–S60; every G rule has meaningful invalid/legal fixtures; reproducible generation, isolation/reporting/false-positive handling accepted; no global rule disablement |
| P7 | D9 on the production support matrix; retain artifact profile/rule versions, runtime protection, and overhead evidence with RC | S40 and applicable platform S41–S60; required blocked/unexecuted checks cannot pass; only development tracing may be stripped |

Update diagnostics/scaffolds in their owning phases, with complete consistency acceptance in P6; do not leave examples broken until the end. Default rule severities follow D0 compatibility governance. Later blocking rules need explicit applicability and migration rather than silently breaking supported valid builds.

P1-config establishes minimal generation and corrects skills before related configuration/schema changes; guidance follows each API change. P6 verifies full generation/guidance consistency. Hand-editing generated code is not a transitional workflow, and unfinished generation cannot block unrelated repairs.

## 13. Acceptance cases

| ID | Scenario | Required outcome |
|---|---|---|
| S01 | Missing/empty/corrupt primary with valid backup | Recover correctly; never overwrite good backup with corrupt primary |
| S02 | Exception/truncation/process interruption at each write/flush boundary | Complete old or complete new snapshot, never mixed model generations |
| S03 | Persisted write reports failure; cached read-back succeeds | No reapplication; cached reads cannot authorize payment confirmation |
| S04 | Revision changes during saving; autosave failure | New state remains dirty; future autosave still runs |
| S05 | Interrupted import, corrupt/future new format, unknown entries, empty inventory | Retry import safely; no stale resurrection, dropped entries, or repeated initial grant |
| S06 | Interrupted DeleteAll, late cloud callback, restart | Reset epoch/tombstone survives; old state does not return |
| S07 | Termination around claim commit boundaries | Claim and reward either both present or both absent |
| S08 | Double tap, failed preparation, stale draft, throwing subscriber | No duplicate reward; notification failure cannot undo commit |
| S09 | Unknown SKU, missing handler/transaction ID, same ID with different SKU | Remains pending, no grant or confirmation |
| S10 | Purchase and two recoveries concurrently target same order | One reward application, consistent fulfillment result |
| S11 | Confirmation failure/restart/UI close after commit | Confirm-only retry; UI lifetime cannot erase returned successful transaction |
| S12 | Replay an old order after 100+ orders; custom NoAds SKU | No FIFO-induced regrant; entitlement and order share a commit |
| S13 | Dispose during load; Clear/Trim interleaved with prewarm | Leases return to baseline; no late instances or Root recreation |
| S14 | Cancel one shared waiter | Other waiter succeeds; eventual cleanup remains correct |
| S15 | Additive cancel/unload failure/duplicate load; post-dispatch Single cancel | Handles remain tracked; actual outcome and retryable cleanup explicit |
| S16 | Presenter factory/OnBind failure; work completes during closing animation | No leaked instance; OpenToken canceled when close starts |
| S17 | Enter/Exit failure, secondary cleanup failure/timeout | No partial Tick; all cleanup attempted; safe recovery or explicit Faulted |
| S18 | Push false/exception/offline/restart | Pending sync survives; complete same/newer snapshot retried |
| S19 | C created while B uploads | C remains pending; old response cannot replace newer acknowledgement |
| S20 | Remote CAS conflict with unsynced local changes | Retain both; no default overwrite or device-clock arbitration |
| S21 | Old scope/epoch callback; NullCloudSaveSync | No cross-scope contamination; Null has no requests/retry jobs |
| S22 | Upgrade framework with fixed, unmodified game consumer source | Compiles within the support window; success/failure/cancellation, defaults and event ordering preserved; immediate/delayed completion both correct |
| S23 | Upgrade fixed custom adapters and model subclasses | No new mandatory members break consumers; declared SPI behavior remains compatible and capability versions diagnosable |
| S24 | Old Prefab/Scene/FrameworkSettings, enums and fields | References/GUIDs preserved, fields migrated, no silent default changes; dependency versions reproducible |
| S25 | Remove module, save, reinstall; future schema and empty data | Retain unknown entries, migrate on reinstall, no repeated initial grant; unsupported data never replaced by defaults |
| S26 | Minimal profile physically omits unselected UI/Config/Network implementations; full preset | Both compile and boot; missing required dependencies fail clearly; no upward/cyclic assembly references |
| S27 | Native IAA without payment SDK, online auth or cloud adapters | Guest saves/gameplay work; zero payment/online-auth/cloud initialization or requests; ads work independently |
| S28 | IAP-only without ad SDK; LiveOps without UI; other dependency-valid combinations | Applicable compositions compile/boot/shut down; no unrelated boot/tick/build callback or settings blocker |
| S29 | Production type exists but is unselected; duplicate providers, missing dependency, optional SDK init failure | Validate actual composition with reasons; configuration fails early, temporary optional failure limits its feature |
| S30 | Upgrade native guest IAA and bind an account without cloud data | Preserve progress and accepted assets with one import; purchases require ready ownership/migration |
| S31 | Bind guest data to an account with cloud data | Retain both and expose conflict; no sum, overwrite or repeated initial grant without explicit policy |
| S32 | Terminate at every migration persistence/remote/cross-scope switch boundary; lose remote response | Query the same migrationId and finish switching; uncertain outcomes keep source assets frozen; no repeated import |
| S33 | Old ad/order/cloud/business callbacks arrive during account switch/logout | Scope/session/epoch checks hold; rewards/orders retain original ownership; no new-account pollution; subscriptions rebound |
| S34 | Same guest source changes migrationId or targets multiple accounts | Server source ownership prevents repeated import beyond request-ID deduplication; queryable rejection/completion retained |
| S35 | WeChat/Douyin auth-code refresh, user switch, first cloud enablement | Stable player identity, isolated namespaces, idempotent creation, no redundant guest-binding flow |
| S36 | Authoritative grant/spend succeeds but response is lost; repeated request or stale receipt | Grant/debit and business outcome commit once; queryable receipt; no local duplicate increment or authoritative-version rollback |
| S37 | Disable/re-enable new purchases, attempt payment removal, compatible binary rollback | Pending orders recover and rights remain readable; retain deduplication/migration evidence; exclude old-format binaries |
| S38 | Restore purchases, refund/revoke, duplicate/out-of-order entitlement results, offline | Converge by authoritative version; explicit offline policy; no consumable regrant; real sandbox reconciliation for supported categories |
| S39 | Move legacy IAA economy to authority; replay ordinary cloud save | Explicit legacy-asset acceptance, one import; saves cannot overwrite authoritative ledgers or resurrect revoked rights |
| S40 | Promised platforms/compositions, actual adapters and minimum devices | Traceable versions/builds/test evidence; package/startup/GC/save/migration/shutdown meet P0 budgets |
| S41 | Zero balance with `[coin:0, coin:10]`, duplicate IDs, overflow, blank IDs, mixed valid/invalid batches | Validate completely before commit; rejection changes no balance/dirty/event/storage; valid duplicates aggregate correctly without truncation |
| S42 | Negative prices, explicit free offers, duplicate config IDs, bad references, NaN/Infinity, partial remote failure | Invalid export/load fails; free policy works; retain complete old config; readers cannot mutate published config |
| S43 | New purchase without handler/known product, caller-specified type or direct confirmation; unknown historical orders | Reject new purchase before store calls; unsafe business entry points fail compilation/rules; retain historical orders without confirmation |
| S44 | Duplicate ad callbacks, failed reward preparation, UI close, post-commit presentation exception, restart | No duplicate reward within declared scope; no partial preparation effects; presentation cannot undo grant; no invented restart recovery without queryable evidence |
| S45 | Repeated/concurrent initialization, reload while dirty, writes before ready, calls after disposal | Coalesce initialization without losing live progress; explicit reload follows protocol; wrong timing causes no writes; late registration loads only its model |
| S46 | Legacy player/player.bak collision; stale scope/epoch reset; query cloud deletion after local reset | Preserve ambiguous import originals pending mapping; wrong-owner reset has no effect; local reset is not reported as completed cloud deletion |
| S47 | Unsupported default DTO fields/missing serialization declaration; custom serializer supports Dictionary | Intended persistent schema fails registration/build if unrepresentable; custom capabilities pass non-default roundtrips without flagging valid transient fields |
| S48 | Controlled mutation without manual MarkDirty, another change during capture, recovery/default installation | Real mutations advance revision and persist automatically; preserve newer dirty state; recovery/initialization creates no fake business changes/notifications |
| S49 | Boot without settings, production class present but Mock selected, invalid unselected test profile, wrong platform | Production validates actual composition; unrelated assets cannot block valid IAA/minimal profiles; internal-test artifacts cannot pass as production |
| S50 | Duplicate UI/state/config registration, explicit Replace, registration after freeze, concurrent parse failure | Diagnose both origins; replacement only before freeze; no partial configuration publication; supported late save registration succeeds through its dedicated path |
| S51 | Required-TArgs window opened without arguments, invalid dynamic call, mismatched Prefab/View | Provable errors fail compile/build; dynamic calls reject before side effects; valid arguments and declared remote asset paths remain usable |
| S52 | Double plain-pool return, cross-pool return for identical address, stale rental returned after reuse | No duplicate stacking, foreign count changes or destruction; old rental cannot release current ownership |
| S53 | Clear with active instances, throwing return callback, access to disposed lease | Active dependencies remain retained; ownership/cleanup stays traceable; actionable development diagnostics with production correctness guards |
| S54 | Read token after close, old task arrives after reopen, SDK callback on wrong thread | Closed context is canceled; old tasks cannot adopt new generation; adapters marshal to main thread and assertions identify misuse; purchase recovery outlives UI |
| S55 | Enter/Exit self-wait interleaved with valid external transitions | Provable self-wait diagnosed/rejected, indirect failure recoverable; deferred navigation/external queues work without global concurrency rejection |
| S56 | Sensitive default headers on foreign absolute URL/cross-origin redirect; valid same-origin/public requests | Unauthorized origins receive no credentials; reject redirects without guaranteed safety; valid requests still work |
| S57 | Change account/headers/payload between retries, retry without idempotency protocol, lose response | Old operation never changes owner; captured payload/operationId remain fixed; no unsafe automatic write retry; query unknown outcome under original owner |
| S58 | Forbidden APIs, alias/fully qualified layer bypass, bad registration, discarded critical results; legitimate adapters/tests/Forget/local suppression | The assigned compiler/registration/semantic checks catch invalid fixtures without rejecting valid scope; actionable diagnostics; global disablement/unexplained suppression cannot masquerade as passing |
| S59 | Generate after source-schema change, regenerate, hand-edit output, outdated skills/examples invoke deprecated entry points | Deterministic output with preserved GUIDs; non-writing check detects drift; generated code/skills/bilingual examples match compiled contracts |
| S60 | Missing required isolated target, Editor lock, wrong SDK/Unity, missing results, test cleanup and unexpected sync changes | Blocked/unexecuted never pass; no killed Editor, removed lock or damaged main-project data; cleanup limited to test namespace; reject unsafe overwrite with differences |
| S61 | Single intent/Dispatching commit fails or is uncertain; exit after persistence but before SDK call | Default successful path makes one intent commit before SDK invocation; zero SDK calls without confirmed persistence; unknown outcomes remain recoverable without repurchase; UI cancellation retains intent; external preorder extensions separately test recovery boundaries |
| S62 | A pays and exits before callback; B logs in or another device queries pending; local binding/fulfillment or server transaction interruptions | Verifiable orders retain A; unresolved ownership never grants/confirms or binds to B; local binding is not fulfillment proof; server ownership/deduplication/grant/receipt share one transaction without a client reservation write; each mode binds one owner and prevents duplicate grants within its declared scope |
| S63 | Reset and replay a Fulfilled order awaiting confirmation; reset with unfulfilled/uncertain orders | Retain deduplication, paid rights, and ownership; fulfilled orders only reconfirm; unresolved orders reject reset without reset effects; gameplay epoch cannot change transaction identity |
| S64 | Reset after completed format/guest migration; remove and reinstall owning modules | Retain Committed watermark, consumed sources, terminal receipts, and unknown protected records; no repeated source import or initial grant |
| S65 | Valid Prepared then truncated first candidate; source changes; candidate succeeds before Committed record | Matching sources resume the same importId/candidate; valid candidates only finish completion records; changed sources/ambiguous records enter RecoveryRequired, without repeated initial grants |
| S66 | Committed import watermark with both new-format slots corrupt, valid legacy keys, or failed legacy cleanup | Never reimport stale keys or create default saves; enter recovery/reconciliation; cleanup failure cannot undo completed import |
| S67 | Interrupt downloaded data/baseline commits at every boundary; migrate downloaded schema locally | Recover matching data/baseline pairs without download echoes; migrations changing synchronized content retain the remote baseline and explicitly create pending content |
| S68 | Metadata-only upload acknowledgement, failed/uncertain persistence, C created while B uploads, late old receipt | No new syncContentId or endless upload from acknowledgement; acknowledge B while C remains pending; no newer-baseline regression; backend writes identical retried content once |
| S69 | Abort before Import, including unknown server ID; lost Abort reply; late old Import | Durable Aborted prevents all late-import asset writes; NotFound/timeouts never thaw; client persists terminal receipt before thawing; new migration captures fresh source under a new ID |
| S70 | Import before Abort, competing requests, local Applied-receipt/switch interruptions | Exactly one irreversible terminal state; Abort returns original Applied receipt; source stays frozen until switching completes; target imports once; local cancellation cannot reverse remote outcome |

Retain every S01–S70 scenario, reusing storage/channel fault fixtures and parameterizing interruption points and fulfillment modes rather than building separate recovery frameworks per case. S08/S43 also verify that precondition rejections before acceptance/submission create no operation record and local claims reuse claim keys/commit recovery. S50/S58 use G10's assigned compiler, registration, or semantic enforcement layer without requiring duplicate implementations.

Use three validation levels: logic/fault-injection EditMode, UI/boot/scenes PlayMode, and actual platform storage/SDK acceptance. The fake store must separate buffered and persistent data and simulate successful writes returning failure. Save/Confirm call-order assertions alone are insufficient.

S41–S60 verify rejection of invalid usage and continued success of valid usage. Assert model/dirty state, storage, SDK calls, events, pool counts, and request identity rather than exceptions alone. Committed or uncertain external effects recover through D1/D3/D8 rather than pretending reality rolled back. Intentionally non-compiling fixtures belong in isolated analyzer/compiler tests, not normal game assemblies. Analyzers/Editor validation do not require production reflection; separately measure check time, false-positive handling, and production guard overhead.

S61–S70 verify protocol persistence order and recovery, not just result enums. Assert SDK counts, owner/transaction bindings, retained records, actual asset changes, business content IDs/sync request counts, and unique server terminal states. At every persistence/network boundary cover both no effect and committed effect with lost response; restart from durable storage rather than test memory. Test both Import/Abort arrival orders and races against a transactional backend. Missing promised channel ownership/recovery capabilities are blocked, never skipped and counted as passed.

Use Unity 2022.3.62f3. Never batchmode a project open in desktop Editor; use verified-safe isolated projects/worktrees. Keep WeChat/Douyin SDKs separate. All EditMode/PlayMode tests need zero failures. Run MiniGameAssetValidator with zero stripping/resource violations and verify Release salt/Mock policy. Payments need store sandbox acceptance; cloud needs real-backend acceptance, each reported separately.

Measure representative save size, serialize/write latency, peak allocations, pause-save latency, mini-game package size, and transition resource baselines. Fix budgets in P0 using minimum target devices and real platform limits; Editor averages are not device acceptance.

Do not exhaust the module powerset. Maintain minimal, full, IAA, Hybrid, IAP-only and declared dependency-boundary compositions; cover every module physically absent/installed/reinstalled at least once, adding focused cases for new required dependencies. Record applicability and evidence paths by platform × composition × adapter version × product/authority mode. Unexecuted is not passed. Run contracts/fault injection in CI and archive device/store/backend evidence against the release candidate.

## 14. Documentation and completion

When a phase changes public APIs, update the relevant English/Chinese module READMEs, CHEATSHEET, FEATURE_COOKBOOK, ARCHITECTURE, and TROUBLESHOOTING_AND_QA sections, including migration examples and deprecated APIs. Preserve existing valid behavior assertions.

D9 also maintains AGENTS, project Skills, compilable examples, generators, and the rule catalog. Rules reference contracts/tests; guidance cannot require hand-editing generated files or using deprecated unsafe entry points. Rules/examples follow the tested contracts rather than becoming a second independent API authority.

The first stable release must meet all these completion criteria:

1. Promised D0–D9 capabilities have implementation, recovery, and acceptance evidence. Complete promised IAA-to-Hybrid paths and module compositions before release rather than defer necessary capability to breaking patches.
2. Game APIs, adapter SPIs, model extensions, serialized data, and Unity assets have frozen baselines, support windows, and migration instructions; fixed consumer/extension regressions pass.
3. Identity, migration, cloud sync, and authoritative operations have runnable reference integrations and actual evidence for promised platforms/adapters. Interfaces plus mocks do not complete delivery. Individual games still configure production services, credentials, and products; that responsibility cannot conceal missing framework implementation.
4. Publish stable/experimental/unsupported status with target versions and evidence. Missing required P0 commitments block the corresponding stable release scope; relabeling them experimental does not complete this plan. Payments require sandbox acceptance; cloud/migration require backend and cross-device acceptance.
5. Bilingual docs, examples, migration and compatible-rollback instructions match behavior. Applicable acceptance covers the original six reliability areas and added compatibility/migration/modularity cases; performance and resource budgets pass.
6. G01–G10 safeguards and S41–S60 invalid/legal-usage acceptance are complete. Production retains data/ownership protection and rules are not globally disabled. Unified reports trace profiles, source/rule/tool versions, execution scope, and evidence; required Blocked/NotRun items prevent release approval.
7. Each of the five protocol additions connects contracts, durable implementation, recovery, and S61–S70 acceptance. Complete applicable logic/integration cases before the P6 freeze and promised platform/channel/backend evidence in P7. Purchase ownership, reset retention, initial import, sync baselines, and termination proof cannot be deferred to breaking post-release repairs.

This revision changes planning documents only and does not claim implementation or passed tests. The pre-existing `IPlayerSession.cs.meta` is outside this documentation revision's file scope.

Implementation addendum: P1-core minimal boot/full-preset assembly separation is implemented. A physically trimmed project passes 3/3 pipeline/container tests and both full projects pass 72/4. Sessions, capability checks and shutdown coordination remain open in P1-core; see implementation status.
