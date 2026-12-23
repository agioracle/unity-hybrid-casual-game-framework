# Testing and Verification

[简体中文](TESTING.zh-CN.md)

Use this guide to choose the right checks for a change, run HCGF's automated verification suites, interpret contract diagnostics, and audit acceptance scenarios `S01`–`S70`. It serves both game developers testing an initialized project and framework contributors running full regressions.

## Choose checks by change type

| What changed | Required checks |
|---|---|
| Game feature, UI, state, or reward | EditMode tests, PlayMode tests for Boot/UI/scenes, and **HCGF → Validate Mini-Game Assets** in the game copy. |
| Config tables, schema, or localization | Run the exporter, `export_configs.py --check --bindings`, and PlayMode startup check after Boot. See [CONFIG_PIPELINE.md](CONFIG_PIPELINE.md). |
| Assets, pools, or scenes | PlayMode lifecycle tests and **HCGF → Validate Mini-Game Assets** in affected targets. See [ASSET_AND_YOOASSET_GUIDE.md](ASSET_AND_YOOASSET_GUIDE.md). |
| Starter templates or host files | `Tools.tests.test_host_skeleton`, `Tools/tests` unittest suite, `verify_creation.py`. |
| Package dependencies or pinned assets | `verify_dependencies.py`, `verify_sample.py`, and `verify_combinations.py`. |
| Framework runtime APIs or contracts | `verify_dependencies.py`, `verify_sample.py`, `verify_combinations.py`, and `verify_contracts.py` on compiled isolated workspaces. |
| Cloud sync, HTTP, or purchase protocol | `Tools/reference_backend` tests and `verify_cloud_protocol.py`. |
| WeChat / Douyin SDK or mini-game export | `platforms/minigames.py test`, `validate`, `export --fresh`, `verify_contracts.py`, and `verify_creation.py --case generated --case workflow`. See [PLATFORM_SDK_AND_RELEASE.md](PLATFORM_SDK_AND_RELEASE.md). |
| Release candidate or pre-tag sign-off | Full Unity candidate workflow (`.github/workflows/unity-candidate.yml`) including `verify_creation.py --release-zip`. |

## Game-level checks

In an initialized main game or target platform copy, run these checks inside Unity:

1. Open **Window → General → Test Runner** and run **EditMode** tests.
2. Run **PlayMode** tests whenever startup, UI, scenes, config loading, or save/purchase flows change.
3. Run **HCGF → Validate Mini-Game Assets** (`MiniGameAssetValidator`). It checks IL2CPP DI constructor annotations (`[Inject]` / `[Preserve]`), DI boundary leaks (`IObjectResolver` / `IContainerBuilder`), default save salts, release mock policies, build scenes, stray `Resources/` folders, textures (>2048 px or Read/Write enabled), and long uncompressed audio.
4. Repeat validation in each affected target platform copy after syncing.
5. For a Create Game regression, change the startup text in the main game, export the configuration and sync. Export each affected target with High stripping. Check the game name and new text in its developer tool simulator. Record the console and screenshot separately from Editor test results.

**Rules:**
- Never run Unity `-batchmode` against a project currently open in an Editor, the clean authoring root, or checked-in `Samples/`.
- Never kill a user's Editor, delete `Temp/UnityLockfile`, or clear global `PlayerPrefs`.

## Framework source and protocol checks

