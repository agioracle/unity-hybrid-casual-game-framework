# HCGF.Template.LiveOps

[English](README.md) | 简体中文

可插拔游戏模板套件，提供混合休闲高频留存外围系统：关卡进度与连胜、7 日循环签到、纯事件驱动每日任务与离线挂机收益（全部自动联动框架红点树 `IRedDotService`）。

## 核心组件

- **`ProgressionModel`**：持久化 `CurrentLevel`、`HighestUnlockedLevel`、`WinStreak`、7 日签到进度与离线收益锚点，自动维护 `LiveOpsRedDots.DailyCheckIn` 与 `LiveOpsRedDots.OfflineEarnings`。
- **`QuestModel`**：基于 `ITimeService.UtcDayIndex` 与配置化的 `LiveOpsSettings.dailyQuests` 每日重置，在构造函数中直接订阅 `LevelFinishedEvent` 与 `ItemChangedEvent`（与核心玩法零耦合），自动维护 `LiveOpsRedDots.Quests`。
- **`ILiveOpsService` / `LiveOpsService`**：直观的领域服务方法（`CompleteLevel`、`TryClaimDailyCheckIn`、`TryClaimQuest`、`ClaimOfflineEarnings`），零样板代码。
- **`LiveOpsInstaller`**：单行安装器（不需要时直接删掉目录与安装行即可）。
