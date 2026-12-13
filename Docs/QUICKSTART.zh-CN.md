# HCGF 快速上手指南

[English](QUICKSTART.md) | 简体中文

在 **Unity 2022.3.62f3** 中跑通 HCGF 框架、模板套件与混合休闲起步游戏，并掌握符合规范的业务模块开发流程与 App / 微信小游戏 / 抖音小游戏多端配置切换。

---

## 1. 环境准备与打开工程

1. 安装 **Unity 2022.3.62f3**（按需勾选 **Android**、**iOS** 与 **WebGL** 构建模块）。
2. 在 Unity Hub 中打开仓库根目录（`ProjectSettings/ProjectVersion.txt` 已锁定版本为 `2022.3.62f3`）。
3. 等待 UPM 自动解析 `UniTask`、`VContainer`、`YooAsset`、`R3.Unity` 与 `Test Framework`。
   - `R3 1.3.1` 核心 NuGet DLL 已预置在 `Assets/Packages/`，首次克隆打开即可零报错进入编辑器，不会触发 Safe Mode。

---

### 创建自己的第一个合成游戏

1. 安装 Python 3.9 或更高版本，让编辑器能找到 `python3`。在仓库工程选择 **HCGF → Create Game**。先用 **Merge**、**None** 和本地存档。输入独立游戏 ID，例如 `com.example.orchard`，选择仓库外的父目录。核对预览中的模块和目标文件夹后点 **Create Game**。已有目录不会被覆盖。
2. 用 Unity Hub 打开新目录，打开 `Assets/Game/Scenes/Boot.unity`，点 Play。依次点第一行的两个 4，右边应变为 8。停止后再点 Play，检查 8 是否保留。
3. 停止运行，选中层级中的 GameLifetimeScope，把 **Goal** 从 **Thirty Two** 调为 **Sixteen**，保存 Boot。再次运行，目标提示和胜利条件都变为 16。旧棋盘保留，已合成的 32 也算完成。点击 Restart 可以重玩。
4. 用 Test Runner 的 PlayMode 运行 `StarterPlayTests`。如果启动失败，打开 **HCGF → Starter → Startup Diagnostics**。检查失败步骤和资源地址，停止运行后通过 **Bind Selected Prefab** 和 **Check Prefabs** 修正本地窗口绑定。完整的真实窗口练习见[转盘教程](FEATURE_COOKBOOK.zh-CN.md)。

**其他起点**　Blank 只有一个空窗口。Counter 保存计数。Runner 和 Idle 需要广告，Idle 还需要背包。Levels 保留完整关卡、商店与活动。Inventory、Daily check-in、Quests 安装领域服务，具体奖励和界面由游戏提供。生成器保留完整框架包，按组合安装服务并选择模板目录。选择平台只创建对应菜单。安装构建模块后再用 **HCGF → Apply … Profile**，微信和抖音各用独立工程安装 SDK。