Run these from an **uninitialized** framework root without starting Unity. Full coverage requires Python 3, `openpyxl` and .NET SDK (see [CONFIG_PIPELINE.md](CONFIG_PIPELINE.md)), Node.js for the JS bridge test, and loopback network access for the reference backend. Inspect any skipped tests explicitly.

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
```

## Unity regression runners

All Unity runners below execute from an **uninitialized** framework root on macOS with Unity Hub `2022.3.62f3` installed. Each stages disposable projects so the authoring checkout stays clean.

### Sample and contract regression

[verify_sample.py](../Tools/verification/verify_sample.py) runs dependency checks, sample config `--check`, EditMode, PlayMode, asset validation, and [verify_contracts.py](../Tools/verification/verify_contracts.py) (which also compiles the first three `csharp` blocks of both [FEATURE_COOKBOOK.md](FEATURE_COOKBOOK.md) and [FEATURE_COOKBOOK.zh-CN.md](FEATURE_COOKBOOK.zh-CN.md)).

```sh
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_sample.py --target wechat --export
python3 Tools/verification/verify_sample.py --target ios
```

Flags: `--target {wechat,douyin,ios}`, `--sdk-root <dir>` (donor `IsolatedProjects` parent), `--export` (requires `wechat` or `douyin`), `--keep-project`.

### Creation, module management, and player upgrade

[verify_creation.py](../Tools/verification/verify_creation.py) generates fresh games and runs their PlayMode, EditMode, and asset checks:

```sh
python3 Tools/verification/verify_creation.py --case host --case standard
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only --case tables-only --case localization-only
python3 Tools/verification/verify_creation.py --mac-player
```

- **Default cases** (when `--case` is omitted): `host` (camera-only scene, wizard, host assets), `standard` (JSON table reload + manifest binding), `full` (all modules; on macOS also verifies development adapters block a Release build), `no-config` (no local tables), `xlsx` (Excel + quests + ads + manifest binding), `daily` (check-in + toast + tables only), `offline` (ads + flying rewards without local config), and `store` (IAP + localization only; injects a purchase probe rejecting `remove_ads`, buying two `test_credit` items, and checking restart recovery).
- **Explicit-only cases** (pass via `--case`): `tables-only` and `localization-only` (one local service each), `remote-only` (Remote Config without tables/localization), `modules` (adds quests, localization, and services via Manage Modules then reloads Boot), `config-menu` (tests `json`, `excel`, and `none` config menus), `workflow` (in-place initialization + multi-target sync; if Android Build Support is missing, records Android as file-sync only), `generated` (fresh mini-game projects with SDK activation; accepts `--target {wechat,douyin}` and `--export`), and `ios` (exports and compiles an unsigned arm64 Release Xcode project).
- **`--mac-player`**: builds a macOS player for an IAA game, runs guest save, upgrades to hybrid (`upgrade_game.py --cloud`), and verifies resume and restart ownership.
- **`--keep-project`**: retains temporary projects for debugging.

### Four-platform Create Game regression

Run from the clean framework root with a trusted source ZIP containing the shared YooAsset collector and platform settings fixes. Unity 2022.3.62f3 needs Android, iOS and WebGL Build Support. If Android support lives in a separate Editor of the same version, add `--android-unity <Unity-executable>`.

```sh
python3 Tools/verification/verify_four_platforms.py --release-zip /path/to/candidate.zip
```

The runner selects all four platforms in one Unity wizard session, runs full PlayMode tests and asset validation in the main game and all four copies, then changes and exports the startup text and invokes **Sync All**. It checks on-disk profiles, collector GUIDs and local files before reopening, then verifies the new text and requires zero updates and deletions on the next sync. See `IsolatedProjects/VerificationLogs/four-platforms-*/`. This Editor check runs without mini-game SDKs. Verify SDK exports and devices separately.

### In-place creation from a Release ZIP

Run against a trusted GitHub **Source code (zip)** archive or a committed local `git archive` (the runner executes code inside the archive):

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip
git archive --format=zip --prefix=HCGF/ --output=/tmp/hcgf-candidate.zip HEAD
python3 Tools/verification/verify_creation.py --release-zip /tmp/hcgf-candidate.zip
```

Each case extracts a fresh project, runs **HCGF → Create Game** in place, removes the probe, and executes all PlayMode, EditMode, and asset checks (reusing only the package cache from the first case). The default matrix covers the 7 non-host cases (`standard`, `full`, `no-config`, `xlsx`, `daily`, `offline`, `store`); `store` omits the injected purchase probe in ZIP mode. Repeat `--case` for a subset. With no kits selected, `Assets/Template/Modules` is absent and documentation/skill link tests still run.

### Phase 6 source ZIP exercises

