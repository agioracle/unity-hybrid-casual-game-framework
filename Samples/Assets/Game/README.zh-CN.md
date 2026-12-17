# 查看示例游戏的实现

[English](README.md)

示例游戏使用框架和全部 5 个功能套件。主要界面使用预制体。程序集边界见[项目目录规范](../../../Docs/PROJECT_STRUCTURE.zh-CN.md)。

隔离测试 `ProgressionModel_ExplicitImportMigratesBestWinStreakAndSurvivesRestart` 显式开启一次性导入，随后修改未划分玩家范围的源数据，确认重启后仍读取快照。正常运行示例时默认关闭该导入。

## 体验一局游戏

1. 用 Unity `2022.3.62f3` 打开 Samples 工程，加载 `Assets/Game/Scenes/Boot.unity`。Build Settings 只启用 Boot。场景根对象为 Main Camera 和 `GameLifetimeScope`。
2. 点击 **Play**。从首页进入商店，再开始关卡并完成结算。检查中英文切换、升级、每日签到和任务角标。
3. 检查配表驱动的关卡、对象池伤害飘字、战斗撤销、激励广告三倍奖励与 GM 调试面板。

## 确定修改位置

- `Core/` 存放 `Game.Core` 契约，包括 `LevelOutcomeArgs`、`IHeroCombatStats`、`IHeroUpgradeService`、`IGameLiveOpsService` 和 `IGameFlowNavigator`。导出器将配置类型写入 `Core/Configs/Generated/`。
- `Features/Gameplay/` 将 `Game.Gameplay` 与局外界面隔离。`CombatSession` 管理战斗，`StrikeBossUndoableCommand` 支持撤销与重做，`ITimerService` 记录技能冷却。相关状态与界面见 `GameplayState`、`GameplayHudView`、`GameplayHudPresenter`、`GameplayPausePopupView` 和 `GameplayPausePopupPresenter`。
- `Game.Features` 包含 Home、Result、HeroUpgrade、Progression、Shop、Settings 和 LiveOps。功能间通过 `Game.Core` 契约与 `IEventBus` 通信。示例包括 `LocalizedTextView`、组合突破、存档迁移，以及由 `IPopupQueue` 调度的七日签到与任务弹窗。
- `Bootstrap/` 对应 `Game.Bootstrap`。先查看 `GameLifetimeScope`、`GameEntry` 和 `GameFlowNavigator`。`SampleAssetService` 解析序列化预制体引用。
- `Data/` 存放 `ConfigManifest.asset` 和运行时数据。`Art/` 存放导入的资源。脚本与预制体放在 `Features/<Name>/` 下。按需在 Gameplay 中增加 Levels 或 Scenes。复用资源与代码分别放在 `Shared/Prefabs/` 和 `Shared/Scripts/`。
- `Editor/` 的 `Game.Editor` 提供预制体工具。`Tests/` 中的 `Game.Tests` 和 `Game.Tests.PlayMode` 分别运行 EditMode 与 PlayMode 测试。

切换到 `YooAssetService` 前，先配置共享和功能预制体的资源包地址，再移除 `Bootstrap/GameLifetimeScope.cs` 中的 `RegisterCustomAssetBackend` 重写。

## 对局入场与结算

进度数据版本 5 新增入场券，旧存档迁移后没有待用券。首页预加载 HUD 后，在同一批次扣除体力并生成入场券。切换失败可复用原券，进入成功后核销。进入玩法时只调用一次 `ILevelAttemptSource.BeginAttempt()`。

进度模型将序列、结算编号和奖励一起提交。只接受当前对局凭据或与最近结果完全一致的重放。已放弃、被替代或重置前的凭据均不能结算。`hcgf-run/` 为保留前缀。外部 ID 在当前进度代次内须逐条保存，长时间运行时优先使用编号凭据。迁移保留版本 3 的最后一个 ID，无法还原此前未记录的 ID。
