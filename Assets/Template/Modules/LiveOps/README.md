# HCGF.Template.LiveOps

[简体中文](README.zh-CN.md)

Install daily check-in and quests independently or together. The game owns rewards, progression and screens in `Assets/Game/`. The kit depends on neither Economy nor UI.

2.3 copies only selected `CheckIn/` and `Quests/` directories. The assembly and day calculation remain shared. Preview file and GUID conflicts before adding the other feature.

## Set the day boundary

`DayKeyUtility.GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)` applies the time zone and reset hour. For example, use `UTC+8` with a reset at `05:00`. On resume, `AppPauseEvent(false)` triggers a check for a new day.

- `new CheckInInstaller(settings).Install(builder)` registers `DailyCheckInModel` and `ICheckInService` through `CheckInService`. Set `cycleDays` to the required length, such as 7, 14 or 30 days. Set `loopAfterComplete` to `true` for recurring cycles or `false` for a single cycle.
- `new QuestInstaller(settings).Install(builder)` registers `QuestTrackerModel` and `IQuestService` through `QuestService`. The service resets `QuestSettings.dailyQuests` each day. `Advance(questId, delta)` marks local changes. `Quests` returns independent copies.

## Commit claims and rewards together

1. Create one batch in the game service. Use `PrepareClaim(batch, out day)` for check-in or `PrepareClaim(batch, questId)` for a completed quest. The current API replaces the old `TryClaim` call.
2. Prepare rewards in that batch. Use `PrepareAdvance` when a debit or level result also changes quest progress. Commit once.
3. Inspect `OperationResult` from the sample's `ClaimDailyCheckInAsync` or `ClaimQuestAsync`. Resolve `PendingRecovery` before another claim.

`DailyCheckInClaimedEvent(dayNumber)` and `QuestClaimedEvent(questId)` report committed changes. Never grant required rewards from listeners. The sample's `GameLiveOpsCoordinator` connects `CanClaim` and `ClaimableCount` to `GameRedDots`. Remove obsolete `redDotPath` settings and the `IRedDotService` constructor parameter when migrating older code.