Run from the clean host with trusted archives. The first two cases run in candidate checks. The final exercise needs a checkout containing the historical commit.

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/candidate.zip --case onboarding --case upgrade
python3 -m unittest Tools.tests.test_profile_workflow -k upgrade -v
git archive --format=zip --prefix=HCGF/ -o /tmp/hcgf-guest.zip aaecb25
python3 Tools/verification/verify_creation.py --release-zip /path/to/candidate.zip --case upgrade --guest-zip /tmp/hcgf-guest.zip
```

- **6C and 6A** Run Samples `Cookbook_AllFiveOutcomes` and the contract checks. `onboarding` removes Samples from the JSON and no-config games and wires the [cookbook](FEATURE_COOKBOOK.md). Require exactly one failure in `reward-*-omitted.xml` from `GameEntry` resolving `ScorePresenter` without `ScoreReward`. After repair, check assets and DI. `recovery` runs the complete L3 example. `open` checks that automatic recovery updates the open window. `first` checks cancellation, retry after rejected storage, repeated taps and reopen. After adding ads, `cold` reads the synthetic save in a new process and `starter` reruns the stock Boot test. Automation cannot establish beginner completion times.
- **6B** `upgrade` runs `upgrade_game.py` from a separate clean extraction of the candidate ZIP. Compare `*-composition.json` for direct creation, in-place addition and the `--cloud` copy. The latter two branches must preserve identity, salt, game code, table sources, GUIDs and bindings and migrate the same guest save. Lose confirmation after granting ad removal. Require one dispatch, one confirmation retry before the second Boot finishes and an idempotent manual recovery. The copy must pass offline addition and the documentation EditMode test. Only the historical fixture models a maintainer repairing broken Samples and workflow links after refusal. Inspect `report.json` for each manual edit and `upgrade-plan.json` for differences and exclusions. Python controls cover synthetic Douyin input recovery and rejection without a historical baseline.
- Inspect `IsolatedProjects/VerificationLogs/creation-*/report.json`, logs and XML. The focused cases report `fullMatrix` as false. Run the seven default ZIP cases separately. Samples `requestedCompilations` must include the checked assemblies, fixed consumer and both cookbook compilations.

### Physically trimmed combinations

[verify_combinations.py](../Tools/verification/verify_combinations.py) compiles and tests 12 physically trimmed Unity projects (`utility-ai`, `rewind`, `simulation`, `core`, `iaa`, `local-config`, `custom-assets`, `merge`, `iap`, `liveops`, `online`, `hybrid`):

```sh
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid
python3 Tools/verification/verify_combinations.py
```

Flags: `--list`, `--case <name>` (repeatable), `--keep-project`.

### Architecture regression for phases 0–3, 4A–4C, 5A–5C and 6

Run from the clean host. First run the full `verify_combinations.py` and desktop `verify_sample.py`. Set `COMBINATIONS` and `SAMPLE` to their respective evidence directories from this run. Omit both arguments for source controls alone. Unity evidence then reads `NotRun`.

```sh
python3 Tools/verification/verify_architecture.py --combinations "$COMBINATIONS" --sample "$SAMPLE"
python3 Tools/verification/verify_creation.py --case standard --case no-config --case ads-only --case hybrid
python3 Tools/verification/verify_creation.py --case host --case modules --case full --case authors --case score
```

- `architecture-*/report.json` records input hashes, duplicate generation of four Shared plans and bootstrap sources, standalone .NET controls and named behavior checks. Run separately for baseline and candidate, keeping each XML set. Input fingerprints must match the current sources and desktop environment. XML hashes must match the original report. Rerun missing or stale evidence in the corresponding checkout. Compare plans and case outcomes, naming expected script differences. Desktop Samples also retains `core-inventory.json`. Review potential serialized fields manually.
- Gameplay controls cover undo, redo and one checkpoint for 1,024 merge cells, one revive via `run-1:revive:100` after reaching 137, and idle reward `ore:10000` taking the balance from 10 to 20. IAA checks `reward-1` without purchasing. Hybrid checks `sku.noads` and cloud composition. Samples rejects replay against a synthetic in-memory v3 save and separately verifies 50 to 150 coins, quest progress of 1 and claim history after restart.
- `*-providers.json` compares fully qualified contract and implementation names, including the storage override. Separate checks verify the four selections and their dependencies. Check readiness and live sales eligibility separately. `--case authors` publishes `score` and `wallet` in disposable copies, compares both windows with CLI metadata, selection and errors, checks registrations, assembly references and GUIDs in `author-equivalence.json` and runs both startup paths. Both modules are test fixtures.

- The contract report uses `baselineCount` for frozen entries in the compiled assemblies and `apiCount` for the current signatures. Compare `apiSha256` with the same checker, target and assembly set. Also inspect `removed`, `newRequired` and fixed consumer compilation for compatibility. The architecture check verifies the digest and category counts of `core-inventory.json`.

#### Capability and ownership checks

| Observation | Expected result |
|---|---|
| Ads omitted | No catalog entry or service. No dispatch |
| Unsupported placement / initializing / busy | `Unavailable` / `Initializing` / `Busy`. Do not open another impression |
| Optional probe absent | Show unknown. Keep the selected service. A mandatory provider readiness check still applies |
| Pending purchase / sales stopped | New sales report `RecoveryRequired` / `Disabled`. Recovery stays available for a ready owner and channel |

- `AdsReliabilityTests` exercises task and callback adapters with cancellation, duplicate and late delivery, rejection and retry. Each expects three shows, three main-thread results and six audio notifications. These fixtures cannot establish SDK behavior on devices. Separate interstitial cases cover cancellation before and after dispatch and cooldown after close. The service must initialize the same instance that shows the ad.
- Compare `HCGF_BOOT` in the generated XML with `bootOrder` in the provider report. Verify platform before consumers, session before save, login and store recovery after save in the hybrid fixture, and entry last. Check stop before drain and a retry from the first failed waiter. The window test repeats 100 open/close cycles. Check one notification while open and zero after closing. Storage read errors must produce zero writes. Recover an ambiguous write and reload the same commit.
- Compare all four fields for the eight `OfflineRegenClock_Boundaries` cases with the original implementation. The standalone compiler inputs are in `compiler.json`. Both forbidden references must fail with `CS0246`. Inspect `replay` in the architecture report for the JSON checkpoint during cooldown and 12 fixed 0.25 s steps. The two paths compare all state fields at every step. Unity checks the actual agent with the same food and timing.

### Save and commerce substitution checks

- Run the full matrix and Samples above. In `online` and `hybrid`, `AccountSaveSubstitutionSurvivesLostReceiptSwitchAndRestart` runs the custom provider without a concrete registration. Base-only, transient or split saves must fail at container construction.
- Check unknown capacity, insufficient space and failed intent writes. The last two must never dispatch. Exercise rejected and uncertain reward writes, UI close and restart with the same operation ID. Expect one impression and one settlement. An unpersisted callback cannot prove success after restart.
- Run `python3 Tools/verification/verify_cloud_protocol.py --desktop`. A temporary Samples copy uses UnityWebRequest and a local SQLite reference server. Drop the HTTP connection after import commits and verify the frozen guest and query by original migration ID. Also drop the purchase response after fulfillment and switch from A to B during verification. Confirm B has no order or grant. Return to A with sales disabled and compare the original attempt, local balance and server revision after replay. This covers only the local desktop protocol.

### Post-level interstitials

Run these checks with `verify_sample.py`. Count provider show calls. A denied request dispatches zero times and an eligible request once. `Dismissed` can mean a policy skip or the close of a displayed ad.

| Entry | Ad removal, remote switch and game gate | Cooldown | Readiness and denial |
|---|---|---|---|
| Platform `IAdsService.TryShowInterstitialAsync` | None | `Time.realtimeSinceStartupAsDouble` and `interstitialCooldownSeconds` return `Cooldown` while active | Checks initialization, shutdown and contention first. Calls direct display after cooldown |
| Platform `IAdsService.ShowInterstitialAsync` | None | Skips the cooldown check. Normal close still updates the platform clock | Uninitialized, stopped or unavailable provider returns `NotReady`. An occupied slot returns `Failed` |
| Kit `IMonetizationService.TryShowInterstitialAsync` | Checks shutdown, ad removal, remote switch and `interstitialGate` in order. Denial returns `Dismissed` | UTC seconds from `ITimeService` and `interstitialMinIntervalSeconds` return `Cooldown` while active | Calls direct platform display once, retaining readiness checks without stacking the platform cooldown |

- The platform updates its clock on `Rewarded` or normal interstitial close. The kit anchors on normal interstitial close and, by default, reward commit. On rollback the kit moves the anchor to the current time. Both default intervals are 45 seconds. A first request can show even with an 86400-second interval. By default, a watched reward also starts kit cooldown if the write fails.
- Reentry from the game gate or readiness probe must produce only one show. Shutdown, ad removal or remote denial during the gate must produce zero. Cancellation or shutdown during audio interruption must restore audio with zero shows. After cancellation of a dispatched wait, shutdown still waits for the host callback.
- `MonetizationReliabilityTests` checks local rules with a missing remote service or key. Remote enablement cannot override ad removal or a game denial. After a reward, roll the clock from 1000 back to 900. Expect denial at 944 and eligibility at 945. Cancellation before dispatch prevents display. After dispatch it only ends the wait.
- `PostLevel_*` and `AdsReliabilityTests` compare the three entries. The sample skips `post_level` on a first-level win or loss, no settled outcome, a claimed reward for this outcome, or unavailable session or save. From level 2 repeated taps dispatch once and wait for the host to close. An unavailable or throwing provider still lets the player return home without another ad.

### Disabling and reinstalling scoring

Run `python3 Tools/verification/verify_creation.py --case score` from the clean host. The runner adds scoring offline to a no-config game. After playing and disabling scoring, it copies the project inputs and test store without Library. It moves the kit, three game feature folders and metadata out of Unity and restores the original profile, installer and three assembly definitions byte for byte. Offline installation sources stay outside Assets. Each state runs two Boot cycles through `StarterPlayTests.BootInteractAndReload`, including the startup screen and awaited shutdown. The test store carries guest identity and snapshot slots between processes. Each boot adds one ticket to the wallet for a final balance of 12.

| State | Expected behavior |
|---|---|
| `enabled` | Merging two ones scores 2. Unequal levels fail. Reopening shows 2. Reset, then score 10 for 600 idle seconds |
| `headless` | Remove the score UI, address and registration. The best rises from 10 to 11 |
| `run-only` | Omit progress registration. Both games still score. Even a run of 20 leaves the saved best at 11 |
| `disabled` | Keep sources but omit consumers and progress registration. The wallet remains writable without changing the entry |
| `trimmed` | Run the copy without the kit, consumer sources or score DLL. Wallet writes retain the old record |
| `restored` | Preview and add the same kit offline via `manage_modules.py`. Restore game files and metadata. Read 11 and raise it to 14. A lower score on reload keeps the best |

After each shutdown a fresh `SnapshotJournal` reads the test store. Check both slots, ownership, reset epoch and all entries. The test key `score.best` uses a distinct module ID, schema 2, progress reset and local-only storage to catch defaulted metadata. EditMode tests also cover a lost write acknowledgement, recovery, a reset while the model is absent, a different module attempting to claim the key, and reinstallation.

Inspect the store digest chain, records and file differences in `score-lifecycle.json`. Compare the trimmed copy against the pre-install game and the restored copy against the enabled game. Check all Assets and the game profile except the temporary test driver and its metadata. With progress enabled, rejected writes must retain the previous value until retry. Dropping the kit reference from `Game.Features` must produce `CS0234` in both consumers. Contracts and assets are checked after reinstallation. Roll back by removing wiring while keeping keys, assembly names and metadata. Use isolated copies only. Keep recovery services available for outstanding orders.

### Feature boundaries and reward use cases

Run the full architecture regression and inspect `consumers` in its report. Each of the four groups lists the matching cases from the same XML evidence. Count each execution once.

- Merge rejects horizontal pairs across row boundaries and unequal levels without losing the previous undo and reloads all 1,024 cells from one checkpoint.
- Idle spans three boots. Starting at 7 ore, 600 seconds produce 10 and the bonus credits just that 10. Persist the mine’s paid interval with its production. The balance stays at 27 through rollback, clock catch-up and login replay, then reaches 28 after the next minute. This policy belongs to the mining fixture. Ordinary energy regeneration still resets its anchor on rollback.
- Runner crashes at 137. Dismissing the ad leaves the run intact. Success restores 100 and replay and restart leave one revive. The next run at the same checkpoint needs its own receipt.
- Combat keeps an active rental through memory pressure and rejects a stale return after reuse across results. A missing quest service fails before display. Reject or interrupt the write for a 50-coin win. The original balance remains until recovery. One generation then contains 150 coins, a claim flag, one quest increment and one history entry. Restart from a copy made before acknowledgement and check that replay writes nothing. Change the outcome or reset while reading policy and expect zero shows. Unrelated recovery must not unlock an in-flight button. Closing or superseding the window preserves an earned reward.

The `ContractCheck.cs` self-test compiles valid and invalid usage and checks the rule, path and lines. `HCGF008` uses `Assets/Game/Features/<Name>/` and bound symbols to locate direct peer access within and across checked `Game.*` assemblies, including aliases, fully qualified names and extension methods. Public interfaces, composition roots and contracts outside feature folders, tests and generated code are excluded from peer checks. Game.Core assembly references are checked separately.

### Result decisions

Run `Decision_*` with `verify_sample.py`, then run the full `verify_combinations.py` matrix including idle mining. Pass both report directories to `verify_architecture.py`.

| Opportunity | Rule and outcome |
|---|---|
| Open a winning result | Offer only an opt-in reward. Skip if claimed or `result.reward_enabled=false`. Ad removal still allows opt-in rewards |
| Open a non-tutorial loss | Offer the shop only for an authenticated player without ad removal, a configured `remove_ads` product and confirmed new-sale readiness. `result.offer_enabled=false` hides this entry. The purchase service controls sales and recovery independently |
| Tap Continue | Evaluate `post_level` only if no other entry was tapped. Apply ad removal, remote controls and frequency as above. Skip when inspection is unsupported |
| Stale result, owner change or reset | Match outcome ID, win or loss, base amount, session generation and save epoch. Reject old requests even when the ID is reused |

All three switches default to enabled. The pure `ResultDecision.Choose` and `WhenReady` return one `Action`, `Reason` and `PolicyVersion` (`result-v1`). This version describes entry selection. Persistent reward terms belong to 5C. Inspection grants nothing and places no order. Inject stops during final readiness and audio callbacks and expect zero provider shows. Closing UI must preserve observed rewards. Legacy facades can only be checked at handoff, with no guarantees about their internal callbacks.

Verify zero shows for a zero bonus, multiplication overflow, a wallet filled during the final probe (also lower the live multiplier and check capacity against the accepted bonus) and a retained receipt for the same result after reset. Replace the result during prior settlement or stop during guard capture and expect no new show. Attempt nested orders in channel readiness and budget callbacks. Expect zero orders from inspection and one from explicit purchase. Reset during catalog lookup, confirm an old quote after reset or buy owned ad removal again and expect no new order. Fill the wallet during playback, disable new rewards and lower the multiplier. Expect `PendingRecovery` with the original ID. Free enough space and verify one credit for the confirmed amount and one show in total.

`IdleTests` uses production and the original claim ID to decide on an offline bonus. Zero production skips. A player can double 10 ore. Replay leaves 20 and a single reward record. The fixture copies only the actual pure policy source from the sample and fingerprints that input.

### Run-start ad policy

Run these checks from the clean host with .NET 10 and openpyxl for Excel.

```sh
python3 -m unittest Tools.tests.test_config_generation -v
python3 Tools/verification/verify_creation.py --case standard --case xlsx --case tables-only --case localization-only --case no-config --case remote-only
python3 Tools/verification/verify_sample.py
```

Creation probes modify only disposable tests. Repeat exports, check bindings and read selected services after two boots. Unselected services must be absent. Skip export without tables. Remote-only must start without fetching. The Excel test changes the sample workbook rate and checks export and round-trip conversion.

`Policy_IssuedRunFreezesUntilNextAttempt` starts offline at 3× and switches to 5× during play. With 10 base coins each, the two runs credit 30 and 50 including base grants. An emergency stop in run two must add no impressions. Check clearing, expiry and rollback, plus owner changes, reset, retry after failed settlement and order recovery during a sales stop.

Claiming the previous reward must preserve the first numbered run and its policy. For indeterminate settlement only successful recovery publishes the original rate. Disable ads in the final readiness callback and fail the switch read separately. Neither case may start an impression. Creation checks match the full Boot and reload test name and both English and Chinese binding paths and translations.

### 5C settlement and recovery

Run `verify_sample.py` above and the architecture regression. Inspect EditMode `Promise_*` and `Policy_ReloadedPromiseIgnoresLiveQuoteAndNeverRepeatsClaim`, plus PlayMode `Promise_PopupShowsTotalAndRequiresChangedOfferConfirmation` and `Policy_ReopenedClaimNeverUsesTodaysQuote`.

- Start with 90 coins, change 3× to 5× and copy the snapshot after the 10-coin base grant. Restart and replay twice. The original total stays 30. A conflicting replay must never write. Expect 120 coins and one quest increment on success, 100 and no increment on refusal. The next 10-coin run offers 40 extra. Reopen a 4× claim after switching to 9× and expect 40.
- Construct old records with the original v3 through v5 fields. Separate enriched imports cover explicit zero, historical amounts, rates and traceable revisions. Unknown dispatch stays pending. Requote only with proof of no dispatch. A changed price requires another click. Rejected or indeterminate confirmation writes allow zero impressions.
- Inject failures before dispatch and after provider success separately. Only the original operation may recover. Interrupt, replace the result, reset and stop sales. Verify no repeated impression. Exercise missing callbacks and throwing providers. The mock cannot query a receipt across processes.

- Omit the external ID list from a legacy fixture. After replacement the previous ID must still reject a second base grant. Re-login before the save rebind must expose no prior price and authorize no new request.
- Test definite refusal separately from provider failure. Only the former permits retry at the original price. After `Failed` or an exception, reopen and restart. The show count stays at one. A reservation alone cannot grant anything.
- After observed success, inject an unrelated pending save, a rejected reward write, a replacement result and an emergency stop. Use `IObservedRewardRecovery.RetryObservedReward` with the original ID to retry settlement only. A missing observation, wrong ID or owner change must never trigger another ad.

### 5B diagnostics and desktop performance

Timing defaults to off in the Editor and development builds. Pass `-hcgfTimings` on desktop for startup or set `HCGF.Core.Log.TimingsEnabled` on the main thread. With Debug installed, use Toggle Timings and Print Timings under System. Disabling clears the buffer. Re-enabling creates a new run ID. Earlier batches can still recover, but their completions do not affect the new buffer or its counters. Release builds stay off. Call `Log.TimingReport()` on demand for the latest 128 records. Group by run and request. Each line contains request number, stage, result and ticks. Divide ticks by header hz for seconds. dropped counts overwritten records and missing counts failed captures. A missing record cannot establish a write outcome.

Boot includes Entry. Entry ends when the entry point returns. The Player separately waits for the Home play button to become interactable. Follow Edit, Copy, Prepare, Copy, Encode, Write, optional Recover and Notify. The copies protect the committed snapshot and the next write. Notify measures post-commit callbacks. A failed callback cannot undo a confirmed write. Check the commit result before any retry. Nested spans must not be summed. Run the architecture command above with both directories and inspect `lostAckDiagnosis`. One of five writes randomly loses its acknowledgement. The parser matches Write Indeterminate, Recover Committed and a single notification for the same anonymous request. It stops the clock before checking the injected position. lookupUs measures only automated lookup in microseconds.

Use a trusted, separate pre-change framework tree on an idle Mac with matching Unity, hardware, power, thermal, cache and network conditions.

```sh
python3 Tools/verification/verify_performance.py --baseline /path/to/pre-change-framework
```

Use identical Samples content and settings on both sides. Only disposable copies build the two headless Development Players. By default, each comparison runs five pairs in alternating order for same-version noise, baseline versus candidate and candidate off versus on. Use `--pairs 10` for a larger repeat. Each launch uses empty memory storage and fresh temporary files. Measure 100 cached Home close/reopen cycles, 1,000 gameplay frames and 100 commits per size and store at 64/256 KiB in memory and on disk. Check actual boot and write records against the requested timing mode. Reopen every store with a new service and verify the final commit ID and payload outside the timed loop. The simulation step is 1/120 s. Durations use wall time. Frame allocations include the engine, game and probe. They cannot establish framework-only allocations. Startup uses a fresh process with OS caches intact. Package bytes sum local app files. Measure cold caches, warm resumes, GPU, target devices and release packages separately.

Read the protocol, per-run JSON and report in `IsolatedProjects/VerificationLogs/performance-*/`. The primary metric is 256 KiB file P95 from Edit through synchronous commit. Apply roadmap section 5. Positive deltas indicate improvement. Review (exit 2) requires a recheck for primary control noise above 5%, primary improvement below 10% or fewer than 80% improving pairs, other median regressions over 5% or unknown allocations. Zero baselines use absolute differences. Measured covers only this desktop workload.

### Provisioned SDK, contracts, and cloud protocol

Complete [PLATFORM_SDK_AND_RELEASE.md](PLATFORM_SDK_AND_RELEASE.md) SDK setup and sync review first. Compile the isolated SDK workspaces before running contracts.

```sh
python3 Tools/verification/platforms/minigames.py check
python3 Tools/verification/platforms/minigames.py test
python3 Tools/verification/platforms/minigames.py validate
python3 Tools/verification/platforms/minigames.py export --fresh
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --case generated --case workflow
```

- [platforms/minigames.py](../Tools/verification/platforms/minigames.py): actions `check`, `plan-sync` (`--plan`, `--keep-settings`), `apply-sync` (`--plan`), `test` (`--target {all,wechat,douyin}`, `--suite {all,EditMode,PlayMode}`, `--filter`, `--timeout-seconds`, `--unity`), `validate`, and `export` (`--fresh`).
- [verify_contracts.py](../Tools/verification/verify_contracts.py): binds Unity's compiled `.rsp` inputs with Roslyn (without launching Unity), checks rules `HCGF001`–`HCGF008`, compiles fixed consumer fixtures and cookbook blocks, and compares public API/SPI against `Tools/verification/contracts/api-baseline.json`. Never pass `--write-candidate` during normal verification.
- [verify_cloud_protocol.py](../Tools/verification/verify_cloud_protocol.py): starts `Tools/reference_backend/server.py` with `--allow-test-login --allow-test-faults` on a local SQLite database and runs `UnityWebRequest` protocol acceptance in both SDK workspaces.

## Contract diagnostics (`HCGF001`–`HCGF008`)

Verified from [ContractCheck.cs](../Tools/verification/contracts/ContractCheck.cs). Fix violations instead of suppressing them; a reviewed inline exemption requires `// hcgf-allow HCGF00X: <reason of at least 20 characters>` on the flagged line.

