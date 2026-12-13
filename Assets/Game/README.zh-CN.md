# Game（L3 具体游戏业务层）

[English](README.md) | 简体中文

本目录严格遵循 [HCGF 游戏项目目录结构规范](../../Docs/PROJECT_STRUCTURE.zh-CN.md)，内置一套零美术资源可运行的混合休闲起步工程，完整串联 L1 框架层（`Packages/com.hcgf.framework/`）与 L2 全部 5 个模板套件（`Assets/Template/Modules/`）。

## 程序集与目录分层

- **`Core/`（`Game.Core`）**：跨特性公共契约（`LevelOutcomeArgs`、`IHeroCombatStats`、`IHeroUpgradeService`、`IGameLiveOpsService`、`IGameFlowNavigator`）及导表生成的配置代码（`Core/Configs/Generated/`）。
- **`Features/Gameplay/`（`Game.Gameplay`）**：核心玩法会话（`CombatSession`）、可撤销/重做命令（`StrikeBossUndoableCommand`）、`ITimerService` 技能冷却、`GameplayState`、`GameplayHudView`/`GameplayHudPresenter` 与 `GameplayPausePopupView`/`GameplayPausePopupPresenter`，与局外商业化 UI 物理隔离。
- **`Features/{Home,Result,HeroUpgrade,Progression,Shop,Settings,LiveOps}/`（`Game.Features`）**：同级互不引用的局外特性纵切（大厅、结算、养成与组合突破、进度与存档迁移、商店、系统设置与 `LocalizedTextView`、7日签到与每日任务弹窗），严格通过 `Game.Core` 契约与 `IEventBus` 协作。
- **`Bootstrap/`（`Game.Bootstrap`）**：唯一根装配入口（`GameLifetimeScope`、`GameEntry`、`GameFlowNavigator`）及零资源演示用的 `ProceduralSampleAssetService`。
- **`Scenes/Boot.unity`**：`Build Settings` 唯一勾选的极简启动场景（仅 `Main Camera` + `GameLifetimeScope`）。
- **`Data/`**、**`Art/`**、**`Shared/`**：随包配置数据区（`ConfigManifest.asset`）、美术子资产交付区与跨特性公共入口区（`Shared/Prefabs/`、`Shared/Scripts/`）。
- **`Features/<Name>/`**：特性纵切（`Scripts/` + `Prefabs/`，`Gameplay/` 另含 `Levels/` 或 `Scenes/`）。
- **`Editor/`（`Game.Editor`）** 与 **`Tests/`（`Game.Tests` / `Game.Tests.PlayMode`）**：项目专属编辑器工具（`Game -> Refresh Config Manifest`）与 EditMode/PlayMode 回归测试。

## 快速运行

1. 在 Unity `2022.3.62f3` 中打开 `Assets/Game/Scenes/Boot.unity`。
2. 点击 **Play** 即可体验完整 `Home -> Shop -> Gameplay -> Result` 混合休闲闭环（配置表驱动关卡、中英文实时切换、养成升级、每日签到与任务红点、对象池飘字、可撤销战斗、激励广告三倍奖励、GM 调试浮窗）。
3. 接入 `Assets/Game/Shared/Prefabs/` 与 `Assets/Game/Features/<Name>/Prefabs/` 下的真实 YooAsset 资源包后，删除 `Bootstrap/GameLifetimeScope.cs` 中的 `RegisterCustomAssetBackend` 覆写即可自动切换至 `YooAssetService`。

## 对局身份

进入玩法时只调用一次 `ILevelAttemptSource.BeginAttempt()`。进度 schema 5 新增入场券，旧存档按无待用券迁移。大厅先预加载 HUD，再将扣体力和入场券一起提交。进入失败可凭原券重试，成功后核销。进度模型 把序列和已结算编号与奖励一起提交。仅当前对局或与最近结果完全相同的重放可成功，已放弃、被替代或重置前的编号不能结算。`hcgf-run/` 为保留前缀。外部 ID 在当前进度周期内逐条保存，长期游玩建议使用编号对局。迁移保留 schema 3 已记录的最后一个 ID，无法还原更早未记录的历史。

## 编辑器示例

打开 Boot 后，通过 **HCGF → Samples** 可单次启动 Counter、Merge、Runner 或 Idle。参见[快速开始](../../Docs/QUICKSTART.zh-CN.md)和 `Bootstrap/EditorSampleInstaller.cs`。各示例使用独立的游戏 ID，只有 Runner 和 Idle 安装模拟广告。三个棋盘示例共用 `Features/Samples/Scripts` 下的被动视图，各自的 Presenter 管理交互、订阅和窗口生命周期。打包时会排除这些分支。
