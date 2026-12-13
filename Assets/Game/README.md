# Game (Tier 3 Concrete Game Layer)

[简体中文](README.zh-CN.md) | English

This directory follows the [HCGF Project Directory Structure Specification](../../Docs/PROJECT_STRUCTURE.md) and ships with a runnable zero-asset Hybrid-Casual starter game combining Tier 1 (`Packages/com.hcgf.framework/`) and all 5 Tier 2 Feature Kits (`Assets/Template/Modules/`).

## Assembly & Directory Layout

- **`Core/` (`Game.Core`)**: Cross-feature contracts (`LevelOutcomeArgs`, `IHeroCombatStats`, `IHeroUpgradeService`, `IGameLiveOpsService`, `IGameFlowNavigator`) and auto-generated config schemas (`Core/Configs/Generated/`).
- **`Features/Gameplay/` (`Game.Gameplay`)**: Core combat session (`CombatSession`), undoable/redoable commands (`StrikeBossUndoableCommand`), `ITimerService` skill cooldown, `GameplayState`, `GameplayHudView`/`GameplayHudPresenter`, and `GameplayPausePopupView`/`GameplayPausePopupPresenter` — isolated from meta UI.
- **`Features/{Home,Result,HeroUpgrade,Progression,Shop,Settings,LiveOps}/` (`Game.Features`)**: Peer-decoupled meta-game slices (including Settings with `LocalizedTextView`, 7-day Check-In & Quest modals via `IPopupQueue`, bundle breakthrough, and save migration) communicating strictly via `Game.Core` contracts and `IEventBus` events.
- **`Bootstrap/` (`Game.Bootstrap`)**: Root composition entry (`GameLifetimeScope`, `GameEntry`, `GameFlowNavigator`) plus `ProceduralSampleAssetService` fallback for zero-asset startup.
- **`Scenes/Boot.unity`**: The **only** scene registered in Unity `Build Settings` (`Main Camera` + `GameLifetimeScope`).
- **`Data/`**, **`Art/`**, **`Shared/`**: In-package config data (`ConfigManifest.asset`), Unity-imported art sub-assets, and shared cross-feature entry assets (`Shared/Prefabs/` & `Shared/Scripts/`).
- **`Features/<Name>/`**: Self-contained slices with `Scripts/` + `Prefabs/` (plus `Levels/` or `Scenes/` under `Gameplay/`).
- **`Editor/` (`Game.Editor`)** & **`Tests/` (`Game.Tests` / `Game.Tests.PlayMode`)**: Project editor utilities (`Game -> Refresh Config Manifest`) and EditMode/PlayMode regression tests.

## Quick Run

1. Open `Assets/Game/Scenes/Boot.unity` in Unity `2022.3.62f3`.
2. Press **Play** to run the full `Home -> Shop -> Gameplay -> Result` loop (with config-driven levels, localization EN/ZH, upgrade, daily check-in, quests, pooled floating damage, undoable combat, rewarded ad x3 bonus, and GM Debug overlay).
3. When switching to real YooAsset bundles under `Assets/Game/Shared/Prefabs/` and `Assets/Game/Features/<Name>/Prefabs/`, remove the `RegisterCustomAssetBackend` override in `Bootstrap/GameLifetimeScope.cs`.

## Run identity

Gameplay captures `ILevelAttemptSource.BeginAttempt()` once on entry. Progression schema 5 adds an admission ticket. Older saves start without a pending ticket. Home preloads the HUD, then commits energy and admission together. Failed transitions can reuse the ticket until successful entry consumes it. Progression stores the series and settled sequence with the reward. Only the active ticket or an identical replay of the latest result is accepted. An abandoned, superseded or pre-reset ticket cannot settle. The `hcgf-run/` prefix is reserved. External outcome IDs use exact history within a progress epoch, so prefer numbered run tickets for long play. Migration preserves the most recent ID available in schema 3. Older IDs that were never recorded cannot be reconstructed.

## Editor samples

With Boot active, **HCGF → Samples** starts one session of Counter, Merge, Runner or Idle. See [Quickstart](../../Docs/QUICKSTART.md) and `Bootstrap/EditorSampleInstaller.cs`. Each has a distinct game ID. Only Runner and Idle install the mock ad provider. The sample boards share a passive view under `Features/Samples/Scripts`. Each presenter owns its own commands, subscriptions and opening lifetime. Player builds exclude these branches.