| Code | Scope | What it catches | Fix |
|---|---|---|---|
| `HCGF001` | All inspected assemblies | `Thread` constructor/`Start`/`Sleep`, `Task.Run`/`Wait`/`WaitAll`/`WaitAny`/`Result`, or `*Awaiter.GetResult`. | Use PlayerLoop `UniTask`/`await`. |
| `HCGF002` | `Game.*`, `HCGF.Template.*` | Direct `YooAsset`, `WeChatWASM`, or `TTSDK` usage. | Program against HCGF contracts (`IAssetService`, `IPlatformService`, etc.). |
| `HCGF003` | `Game.*`, `HCGF.Template.*` | Direct `UnityEngine.PlayerPrefs` calls. | Persist state through scoped `SaveableModel<TData>`. |
| `HCGF004` | All inspected assemblies | Discarded `OperationResult` or `SaveCommitResult` (bare expression, `_ = ...`, or `.Forget()` on a `UniTask` of those types). | Inspect the returned result, including `PendingRecovery`, before proceeding. |
| `HCGF005` | All inspected assemblies | Calling `HCGF.Core.FSM` `ChangeStateAsync` inside `EnterAsync` or `ExitAsync`. | Call `DeferStateChange` instead. |
| `HCGF006` | `Game.*`, `HCGF.Template.*` | Direct invocation of `HCGF.Platform.IIapService`. | Use `IPurchaseService` and its recoverable ledger. |
| `HCGF007` | All inspected assemblies | Calling single-type-argument `HCGF.UI` `OpenAsync<TPresenter>` for a presenter implementing `IPresenter<TArgs>`. | Call `OpenAsync<TPresenter, TArgs>(args)`. |
| `HCGF008` | Game features and Game.Core | Using another feature’s implementation or referencing higher layers from Game.Core. | Use a `Game.Core` contract or committed event. Inspect the reported source and line. |

