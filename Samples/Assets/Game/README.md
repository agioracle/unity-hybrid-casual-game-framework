# Sample Game Code (`Samples/Assets/Game/`)

[简体中文](README.zh-CN.md)

Source layout of the HCGF reference game inside `Samples/`. See [Samples/README.md](../../README.md) to run or verify the project, and [PROJECT_STRUCTURE.md](../../../Docs/PROJECT_STRUCTURE.md) for assembly dependency rules.

## Directory and assembly layout

| Folder | Assembly | Responsibility |
|---|---|---|
| `Bootstrap/` | `Game.Bootstrap` | Composition root ([GameLifetimeScope.cs](Bootstrap/GameLifetimeScope.cs)), `GameEntry`, `GameFlowNavigator`, installers (`GameEconomyInstaller`, `GameFeatureInstaller`, `GameUIInstaller`), `GameConfigBootStep`, `SampleAssetService`, `StarterDiagnostics`, and Editor-only `Simulation/` sandbox installers (`DevelopmentAccountInstaller`, `DevelopmentStoreInstaller`). |
| `Core/` | `Game.Core` | Cross-feature contracts ([GameContracts.cs](Core/Contracts/GameContracts.cs)), `GameConfigQueries.cs`, and exporter-generated config DTOs/manifest under `Core/Configs/Generated/`. |
| `Features/` | `Game.Features`, `Game.Gameplay`, `Game.Gameplay.Simulation` | Vertical feature slices (each owning its `Scripts/` and `Prefabs/`). `Gameplay` is isolated in its own assembly; `Simulation` is a standalone opt-in assembly for `HCGF.UtilityAI` and `HCGF.Rewind`. |
| `Data/` | — | `ConfigManifest.asset` and exported runtime JSON tables and localization files under `Data/Configs/`. |
| `Art/` | — | Imported sample art assets (`Art/Fonts/DouyinSansBold.ttf`). |
| `Scenes/` | — | `Boot.unity` (sole enabled build scene; contains only Main Camera and `GameLifetimeScope`). |
| `Editor/` | `Game.Editor` | Sample-only Editor menus: `SandboxMenu.cs` (`HCGF → Samples → Play Local Account and Store`) and `StarterPrefabMenu.cs` (`HCGF → Starter → ...`). |
| `Tests/` | `Game.Tests`, `Game.Tests.PlayMode`, `Game.Simulation.Tests` | EditMode tests (`Tests/Editor/`), PlayMode end-to-end & restart/sandbox tests (`Tests/PlayMode/`), and simulation tests (`Tests/PlayMode/Simulation/`). |

## Features (`Features/<Name>`)

| Feature | Assembly | Key types & prefabs | What it demonstrates |
|---|---|---|---|
| `Gameplay/` | `Game.Gameplay` (+ `Game.Gameplay.Simulation`) | `GameplayState`, `CombatSession`, `StrikeBossUndoableCommand`, `FloatingDamageText`, `GameplayHudPresenter`/`View`, `GameplayPausePopupPresenter`/`View`; `Simulation/`: `Forager`, `LocalHistory`, `RewindExample`; 3 prefabs | Table-driven boss combat, `CommandHistory` undo/redo, `ITimerService` skill cooldown, pooled floating damage labels, pause popup, and standalone UtilityAI + Rewind examples. |
| `Home/` | `Game.Features` | `HomeState`, `HomePresenter`, `HomeView`; `HomeView.prefab` | Lobby screen, BGM playback, `IPopupQueue` resume, `IPreloadService` resume, energy admission preflight before entering gameplay, and navigation via `IGameFlowNavigator`. |
| `Result/` | `Game.Features` | `ResultState`, `ResultPopupPresenter`, `ResultPopupView`; `ResultPopupView.prefab` | Typed `IPayloadState<LevelOutcomeArgs>`, atomic level settlement with `PendingRecovery` handling, rewarded-ad multiplier, and share reward. |
| `HeroUpgrade/` | `Game.Features` | `HeroUpgradeModel`, `HeroUpgradeService` | `SaveableModel<HeroUpgradeDto>` implementing `IHeroCombatStats`, atomic `SaveBatch` coin/gem upgrade and breakthrough spends, and quest progress reporting. |
| `Progression/` | `Game.Features` | `ProgressionModel`, `ProgressionService`, `ResultRewardService`, `SidebarRewardModel`, `GameLiveOpsCoordinator` | Schema-5 level admission tickets (`ILevelAdmission`, `ILevelAttemptSource`), idempotent run settlement (`hcgf-run/` prefix), atomic ad/share reward claims, red-dot coordination, and explicit legacy save migration. |
| `LiveOps/` | `Game.Features` | `CheckInPopupPresenter`/`View`, `QuestPopupPresenter`/`View`; 2 prefabs | 7-day daily check-in and daily quest modals, `IPopupQueue` lobby scheduling, and `IFlyingRewardService` arrival animations. |
| `Shop/` | `Game.Features` | `ShopService`, `ShopQuotes`, `ShopPopupPresenter`/`View`; `ShopPopupView.prefab` | Config-driven `ShopConfigTable` offers, quote staleness check (`PurchaseQuotedAsync`), atomic `SaveBatch` currency exchanges, and `remove_ads` purchase flow. |
| `Settings/` | `Game.Features` | `SettingsPopupPresenter`/`View`; `SettingsPopupView.prefab` | `IAudioService` music/SFX toggles, `IHapticsService.Enabled`, language switching with declarative `LocalizedTextView`, and `CloseOnBack`. |

## Level admission and settlement flow

1. `HomePresenter` preloads the HUD (`IGameplayPreflight`) and reserves an energy + admission ticket (`ILevelAdmission.Reserve`) in one save commit. A failed transition reuses the pending ticket; entering gameplay consumes it.
2. `GameplayState` calls `ILevelAttemptSource.BeginAttempt()` once on entry to issue a run ID (`hcgf-run/<series>/<number>`).
3. `ResultState` settles via `IProgressionService.CompleteLevelAsync(payload)`. `ProgressionModel` accepts only the active ticket or an identical replay of the latest result, and rejects abandoned, superseded, or pre-reset tickets.

## Switching from `SampleAssetService` to YooAsset

`GameLifetimeScope` overrides `RegisterCustomAssetBackend` to install `SampleAssetService` with serialized `starterPrefabs`. To switch a game to `YooAssetService`, collect all UI and gameplay prefabs into YooAsset bundles with matching addresses, then remove the `RegisterCustomAssetBackend` override. See [ASSET_AND_YOOASSET_GUIDE.md](../../../Docs/ASSET_AND_YOOASSET_GUIDE.md) and [ARCHITECTURE.md](../../../Docs/ARCHITECTURE.md).
