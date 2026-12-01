# Game (Tier 3 Concrete Game Layer)

[简体中文](README.zh-CN.md) | English

This directory follows the [HCGF Project Directory Structure Specification](../../Docs/PROJECT_STRUCTURE.md) and ships with a runnable zero-asset Hybrid-Casual starter game combining Tier 1 (`Packages/com.hcgf.framework/`) and all 5 Tier 2 Feature Kits (`Assets/Template/Modules/`).

## Assembly & Directory Layout

- **`Core/` (`Game.Core`)**: Cross-feature contracts (`LevelOutcomeArgs`, `IHeroCombatStats`, `IGameFlowNavigator`) and auto-generated config schemas (`Core/Configs/Generated/`).
- **`Features/Gameplay/` (`Game.Gameplay`)**: Core combat session (`CombatSession`), undoable commands (`StrikeBossUndoableCommand`), `GameplayState`, and `GameplayHudView`/`GameplayHudPresenter` — isolated from meta UI.
- **`Features/{Home,Result,HeroUpgrade}/` (`Game.Features`)**: Meta-game slices (`HomeState`/`HomeView`/`HomePresenter`, `ResultState`/`ResultPopupView`/`ResultPopupPresenter`, `HeroUpgradeModel`).
- **`Bootstrap/` (`Game.Bootstrap`)**: Root composition entry (`GameLifetimeScope`, `GameEntry`, `GameFlowNavigator`) plus `ProceduralSampleAssetService` fallback for zero-asset startup.
- **`Scenes/Boot.unity`**: The **only** scene registered in Unity `Build Settings` (`Main Camera` + `GameLifetimeScope`).
- **`Data/`**, **`Art/`**, **`Bundles/`**: In-package config data, Unity-imported sub-assets, and YooAsset Collector roots.
- **`Editor/` (`Game.Editor`)** & **`Tests/Editor/` (`Game.Tests`)**: Project editor utilities and EditMode unit tests.

## Quick Run

1. Open `Assets/Game/Scenes/Boot.unity` in Unity `2022.3.62f3`.
2. Press **Play** to run the full `Home -> Gameplay -> Result` loop (with upgrade, daily check-in, undoable combat, rewarded ad x3 bonus, and GM Debug overlay).
3. When switching to real YooAsset bundles under `Assets/Game/Bundles/`, remove the `RegisterCustomAssetBackend` override in `Bootstrap/GameLifetimeScope.cs`.
