# HCGF.Rewind

[English](README.md)

固定容量的环形缓冲时间线，用于记录并无损回溯 `unmanaged` 玩法快照。纯 C# 实现，每帧零堆分配，不依赖 Unity 引擎。

| | |
|---|---|
| 程序集 | `HCGF.Rewind`（命名空间 `HCGF.Rewind`） |
| 依赖 | 无（`noEngineReferences: true`） |
| 接入方式 | 在业务程序集的 `.asmdef` 中引用 `HCGF.Rewind` |

## 适用场景

当玩法需要本地时间回溯（如回退移动、物理姿态或固定步长状态），且玩家在确认前需要拖动预览历史帧时使用 `HCGF.Rewind`。切勿用于回滚持久化存档、内购、广告奖励或任务领取记录。

## 配置

在玩法程序集的 `.asmdef` 的 `references` 中添加 `"HCGF.Rewind"`。缓冲容量按 `ceil(seconds / fixedStep) + 1` 计算（例如 50 Hz 下记录 5 秒需要 `251` 帧）。若固定步长发生变化，请重建时间线。

## 用法

| `RewindTimeline<TFrame>` 成员 | 用途 |
|---|---|
| `RewindTimeline(int capacity)` | 为 `where TFrame : unmanaged` 分配环形缓冲（`capacity >= 2`）。 |
| `Capacity`、`Count`、`IsPreviewing`、`Offset`、`Branch` | 缓冲容量、已记录帧数、是否处于预览、距最新帧的回退步数（`0` 为最新）以及单调递增的分支计数。 |
| `Reset(in TFrame initial)` | 结束预览，仅保留 `initial`（`Count = 1`、`Offset = 0`），并递增 `Branch`。 |
| `Record(in TFrame frame)` | 追加快照，缓冲满时覆盖最旧帧；预览期间调用会抛出异常。 |
| `Begin()` | 在未预览且 `Count >= 2` 时进入预览模式。 |
| `Seek(int stepsBack)` | 将 `Offset` 设为 `min(stepsBack, Count - 1)` 并返回对应帧；未预览或 `stepsBack < 0` 时抛出异常。 |
| `Cancel()` | 结束预览（`IsPreviewing = false`、`Offset = 0`），不修改已记录的历史。 |
| `Commit(out TFrame frame)` | 若处于预览且 `Offset > 0`，丢弃后续帧、递增 `Branch`、退出预览并输出目标帧；否则取消预览并返回 `false`。 |

```csharp
using HCGF.Rewind;

public static class PositionHistory
{
    public static int Example()
    {
        var track = new RewindTimeline<int>(251);
        track.Reset(0);
        track.Record(10);
        track.Record(20);
        if (!track.Begin()) return 20;
        int preview = track.Seek(1);
        if (preview < 0)
        {
            track.Cancel();
            return 20;
        }
        return track.Commit(out int position) ? position : 20; // 返回 10
    }
}
```

## 规则

- 在每个固定步长的同一阶段调用 `Record`（包括静止帧），使 `stepsBack` 与时间线性对应。
- 如果预览过程修改了场景变换或刚体状态，取消预览（`Cancel()`）时由业务侧自行恢复原始实时状态。
- `IsPreviewing` 为 `true` 时阻止命令写入，并暂停相关 AI 和计时器。
- 与 `CommandHistory` 联合处理耦合规则时，联合 `Commit` 后清空双方撤销/重做栈；普通 Undo/Redo 成功后对时间线调用 `Reset`。
- 关卡结算前封存时间线；应用失焦、暂停或组件禁用时取消未完成的预览。
- `Branch` 仅在单个实例内区分分支；跨关卡或对象池复用时需另外校验对象代次（generation）。

## 测试

- 实现代码：[RewindTimeline.cs](RewindTimeline.cs)
- 单元测试：[RewindTests.cs](../../Tests/Rewind/RewindTests.cs)（覆盖无损预览、`Cancel`/`Commit`、环形覆盖、偏移钳制与零 GC 分配）。
- 在仓库根目录执行 `python3 Tools/verification/verify_combinations.py --case rewind` 可验证独立编译。
- 物理与 `CommandHistory` 联动示例见 `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/LocalHistory.cs` 和 `RewindExample.cs`。
