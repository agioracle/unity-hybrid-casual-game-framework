# Diagnose failures and collect regression evidence

[简体中文](TROUBLESHOOTING_AND_QA.zh-CN.md)

Find the shortest sequence of steps that reproduces the failure. Record the workspace, version, exact inputs and first error. Back up the data before recovery. Never mark an incomplete run as a pass.

## Troubleshooting by symptom

| Symptom | Check first | Recovery |
|---|---|---|
| No Create Game menu | Project markers, compile errors and `Assets/Editor/Creation` | Use a fresh root copy for a new game. Leave existing profiles intact. |
| Preview fails | Python path, Excel prerequisites, changed inputs or ID | Fix the named input and preview again. Compare managed files with the matching source revision. |
| Creation interrupted | `.hcgf/initializing` exists | Close Unity, back up pending files, run `python3 Tools/create_game.py --recover` from that copy and inspect the restored state. |
| Module installation interrupted | `.hcgf/adding-modules` exists | Close Unity, back up that directory and run `python3 Tools/manage_modules.py --recover`. If you used `--project`, specify the same path. Inspect files and profile before previewing. Recovery keeps completed commits. |
| One target failed | `.hcgf/last-sync.json`, locks, untracked collision, missing SDK | Close the target and resolve the conflict. For an interrupted transaction only, use `python3 Tools/sync_profiles.py --recover WeChat` with the actual target. Retry Sync All. |
| Boot reaches Ready but screen is blank | GameEntry completion, active backend, address, View type and Canvas | Follow the first failing await. Check typed arguments and prefab bindings. |
| Old text or missing table | Check `tables` and `localization` in `resolvedModules` before inspecting `--check --bindings` and the Boot manifest. | For JSON or Excel add a missing service in Manage Modules. For source changes export and restart. None has no local source. |
| Missing simulated product | Check `iap`, `entitlements` and `debug` in the generated game. | Enable Debug tools for panel commands. The test store offers `test_credit` with IAP. Add Permanent entitlements for `remove_ads`. |
| Duplicate or missing reward | Owner, claim ID, pending commits and confirmed transactions | Stop repeat requests. Reconcile through the owning service and inspect durable state after restart. |
| Player fails only after stripping | Selected profile, constructors, simulated providers, SDK defines | Fix DI annotations or integration. Rebuild with stripping enabled. |

## Pick checks by change

For a game, use Unity Test Runner in the game copy. Run EditMode, PlayMode for changed startup, UI or scenes, and **HCGF → Validate Mini-Game Assets**. Test the actual affected targets. Framework runners below use an **uninitialized** repository root and macOS Unity Hub 2022.3.62f3 for Unity tasks. Never start batchmode on a project already open in an editor.

### Source and protocol tests

Install the [Excel prerequisites](CONFIG_PIPELINE.md) for full coverage and Node.js for the bridge. The local backend tests need loopback access. Inspect skips explicitly.

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
```

### Unity regression

```sh
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_creation.py --case host --case standard
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only
python3 Tools/verification/verify_creation.py --mac-player
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py
```

- Sample checks include the illustrated game, asset validation and contracts. The first three C# blocks of both [feature guides](FEATURE_COOKBOOK.md) compile as consumers. Separately check scene wiring in PlayMode.
- Creation defaults to `host`, `standard`, `full`, `no-config`, `xlsx`, `daily`, `offline` and `store`. The host checks the camera scene, wizard and assets. Generated games exercise Boot and reload. Standard JSON and Excel games also check serialized manifest bindings. `--case` selects a subset. `--mac-player` adds a guest save, ad-to-hybrid upgrade, resume and restart. `remote-only` checks Remote Config without tables or localization. `remote-only`, `modules`, `config-menu`, `workflow`, `generated` and `ios` require explicit selection.
- `daily` combines check-in, Toast and tables only. `offline` combines ads and Flying rewards without local data. `store` combines IAP with **Localization Only**. The generated store probe rejects `remove_ads`, buys two credits and checks recovery after restart. ZIP tests omit this purchase probe.
- `modules` starts with check-in and tables. It adds quests, localization and other services through Manage Modules, then reloads Boot. `full` also checks on macOS that development adapters block a production build.
- Use `python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid` to test physically trimmed assemblies. Create Game keeps the framework package source. Omit filters for all combinations. Use `--keep-project` to retain temporary copies for debugging.

### In-place creation from a Release ZIP

Run this from the framework checkout with a trusted GitHub **Source code (zip)** download. The runner executes code from the ZIP. For a local candidate, use the second pair of commands after committing your changes. Git archives include only the named commit.

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip
git archive --format=zip --prefix=HCGF/ --output=/tmp/hcgf-candidate.zip HEAD
python3 Tools/verification/verify_creation.py --release-zip /tmp/hcgf-candidate.zip
```

