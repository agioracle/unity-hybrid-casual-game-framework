# 运营活动套件（HCGF.Template.LiveOps）

[English](README.md)

无策略绑定的每日签到和每日任务状态追踪器，支持按时区与重置小时计算跨天边界。两项功能共享同一程序集和 `DayKeyUtility`，但可独立安装；奖励内容、成长规则和界面由游戏层负责。

| | |
|---|---|
| Assembly | `HCGF.Template.LiveOps`（命名空间 `HCGF.Template.LiveOps`） |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md)、[HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)、UniTask、VContainer、R3.Unity |
| Installed by | **HCGF → Create Game** 中的 `CheckInInstaller`（模块 ID `checkin`）和/或 `QuestInstaller`（模块 ID `quests`） |

## 适用场景

需要多日签到周期（如 7/14/30 天，支持循环或单轮）时安装 `checkin`，需要每日目标进度与领取追踪时安装 `quests`。生成器 2.3 只会向生成的游戏复制选中的 `CheckIn/` 和/或 `Quests/` 子目录；后续可通过 **HCGF → Manage Modules** 补装另一项。

## 安装与配置

在 `ConfigureGame` 中按需注册一个或两个安装器：

```csharp
new CheckInInstaller(new CheckInSettings
{
    cycleDays = 7,
    loopAfterComplete = true,
    utcOffsetHours = 8,
    resetHourOfDay = 5, // UTC+8 05:00 重置
}).Install(builder);

new QuestInstaller(new QuestSettings
{
    utcOffsetHours = 8,
    resetHourOfDay = 5,
    dailyQuests = new[]
    {
        new QuestDefinition { id = "win_levels", target = 2 },
        new QuestDefinition { id = "spend_coins", target = 40 },
    },
}).Install(builder);
```

- `CheckInInstaller` 注册 `DailyCheckInModel`（存档键 `tpl.liveops.checkin`，schema `1`）和 `ICheckInService`（`CheckInService`）。
- `QuestInstaller` 注册 `QuestTrackerModel`（存档键 `tpl.liveops.quests`，schema `2`）和 `IQuestService`（`QuestService`）。

## 用法

| 类型 | 用途 |
|---|---|
| `DayKeyUtility` | `GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)` 按向下取整计算日期序号。 |
| `DailyCheckInModel` | 提供 `CycleDays`、`CurrentDayIndex`、`IsCompleted`、`CanClaim`、`EvaluateCanClaim()` 和 `RefreshStatus()`。 |
| `ICheckInService` | 提供 `CanClaim`、`Refresh()` 和 `PrepareClaim(SaveBatch batch, out int claimedDayNumber)`。 |
| `DailyCheckInClaimedEvent` | 提交后通过 `IEventBus` 发布，包含从 1 开始的 `DayNumber`。 |
| `QuestTrackerModel` | 提供 `Quests`（独立拷贝）、`ClaimableCount` 和 `EnsureDailyReset()`。 |
| `IQuestService` | 提供 `Advance(questId, delta)`、`PrepareAdvance(batch, questId, delta)` 和 `PrepareClaim(batch, questId)`。 |
| `QuestClaimedEvent` | 提交后通过 `IEventBus` 发布，包含 `QuestId`。 |

在同一个 `SaveBatch` 中提交领取状态和奖励：

```csharp
var batch = _save.BeginBatch();
if (!_checkIn.PrepareClaim(batch, out var dayNumber))
    return new OperationResult(OperationStatus.Rejected, "already_claimed");

// 在同一批次中准备第 dayNumber 天的游戏奖励。
return _save.Commit(batch).ToOperationResult();
```

提供 `IEventBus` 时，两个模型都会订阅 `AppPauseEvent`，在应用回到前台时检测跨天重置。`QuestTrackerModel` 还会监听 `LocalSaveRecoveredEvent` 以重新执行 `EnsureDailyReset()`。

## 规则

- 必须在同一个 `SaveBatch` 中同时准备领取（`PrepareClaim`）和奖励发放；禁止在 `DailyCheckInClaimedEvent` 或 `QuestClaimedEvent` 监听器中发放必需奖励。
- 当任务进度必须与扣费或关卡结算原子提交时，使用 `IQuestService.PrepareAdvance(batch, questId, delta)`；仅在独立的本地更新时使用 `Advance(questId, delta)`。
- 检查游戏领取服务返回的 `OperationResult`，遇到 `PendingRecovery` 必须先完成恢复再接受新的领取。
- 每条 `QuestDefinition` 都必须有非空唯一 `id` 且 `target > 0`；非法定义会在 `ResetDay` 或存档校验时抛出异常。

## 测试

EditMode 测试位于 `Assets/Template/Tests/Editor/TemplateEditModeTests.cs`（独立安装签到与任务、时区跨天边界、单轮周期、切回前台刷新与空任务脏标记校验）和 `Samples/Assets/Game/Tests/Editor/DomainCommitTests.cs`。
