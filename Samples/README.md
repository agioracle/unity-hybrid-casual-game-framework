# HCGF Reference Sample (`Samples/`)

[简体中文](README.zh-CN.md)

Standalone playable Unity **2022.3.62f3** reference project demonstrating `com.hcgf.framework` together with all five template feature kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`). It references both local packages via relative `file:` paths in [Packages/manifest.json](Packages/manifest.json) while leaving the repository root uninitialized.

## Open and play

1. Open `Samples/` directly in Unity `2022.3.62f3` (keep `Samples/` in place inside the repo checkout).
2. Load `Assets/Game/Scenes/Boot.unity` (the only enabled scene in Build Settings) and press **Play**.
3. Run the core loop: start a level from Home, strike the boss, test skill cooldown and combat Undo/Redo, pause/resume, finish the round, claim the rewarded-ad multiplier on Result, and return to Home.
4. Exercise hero upgrades, 7-day check-in, daily quests, the shop (`remove_ads`), language switching (English / Chinese), and the GM debug overlay (**LiveOps → Toggle A/B RemoteCfg** switches in-memory energy cost and ad multiplier overrides).
5. Restart Play Mode to confirm progress persists without duplicate rewards.

### Post-level interstitials

Level 1 is the sample tutorial. Wins and losses both skip interstitials. From level 2, Continue on the result screen can show one. A claimed reward for this result, ad removal, remote disablement, cooldown or an unavailable ad lets the player go straight home. Repeated taps cannot leave before the ad closes. Rewarded ads remain opt-in. If another level settles, the older screen skips the ad. A late close callback cannot navigate away from a reopened result.

Adjust the tutorial range in `ProgressionModel.IsTutorialResult`. A win has already advanced the level, so the check subtracts one. `GameFeatureInstaller` connects the rule to `MonetizationSettings.interstitialGate` only for `post_level`. See [interstitial checks](../Docs/TESTING.md#post-level-interstitials).

### Optional result entries

- A win can offer a player-initiated reward. Ad removal still allows this choice. The base reward has already committed.
- In the local account and store sandbox below, clear level 1 and lose level 2. If new purchases are ready and ad removal is unowned, Open Shop leads to the ad-removal offer. Only a separate tap on the product places an order. The ordinary offline game has no such entry.
- After a tap on either entry, Continue skips the interstitial for this opening. A stopped, refused or failed choice never triggers another commercial action. See [decision checks](../Docs/TESTING.md#result-decisions).

The bonus must be positive and fit in the wallet. A surviving claim receipt blocks both ads for the same result after reset. Reopen the shop after an account change or reset to confirm a fresh quote. Repeated taps cannot place another ad-removal order once ownership is confirmed.

### Result ad multiplier

At run start `ResultAdPolicy` reads the `default` row in `result_ads.json` (3), then an optional row named after a `PlatformKind` such as `WeChatMiniGame`, then `result_ad_multiplier`. The code default is 3 without a table. Valid rates are integers from 2 through 10. Publish `v1:positiveRevision:multiplier:expiryUnixSeconds`, for example `v1:7:5:2000000000`. Revision identifies a release and allows rollback. Legacy integers use revision 0 with no expiry.

Switch the GM toggle to B to apply 5× starting next run for one hour. A clears the key. Invalid, expired or unreadable overrides fall back to valid local values. Inspect `AttemptAdPolicy` and `LastAdPolicy` for source, revision and fallback reason. Dispatch still checks `result.reward_enabled`.

Progression v6 saves the base award, rate, revision, source, fallback and extra coins at settlement. The popup shows the base award and the ad button shows the potential total. Restart and replay preserve the price. Overflow disables the bonus only. Confirm a new external offer again if the price changes. Stock v5 and earlier saves lack both price and proof of no dispatch. Show only the status for prior claims and hold unresolved offers for reconciliation. Never infer historical terms from current rates or placement names.

One extra local commit before dispatch records the operation ID, epoch and terms in `game.result_dispatches`. This player-scoped record survives progress reset and stays out of cloud sync. Ad success commits coins, quest progress, deduplication and removal of the pending record together. A definite refusal releases the reservation and retains the price. A provider returning `Failed`, throwing or losing its response leaves the operation pending. Never replay or infer a grant. The kit’s `IObservedRewardRecovery` retries a previously observed settlement by original ID even after a new result or an emergency stop. The mock retries observed successes within the process only. Cross-crash reconciliation requires a provider receipt. To roll back, clear overrides and retain the v6 reader and recovery path.

### Local account and store sandbox

Stop Play Mode with `Assets/Game/Scenes/Boot.unity` open and run `HCGF → Samples → Play Local Account and Store`. This launches Play Mode with `DevelopmentAccountInstaller` and `DevelopmentStoreInstaller` active under a separate session game ID (`hcgf.showcase.sandbox`) so you can test `remove_ads`, **Simulation** debug commands (stop sales, recovery, sync), and local cloud sync without affecting normal offline Play Mode.

## What it demonstrates

- **Composition & Boot:** [GameLifetimeScope.cs](Assets/Game/Bootstrap/GameLifetimeScope.cs) wires the framework, all five template kits, local + remote config (`LocalConfigInstaller` + `RemoteConfigInstaller`), and vertical features.
- **Prefab-backed UI & local asset backend:** `SampleAssetService` resolves serialized `Starter Prefabs` bindings on `GameLifetimeScope` without YooAsset bundles.
- **Gameplay & simulation:** Table-driven boss combat, pooled floating damage text, `CommandHistory` undo/redo, plus standalone `HCGF.UtilityAI` (`Forager`) and `HCGF.Rewind` (`LocalHistory`, `RewindExample`) examples.
- **Safe progression & saves:** Schema-5 admission tickets, atomic `SaveBatch` claims, and isolated tests for legacy save migration.

See [Assets/Game/README.md](Assets/Game/README.md) for the full code layout and feature table.

## Editor tools in Samples

With Play Mode stopped and `Boot.unity` open, use the sample-only tools in [StarterPrefabMenu.cs](Assets/Game/Editor/StarterPrefabMenu.cs):

- `HCGF → Starter → Startup Diagnostics`: inspect the last recorded boot error for this editor session and jump to `GameUIInstaller.cs` or `Boot.unity`.
- `HCGF → Starter → Check Prefabs`: validate all `Starter Prefabs` addresses, missing scripts, and required root UI components (`ViewBase`, `Canvas`, `CanvasGroup`, `GraphicRaycaster`, `SafeAreaFitter`).
- `HCGF → Starter → Bind Selected Prefab`: bind the selected root prefab asset in the Project window as `UI/<prefab-name>` on `GameLifetimeScope`. Register the same address in `GameUIInstaller.cs` and save `Boot.unity`.

## Run tests and verification

Run all commands from the **repository root**:

```sh
# Re-export after editing Samples/Sources/ConfigSource/JSON/
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check

