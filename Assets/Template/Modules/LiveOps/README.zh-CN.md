# HCGF.Template.LiveOps

[English](README.md) | 简体中文

无业务策略耦合的 **每日签到** 与 **每日任务** 纯状态机内核套件，内置自定义时区与跨天重置点计算、只读响应式领取状态，以及小游戏后台隔夜唤醒（`AppPauseEvent(false)`）自动刷新。具体的发奖数值表与关卡进度拓扑留置在 `Assets/Game/` 业务层自由定制。

## 核心组件

- **`DayKeyUtility`**：支持时区偏移与每日凌晨刷点偏移的天序号计算器（`GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)`，如东八区每日 05:00 重置）。
- **每日签到内核（`CheckInInstaller`）**：
  - `DailyCheckInModel` 与 `ICheckInService`（`CheckInService`）：支持配置任意周期 `cycleDays`（7 日/14 日/30 日）及 `loopAfterComplete`（循环周签或一次性七日新手礼）。
  - 通过 `CanClaim` 暴露状态供游戏绑定 UI，并在领取成功时发布 `DailyCheckInClaimedEvent(dayNumber)`。
- **每日任务内核（`QuestInstaller`）**：
  - `QuestTrackerModel` 与 `IQuestService`（`QuestService`）：跨天自动重置 `QuestSettings.dailyQuests`；业务层通过 `Advance(questId, delta)` 推进进度、调用 `PrepareClaim(batch, questId)` 核销状态，通过 `ClaimableCount` 暴露可领取数量并发布 `QuestClaimedEvent(questId)`。
- **按需独立选装**：签到（`CheckInInstaller`）与任务（`QuestInstaller`）可单独或组合注册。

本套件不依赖 HCGF.UI。示例 GameLiveOpsCoordinator 负责订阅 CanClaim/ClaimableCount 并更新 GameRedDots。发布前迁移：移除 redDotPath 配置和构造函数的 IRedDotService 参数；游戏按需安装 UI。

## 批次领取

发布前迁移：原 `TryClaim` 裸领取入口已移除。Game 领域服务先 `BeginBatch()`，再调用签到 `PrepareClaim(batch, out day)` 或任务 `PrepareClaim(batch, questId)`，将 Economy 的 `PrepareGrant` 放进同一批次，最后仅提交一次。事件只通知已完成事实，不负责必须成功的发奖。与扣款/过关强关联的任务进度使用 `PrepareAdvance` 加入同一批次。普通 `Advance` 是本地 dirty 变化。`Quests` 返回副本，不开放持久化对象的修改权。

示例 Game 对外使用 `ClaimDailyCheckInAsync` / `ClaimQuestAsync`，返回 `OperationResult`；待恢复不能解释为可重新领取。模板保持不依赖 Economy/UI。
