# HCGF Troubleshooting & Cross-Role QA Checklist

English | [简体中文](TROUBLESHOOTING_AND_QA.zh-CN.md)

Fast-lookup diagnostic dictionary for **Engineers & AI Coding Agents**, paired with 1-page pre-commit/pre-release checklists for **Artists**, **Designers**, and **QA** on lean teams without a dedicated Technical Artist.

---

## 1. Engineering & AI Agent Troubleshooting Dictionary

| Symptom / Error Message | Root Cause | Exact Fix |
|---|---|---|
| `VContainerException: No such constructor` or `MissingMethodException` in WebGL / IL2CPP build | IL2CPP `ManagedStrippingLevel.High` stripped a DI service's parameterized constructor (`[Preserve]` on a `class` only keeps its default parameterless constructor!). | Annotate the **parameterized constructor directly** with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`, and run `HCGF -> Validate Mini-Game Assets`. |
| `SaveableModel` properties always read as `0` / `false` / default values | State was read inside a constructor or `IInitializable.Initialize()`, **before** `SaveBootStep` (`BootOrder.Save = 300`) ran `ISaveService.LoadAll()`. | Read initial hydrated values inside `IGameEntry.OnBootCompletedAsync` or `Presenter.OnOpenAsync`, or subscribe reactively via `Observe()`. |
| `InvalidOperationException: Duplicate SaveKey '...' detected` | Two `SaveableModel<T>` classes returned the same `SaveKey` (often from copy-pasting a model file). | Assign a globally unique `SaveKey` (e.g., `"game.<feature_name>"`). Never rename keys that have already shipped to production. |
| `InvalidOperationException: Already continuation registered, can not await twice` | Two concurrent callers awaited a `UniTask<T>.Preserve()` (`MemoizeSource<T>`) before it completed. | Share in-flight async creation via `UniTaskCompletionSource<T>` + `.Task.AttachExternalCancellation(ct)` (as implemented in `UIService` and `GameObjectPool`). |
| WebGL crashes with Emscripten `abort()` / `RuntimeError: unreachable` on `UniTask` cancel or save check | `PlayerSettings.WebGL.exceptionSupport` was set to `None`, causing managed `OperationCanceledException` / `try-catch` to abort WASM. | Open the platform project from `HCGF → Sync to Target Platforms` to set `WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly`. |
| Chinese characters render as blank spaces or `□□□` boxes in WebGL Mini Games | Unity WebGL cannot fall back to OS fonts, and built-in `LegacyRuntime.ttf` has zero CJK glyphs. | Use a static subset `TMP_FontAsset` (+ optional `WX.GetWXFont` fallback) or assign a CJK font to `TemplateUISettings.customFont`. See [ASSET_AND_YOOASSET_GUIDE.md](ASSET_AND_YOOASSET_GUIDE.md). |
| Window opens visually, but buttons do not respond to clicks | 1. Custom `ViewBase` prefab root is missing `GraphicRaycaster` or `CanvasGroup`; or<br>2. A full-screen decorative `Image` above it left `raycastTarget = true`. | Ensure prefab root has `Canvas + GraphicRaycaster + CanvasGroup`, and uncheck `Raycast Target` on non-interactive images/texts. |
| `[HCGF] SDK Conflict Detected` error dialog or broken WebGL build | Both WeChat (`WX-WASM-SDK-V2`) and Douyin (`com.bytedance.starksdk`) SDKs exist in the same Unity project. | Keep trunk `Assets/` free of mini-game SDKs; use HCGF → Sync to Target Platforms in the main project. |
| Headless Unity CLI fails with `"another Unity instance is running with this project open"` | Desktop Unity Editor holds a single-instance lock on the trunk directory. | Never run `-batchmode` against an open trunk directory; run CLI tests against `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame`. |

---

## 2. Non-Coder Collaboration Cards (Lean Hybrid-Casual Teams)

