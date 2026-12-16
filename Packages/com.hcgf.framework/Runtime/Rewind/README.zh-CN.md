# HCGF.Rewind

[English](README.md) | 简体中文

使用方 asmdef 引用 `HCGF.Rewind` 即可。时间轴以定长数组保存局内值快照，帧类型必须满足 unmanaged。时间轴只返回数据，游戏负责采样、控制权和恢复。

## 示例：从第 2 步返回第 1 步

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

示例返回 10。提交后保留 0 和 10，新采样从此处继续。取消则保留 20。若预览时修改了场景，取消时还要由游戏恢复预览前的实时状态。

## 时间轴规则

| 操作 | 行为 |
| --- | --- |
| 构造与 Reset | 容量至少为 2。Reset 结束预览，仅保留给定起点，并增加 Branch。 |
| Record | 每个固定步在同一阶段记录一次，静止也记录。满时覆盖最旧帧，预览中调用会抛异常。 |
| Begin / Seek | 至少有两帧且未在预览时才能开始。Seek 的绝对偏移从最新帧 0 算起，超出范围停在最旧帧。负数或预览外调用会抛异常。 |
| Cancel / Commit | Cancel 只关闭预览。Commit 在正偏移时返回目标帧、裁掉未来并增加 Branch，其他情况结束预览并返回 false 和默认帧。 |

容量按 `ceil(秒数 / 固定步长) + 1` 计算。50 Hz 记录 5 秒需要 251 帧，每帧 64 字节时每条轨道数据为 16,064 字节。改变步长时重新建轨。Branch 仅在同一实例内标记分支，跨关或回池另行检查对象代次。

## 与命令和物理协作

- 预览时阻止命令写入，暂停相关 AI 和计时器。若只恢复位置，且命令连有效性判断都与位置无关，可保留 Undo 和 Redo。位置影响攻击距离时两者关联，需联合恢复或禁止越过攻击。
- 联合恢复成功后清空相关 CommandHistory 的两个栈。普通 Undo 或 Redo 成功后以新状态重建联合时间轴。恢复回调内调用 LocalHistory.Seek 只返回已选帧，不能移动游标。结算前封闭历史，排除存档、支付、广告奖励和任务发放。
- 在接管刚体前保存位姿、速度、角速度、插值、碰撞和运动学设置。提交前验证落点，失焦、暂停或禁用时取消预览。开始通知抛异常时，RewindExample 会取消预览、恢复物理状态并向上传递异常。取消通知也失败时，AggregateException 会保留两个异常。

## 验证

参见 [实现](RewindTimeline.cs) 和 [测试](../../Tests/Rewind/RewindTests.cs)。在 HCGF 仓库根目录运行 `python3 Tools/verification/verify_combinations.py --case rewind`。组合示例位于 `Assets/Game/Features/Gameplay/Scripts/Simulation/` 下的 LocalHistory 和 RewindExample。
