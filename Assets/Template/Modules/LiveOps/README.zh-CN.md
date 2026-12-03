# HCGF.Template.LiveOps

[English](README.md) | 简体中文

无业务策略耦合的 **每日签到** 与 **每日任务** 纯状态机内核套件，内置自定义时区与跨天重置点计算、红点树 `IRedDotService` 自动联动，以及小游戏后台隔夜唤醒（`AppPauseEvent(false)`）自动刷新。具体的发奖数值表与关卡进度拓扑留置在 `Assets/Game/` 业务层自由定制。

## 核心组件

- **`DayKeyUtility`**：支持时区偏移与每日凌晨刷点偏移的天序号计算器（`GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)`，如东八区每日 05:00 重置）。
- **每日签到内核（`CheckInInstaller`）**：
  - `DailyCheckInModel` 与 `ICheckInService`（`CheckInService`）：支持配置任意周期 `cycleDays`（7 日/14 日/30 日）及 `loopAfterComplete`（循环周签或一次性七日新手礼）。
  - 自动维护 `CheckInSettings.redDotPath` 红点叶节点，并在领取成功时发布 `DailyCheckInClaimedEvent(dayNumber)`。
- **每日任务内核（`QuestInstaller`）**：
  - `QuestTrackerModel` 与 `IQuestService`（`QuestService`）：跨天自动重置 `QuestSettings.dailyQuests`；业务层通过 `Advance(questId, delta)` 推进进度、调用 `TryClaim(questId)` 核销状态，自动联动 `QuestSettings.redDotPath` 红点数量并发布 `QuestClaimedEvent(questId)`。
- **按需独立选装**：签到（`CheckInInstaller`）与任务（`QuestInstaller`）可单独或组合注册。
