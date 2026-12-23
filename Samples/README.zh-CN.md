# HCGF 参考示例工程（`Samples/`）

[English](README.md)

独立可运行的 Unity **2022.3.62f3** 参考游戏工程，完整展示 `com.hcgf.framework` 与全部 5 个模板功能套件（`Economy`、`Monetization`、`LiveOps`、`UI`、`Debug`）的协作方式。工程通过 [Packages/manifest.json](Packages/manifest.json) 中的相对 `file:` 路径引用本地包，使仓库根目录保持未初始化状态。

## 打开与试玩

1. 在 Unity `2022.3.62f3` 中直接打开 `Samples/` 目录（保持其位于仓库内原位置）。
2. 打开 `Assets/Game/Scenes/Boot.unity`（Build Settings 中唯一启用的场景）并点击 **Play**。
3. 跑通主循环：从 Home 进入关卡、攻击 Boss、测试技能冷却与战斗撤销/重做、暂停/继续、结算并在 Result 领取激励广告多倍奖励，返回 Home。
4. 体验英雄升级、7 日签到、每日任务、商店（`remove_ads`）、中英文切换，以及 GM 调试面板（**LiveOps → Toggle A/B RemoteCfg** 可在内存中切换体力消耗与广告倍率）。
5. 停止并重新进入 Play Mode，确认进度持久化且不会重复发放奖励。

### 关后插屏

第 1 关是示例的教程关。输赢都不展示插屏。第 2 关起，点击结算页的“继续”才尝试展示。已领取本次激励、拥有免广告、远程关闭、冷却中或广告不可用时直接回到 Home。广告未关闭时连点不会提前离开。主动激励仍由玩家选择。若期间发生新结算，旧窗口跳过插屏。旧广告的延迟关闭回调不会跳转新窗口。

