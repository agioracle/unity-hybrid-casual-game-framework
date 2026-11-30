# HCGF.Sample

[English](README.md) | 简体中文

零美术资源可运行的混合休闲完整示例，演示 **第一层框架 v0.2** 与 **全部 5 个第二层游戏模板套件** 的端到端协同。

## 演示内容

1. **组合根（`SampleLifetimeScope`）**：继承 `FrameworkLifetimeScope`，一键组装 `EconomyInstaller`、`MonetizationInstaller`、`LiveOpsInstaller`、`TemplateUIInstaller` 与 `DebugToolsInstaller`，并用 `SampleProceduralAssetService` 替代二进制 Prefab，开箱即跑。
2. **大厅（`HomeState` / `HomePresenter`）**：R3 响应式绑定金币/钻石/体力、攻击力升级（`UpgradeHeroPowerCommand`）、红点驱动 7 日签到 + 飞金币动效 + Toast。
3. **核心战斗（`GameplayState` / `GameplayHudPresenter`）**：战斗期间暂停 `IPreloadService` 后台下载、抖音端自动开启 `IGameRecorderService` 录屏、Boss 点击战斗与 `CommandHistory` 撤回操作。
4. **结算与变现（`ResultState` / `ResultPopupPresenter`）**：零装箱 `OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>`、x3 激励视频广告（`ClaimAdRewardCommand`）与 `HybridAdsGate` 插屏门控。

## 运行方式

1. 使用 **Unity 2022.3.62f3** 打开工程。
2. 新建空场景，创建 `GameObject` 挂载 `HCGF.Sample.SampleLifetimeScope`，点击 **Play** 即可体验。