### 2.1 Artist Delivery Checklist (5 Rules Before Git Commit)
1. **Raw Masters Outside `Assets/`**: Put `.psd`, `.blend`, `.max`, `.aep`, and uncompressed `.wav` masters in `Sources/ArtSource/` — never inside `Assets/`.
2. **Sub-Assets vs Prefabs**: Import textures, materials, meshes, and compressed audio into `Assets/Game/Art/`; place reusable UI/VFX prefabs in `Assets/Game/Shared/Prefabs/` or `Assets/Game/Features/<Name>/Prefabs/`. Never create `Resources/` folders.
3. **Texture Budgets**: Disable **Read/Write Enabled**; clamp UI icons/sprites to `<= 1024px` and atlases/lightmaps to `<= 2048px`; trim transparent borders to reduce mobile overdraw.
4. **Audio Budgets**: Short SFX (`<= 2s`) -> `Decompress On Load` + **ADPCM**; long BGM (`> 2s`) -> `Streaming` (App) / `Compressed In Memory` (WebGL) + **Vorbis** (Force To Mono recommended for mini-games).
5. **UI Window Prefab Root**: Every window prefab root must carry `Canvas` + `GraphicRaycaster` + `CanvasGroup`, with top HUD bars placed inside a `SafeAreaFitter` child container.

### 2.2 Game Designer Checklist (Configs & Levels)
1. **Config Source of Truth**: Edit spreadsheets/JSON under `Sources/ConfigSource/`, run `python3 Sources/ConfigSource/export_configs.py` and then `--check`; schemas and manifest bindings come from `schema.json`. Never hand-edit generated C# or manifest YAML.
2. **Zero-Code Currency/Item Expansion**: Add new currencies, keys, or shards by defining new string IDs in config tables (`EconomySettings.initialItems` / `ShopConfigTable`) without asking engineers to modify framework enums.
3. **Level Scene Safety**: Place level prefabs in `Features/Gameplay/Levels/` or level scenes in `Features/Gameplay/Scenes/`. **Never drag gameplay `.unity` scenes into `File -> Build Settings`** (that bloats the `< 4 MB` first package and fails the build guardrail).
4. **Live A/B Tuning Keys**: Document every `IRemoteConfigService` key default value alongside its baseline table value so offline players always get sane fallbacks.

---

## 3. QA Pre-Release Device & Mini-Game Acceptance Matrix

Run these **8 high-risk scenarios** on real iOS & Android devices (inside WeChat / Douyin apps and native APK/IPA) before signing off a release:

| # | Test Scenario | Pass Criteria |
|---:|---|---|
| 1 | **Cold Start & Weak-Network Retry** | Enters `HomeState` in `< 3s` on 4G/Wi-Fi; toggling airplane mode during boot retries cleanly without hanging at 0%. |
| 2 | **Swipe-Kill Persistence (`AppPauseEvent`)** | Claim daily check-in or upgrade hero, immediately background the app/mini-game and swipe-kill the host app; reopen and verify zero progress rollback. |
| 3 | **Rewarded Video Early Close vs Full Complete** | Closing a rewarded ad early grants **nothing** and restores BGM (`AudioListener.pause == false`); watching to completion grants the exact reward once. |
| 4 | **Post-Rewarded Interstitial Grace & `NoAds`** | Watching a rewarded ad resets interstitial cooldown (when configured) so player is not hit with back-to-back ads; purchasing `NoAds` suppresses all interstitials & banners immediately and across restarts. |
| 5 | **Capsule & Notch Safe Area** | On iPhone Dynamic Island / Notch and WeChat/Douyin Portrait mode, top-right capsule menu never overlaps currency counters, close buttons, or red-dot badges; returning from background (`OnShow`) preserves layout. |
| 6 | **Overnight Background Resume (`LiveOps`)** | Leave mini-game in background across daily reset time (or advance test server clock + background/foreground); Daily Check-In and Daily Quest red-dots refresh automatically without restarting. |
| 7 | **iOS Low-Memory Survival** | In a Development build, tap `GM -> [System] Trigger LowMemory Trim` 5 times during gameplay -> lobby transitions; zero missing sprites, zero audio mute lockups, and stable memory (`< 350 MB` on iOS mini-game). |
| 8 | **Platform-Specific Review Gates (Douyin & Release)** | On Douyin: Sidebar entry navigates to sidebar and unlocks reward upon sidebar relaunch; `< 3s` round handles recorder gracefully. On Release package: GM pill is completely absent and `Validate Mini-Game Assets` passes with `0` errors/warnings. |