# Full isolated verification (copies Samples into a disposable workspace)
python3 Tools/verification/verify_sample.py
```

`verify_sample.py` checks dependency pinning and NuGet parity, verifies config export cleanliness, runs EditMode, PlayMode, `MiniGameAssetValidator.ValidateProjectAssetsBatch`, and `verify_contracts.py` against a disposable copy, and writes evidence under `Evidence/`. Optional flags: `--target wechat|douyin|ios`, `--sdk-root <dir>`, `--export`, `--keep-project`. See [TESTING.md](../Docs/TESTING.md).

## Rules

- Keep `Samples/` in place; moving it breaks the relative `file:../../` package links in `Samples/Packages/manifest.json`.
- Author real example prefabs, demonstrations, and their tests here. Keep reusable mechanisms in `Packages/com.hcgf.framework/` or `Assets/Template/`.
- Never run Unity `-batchmode` directly against the checked-in `Samples/` folder; always use `python3 Tools/verification/verify_sample.py` (which uses a disposable copy).
- Never import WeChat/Douyin SDKs or place builds inside `Samples/`. Follow [PLATFORM_SDK_AND_RELEASE.md](../Docs/PLATFORM_SDK_AND_RELEASE.md) for target copies.
- Do not copy `Samples/` to start a new game; use `HCGF → Create Game` as described in [QUICKSTART.md](../Docs/QUICKSTART.md) and [FEATURE_COOKBOOK.md](../Docs/FEATURE_COOKBOOK.md).
- Treat `SampleAssetService`, sandbox accounts/store, and the default save salt as development-only conveniences; replace them before any production release.