Each case extracts a fresh project, runs the Unity Create Game wizard in place, removes the probe, then runs all PlayMode and EditMode tests plus asset validation. Only the package cache restored by the first case is reused. The default matrix covers JSON (`standard`), no tables (`no-config`), daily check-in (`daily`), ads without tables (`offline`), purchases (`store`), Excel with quests and ads (`xlsx`), and combined features (`full`). Repeat `--case` for a subset. The Excel case needs the [Excel tools](CONFIG_PIPELINE.md).

With no kits, `Assets/Template/Modules` is absent. Documentation and skill links still run in this layout. Check `archiveSha256`, `fullMatrix`, each suite and its XML under `IsolatedProjects/VerificationLogs/creation-*/`. A published ZIP retains its original tests. The Unity candidate workflow checks an archive of the candidate commit.

### Provisioned SDK regression

Complete [SDK setup and sync review](PLATFORM_SDK_AND_RELEASE.md) first. Run dependency checks and compile the isolated projects before inspecting contracts. The protocol runner starts a local HTTP/SQLite service with fault injection.

```sh
python3 Tools/verification/platforms/minigames.py test
python3 Tools/verification/platforms/minigames.py validate
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --case generated --case workflow
```

When Android Build Support is missing, workflow verification covers Android file sync only. Record that omission. Contract diagnostics HCGF001–007 cover blocking, bypassed adapters, unscoped persistence, discarded results, self-waiting transitions, legacy purchases and missing window arguments respectively. Fix the violation and preserve the fixed fixtures.

## Evidence and CI

Read the current run under `IsolatedProjects/VerificationLogs/`. Require non-empty XML, all cases passed, zero skipped, successful exit and complete validator output. Check per-target `report.json` including nested runs. Compare `snapshotTimings` only for matched payload, storage and hardware. Keep database files, credentials and raw process arguments private.

[Source CI](../.github/workflows/config-generation.yml) runs on push and PR. [Unity candidate](../.github/workflows/unity-candidate.yml) requires manual dispatch on a provisioned self-hosted macOS runner with `HCGF_VERIFICATION_ROOT` at the requested clean SHA and an empty sync diff. Record exact cases, commit, build hashes, logs and outstanding gates. Report Blocked, NotRun and partial runs separately.

Candidate CI isolates evidence by run ID and attempt, uploading only reports and XML from that attempt. Unfiltered SDK EditMode suites require test cases from the matching platform fixture.

## Acceptance scenarios

The IDs below describe required behavior, independent of execution status. Inject failures before mutation and after durable commit with lost response. Restart and compare owner, balances, ledger, notifications and provider call counts.

### Local snapshots and rewards

- **S01** Corrupt the primary record. Recover a valid backup without overwriting it.
- **S02** Interrupt every write and flush. Restart with one complete generation.
- **S03** Lose the write result. Cached reads alone never prove fulfillment.
- **S04** Change revision during save or fail autosave. Keep new changes dirty.
- **S05** Interrupt migration or load unknown/future data. Preserve unknown records and avoid repeated starter grants.
- **S06** Interrupt reset and deliver an old cloud response. Respect the new epoch and tombstone.
- **S07** Stop the process just before or after a claim. Persist both claim and reward or neither.
- **S08** Double-tap, fail preparation or throw in notification. Reject stale drafts and grant at most once.

### Orders and entitlements

- **S09** Do not confirm an unknown SKU, a missing handler, an empty transaction ID or one ID for different products.
- **S10** Race purchase with concurrent recovery. Observe a single fulfillment.
- **S11** Close UI after fulfillment and fail confirmation. Retry confirmation alone.
- **S12** Replay an old order after 100 more and test a custom no-ads SKU. Keep durable entitlement evidence.

### Assets and lifecycle

- **S13** Dispose or trim a pool during prewarm. Do not install late objects.
- **S14** Cancel one shared waiter. Other waiters still complete.
- **S15** Cancel scene loading and fail additive unload. Preserve ownership and prevent duplicate loads.
- **S16** Fail presenter creation or binding. Clean partial UI and ignore late work during close.
- **S17** Fail state entry, exit and cleanup. Surface faults and deadlines without losing ownership.

### Cloud progress

- **S18** Fail push, disconnect and restart. Unsent progress remains retryable.
- **S19** Edit during upload. An earlier acknowledgement cannot mark newer progress clean.
- **S20** Force a CAS conflict with local changes. Preserve both candidates without trusting device time.
- **S21** Switch scope or use null sync. Reject stale callbacks and false success.