## Snapshot persistence migration

The save service now requires a ready player session and a confirming snapshot store. Related claims/rewards must use a detached SaveBatch and check the three-state commit result; old raw-KV cloud adapters are rejected. Progress reset preserves commercial and recovery records. See the [Save module](../Packages/com.hcgf.framework/Runtime/Save/README.md) for recovery, import watermarks and test storage isolation. Related business changes must use the current domain entry points, not separated claim/reward callbacks.


## CI and verification entry points

The source workflow [config-generation.yml](../.github/workflows/config-generation.yml) runs config, dependencies, Python tools/backend and JS bridge checks on GitHub Ubuntu for pushes/PRs (job `check`). [unity-candidate.yml](../.github/workflows/unity-candidate.yml) manually runs Unity verification (job `candidate`); PR code does not automatically execute on the local runner. Both request read-only repository permissions. Passing CI does not establish branch protection; do not require the Unity job on every PR without an available runner.

Provision a clean disposable checkout matching the requested SHA, licensed Unity 2022.3.62f3, Python and separate WeChat/Douyin SDK projects. Set `HCGF_VERIFICATION_ROOT`, review/apply isolated sync, then confirm zero pending changes. Besides isolated caches, the root `Library/PackageCache` must contain pinned UniTask, VContainer, test-framework, NUnit, R3.Unity and YooAsset packages; missing packages fail composition verification. Never batch an open developer project, delete locks or kill user Editors.

Use a repository-scoped ephemeral runner labeled `self-hosted,macOS,hcgf-unity-2022`: one job then unregister, no persistent service. Credentials stay in ignored storage, never Git/reports. Jobs execute as the local OS user; a disposable checkout is not a security sandbox. Manual dispatch requires the workflow on the default branch; before merging, existing runs can be rerun.

```sh
python3 Sources/ConfigSource/export_configs.py --check
python3 Tools/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
# After provisioning and syncing isolated projects:
python3 Tools/verify_minigames.py test
python3 Tools/verify_minigames.py validate
python3 Tools/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verify_cloud_protocol.py
python3 Tools/verify_combinations.py
python3 Tools/verify_starters.py --mac-player
python3 Tools/verify_profile_workflow.py
python3 Tools/verify_minigames.py export
```

See the [reference backend](../Tools/reference_backend/README.md) for startup, test flags and protocols. Tests start/stop loopback services with independent temporary storage and never clear global PlayerPrefs. The Unity workflow uploads structured reports/XML even on failure, excluding databases/tokens. `IsolatedProjects/VerificationLogs/` is local evidence; shared acceptance needs commit-associated CI artifacts or release archives, not inaccessible local paths alone. Queued jobs, missing/empty XML, skips, partial matrices and unexecuted checks never pass. NotApplicable requires explicit configuration evidence.

### Semantic guardrails and developer tools

HCGF001 rejects threads/blocking; 002 game SDK bypass; 003 direct game PlayerPrefs; 004 discarded critical results; 005 directly identifiable lifecycle navigation; 006 legacy IAP callback business entry; 007 missing typed window arguments. Aliases and qualified names are symbol-bound, with explicit Editor/test/legitimate-adapter scope; ordinary Forget is not banned. Only a same-line `// hcgf-allow HCGFxxx: reason of at least 20 characters` allows a recorded local exemption, with no global bypass. Indirect self-waits use deadlines, Faulted state and retained cleanup; arbitrary call graphs are not statically proven.

