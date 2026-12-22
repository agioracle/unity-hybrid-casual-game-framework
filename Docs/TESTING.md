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
| Release candidate or pre-tag sign-off | Full [Unity candidate workflow](../.github/workflows/unity-candidate.yml) including `verify_creation.py --release-zip`. |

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
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only
python3 Tools/verification/verify_creation.py --mac-player
```

- **Default cases** (when `--case` is omitted): `host` (camera-only scene, wizard, host assets), `standard` (JSON table reload + manifest binding), `full` (all modules; on macOS also verifies development adapters block a Release build), `no-config` (no local tables), `xlsx` (Excel + quests + ads + manifest binding), `daily` (check-in + toast + tables only), `offline` (ads + flying rewards without local config), and `store` (IAP + localization only; injects a purchase probe rejecting `remove_ads`, buying two `test_credit` items, and checking restart recovery).
- **Explicit-only cases** (pass via `--case`): `remote-only` (Remote Config without tables/localization), `modules` (adds quests, localization, and services via Manage Modules then reloads Boot), `config-menu` (tests `json`, `excel`, and `none` config menus), `workflow` (in-place initialization + multi-target sync; if Android Build Support is missing, records Android as file-sync only), `generated` (fresh mini-game projects with SDK activation; accepts `--target {wechat,douyin}` and `--export`), and `ios` (exports and compiles an unsigned arm64 Release Xcode project).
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

### Physically trimmed combinations

[verify_combinations.py](../Tools/verification/verify_combinations.py) compiles and tests 12 physically trimmed Unity projects (`utility-ai`, `rewind`, `simulation`, `core`, `iaa`, `local-config`, `custom-assets`, `merge`, `iap`, `liveops`, `online`, `hybrid`):

```sh
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid
python3 Tools/verification/verify_combinations.py
```

Flags: `--list`, `--case <name>` (repeatable), `--keep-project`.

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
- [verify_contracts.py](../Tools/verification/verify_contracts.py): binds Unity's compiled `.rsp` inputs with Roslyn (without launching Unity), checks rules `HCGF001`–`HCGF007`, compiles fixed consumer fixtures and cookbook blocks, and compares public API/SPI against `Tools/verification/contracts/api-baseline.json`. Never pass `--write-candidate` during normal verification.
- [verify_cloud_protocol.py](../Tools/verification/verify_cloud_protocol.py): starts `Tools/reference_backend/server.py` with `--allow-test-login --allow-test-faults` on a local SQLite database and runs `UnityWebRequest` protocol acceptance in both SDK workspaces.

## Contract diagnostics (`HCGF001`–`HCGF007`)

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
- [Source CI](../.github/workflows/config-generation.yml) (`push`, `pull_request` on `ubuntu-latest`): installs Python 3.12, .NET 10, `openpyxl==3.1.5`, and Node 20, then runs the six source and protocol commands above.
- [Unity candidate verification](../.github/workflows/unity-candidate.yml) (`workflow_dispatch` on self-hosted macOS `hcgf-unity-2022`): verifies `HCGF_VERIFICATION_ROOT` is clean at `GITHUB_SHA` with an empty `plan-sync` diff, runs source checks, `minigames.py test`/`validate`, contracts for both SDK workspaces, cloud protocol, combinations, sample, creation (`config-menu`, `modules`, `remote-only`, `--mac-player`, `--release-zip`, `generated`, `workflow`), and `minigames.py export --fresh`, then uploads `report.json` and `*.xml` for that run attempt.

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
