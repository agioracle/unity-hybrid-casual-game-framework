---
name: hcgf-feature-scaffold
description: Build or extend an HCGF game feature, presenter, gameplay state or reward flow in an initialized game or Samples. Use for 新增玩法、界面、状态、任务或奖励 and tracing DI or UI wiring.
---

# Deliver a vertical feature

Read [project rules](../../../AGENTS.md) and [the score walkthrough](../../../Docs/FEATURE_COOKBOOK.md). Resolve paths relative to the active Unity project.

## Choose the owner

- Inspect `game-profile.json`, `.hcgf-profile.json`, asmdefs and GameLifetimeScope. Target copies receive shared edits through sync. For a demonstration use `Samples/Assets/Game`. Leave the uninitialized root unchanged unless the task explicitly changes the starter.
- Name the user action, success state, rejection path and lifetime. Find a comparable feature in the same game. The generated game has Startup. The clean host keeps only the camera scene and metadata. Edit shared starter templates under `Tools/creation/templates/Game/`. The sample includes Home, Gameplay, Result, Shop, HeroUpgrade and LiveOps.
- Game.Features includes Audio and HTTP services and references Utility AI and Rewind. Debug is optional even with accounts, cloud saves or purchases.
- Local tables and Advertising do not enable Remote Config. Select `remote` independently for feature flags.
- In 2.3, select toast and flying separately. Ads keep the reward ledger without a permanent grant writer. For a no-ads product select iap and entitlements. Only cloud adds synchronization. Keep the existing monetization save key and history guards. Generated stores provide test_credit in the Editor and development builds. The independent sample store demonstrates remove_ads.
- Check actual service installation and readiness. A selected assembly can contain inactive services. For missing optional modules use **HCGF → Manage Modules** in the main game. Review conflicts and dependencies, verify Boot, then sync closed targets. Never rerun Create Game to add a feature.

## Make one path work end to end

1. Place rules and data in `Assets/Game/Features/<Name>/Scripts/`. Extract only genuinely shared contracts into Game.Core. Check asmdef references in both directions before adding one. Use an existing domain service for routine actions. Avoid a second state machine for a popup.
2. For persistence register a unique SaveKey, initialize after load, mutate DTOs and expose read-only projections. For a claim prepare the flag, cost, quest changes and reward in one SaveBatch with a stable claim ID. Inspect every commit. On PendingRecovery retain the original operation and recover before accepting a repeat.
3. For a screen, derive a passive view from `ViewBase`. Attach the concrete component to a nested Canvas with CanvasGroup and GraphicRaycaster. Assign the serialized controls and keep them inside the safe area. Bind inputs in OnBind with Bindings and observations in OnOpenAsync with OpenBindings. Capture OpenToken before awaiting. Keep operations with observed commercial effects owned by the service.
4. Check the asset path. The starter's LocalAssets has a specific startup guard. Add a reachable address and prefab reference as in the walkthrough. In Samples update the serialized catalog. For YooAsset check collector address and lease lifetime. Keep GUIDs paired.
5. In the composition root register services, presenters or states before use. Annotate injected parameterized constructors directly for IL2CPP. Use typed window arguments. Schedule lifecycle transitions with DeferStateChange. Keep the existing entry and Boot scene unless replacing the flow deliberately.

## Prove it

Run focused EditMode tests for valid and invalid input. Exercise Boot, open, close, reopen, rapid repeat input and cancellation in PlayMode. If the first screen changes, update its assertion. Keep the second load and wait for shutdown to finish.

Use ResetProgress with the captured scope and epoch for progress resets. Leave SaveSettings.importUnscopedGuestSaves disabled for normal startup, snapshot schema upgrades and guest-to-account migration. For persistent changes, restart the game. Check the exact balance, owner and claim count. Test write failures and replay. Run asset validation.

For sample work run `python3 Tools/verification/verify_sample.py` from the clean repository. For starter changes review affected seed hashes and run `python3 Tools/verification/verify_creation.py --case host --case standard --case modules`. For in-place creation, run `python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip` on a trusted candidate ZIP. Check the archive hash and all seven cases, including the default game without a Modules folder. If public contracts change follow [QA](../../../Docs/TROUBLESHOOTING_AND_QA.md). Report the working project, registration and address, tests, manual prefab work still needed and unverified targets.
