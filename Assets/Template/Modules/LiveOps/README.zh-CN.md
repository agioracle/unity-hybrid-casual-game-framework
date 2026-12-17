# HCGF.Template.LiveOps

[English](README.md)

每日签到和任务可独立安装，也可同时安装。奖励、进度规则与界面放在 `Assets/Game/`。活动套件不依赖经济或 UI 套件。

2.3 只复制所选的 `CheckIn/` 或 `Quests/` 子目录。二者共用原程序集和换日算法。增装前检查同名文件和 GUID 冲突。

## 设置换日时间

`DayKeyUtility.GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)` 根据时区与重置时间计算日期编号。例如，在 `UTC+8` 时区每天 `05:00` 重置。应用恢复时，`AppPauseEvent(false)` 触发换日检查。

- `new CheckInInstaller(settings).Install(builder)` 注册 `DailyCheckInModel` 和由 `CheckInService` 实现的 `ICheckInService`。用 `cycleDays` 设置周期，例如 7、14 或 30 天。将 `loopAfterComplete` 设为 `true` 可循环签到，设为 `false` 则只运行一个周期。
- `new QuestInstaller(settings).Install(builder)` 注册 `QuestTrackerModel` 和由 `QuestService` 实现的 `IQuestService`。服务每天重置 `QuestSettings.dailyQuests`。`Advance(questId, delta)` 将本地进度标为已修改。`Quests` 返回独立副本。

## 同时提交领取记录与奖励

1. 在游戏服务中创建一个批次。签到调用 `PrepareClaim(batch, out day)`，已完成的任务调用 `PrepareClaim(batch, questId)`。当前接口已取代旧的 `TryClaim`。
2. 在同一批次准备奖励。若扣费或结算也改变任务进度，使用 `PrepareAdvance`。最后只提交一次。
3. 检查示例中 `ClaimDailyCheckInAsync` 或 `ClaimQuestAsync` 返回的 `OperationResult`。遇到 `PendingRecovery` 时先恢复，不能直接重复领取。

`DailyCheckInClaimedEvent(dayNumber)` 和 `QuestClaimedEvent(questId)` 只通知已经提交的变更。不要在监听器中发放必需奖励。示例中的 `GameLiveOpsCoordinator` 以 `CanClaim` 和 `ClaimableCount` 更新 `GameRedDots`。迁移早期代码时，移除旧的 `redDotPath` 设置与 `IRedDotService` 构造参数。
