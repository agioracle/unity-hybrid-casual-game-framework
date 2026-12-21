# HCGF Reference Sample (`Samples/`)

[简体中文](README.zh-CN.md)

Standalone playable Unity **2022.3.62f3** reference project demonstrating `com.hcgf.framework` together with all five template feature kits (`Economy`, `Monetization`, `LiveOps`, `UI`, `Debug`). It references both local packages via relative `file:` paths in [Packages/manifest.json](Packages/manifest.json) while leaving the repository root uninitialized.

## Open and play

1. Open `Samples/` directly in Unity `2022.3.62f3` (keep `Samples/` in place inside the repo checkout).
2. Load `Assets/Game/Scenes/Boot.unity` (the only enabled scene in Build Settings) and press **Play**.
3. Run the core loop: start a level from Home, strike the boss, test skill cooldown and combat Undo/Redo, pause/resume, finish the round, claim the rewarded-ad multiplier on Result, and return to Home.
4. Exercise hero upgrades, 7-day check-in, daily quests, the shop (`remove_ads`), language switching (English / Chinese), and the GM debug overlay (**LiveOps → Toggle A/B RemoteCfg** switches in-memory energy cost and ad multiplier overrides).
5. Restart Play Mode to confirm progress persists without duplicate rewards.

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
