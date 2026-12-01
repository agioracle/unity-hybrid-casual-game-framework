# HCGF 快速上手指南

[English](QUICKSTART.md) | 简体中文

5 分钟内在 **Unity 2022.3.62f3** 中跑通 HCGF 框架与混合休闲游戏模板，并掌握新建游戏特性以及切换原生 App / 微信小游戏 / 抖音小游戏构建配置的标准流程。

---

## 1. 环境准备与打开工程

1. 安装 **Unity 2022.3.62f3**（按需勾选 **Android**、**iOS** 与 **WebGL** 构建模块）。
2. 在 Unity Hub 中打开仓库根目录（`ProjectSettings/ProjectVersion.txt` 已锁定版本为 `2022.3.62f3`）。
3. 等待 UPM 自动解析 `UniTask`、`VContainer`、`YooAsset`、`R3.Unity` 与 `Test Framework`。
   - `R3 1.3.1` 核心 NuGet DLL 已预置在 `Assets/Packages/`，首次打开即可零报错进入编辑器，不会触发 Safe Mode。

---

## 2. 运行内置混合休闲示例（2 分钟）

1. 在 Unity 中直接打开 `Assets/Game/Scenes/Boot.unity`（已预置 `Main Camera` 与挂载 **`Game.Bootstrap.GameLifetimeScope`** 的 `Bootstrap` 节点，详见 [Assets/Game/README.zh-CN.md](../Assets/Game/README.zh-CN.md)）。
2. 点击 **Play**：
   - **大厅（Home）**：实时查看 R3 绑定的金币/钻石/体力，点击 **CLAIM DAILY BONUS** 体验红点消除、Toast 提示与飞金币动效，或点击 **UPGRADE POWER** 升级攻击力。
   - **核心战斗（Gameplay）**：消耗 5 点体力进入 Boss 战，点击 **ATTACK** 与 **UNDO MOVE**（体验 `CommandHistory` 撤回操作）。
   - **结算与变现（Result）**：点击模拟 **x3 激励视频广告**（`ClaimAdRewardCommand`），再经由 `HybridAdsGate` 返回大厅。
   - **GM 面板**：点击左上角 `GM | 60 FPS` 浮窗，一键加资源、跳关、触发低内存清理或重置存档。

---

## 3. 运行 EditMode 单元测试

1. 打开 **Window -> General -> Test Runner**。
2. 切换到 **EditMode** 页签并点击 **Run All**。
3. 框架层（`HCGF.Tests`）、模板层（`HCGF.Template.Tests`）与业务层（`Game.Tests`）测试将全部运行通过。

---

## 4. 基于「框架 + 模板」开发新游戏

### 第一步：创建根 `LifetimeScope`

在轻量启动场景 `Boot.unity` 中创建继承自 `FrameworkLifetimeScope` 的根容器，并挂载 `FrameworkSettings` 资产（可通过 **HCGF -> Create Preset FrameworkSettings Assets** 一键生成）：

```csharp
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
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
        // 1. 按需插拔模板特性套件（不需要的直接删掉对应行与目录）
        new EconomyInstaller().Install(builder);
        new MonetizationInstaller().Install(builder);
        new LiveOpsInstaller().Install(builder);
        new TemplateUIInstaller().Install(builder);
        new DebugToolsInstaller().Install(builder);

        // 2. 注册你的 MVP 窗口、状态机状态、业务模型与入口
        builder.RegisterWindow<MyLobbyPresenter>(new UIWindowConfig("UI/MyLobbyView", UILayer.Screen) { Fullscreen = true });
        builder.RegisterState<MyLobbyState>();
        builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}
```

### 第二步：按 MVP + Command + R3 规范新增业务功能

1. **View (`MonoBehaviour`)**：继承 `ViewBase`（预制体根节点挂 `Canvas + GraphicRaycaster + CanvasGroup`），只暴露按钮与文本组件，不写业务逻辑。
2. **Model (`SaveableModel<TDto>`)**：持有 `[Serializable]` DTO 与 `R3.ReactiveProperty<T>`，数据变动调用 `MarkDirty()`，通过 `builder.RegisterSaveable<T>()` 注册。
3. **Command (`readonly struct` + Handler)**：所有状态修改封装在 `ICommandHandler<TCmd, TRes>` 中，通过 `builder.RegisterCommandHandlers<THandler>()` 注册。
4. **Presenter (`Presenter<TView>` / `Presenter<TView, TArgs>`)**：在 `OnBind` 绑定视图事件到 `Bindings`，在 `OnOpenAsync` 订阅模型属性到 `OpenBindings`，通过 `ICommandBus` 派发意图。

---

## 5. 多端配置切换与小游戏隔离工程规范

> **重要提醒 — 不同小游戏平台 SDK 不可共存**：微信小游戏 SDK 与抖音小游戏 SDK 存在冲突（WebGL 模板、`.jslib` 插件、转换工具等），**不能同时导入到同一个 Unity 项目中**。构建不同小游戏平台包时，请使用各自独立的隔离项目目录（例如独立的 `git worktree` 或 CI 构建空间），在对应项目中仅导入该平台的 SDK：
> - **微信小游戏 SDK**：[官方安装指引](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html)
> - **抖音小游戏 SDK**：[官方安装指引](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk)

在各自隔离工程的 Unity 顶部菜单栏使用 **HCGF** 工具集：

| 目标平台 | 菜单操作 | 说明 |
|---|---|---|
| **Android / iOS 原生 App** | `HCGF -> Switch Profile -> Native App (Android / iOS)` | 配置 IL2CPP、ARM64、Medium 裁剪；在 `IAdProvider` 后对接 AppLovin MAX / LevelPlay。 |
| **微信小游戏** | `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)` | 设置 `HCGF_WECHAT_MINIGAME`、High 裁剪、关闭 WASM C++ 异常、256 MB 内存；安装 `com.qq.weixin.minigame` 自动激活 `HCGF.Platform.WeChat`。 |
| **抖音小游戏** | `HCGF -> Switch Profile -> Douyin Mini Game (WebGL)` | 设置 `HCGF_DOUYIN_MINIGAME` 与小游戏 WebGL 参数；安装 `com.bytedance.starksdk` 自动激活 `HCGF.Platform.Douyin`（含录屏与侧边栏）。 |
| **小游戏资源质检** | `HCGF -> Validate Mini-Game Assets` | 自动扫描 `Assets/` 中的 Read/Write 纹理、超大贴图、PCM 长音频与 `Resources/` 残留文件。 |

继续阅读：[项目介绍与模块索引](INTRODUCTION.zh-CN.md) 或 [架构与多端工程指南](ARCHITECTURE.zh-CN.md)。