### Contracts and trimming

- **S22** Compile the fixed game consumer unchanged.
- **S23** Compile fixed adapters and model subclasses unchanged.
- **S24** Deserialize existing scenes, prefabs, settings and enum values without drift.
- **S25** Remove a module, save and reinstall it. Retain its records while absent and protect data from newer schemas.
- **S26** Physically trim optional implementations. Boot minimal and preset projects independently.
- **S27** Run anonymous native ads with no login, store or cloud dependencies.
- **S28** Build IAP without ads. Build and run LiveOps without UI dependencies.
- **S29** Inject missing, duplicate or unselected providers. Report actual availability after initialization fails.

### Migration and provider integration

- **S30** Bind guest progress to an empty account once. Enable purchases only after migration.
- **S31** Bind to an existing account. Require explicit resolution without silent overwrite.
- **S32** Interrupt migration around receipts and scope switch. Resume the original operation.
- **S33** Deliver ad, store and cloud results after logout. Never credit the next player.
- **S34** Change migration ID or destination. Reject duplicate imports from one guest.
- **S35** Rotate platform login codes, change user and enable cloud. Isolate identities.
- **S36** Lose fulfillment or spend responses. Reconcile the original receipt idempotently.
- **S37** Stop and resume sales. Preserve recovery on removal attempts and rollback.
- **S38** Restore, revoke and refund out of order. Handle duplicate and offline observations.
- **S39** Move offline balances to authority explicitly. Reject paid-asset replay through cloud.
- **S40** Run each promised combination on minimum devices against delivery budgets.

### Validation and registration

- **S41** Sum duplicate item IDs before checking balances. Reject blank IDs, invalid amounts, overflow and invalid bundles without partial debit.
- **S42** Reject invalid prices, duplicate IDs, broken references and nonfinite values. Test explicit free offers.
- **S43** Require catalog-defined purchase types and handlers. Prevent manual confirmation of unknown orders.
- **S44** Replay ad callbacks around close and restart. Persist observed reward intent once.
- **S45** Race initialization, dirty reload and disposal. Reject premature and late writes.
- **S46** Check that a new guest ignores unscoped keys and backups. Exercise key collisions with explicit import enabled. Reject stale reset requests and distinguish local reset from cloud deletion.
- **S47** Round-trip nested DTOs. Unsupported fields need an appropriate custom serializer.
- **S48** Mutate without manual dirty flags and during capture. Keep the expected revision when you reload.
- **S49** Break Boot settings or select a mock despite production code. Inspect the active configuration.
- **S50** Reject duplicate registrations and replacements after the registry freezes. Test late save model registration and atomic configuration loading.

### UI, resource ownership and API boundaries

- **S51** Open without required arguments or with the wrong View. Fail without leaving a window.
- **S52** Double return, cross pools or return a stale rental. Protect the current renter.
- **S53** Clear active pools and trigger an exception during recycling. Preserve ownership and reject access to disposed leases.
- **S54** Reopen before old work returns. Reject stale tokens and route SDK callbacks to the main thread.
- **S55** Queue external transitions during lifecycle callbacks. Avoid self-wait and preserve valid requests.
- **S56** Test authenticated cross-origin URLs and redirects. Keep credentials local and permit safe requests.
- **S57** Change account, headers or body between retries. Never blindly repeat a non-idempotent request.
- **S58** Check semantic diagnostics through aliases and qualified names. Retain valid adapter and test cases.
- **S59** Change the schema, regenerate twice and modify the output by hand. Detect drift and stale commands in the documentation.
- **S60** Remove SDK inputs, lock editors or omit XML. Block safely without killing processes or clearing user data.

### Recovery and competing receipts

- **S61** Fail intent or Dispatching persistence and exit before SDK calls. Reconcile before retry.
- **S62** Change owners before the payment callback. Resume only under the original owner across devices.
- **S63** Reset progress with unresolved or fulfilled orders. Preserve pending confirmation and prevent regrant.
- **S64** Reset after migration and reinstall missing modules. Do not repeat historical imports.
- **S65** Truncate the first prepared candidate or change its source. Validate before completing import.
- **S66** Corrupt both slots after committed import. Never resurrect stale keys on cleanup failure.
- **S67** Interrupt download installation and schema migration. Keep applied data and baseline coherent.
- **S68** Lose an upload acknowledgement write. Preserve newer changes while recovering the receipt.
- **S69** Abort before import, lose the response and deliver a late import. The cancellation stays final.
- **S70** Run import and abort concurrently. With an `Applied` receipt, switch to the target exactly once. Keep the source frozen after the switch.
