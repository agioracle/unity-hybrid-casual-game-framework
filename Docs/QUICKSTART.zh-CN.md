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

### 初始化当前工程

1. 为每款游戏准备一份新的框架检出，用 Unity 2022.3.62f3 打开。准备 Python 3.9+。在 **HCGF → Create Game** 填写游戏名（默认目录名）和永久游戏 ID。**Target Platforms** 可多选 Android、iOS、微信、抖音，也可全部留空。
2. 选择功能模块与 JSON、Excel 或无表模式，核对自动依赖和平台目录后点击 **Initialize project**。主工程只初始化一次，保留 Git 和自定义内容。模板已修改时先处理冲突。Unity 重新编译后打开 `Assets/Game/Scenes/Boot.unity` 运行，使用 `GameEntry.cs` 替换启动窗口。
3. 选中的平台在 `IsolatedProjects/Profiles/<平台>` 下分别创建。打开主工程 **HCGF → Sync to Target Platforms** 查看结果、打开副本或补选平台。关闭目标编辑器后点击 **Sync All**，一次同步所有已选和新选平台。遇到占用或失败时会继续其他平台，处理提示后再次同步。返回主工程时，切换到主工程的编辑器窗口，或通过 Unity Hub 打开主工程。
4. 在主工程修改共享代码、配置和资源。每次同步完整核对 Assets、Packages、ProjectSettings、Sources、Tools、工程清单与基础说明，补齐缺失文件，更新改动并删除主工程已移除的受管文件。仅存在于平台的 SDK 目录和缓存保留。受管文件在副本中的修改会被备份后覆盖。不要在副本中开发共享功能。确认游戏 ID、盐与订单记录保持稳定。

Excel 使用 openpyxl 3.1.5 和 .NET 10，必要时给 Unity Hub 设置 HCGF_PYTHON 和 HCGF_DOTNET 可执行文件路径。改表后使用 **HCGF → Config → Export Configs**，或运行 `python3 Sources/ConfigSource/export_configs.py` 和 `--check` 再同步。正式发布前替换模拟服务。 参见[配置表与本地化使用指南](CONFIG_PIPELINE.zh-CN.md)。

### CLI、示例和升级

当前工程的命令行等价操作如下。初始化前关闭 Unity。初始化与下方独立工程命令二选一，独立生成器和升级工具在未初始化的框架检出中运行。

```sh
python3 Tools/init_game.py --id com.studio.game --platform Android --platform WeChat --module quests
python3 Tools/sync_profiles.py
python3 Tools/sync_profiles.py --add iOS
```

下列命令分别预览、创建新工程、创建独立示例、预览升级和创建升级副本。升级前关闭原工程。保留 ID、存档盐、GUID 和购买记录。遇到自定义装配冲突时手工合并。

```sh
python3 Tools/create_game.py --id com.studio.game --output ../MyGame --module ads --preview
python3 Tools/create_game.py --id com.studio.game --output ../MyGame --module ads
python3 Tools/create_sample.py merge com.studio.merge ../Merge
python3 Tools/create_sample.py levels com.studio.levels ../Levels
python3 Tools/upgrade_game.py ../MyGame --cloud
python3 Tools/upgrade_game.py ../MyGame --cloud --output ../Hybrid
```

可选参数为 `--config json|excel|none`、`--platform Android|iOS|WeChat|Douyin` 和可重复的 `--module`。模块 ID 见[模块目录](../Tools/game_modules.json)。升级按原始模板比对，复制 Assets、Packages、ProjectSettings、Sources、项目清单与基础说明文件。另行保留自定义根目录。旧 CLI 的玩法位置参数仍可用。

### 选择模块组合

用 `python3 Tools/verify_combinations.py --list` 查看实际依赖，按需从下列组合起步。裁剪测试会另建只包含所选模块的工程。

| 需求 | 验证组合 |
| --- | --- |
| 只需启动流程或自定义资源 | `core`、`custom-assets` |
| 本地进度或独立运营活动 | `merge`、`liveops` |
| 仅广告或仅支付 | `iaa`、`iap` |
| 无商业化的账号和云存档 | `online` |
| 广告、支付、经济和云存档并用 | `hybrid` |

例如，执行 `python3 Tools/verify_combinations.py --case iaa --case hybrid` 验证迁移两端的依赖组合。继续沿用原游戏 ID、玩家命名空间和历史存档。接入支付前单独验证账号绑定、历史交易核对和待处理订单恢复。合并前省略 `--case` 运行全部组合。

## 2. 独立 Levels 示例（先运行上面的 levels 命令）

1. 打开 `Assets/Game/Scenes/Boot.unity`（`Build Settings` 唯一勾选场景，仅含 `Main Camera` 与 `Game.Bootstrap.GameLifetimeScope`，详见 [Assets/Game/README.zh-CN.md](../Samples/Classic/Assets/Game/README.zh-CN.md)）。
2. 点击 **Play**：
   - **大厅（`HomePresenter`）**：查看 R3 实时绑定的金币/钻石/体力，点击 **LANG: EN / ZH** 实时切换多语言（`ILocalizationService`），点击 **CLAIM DAILY BONUS** 体验签到领奖、Toast 与贝塞尔飞币动效，点击 **UPGRADE TAP POWER** 升级伤害（`IHeroUpgradeService`），达成消费后领取任务消除红点（`IQuestService` + `RedDotBadgeView`），或打开**商店弹窗**（`ShopPopupPresenter`）。
   - **核心玩法（`GameplayState`）**：消耗 5 点体力进入 Boss 战，点击 **TAP TO ATTACK**（触发 `IGameObjectPool` 池化飘字）与 **UNDO MOVE**（体验 `CommandHistory` 撤回操作）。
   - **结算与变现（`ResultPopupPresenter`）**：点击模拟 **x3 激励视频广告**（`IMonetizationService.ShowRewardedAsync`），再经插屏频控门禁（`TryShowInterstitialAsync`）返回大厅。
   - **GM 调试浮窗**：点击左上角 `GM | 60 FPS` 状态胶囊，体验基于 `IDebugCommandRegistry` 注册的加金币、加体力、一键通关、模拟低内存回收与重置全部存档。

---

## 3. 运行单元与集成测试

运行 StarterPlayTests 验证新工程。完整业务测试位于 Samples/Classic，双平台隔离工程运行完整回归。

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

## 5. 平台隔离

平台首次打开时自动应用构建目标。iOS 最低版本为 15，抖音添加 Newtonsoft Json 3.2.1。微信、抖音 SDK 必须分别安装在对应副本。如果本机有可用的经典回归工程，首次建项会从对应工程复制 SDK。回归工程和同步工具使用不同目录，详见[平台指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
