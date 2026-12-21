# LiveOps kit (HCGF.Template.LiveOps)

[简体中文](README.zh-CN.md)

Policy-free daily check-in and daily quest state trackers with timezone-aware day boundaries. Both features share one assembly and `DayKeyUtility`, but each can be installed independently; the game owns rewards, progression rules and UI.

| | |
|---|---|
| Assembly | `HCGF.Template.LiveOps` (namespace `HCGF.Template.LiveOps`) |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.md), [HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.md), UniTask, VContainer, R3.Unity |
| Installed by | `CheckInInstaller` (module ID `checkin`) and/or `QuestInstaller` (module ID `quests`) in **HCGF → Create Game** |

## When to use

Install `checkin` for multi-day daily login cycles (7, 14 or 30 days, looping or one-shot) and `quests` for daily goal progress and claim tracking. Generator 2.3 copies only the selected `CheckIn/` and/or `Quests/` subfolder into a generated game; use **HCGF → Manage Modules** to add the other later.

## Setup

Install either or both installers in `ConfigureGame`:

```csharp
new CheckInInstaller(new CheckInSettings
{
    cycleDays = 7,
    loopAfterComplete = true,
    utcOffsetHours = 8,
    resetHourOfDay = 5, // 05:00 UTC+8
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

- `CheckInInstaller` registers `DailyCheckInModel` (save key `tpl.liveops.checkin`, schema `1`) and `ICheckInService` (`CheckInService`).
- `QuestInstaller` registers `QuestTrackerModel` (save key `tpl.liveops.quests`, schema `2`) and `IQuestService` (`QuestService`).

## Usage

| Type | Purpose |
|---|---|
| `DayKeyUtility` | `GetDayIndex(utcNowSeconds, utcOffsetHours, resetHourOfDay)` computes the floor-divided day index. |
| `DailyCheckInModel` | Exposes `CycleDays`, `CurrentDayIndex`, `IsCompleted`, `CanClaim`, `EvaluateCanClaim()` and `RefreshStatus()`. |
| `ICheckInService` | `CanClaim`, `Refresh()`, and `PrepareClaim(SaveBatch batch, out int claimedDayNumber)`. |
| `DailyCheckInClaimedEvent` | Published on `IEventBus` after commit with 1-based `DayNumber`. |
| `QuestTrackerModel` | Exposes `Quests` (defensive copies), `ClaimableCount` and `EnsureDailyReset()`. |
| `IQuestService` | `Advance(questId, delta)`, `PrepareAdvance(batch, questId, delta)` and `PrepareClaim(batch, questId)`. |
| `QuestClaimedEvent` | Published on `IEventBus` after commit with `QuestId`. |

Commit a claim and its reward in a single `SaveBatch`:

```csharp
var batch = _save.BeginBatch();
if (!_checkIn.PrepareClaim(batch, out var dayNumber))
    return new OperationResult(OperationStatus.Rejected, "already_claimed");

// Prepare your game's reward for dayNumber on the same batch.
return _save.Commit(batch).ToOperationResult();
```

Both models subscribe to `AppPauseEvent` when `IEventBus` is provided and refresh day rollovers on foreground resume. `QuestTrackerModel` also listens to `LocalSaveRecoveredEvent` to re-run `EnsureDailyReset()`.

## Rules

- Always prepare the claim (`PrepareClaim`) and the reward grant in the same `SaveBatch`; never grant required rewards inside `DailyCheckInClaimedEvent` or `QuestClaimedEvent` listeners.
- Use `IQuestService.PrepareAdvance(batch, questId, delta)` when quest progress must commit atomically with a spend or level result; use `Advance(questId, delta)` only for standalone local updates.
- Inspect `OperationResult` from your game's claim service and resolve `PendingRecovery` before accepting another claim.
- Ensure every `QuestDefinition` has a non-empty unique `id` and `target > 0`; invalid definitions throw during `ResetDay` or save validation.

## Tests

EditMode coverage lives in `Assets/Template/Tests/Editor/TemplateEditModeTests.cs` (standalone check-in/quest installation, timezone boundaries, one-shot cycles, resume rollover and empty-quest dirty check) and `Samples/Assets/Game/Tests/Editor/DomainCommitTests.cs`.
