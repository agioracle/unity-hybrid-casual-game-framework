# Explore the reference game

[简体中文](README.zh-CN.md)

This game combines the framework and all five feature kits. It uses prefab assets for the main screens. See [project layout](../../../Docs/PROJECT_STRUCTURE.md) for the boundaries between assemblies.

`ProgressionModel_ExplicitImportMigratesBestWinStreakAndSurvivesRestart` opts in to a one-time import in an isolated test. The next load reads the snapshot even after the unscoped source changes. Normal sample startup leaves this import disabled.

## Run a round

1. Open the Samples project in Unity `2022.3.62f3`. Load `Assets/Game/Scenes/Boot.unity`. Only Boot should be active in Build Settings. Its root objects are Main Camera and `GameLifetimeScope`.
2. Press **Play**. Visit the shop from Home. Start a level and continue to the result screen. Try English and Chinese, upgrades, daily check-in and quest badges.
3. Check table-driven levels, pooled damage labels, combat undo, the triple reward from a rewarded ad and the GM overlay.

## Locate a change

- `Core/` contains `Game.Core` contracts such as `LevelOutcomeArgs`, `IHeroCombatStats`, `IHeroUpgradeService`, `IGameLiveOpsService` and `IGameFlowNavigator`. The exporter writes schemas to `Core/Configs/Generated/`.
- `Features/Gameplay/` isolates `Game.Gameplay` from other screens. `CombatSession` manages combat. `StrikeBossUndoableCommand` supports undo and redo. `ITimerService` tracks skill cooldowns. Trace `GameplayState`, `GameplayHudView`, `GameplayHudPresenter`, `GameplayPausePopupView` and `GameplayPausePopupPresenter`.
- `Game.Features` contains Home, Result, HeroUpgrade, Progression, Shop, Settings and LiveOps. These features communicate through `Game.Core` contracts and `IEventBus`. Examples include `LocalizedTextView`, bundle upgrades, save migration and `IPopupQueue` for seven-day check-in and quests.
- `Bootstrap/` contains `Game.Bootstrap`. Start with `GameLifetimeScope`, `GameEntry` and `GameFlowNavigator`. `SampleAssetService` resolves serialized prefab references.
- `Data/` contains `ConfigManifest.asset` and runtime data. `Art/` contains imported assets. Keep scripts and prefabs in `Features/<Name>/`. Add Levels or Scenes under Gameplay as needed. Use `Shared/Prefabs/` and `Shared/Scripts/` for reused assets and code.
- `Editor/` contains prefab tools in `Game.Editor`. `Tests/` contains `Game.Tests` and `Game.Tests.PlayMode` for EditMode and PlayMode.

Before switching to `YooAssetService`, configure bundle addresses for shared and feature prefabs. Then remove the `RegisterCustomAssetBackend` override in `Bootstrap/GameLifetimeScope.cs`.

## Admit and settle one attempt

Progression schema 5 adds an admission ticket. Older saves start without a pending ticket. Home preloads the HUD before it commits the energy cost and ticket together. A failed transition can reuse that ticket. Successful entry consumes it. Gameplay calls `ILevelAttemptSource.BeginAttempt()` once on entry.

Progression commits the series and settled sequence with the reward. It accepts the active ticket or an identical replay of the latest result. It rejects abandoned, superseded and pre-reset tickets. Reserve the prefix `hcgf-run/`. External IDs require exact history for the current progress epoch. Prefer numbered tickets for long sessions. Migration retains the last ID from schema 3. It cannot reconstruct earlier IDs that the game never recorded.