## Evidence, pass criteria, and CI

All verification runners write logs, NUnit XML, and `report.json` under `IsolatedProjects/VerificationLogs/` (or `IsolatedProjects/VerificationLogs/<HCGF_VERIFY_RUN>/` when `HCGF_VERIFY_RUN=<run_id>-<attempt>` is set).

**Pass criteria:**
- Process exits with code `0` and `report.json` (plus any nested run reports) reports `"status": "Passed"`.
- Every NUnit XML exists, is non-empty, and has `result="Passed"`, `total > 0`, `passed == total`, `failed == 0`, and `skipped == 0`.
- Unfiltered SDK EditMode suites include `WeChatSdkEditModeTests` or `DouyinSdkEditModeTests` for the matching target.
- Asset validation completes with `0 error(s)`.
- For ZIP runs, verify `archiveSha256` and `fullMatrix`. Compare `snapshotTimings` only across matched payload, storage, and hardware.
- Keep SQLite databases, credentials, and raw process arguments private. Report `Blocked`, `NotRun`, and partial runs separately.

**CI workflows:**
- Source CI (`.github/workflows/config-generation.yml`) (`push`, `pull_request` on `ubuntu-latest`): installs Python 3.12, .NET 10, `openpyxl==3.1.5`, and Node 20, then runs the six source and protocol commands above.
- Unity candidate verification (`.github/workflows/unity-candidate.yml`) (`workflow_dispatch` on self-hosted macOS `hcgf-unity-2022`): verifies `HCGF_VERIFICATION_ROOT` is clean at `GITHUB_SHA` with an empty `plan-sync` diff, runs source checks, `minigames.py test`/`validate`, contracts for both SDK workspaces, cloud protocol, combinations, sample, architecture controls, creation (`ads-only`, `hybrid`, `authors`, `config-menu`, `modules`, `remote-only`, `tables-only`, `localization-only`, `--mac-player`, `--release-zip`, `generated`, `workflow`), and `minigames.py export --fresh`, then uploads reports, test XML, the Core inventory, provider mappings, kit comparisons and generated bootstrap scripts for that attempt.