要调整教程范围，修改 `ProgressionModel.IsTutorialResult`。胜利已推进当前等级，判断时要减一。策略由 `GameFeatureInstaller` 接到 `MonetizationSettings.interstitialGate`，只限制 `post_level`。参见[插屏验证](../Docs/TESTING.zh-CN.md#关后插屏)。

### 结算页的可选入口

- 胜利后可主动选择激励。拥有免插屏权益仍能看激励，观看前的基础奖励已提交。
- 用下方本地账号与商店沙盒通过第 1 关，再在第 2 关失败。未购买免插屏且允许新购时，点击“打开商店”可以查看免插屏商品。只有在商店里再次点击商品才会下单。普通离线游戏没有该入口。
- 点击过任一入口后，本次窗口的“继续”不再派发插屏。停用、拒绝或失败都不会触发另一项商业动作。见[决策验证](../Docs/TESTING.zh-CN.md#结算商业决策)。

结算奖励必须大于零，且钱包能容纳加成。重置后若同一局的领取记录仍在，结算页不会再次派发激励或插屏。切号或重置会使已打开的商店报价失效，请重新打开商店确认。已拥有去广告时，重复点击不会下新单。

### 结算激励倍率

`ResultAdPolicy` 在开局读取 `result_ads.json` 的 `default` 行（默认 3），再读与 `PlatformKind` 同名的可选行（如 `WeChatMiniGame`），最后应用 `result_ad_multiplier`。无表时用代码默认 3。仅接受 2–10 的整数。新覆盖格式为 `v1:正整数修订号:倍率:UTC过期秒数`，例如 `v1:7:5:2000000000`。修订号标记发布版本，允许回滚。旧整数覆盖仍可用，修订号为 0，无过期时间。

GM 切换到 B 后，下一局使用 5 倍，覆盖有效一小时。切回 A 清空该键。无效、过期或读取失败时使用有效本地值。`AttemptAdPolicy` 和 `LastAdPolicy` 可查看来源、修订号与回退原因。`result.reward_enabled` 仍在派发前检查。

进度存档 v6 在结算时同时保存基础奖励、倍率、版本、来源、回退原因和额外金币。开窗显示基础奖励，广告按钮显示含基础奖励的总额。重启和重放不会改价。金额溢出只关闭额外奖励。新外部结果需要确认报价，变价后须再次点击。原生 v5 及更早的结果缺少报价和未派发证明，已领取只显示状态，未领取保留待核对。不要用今天的倍率或位置名补算。

派发前多一次本地提交，将原操作 ID、epoch 和金额写入 `game.result_dispatches`。该记录按玩家隔离、重置时保留、不做云同步。广告成功后，金币、任务、去重和移除未决记录同批提交。明确拒绝则释放预约，原报价保留。渠道返回 `Failed`、抛出异常或丢失回调时保留预约，禁止重播或猜测发奖。原 ID 对应的已观察奖励可通过套件的 `IObservedRewardRecovery` 重试结算，换局和紧急停用不影响这条恢复路径。模拟渠道只能在进程内重试已观测的成功，跨崩溃核对需要渠道回执。回退时清空覆盖，保留 v6 读取和恢复路径。

### 本地账号与商店沙盒

在停止 Play Mode 且打开 `Assets/Game/Scenes/Boot.unity` 时，执行菜单 `HCGF → Samples → Play Local Account and Store`。该入口会以独立会话游戏 ID（`hcgf.showcase.sandbox`）启用 `DevelopmentAccountInstaller` 与 `DevelopmentStoreInstaller`，用于验证 `remove_ads`、**Simulation** 调试命令（停售、补单恢复、同步）和本地云同步，不影响常规离线 Play Mode。

## 展示内容

- **组合根与启动流程**：[GameLifetimeScope.cs](Assets/Game/Bootstrap/GameLifetimeScope.cs) 装配框架、全部 5 个模板套件、本地与远程配置（`LocalConfigInstaller` + `RemoteConfigInstaller`）及垂直功能切片。
- **预制体 UI 与本地资产后端**：`SampleAssetService` 通过 `GameLifetimeScope` 上序列化的 `Starter Prefabs` 映射加载预制体，无需构建 YooAsset 资源包。
- **玩法与模拟**：配表驱动的 Boss 战斗、对象池飘字、`CommandHistory` 撤销/重做，以及独立的 `HCGF.UtilityAI`（`Forager`）和 `HCGF.Rewind`（`LocalHistory`、`RewindExample`）示例。
- **安全进度与存档**：Schema 5 入场票据、原子 `SaveBatch` 领取，以及旧版本存档迁移的隔离测试。

完整代码结构与功能列表见 [Assets/Game/README.zh-CN.md](Assets/Game/README.zh-CN.md)。

## 示例内置编辑器工具

在停止 Play Mode 且打开 `Boot.unity` 时，可使用 [StarterPrefabMenu.cs](Assets/Game/Editor/StarterPrefabMenu.cs) 提供的工具：

- `HCGF → Starter → Startup Diagnostics`：查看当前编辑器会话最近一次启动失败信息，并快速跳转到 `GameUIInstaller.cs` 或 `Boot.unity`。
- `HCGF → Starter → Check Prefabs`：校验所有 `Starter Prefabs` 地址、丢失脚本以及必需的根 UI 组件（`ViewBase`、`Canvas`、`CanvasGroup`、`GraphicRaycaster`、`SafeAreaFitter`）。
- `HCGF → Starter → Bind Selected Prefab`：将在 Project 窗口选中的根预制体以 `UI/<prefab-name>` 绑定到 `GameLifetimeScope`。随后在 `GameUIInstaller.cs` 中注册相同地址并保存 `Boot.unity`。

## 运行测试与验证

在**仓库根目录**执行以下命令：

```sh
# 修改 Samples/Sources/ConfigSource/JSON/ 后重新导表并校验
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check

# 完整隔离验证（自动复制到临时工作区运行）
python3 Tools/verification/verify_sample.py
```

`verify_sample.py` 会检查依赖版本与 NuGet 一致性、验证配置导出无脏差异，并在临时副本中依次执行 EditMode、PlayMode、`MiniGameAssetValidator.ValidateProjectAssetsBatch` 与 `verify_contracts.py`，结果写入 `Evidence/`。可选参数：`--target wechat|douyin|ios`、`--sdk-root <dir>`、`--export`、`--keep-project`。详见 [TESTING.zh-CN.md](../Docs/TESTING.zh-CN.md)。

## 规则

- 保持 `Samples/` 在仓库中的原始位置，移动会破坏 `Samples/Packages/manifest.json` 中的相对 `file:../../` 包引用。
- 在此编写真实的示例预制体、演示玩法及其测试；可复用的通用机制应放在 `Packages/com.hcgf.framework/` 或 `Assets/Template/`。
- 切勿直接对仓库内的 `Samples/` 目录运行 Unity `-batchmode`，必须通过 `python3 Tools/verification/verify_sample.py` 在临时副本中运行。
- 切勿将微信/抖音 SDK 或构建产物放入 `Samples/`；平台目标副本流程见 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
- 新建游戏时不要复制 `Samples/`，请按 [QUICKSTART.zh-CN.md](../Docs/QUICKSTART.zh-CN.md) 使用 `HCGF → Create Game`，功能开发参考 [FEATURE_COOKBOOK.zh-CN.md](../Docs/FEATURE_COOKBOOK.zh-CN.md)。
- `SampleAssetService`、沙盒账号/商店和默认存档盐值仅用于开发演示，正式发布前必须替换为生产实现。
