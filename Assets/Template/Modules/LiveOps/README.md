# HCGF.Template.LiveOps

English | [简体中文](README.zh-CN.md)

Pluggable Game Template kit for Hybrid-Casual meta retention systems: level progression, 7-day check-in, event-driven daily quests, and offline idle earnings—all wired to `IRedDotService`.

## Key Components

- **`ProgressionModel`**: Persists `CurrentLevel`, `HighestUnlockedLevel`, `WinStreak`, 7-day `CheckInDay`, and `OfflineEarnings` anchor. Automatically updates `LiveOpsRedDots.DailyCheckIn` and `LiveOpsRedDots.OfflineEarnings`.
- **`QuestModel`**: Resets daily via `ITimeService.UtcDayIndex` using data-driven `LiveOpsSettings.dailyQuests` definitions, and subscribes directly to `LevelFinishedEvent` and `ItemChangedEvent` via `IEventBus` (zero coupling to gameplay classes). Automatically updates `LiveOpsRedDots.Quests`.
- **`ILiveOpsService` / `LiveOpsService`**: Clean domain methods (`CompleteLevel`, `TryClaimDailyCheckIn`, `TryClaimQuest`, `ClaimOfflineEarnings`) replacing per-button CommandBus boilerplate.
- **`LiveOpsInstaller`**: Single-line installer (delete the folder and remove this line if your game does not need these retention systems).
