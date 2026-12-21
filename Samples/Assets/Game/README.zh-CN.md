# 示例游戏代码结构（`Samples/Assets/Game/`）

[English](README.md)

`Samples/` 参考游戏的源码组织说明。启动与验证步骤见 [Samples/README.zh-CN.md](../../README.zh-CN.md)，程序集依赖边界见 [PROJECT_STRUCTURE.zh-CN.md](../../../Docs/PROJECT_STRUCTURE.zh-CN.md)。

## 目录与程序集布局

| 目录 | 程序集 | 职责 |
|---|---|---|
| `Bootstrap/` | `Game.Bootstrap` | 组合根（[GameLifetimeScope.cs](Bootstrap/GameLifetimeScope.cs)）、`GameEntry`、`GameFlowNavigator`、各安装器（`GameEconomyInstaller`、`GameFeatureInstaller`、`GameUIInstaller`）、`GameConfigBootStep`、`SampleAssetService`、`StarterDiagnostics`，以及仅限编辑器的 `Simulation/` 沙盒安装器（`DevelopmentAccountInstaller`、`DevelopmentStoreInstaller`）。 |
| `Core/` | `Game.Core` | 跨功能契约（[GameContracts.cs](Core/Contracts/GameContracts.cs)）、`GameConfigQueries.cs`，以及导表生成的 `Core/Configs/Generated/` DTO 与清单。 |
| `Features/` | `Game.Features`、`Game.Gameplay`、`Game.Gameplay.Simulation` | 垂直功能切片（各自持有 `Scripts/` 与 `Prefabs/`）。`Gameplay` 独立成程序集；`Simulation` 是按需引用的独立程序集，演示 `HCGF.UtilityAI` 与 `HCGF.Rewind`。 |
| `Data/` | — | `ConfigManifest.asset` 及导出至 `Data/Configs/` 的运行时 JSON 配表与多语言文件。 |
| `Art/` | — | 示例美术资源（`Art/Fonts/DouyinSansBold.ttf`）。 |
| `Scenes/` | — | `Boot.unity`（Build Settings 中唯一启用的场景，仅包含 Main Camera 与 `GameLifetimeScope`）。 |
| `Editor/` | `Game.Editor` | 示例专用编辑器菜单：`SandboxMenu.cs`（`HCGF → Samples → Play Local Account and Store`）与 `StarterPrefabMenu.cs`（`HCGF → Starter → ...`）。 |
| `Tests/` | `Game.Tests`、`Game.Tests.PlayMode`、`Game.Simulation.Tests` | EditMode 测试（`Tests/Editor/`）、PlayMode 端到端与重启/沙盒测试（`Tests/PlayMode/`），以及模拟模块测试（`Tests/PlayMode/Simulation/`）。 |

## 功能列表（`Features/<Name>`）

| 功能目录 | 程序集 | 核心类型与预制体 | 展示内容 |
|---|---|---|---|
| `Gameplay/` | `Game.Gameplay`（+ `Game.Gameplay.Simulation`） | `GameplayState`、`CombatSession`、`StrikeBossUndoableCommand`、`FloatingDamageText`、`GameplayHudPresenter`/`View`、`GameplayPausePopupPresenter`/`View`；`Simulation/`：`Forager`、`LocalHistory`、`RewindExample`；3 个预制体 | 配表驱动的 Boss 战斗、`CommandHistory` 撤销/重做、`ITimerService` 技能冷却、对象池伤害飘字、暂停弹窗，以及独立的 UtilityAI 与 Rewind 示例。 |
| `Home/` | `Game.Features` | `HomeState`、`HomePresenter`、`HomeView`；`HomeView.prefab` | 大厅界面、BGM 播放、恢复 `IPopupQueue` 与 `IPreloadService`、入局前预加载与体力票据预留，以及通过 `IGameFlowNavigator` 跳转。 |
| `Result/` | `Game.Features` | `ResultState`、`ResultPopupPresenter`、`ResultPopupView`；`ResultPopupView.prefab` | 带载荷的 `IPayloadState<LevelOutcomeArgs>`、支持 `PendingRecovery` 等待的原子关卡结算、激励广告多倍奖励与分享奖励。 |
| `HeroUpgrade/` | `Game.Features` | `HeroUpgradeModel`、`HeroUpgradeService` | 实现 `IHeroCombatStats` 的 `SaveableModel<HeroUpgradeDto>`、基于 `SaveBatch` 的金币/宝石原子升级与突破，以及任务进度上报。 |
| `Progression/` | `Game.Features` | `ProgressionModel`、`ProgressionService`、`ResultRewardService`、`SidebarRewardModel`、`GameLiveOpsCoordinator` | Schema 5 入场票据（`ILevelAdmission`、`ILevelAttemptSource`）、幂等局结算（`hcgf-run/` 前缀）、原子广告/分享领奖、红点协调与显式旧存档迁移。 |
| `LiveOps/` | `Game.Features` | `CheckInPopupPresenter`/`View`、`QuestPopupPresenter`/`View`；2 个预制体 | 7 日签到与每日任务弹窗、`IPopupQueue` 大厅弹窗排队，以及 `IFlyingRewardService` 飞入动效回调。 |
| `Shop/` | `Game.Features` | `ShopService`、`ShopQuotes`、`ShopPopupPresenter`/`View`；`ShopPopupView.prefab` | 配表驱动的 `ShopConfigTable` 商品、报价防过期校验（`PurchaseQuotedAsync`）、`SaveBatch` 原子兑换与 `remove_ads` 购买流程。 |
| `Settings/` | `Game.Features` | `SettingsPopupPresenter`/`View`；`SettingsPopupView.prefab` | `IAudioService` 音乐/音效开关、`IHapticsService.Enabled`、声明式 `LocalizedTextView` 多语言切换与 `CloseOnBack`。 |

## 关卡入场与结算流程

1. `HomePresenter` 先通过 `IGameplayPreflight` 预加载 HUD，再通过 `ILevelAdmission.Reserve` 在单次存档提交中扣除体力并生成入场票据。若切场景失败会复用该票据；成功进入玩法后消耗票据。
2. `GameplayState` 在进入时调用一次 `ILevelAttemptSource.BeginAttempt()`，签发当次局 ID（`hcgf-run/<series>/<number>`）。
3. `ResultState` 调用 `IProgressionService.CompleteLevelAsync(payload)` 结算。`ProgressionModel` 仅接受当前有效票据或最新结果的完全重放，拒绝废弃、被替代或重置前的票据。

## 从 `SampleAssetService` 切换至 YooAsset

`GameLifetimeScope` 重写了 `RegisterCustomAssetBackend`，使用序列化的 `starterPrefabs` 装配 `SampleAssetService`。切换到 `YooAssetService` 时，先将所有 UI 与玩法预制体按相同地址配置到 YooAsset 资源包，再移除 `RegisterCustomAssetBackend` 重写即可。详见 [ASSET_AND_YOOASSET_GUIDE.zh-CN.md](../../../Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md) 与 [ARCHITECTURE.zh-CN.md](../../../Docs/ARCHITECTURE.zh-CN.md)。