## Acceptance scenarios (`S01`–`S70`)

These IDs define required framework behavior independent of execution status. Inject faults both before mutation and after durable commit with a lost response; restart and compare owner, balances, ledger, notifications, and provider call counts.

### Local snapshots and rewards

- **S01** Corrupt the primary record; recover a valid backup without overwriting it.
- **S02** Interrupt every write and flush; restart with one complete generation.
- **S03** Lose the write result; cached reads alone never prove fulfillment.
- **S04** Change revision during save or fail autosave; keep new changes dirty.
- **S05** Interrupt migration or load unknown/future data; preserve unknown records and avoid repeated starter grants.
- **S06** Interrupt reset and deliver an old cloud response; respect the new epoch and tombstone.
- **S07** Stop the process just before or after a claim; persist both claim and reward or neither.
- **S08** Double-tap, fail preparation, or throw in notification; reject stale drafts and grant at most once.

### Orders and entitlements

- **S09** Refuse to confirm an unknown SKU, missing handler, empty transaction ID, or one ID reused across different products.
- **S10** Race purchase with concurrent recovery; observe a single fulfillment.
- **S11** Close UI after fulfillment and fail confirmation; retry confirmation alone.
- **S12** Replay an old order after 100 more and test a custom no-ads SKU; keep durable entitlement evidence.

