# HCGF.Template.LiveOps

English | [简体中文](README.zh-CN.md)

Policy-free retention state-machine kernels for **Daily Check-In** and **Daily Quests**, supporting custom timezones/reset hours, read-only reactive claim state, and overnight app-resume (`AppPauseEvent(false)`) refresh. Concrete reward tables and genre-specific stage progression stay cleanly in `Assets/Game/`.

## Key Components

- **`DayKeyUtility`**: Computes timezone- and reset-hour-shifted day keys (`GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)`), e.g., `UTC+8` resetting at `05:00`.
- **Daily Check-In Kernel (`CheckInInstaller`)**:
  - `DailyCheckInModel` & `ICheckInService` (`CheckInService`): Supports configurable `cycleDays` (7-day, 14-day, 30-day) and `loopAfterComplete` (`true` for recurring login calendars, `false` for one-shot newbie check-ins).
  - Exposes `CanClaim` for game-owned UI bindings and publishes `DailyCheckInClaimedEvent(dayNumber)`.
- **Daily Quest Kernel (`QuestInstaller`)**:
  - `QuestTrackerModel` & `IQuestService` (`QuestService`): Resets `QuestSettings.dailyQuests` across daily boundaries, advances quest progress via `Advance(questId, delta)`, claims completed quests via `PrepareClaim(batch, questId)`, exposes `ClaimableCount`, and publishes `QuestClaimedEvent(questId)`.
- **Independent Installation**: Install either `new CheckInInstaller(settings).Install(builder)` or `new QuestInstaller(settings).Install(builder)` (or both).

The kit has no HCGF.UI dependency. The sample GameLiveOpsCoordinator owns subscriptions from CanClaim/ClaimableCount to GameRedDots. Pre-release migration: remove redDotPath settings and the IRedDotService constructor parameter; install UI only in games that display it.

## Batched claims

Pre-release migration: bare `TryClaim` was removed. The game domain service creates a batch, calls check-in `PrepareClaim(batch, out day)` or quest `PrepareClaim(batch, questId)`, prepares Economy rewards in that same batch, and commits once. Events only announce committed facts; required rewards are never event handlers. Use `PrepareAdvance` for quest progress coupled to a debit or level result. Ordinary `Advance` remains a local dirty change. `Quests` returns detached copies.

The sample Game exposes `ClaimDailyCheckInAsync` / `ClaimQuestAsync` with `OperationResult`; pending recovery must not be treated as permission to repeat a claim. The kit still has no Economy/UI dependency.