If WeChat CLI `automation_game_action` returns `canvas not found` for Unity, retain CLI screenshots/logs and use native window input from fresh screenshots (a 1-pixel drag has triggered buttons successfully). Do not patch SDK/canvas IDs to fabricate success. Check Home, Gameplay, Result, return and FSM logs step by step. For an unresponsive simulator/blank debugger, reopen only the test project and establish fresh screenshot/console baselines; repeat evidence collection after refresh/export. Pause acceptance requires observing lifecycle events and recovery, not a click after timeout.

## Reliability regression acceptance requirements

S01–S70 retain scenarios and expected outcomes as requirements, not a claim that every scenario passed or a duplicate index of test names. Consult framework/template/game Tests, `Tools/tests`, `Tools/reference_backend`, `Tools/composition_fixtures` and contract fixtures for implementations/evidence. S09–S12, S18–S21, S27, S30–S39, S43, S61–S63 and S67–S70 include simulated/reference-protocol evidence; real-provider/backend/cross-device portions remain open. S22–S24 have contract-compatibility evidence; S40 lacks minimum-device/real-channel acceptance; S54 has window/generation protection but lacks production SDK wrong-thread callback acceptance. The [release guide](PLATFORM_SDK_AND_RELEASE.md) owns release boundaries.

| ID | Scenario | Required observable outcome |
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
| S40 | Promised platforms/compositions, actual adapters and minimum devices | Traceable versions/builds/test evidence; package/startup/GC/save/migration/shutdown meet the budgets in the [release guide](PLATFORM_SDK_AND_RELEASE.md) |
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

Fault injection covers both no effect and committed-but-response-lost outcomes. Verify persisted restart state, assets/owners, SDK call counts, events and terminal receipts, not just exceptions/enums. S41–S60 cover rejected misuse and valid extension paths; S61–S70 cover original ownership, reset retention, first import, sync baselines and Import/Abort races. Fixed consumers/models/adapters/serialized fixtures stay unchanged when implementation changes. API text, compilation and mock success do not replace behavior, device durability or channel-sandbox acceptance.

## Repeatable save measurements

`python3 Tools/verify_minigames.py test --suite EditMode` writes `snapshotTimings` in each platform check in `report.json`. Compare matching SDK, Unity version, backend and payload size on the same host. Each case alternates 64 or 256 KiB of ASCII data, warms up four times and records 100 complete draft and commit cycles with signing. The file backend includes synchronous flushes to a temporary A/B store. Percentiles use nearest rank. A null allocation value means the runtime did not report a usable counter. Keep timing separate from correctness gates. Profile actual saves, host quotas, GC and frame stalls on minimum supported devices before release.

On macOS run `python3 Tools/verify_starters.py --mac-player` for the neutral host, seven new combinations (including Excel), six classic starters, the saved wheel prefab across Editor processes and both v1 and v2 player upgrades with simulated purchases, stopped sales, restore and restart. For a single template use `--case merge` without `--mac-player`. Development players do not establish mobile device or store acceptance.

Fresh copies can default to desktop. Mini-game tests, asset validation, protocol checks and exports explicitly target WebGL. The contract checker also requires the installed SDK adapter assembly and its platform define. Recompile for WebGL if either is missing.


### Initialization and platform troubleshooting

- On a template conflict inspect the file and `Tools/host-seed.json`. Never rehash customized game code to bypass the guard. Framework template changes require review of the matching SHA-256 values and tests from a clean checkout.
- Track `game-profile.json` for identity and modules and `game-platforms.json` for targets. Keep platform copies and local `.hcgf` recovery records out of version control.
- Framework maintainers can run `python3 Tools/verify_config_menu.py` to exercise JSON, Excel, Classic Levels and no-table projects in isolation. It checks read-only validation, export repair and script reload. Batch mode verifies the source path without opening a file manager.
- `Tools/verify_profile_workflow.py` drives the Editor wizard in a temporary copy and tests selection, reload, additions and deletions. SDK checks need provisioned SDK workspaces. Without Android Build Support it verifies Android file synchronization only.