### Assets and lifecycle

- **S13** Dispose or trim a pool during prewarm; do not install late objects.
- **S14** Cancel one shared waiter; other waiters still complete.
- **S15** Cancel scene loading and fail additive unload; preserve ownership and prevent duplicate loads.
- **S16** Fail presenter creation or binding; clean partial UI and ignore late work during close.
- **S17** Fail state entry, exit, and cleanup; surface faults and deadlines without losing ownership.

### Cloud progress

- **S18** Fail push, disconnect, and restart; unsent progress remains retryable.
- **S19** Edit during upload; an earlier acknowledgement cannot mark newer progress clean.
- **S20** Force a CAS conflict with local changes; preserve both candidates without trusting device time.
- **S21** Switch scope or use null sync; reject stale callbacks and false success.

### Contracts and trimming

- **S22** Compile the fixed game consumer unchanged.
- **S23** Compile fixed adapters and model subclasses unchanged.
- **S24** Deserialize existing scenes, prefabs, settings, and enum values without drift.
- **S25** Remove a module, save, and reinstall it; retain its records while absent and protect data from newer schemas.
- **S26** Physically trim optional implementations; boot minimal and preset projects independently.
- **S27** Run anonymous native ads with no login, store, or cloud dependencies.
- **S28** Build IAP without ads; build and run LiveOps without UI dependencies.
- **S29** Inject missing, duplicate, or unselected providers; report actual availability after initialization fails.

