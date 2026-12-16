# HCGF.Rewind

[English](README.md)

在使用方的 asmdef 中引用 `HCGF.Rewind`。时间线用固定数组保存非托管帧类型的快照。采样、预览控制和恢复由游戏负责。

## 从第 2 步回到第 1 步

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
        return track.Commit(out int position) ? position : 20;
    }
}
```

示例返回 10。提交后保留 0 和 10，从 10 继续记录。取消则保留 20。若预览已改变场景，取消时还要单独恢复预览前的实际状态。

## 时间线规则

1. 至少预留两个位置。`Reset` 结束预览，只保留传入的初始帧，并递增 `Branch`。
2. 每个固定步长都在相同阶段调用 `Record`，空闲时也要记录。缓冲区满后覆盖最旧帧。预览期间记录会抛出异常。
3. `Begin` 至少需要两帧，且当前没有预览。`Seek` 以最新帧为零点，接收绝对偏移量。超过范围时停在最旧帧。负偏移或在预览外调用会抛出异常。
4. `Cancel` 只结束预览。偏移量为正时，`Commit` 返回选中的帧，丢弃后续帧并递增 `Branch`。否则结束预览，返回 false 并输出默认帧。

预留 `ceil(seconds / fixedStep) + 1` 个位置。以 50 Hz 记录 5 秒需要 251 帧。每帧 64 字节时，每条轨道的数据占 16,064 字节。步长变化后重建时间线。分支编号只在同一实例内有效，切换关卡或复用池中对象时另行检查对象代次。

## 命令与物理状态

- 预览期间禁止写入命令，暂停相关 AI 和计时器。只回退位置时，必须确保位置不影响命令及其有效性，才能保留撤销和重做。若距离影响命中判定，应同时回退两者，或禁止跨过命中点。
- 联合恢复成功后清空受影响的 `CommandHistory` 撤销栈和重做栈。普通撤销或重做成功后重置联合时间线。恢复期间，`LocalHistory.Seek` 返回所选帧但不移动游标。结算前封存时间线。存档、购买、广告奖励和任务奖励不参与回退。
- 接管前记录位姿、线速度、角速度、插值设置、碰撞与运动学标志。检查落点。失焦、暂停或禁用时取消预览。开始通知抛出异常时，`RewindExample` 取消预览、恢复物理状态并继续抛出异常。取消也失败时，`AggregateException` 包含两个错误。

参阅[实现](RewindTimeline.cs)和[测试](../../Tests/Rewind/RewindTests.cs)。在框架根目录运行 `python3 Tools/verification/verify_combinations.py --case rewind`。`LocalHistory` 和 `RewindExample` 位于 `Samples/Assets/Game/Features/Gameplay/Scripts/Simulation/`。