**模拟与升级**　在 Boot 引用的 FrameworkSettings 中调整 Mock Rewarded Result 和 Mock Ad Delay Seconds。Rewarded、Dismissed、NotReady、Failed 分别模拟成功、跳过、无填充和错误。存储故障通过 `Starter_RewardSurvivesPresetShutdownAfterRejectedWrite` 测试注入。Purchases 或 Hybrid 会安装本地测试账号和模拟商店，云进度可单独选装。GM → Simulation 可测试购买、停售、恢复和可选同步。正式发布前须替换开发适配器并完成[平台验收](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

关闭原广告工程。以下命令先预览，再复制到新目录并接入模拟内购。去掉两行中的 `--cloud` 即可保持本地进度。仅支持本工具生成的离线广告工程。复制范围为 Assets、Packages、ProjectSettings、Sources 和起步说明文件。检查版本控制中的其他自定义目录。遇到已改写的装配代码时，按提示手工合并。已有玩家必须保留游戏 ID、平台、存档校验盐、脚本 GUID 和历史订单。

```sh
python3 Tools/upgrade_game.py ../MyAdGame --cloud
python3 Tools/upgrade_game.py ../MyAdGame --cloud --output ../MyHybridGame
```

### 先跑一个计数器

打开 `Assets/Game/Scenes/Boot.unity`，选择 **HCGF → Samples → Play Counter**。点击 +1，停止运行，再次选择同一菜单，确认数字保留。该入口仅在编辑器有效，使用独立的存档空间。普通 Play 仍进入完整游戏。

依次阅读 `CounterEntry`、`CounterView`、`CounterPresenter` 和 `CounterModel`。在 [EditorSampleInstaller](../Assets/Game/Bootstrap/EditorSampleInstaller.cs) 中对照每种玩法实际安装的模块。

### 按玩法选择起点

在 Boot 场景通过 **HCGF → Samples** 启动。每个示例使用独立存档。示例中的广告由编辑器模拟，三种玩法都不接入支付。

| 菜单 | 先试什么 | 重点代码 |
| --- | --- | --- |
| Play Merge | 选择同一行或列的两个相同数字，合成 32。尝试撤销、重做和重新进入 | `MergeBoard` 保存棋盘，撤销栈只属于当前会话 |
| Play Runner | 左右换道避开红格，每 5 行记录进度。碰撞后可看一次广告从检查点复活 | `RelayRun` 将复活标记与广告记录一起提交 |
| Play Idle | 收取面粉、升级磨坊、将最近一次收获翻倍。最多累计 8 小时 | `MillService` 先按旧等级结算，再在同一批次扣费升级 |

### 选择模块组合

用 `python3 Tools/verify_combinations.py --list` 查看实际依赖，按需从下列组合起步。示例菜单在完整仓库内选择安装项。裁剪测试会另建只包含所选模块的工程。

| 需求 | 验证组合 |
| --- | --- |
| 只需启动流程或自定义资源 | `core`、`custom-assets` |
| 本地进度或独立运营活动 | `merge`、`liveops` |
| 仅广告或仅支付 | `iaa`、`iap` |
| 无商业化的账号和云存档 | `online` |
| 广告、支付、经济和云存档并用 | `hybrid` |

例如，执行 `python3 Tools/verify_combinations.py --case iaa --case hybrid` 验证迁移两端的依赖组合。继续沿用原游戏 ID、玩家命名空间和历史存档。接入支付前单独验证账号绑定、历史交易核对和待处理订单恢复。合并前省略 `--case` 运行全部组合。

## 2. 运行内置混合休闲起步游戏（2 分钟）

1. 打开 `Assets/Game/Scenes/Boot.unity`（`Build Settings` 唯一勾选场景，仅含 `Main Camera` 与 `Game.Bootstrap.GameLifetimeScope`，详见 [Assets/Game/README.zh-CN.md](../Assets/Game/README.zh-CN.md)）。
2. 点击 **Play**：
   - **大厅（`HomePresenter`）**：查看 R3 实时绑定的金币/钻石/体力，点击 **LANG: EN / ZH** 实时切换多语言（`ILocalizationService`），点击 **CLAIM DAILY BONUS** 体验签到领奖、Toast 与贝塞尔飞币动效，点击 **UPGRADE TAP POWER** 升级伤害（`IHeroUpgradeService`），达成消费后领取任务消除红点（`IQuestService` + `RedDotBadgeView`），或打开**商店弹窗**（`ShopPopupPresenter`）。
   - **核心玩法（`GameplayState`）**：消耗 5 点体力进入 Boss 战，点击 **TAP TO ATTACK**（触发 `IGameObjectPool` 池化飘字）与 **UNDO MOVE**（体验 `CommandHistory` 撤回操作）。
   - **结算与变现（`ResultPopupPresenter`）**：点击模拟 **x3 激励视频广告**（`IMonetizationService.ShowRewardedAsync`），再经插屏频控门禁（`TryShowInterstitialAsync`）返回大厅。
   - **GM 调试浮窗**：点击左上角 `GM | 60 FPS` 状态胶囊，体验基于 `IDebugCommandRegistry` 注册的加金币、加体力、一键通关、模拟低内存回收与重置全部存档。

---

## 3. 运行单元与集成测试

1. 打开 **Window -> General -> Test Runner**。
2. 在 **EditMode** 页签点击 **Run All**，验证框架层（`HCGF.Tests`）、模板层（`HCGF.Template.Tests`）与业务层（`Game.Tests`）全部通过。
3. 切换到 **PlayMode** 页签运行 `BootScene_EndToEnd_FullHybridCasualLoop`（`Game.Tests.PlayMode`），自动回归验证完整启动至结算闭环。

---

## 4. 基于 HCGF 开发你的游戏业务

### 第一步：配置根装配容器（`Assets/Game/Bootstrap/`）

在轻量启动场景 `Boot.unity` 中继承 `FrameworkLifetimeScope`，并挂载 `FrameworkSettings` 资产（可通过 **HCGF -> Create Preset FrameworkSettings Assets** 一键生成）：

```csharp
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using VContainer;

public sealed class MyGameLifetimeScope : FrameworkLifetimeScope
{
    protected override void ConfigureGame(IContainerBuilder builder)
    {
        // 1. 按需选装零耦合模板套件（检查注册、依赖与程序集引用后再裁剪）
        new EconomyInstaller().Install(builder);
        new MonetizationInstaller().Install(builder);
        new CheckInInstaller(new CheckInSettings { cycleDays = 7 }).Install(builder);
        new QuestInstaller(new QuestSettings()).Install(builder);
        new TemplateUIInstaller().Install(builder);
        new DebugToolsInstaller().Install(builder);

        // 2. 注册持久化 Model、直观 Domain Service、MVP 窗口、宏观状态与 IGameEntry
        builder.RegisterSaveable<MyHeroModel>();
        builder.Register<MyHeroService>(Lifetime.Singleton).As<IMyHeroService>();
        builder.RegisterWindow<MyLobbyPresenter>(new UIWindowConfig("UI/MyLobbyView", UILayer.Screen) { Fullscreen = true });
        builder.RegisterState<MyLobbyState>();
        builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}
```

### 第二步：遵循「Passive MVP + Domain Service + R3」开发新特性

1. **Model（`SaveableModel<TDto>`）**：持有 `[Serializable]` DTO 与 `R3.ReactiveProperty<T>`，对外只暴露 `ReadOnlyReactiveProperty<T>`，修改状态设为 `internal` ，普通修改使用 `Mutate(data => ...)`，关联扣费、领奖标记和奖励使用同一个 `SaveBatch`，声明全局唯一的 `SaveKey`。
2. **Domain Service（普通业务方法）**：常规业务修改（扣费、升级、领奖）直接编写普通 C# 服务方法——**严禁为每个按钮创建冗余的 `XxxCommand + XxxCommandHandler`**；仅在需要撤销/重做（`IUndoableCommand`）或串行异步队列（`AsyncCommandQueue`）时使用命令模式。
3. **View（`ViewBase`）**：预制体根节点挂载 `Canvas + GraphicRaycaster + CanvasGroup`，内部交互区放入 `SafeAreaFitter` 容器；只序列化引用 UI 控件，零业务逻辑。
4. **Presenter（`Presenter<TView>` / `Presenter<TView, TArgs>`）**：有参构造函数**必须**标注 `[UnityEngine.Scripting.Preserve]`（防小游戏 IL2CPP 裁剪）；在 `OnBind()` 绑定按钮点击（`.AddTo(Bindings)`），在 `OnOpenAsync(...)` 订阅模型数据流（`.AddTo(OpenBindings)`），异步调用传入 `OpenToken`。
5. **同级特性零互引**：跨 Feature 共享的接口与事件统一定义在 `Assets/Game/Core/`，`Assets/Game/Features/` 下的兄弟目录严禁互相 `using`。

完整可复制代码骨架请直接参阅 [业务研发实战手册 (Cookbook)](FEATURE_COOKBOOK.zh-CN.md)。

---

## 5. 多端配置切换与小游戏隔离工程

> **重要红线 — 严禁混装小游戏 SDK**：微信（`WX-WASM-SDK-V2`）与抖音（`com.bytedance.starksdk`）SDK 底层互斥，**严禁同时导入同一 Unity 工程或提交进主干 `Assets/`**。请通过 `Tools/sync_isolated_projects.sh` 将主干代码单向同步至 `IsolatedProjects/WeChatMiniGame` 与 `IsolatedProjects/DouyinMiniGame` 独立工程分别导入对应 SDK 构建（详见 [多端 SDK 对接与小游戏提审发布手册](PLATFORM_SDK_AND_RELEASE.zh-CN.md)）。

| 目标操作 | Unity 顶部菜单 | 作用说明 |
|---|---|---|
| **Android / iOS 原生 App** | `HCGF -> Switch Profile -> Native App (Android / iOS)` | 配置 IL2CPP、ARM64、Medium 代码裁剪，清除小游戏宏定义。 |
| **微信小游戏** | `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)` | 配置 `HCGF_WECHAT_MINIGAME`、High 裁剪、`ExplicitlyThrownExceptionsOnly` 与 256 MB 线性内存。 |
| **抖音小游戏** | `HCGF -> Switch Profile -> Douyin Mini Game (WebGL)` | 配置 `HCGF_DOUYIN_MINIGAME` 与 WebGL 小游戏参数，安装 `TTSDK` 后自动激活录屏与侧边栏适配。 |
| **出包前合规质检** | `HCGF -> Validate Mini-Game Assets` | 一键扫描 IL2CPP DI 构造函数、DI 边界泄漏、违规 `Resources/`、`Build Settings` 场景、贴图/音频规格与 Release 存档默认盐值。 |

继续阅读：[核心契约与时序速查表](CHEATSHEET.zh-CN.md) · [业务研发实战手册](FEATURE_COOKBOOK.zh-CN.md) · [架构设计指南](ARCHITECTURE.zh-CN.md)
