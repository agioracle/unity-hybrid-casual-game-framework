# HCGF.Template.LiveOps

English | [简体中文](README.zh-CN.md)

Policy-free retention state-machine kernels for **Daily Check-In** and **Daily Quests**, supporting custom timezones/reset hours, automatic `IRedDotService` badge updates, and overnight app-resume (`AppPauseEvent(false)`) refresh. Concrete reward tables and genre-specific stage progression stay cleanly in `Assets/Game/`.

## Key Components

- **`DayKeyUtility`**: Computes timezone- and reset-hour-shifted day keys (`GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)`), e.g., `UTC+8` resetting at `05:00`.
- **Daily Check-In Kernel (`CheckInInstaller`)**:
  - `DailyCheckInModel` & `ICheckInService` (`CheckInService`): Supports configurable `cycleDays` (7-day, 14-day, 30-day) and `loopAfterComplete` (`true` for recurring login calendars, `false` for one-shot newbie check-ins).
  - Automatically syncs `CheckInSettings.redDotPath` and publishes `DailyCheckInClaimedEvent(dayNumber)`.
- **Daily Quest Kernel (`QuestInstaller`)**:
  - `QuestTrackerModel` & `IQuestService` (`QuestService`): Resets `QuestSettings.dailyQuests` across daily boundaries, advances quest progress via `Advance(questId, delta)`, claims completed quests via `TryClaim(questId)`, updates `QuestSettings.redDotPath`, and publishes `QuestClaimedEvent(questId)`.
- **Independent Installation**: Install either `new CheckInInstaller(settings).Install(builder)` or `new QuestInstaller(settings).Install(builder)` (or both).