### Migration and provider integration

- **S30** Bind guest progress to an empty account once; enable purchases only after migration.
- **S31** Bind to an existing account; require explicit resolution without silent overwrite.
- **S32** Interrupt migration around receipts and scope switch; resume the original operation.
- **S33** Deliver ad, store, and cloud results after logout; never credit the next player.
- **S34** Change migration ID or destination; reject duplicate imports from one guest.
- **S35** Rotate platform login codes, change user, and enable cloud; isolate identities.
- **S36** Lose fulfillment or spend responses; reconcile the original receipt idempotently.
- **S37** Stop and resume sales; preserve recovery on removal attempts and rollback.
- **S38** Restore, revoke, and refund out of order; handle duplicate and offline observations.
- **S39** Move offline balances to authority explicitly; reject paid-asset replay through cloud.
- **S40** Run each promised combination on minimum devices against delivery budgets.

### Validation and registration

- **S41** Sum duplicate item IDs before checking balances; reject blank IDs, invalid amounts, overflow, and invalid bundles without partial debit.
- **S42** Reject invalid prices, duplicate IDs, broken references, and nonfinite values; test explicit free offers.
- **S43** Require catalog-defined purchase types and handlers; prevent manual confirmation of unknown orders.
- **S44** Replay ad callbacks around close and restart; persist observed reward intent once.
- **S45** Race initialization, dirty reload, and disposal; reject premature and late writes.
- **S46** Verify a new guest ignores unscoped keys and backups; exercise key collisions with explicit import enabled; reject stale reset requests and distinguish local reset from cloud deletion.
- **S47** Round-trip nested DTOs; unsupported fields require an appropriate custom serializer.
- **S48** Mutate without manual dirty flags and during capture; keep the expected revision when reloading.
- **S49** Break Boot settings or select a mock despite production code; inspect the active configuration.
- **S50** Reject duplicate registrations and replacements after the registry freezes; test late save model registration and atomic configuration loading.

### UI, resource ownership, and API boundaries

- **S51** Open without required arguments or with the wrong View; fail without leaving a window.
- **S52** Double return, cross pools, or return a stale rental; protect the current renter.
- **S53** Clear active pools and trigger an exception during recycling; preserve ownership and reject access to disposed leases.
- **S54** Reopen before old work returns; reject stale tokens and route SDK callbacks to the main thread.
- **S55** Queue external transitions during lifecycle callbacks; avoid self-wait and preserve valid requests.
- **S56** Test authenticated cross-origin URLs and redirects; keep credentials local and permit safe requests.
- **S57** Change account, headers, or body between retries; never blindly repeat a non-idempotent request.
- **S58** Check semantic diagnostics through aliases and qualified names; retain valid adapter and test cases.
- **S59** Change the schema, regenerate twice, and modify the output by hand; detect drift and stale commands in the documentation.
- **S60** Remove SDK inputs, lock editors, or omit XML; block safely without killing processes or clearing user data.

### Recovery and competing receipts

- **S61** Fail intent or `Dispatching` persistence and exit before SDK calls; reconcile before retry.
- **S62** Change owners before the payment callback; resume only under the original owner across devices.
- **S63** Reset progress with unresolved or fulfilled orders; preserve pending confirmation and prevent regrant.
- **S64** Reset after migration and reinstall missing modules; do not repeat historical imports.
- **S65** Truncate the first prepared candidate or change its source; validate before completing import.
- **S66** Corrupt both slots after committed import; never resurrect stale keys on cleanup failure.
- **S67** Interrupt download installation and schema migration; keep applied data and baseline coherent.
- **S68** Lose an upload acknowledgement write; preserve newer changes while recovering the receipt.
- **S69** Abort before import, lose the response, and deliver a late import; the cancellation stays final.
- **S70** Run import and abort concurrently; with an `Applied` receipt, switch to the target exactly once and keep the source frozen after the switch.
