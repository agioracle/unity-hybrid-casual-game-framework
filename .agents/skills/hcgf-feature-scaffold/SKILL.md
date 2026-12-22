---
name: hcgf-feature-scaffold
description: Build or extend an HCGF game feature, presenter, gameplay state or reward flow in an initialized game or Samples. Use for 新增玩法、界面、状态、任务或奖励 and tracing DI or UI wiring.
---

# Build or extend a vertical feature

Read [AGENTS.md](../../../AGENTS.md), [FEATURE_COOKBOOK.md](../../../Docs/FEATURE_COOKBOOK.md) and [ARCHITECTURE.md](../../../Docs/ARCHITECTURE.md). Resolve all paths relative to the active Unity project.

## When to use

Use this procedure when adding a gameplay feature, UI screen/presenter, state machine state, saveable model, quest/check-in flow or reward grant in an initialized game or `Samples/`.

## Steps

### 1. Identify workspace, modules and boundaries

1. Inspect `game-profile.json`, `.hcgf-profile.json`, `Packages/manifest.json`, asmdefs and `GameLifetimeScope.cs`:
   - Edit shared code in the **initialized main game** (never in a synced target copy).
   - For framework demonstrations, work in `Samples/Assets/Game`.
   - Leave the clean host root untouched unless explicitly modifying starter templates under `Tools/creation/templates/Game/`.
2. Check actual installers in `GameLifetimeScope` / `SelectionInstaller` before injecting optional services (see [MODULES.md](../../../Docs/MODULES.md)):
   - `Game.Features` has `HCGF.Audio`, `HCGF.Network`, `HCGF.UtilityAI` and `HCGF.Rewind` available.
   - `toast` and `flying`, `checkin` and `quests`, `tables` and `localization`, and `remote` are all independently selectable.
   - `ads` provides the rewarded-ad ledger without `IEntitlementWriter`; permanent products like Remove Ads require `iap` (which requires `account`) plus `entitlements`. `debug` is always optional.
   - To add a missing optional module in an initialized main game, use **HCGF → Manage Modules** (preview conflicts, verify Boot, then sync closed targets). Never rerun **HCGF → Create Game**.
3. Define the user action, success state, rejection path and lifetime. Match existing patterns in the same project (`Startup` in generated games; `Home`, `Gameplay`, `Result`, `Shop`, `HeroUpgrade`, `LiveOps` in `Samples/`).

### 2. Implement the vertical slice

1. **Domain & assembly structure**: place feature logic in `Assets/Game/Features/<Name>/Scripts/` and prefabs in `Prefabs/`. Put only genuinely shared contracts in `Game.Core`. Check asmdef references in both directions to avoid cycles. Use direct service calls for routine actions; do not create a second state machine for a popup.
2. **Persistence & atomic claims**: register each `SaveableModel<TData>` via `RegisterSaveable` with a unique `SaveKey` and expose read-only R3 projections. For coupled claims, costs, quest progress and rewards, prepare all mutations in one `SaveBatch` with a stable business claim ID and inspect `OperationResult` / `SaveCommitResult`. On `PendingRecovery`, retain the original operation and recover before accepting repeats.
3. **Passive view & presenter**: derive views from `ViewBase` on a root with `Canvas`, `GraphicRaycaster` and `CanvasGroup` inside the safe area. Bind UI inputs once in `OnBind` (`Bindings`) and model subscriptions in `OnOpenAsync` (`OpenBindings`). Capture `OpenToken` before the first `await` and re-check before touching the view. Keep commercial settlement owned by the service, not the presenter.
4. **Asset address & prefabs**: register the prefab address in the active loader (`LocalAssets` in starter games, serialized catalog in `Samples/`, or YooAsset collector address). Preserve `.meta` GUID pairs and release leases deterministically.
5. **DI & lifecycle wiring**: register services, presenters and states in `ConfigureGame` (keep `Configure` sealed). Explicitly declare every DI-resolved constructor, including parameterless ones, and annotate it directly with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]` for IL2CPP stripping. Use typed window arguments and `DeferStateChange` inside state entry/exit.

### 3. Verify and run regressions

1. Run focused EditMode tests covering valid actions, rejected actions, write failures and replay.
2. Run PlayMode tests covering Boot, open/close/reopen, rapid repeat input, cancellation, persistence across restart and awaited shutdown.
   - Use `ResetProgress` with the captured scope and epoch for progress resets.
   - Keep `SaveSettings.importUnscopedGuestSaves` disabled for normal startup, schema upgrades and guest-to-account migration.
3. Run **HCGF → Validate Mini-Game Assets** and fix any DI, address or release errors.
4. Run framework runners when working in the clean framework repo (see [TESTING.md](../../../Docs/TESTING.md)):
   ```sh
   # Sample changes
   python3 Tools/verification/verify_sample.py

   # Starter template changes (also review affected hashes in Tools/creation/host-seed.json)
   python3 Tools/verification/verify_creation.py --case host --case standard --case modules

   # In-place creation check on a trusted candidate release ZIP (runs all archive cases)
   python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip
   ```

## Evidence to report

Report: active project, files and DI/address registrations changed, EditMode/PlayMode test counts and failures, asset validation result, any manual prefab wiring still needed, and unverified targets.
