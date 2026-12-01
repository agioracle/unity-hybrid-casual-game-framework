# HCGF 混合休闲游戏框架介绍

[English](INTRODUCTION.md) | 简体中文

**HCGF（Hybrid-Casual Game Framework）** 是一套面向 **Unity `2022.3.62f3`** 的模块化、可复用、高性能框架与游戏模板，专为一套代码同时发布 **iOS / Android 原生 App**、**微信小游戏** 与 **抖音小游戏** 的混合休闲项目而设计。

---

## 1. 两层模块化设计理念

为了在多款新立项游戏中既保持底层基础设施的统一演进，又允许每个项目自由定制 UI、数值与运营活动，HCGF 严格划分为两层：

1. **第一层：业务无关框架包（`Packages/com.hcgf.framework`，v0.2.0）**
   - 以 UPM 包形式维护，**零业务枚举、零美术 Prefab、零玩法假设**。
   - 沉淀 VContainer 依赖注入、UniTask 异步管线、YooAsset 资源与低内存治理、被动视图 MVP UI、脏标记+HMAC 存档、WebGL 安全 HTTP、通道池音频以及 App/微信/抖音跨端适配。
2. **第二层：可插拔游戏模板套件（`Assets/Template/Modules/`）**
   - 拆分为 5 个独立 `.asmdef` 特性套件（`Economy`、`Monetization`、`LiveOps`、`UI`、`Debug`），套件间仅通过框架 `IEventBus` 与 `ICommandBus` 通信。
   - 新游戏立项直接 Fork 模板并按需选装套件——不需要某个系统时，删除对应目录并去掉一行 `Installer` 注册即可，零编译错误。

---

## 2. 核心指南文档

- **[快速上手指南](QUICKSTART.zh-CN.md)** — 5 分钟在 Unity `2022.3.62f3` 中跑通示例、运行测试、搭建新游戏并切换 App / 微信 / 抖音构建配置。
- **[架构与多端工程指南](ARCHITECTURE.zh-CN.md)** — 两层模块依赖图、MVP + Command + R3 单向数据流、uGUI 渲染优化与小游戏生产清单。
- **[仓库总览](../README.zh-CN.md)** — 技术栈总表与工程目录结构。

---

## 3. 第一层：框架模块文档（`Packages/com.hcgf.framework`）

| 模块 | 程序集 | 模块文档 | 核心职责 |
|---|---|---|---|
| **Core** | `HCGF.Core` | [Runtime/Core/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md) | `EventBus`、作用域 `CommandBus`、`CommandHistory`、`AsyncCommandQueue`、`GameStateMachine`、`ITimeService`、`OfflineRegenClock`、`TimerService`、`Pool<T>`、`IKeyValueStorage`、`Log`。 |
| **Network** | `HCGF.Network` | [Runtime/Network/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Network/README.zh-CN.md) | WebGL/WASM 安全 `IHttpService`（`UnityWebRequest` + 自动重试 + 非幂等 `POST` 防重）。 |
| **Assets** | `HCGF.Assets` | [Runtime/Assets/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md) | YooAsset 2.3.x 外观（`AssetLease<T>`）、`ISceneService`、分帧预算作用域 `GameObjectPool`、`IMemoryPressureService`、`IPreloadService`。 |
| **Save** | `HCGF.Save` | [Runtime/Save/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md) | 脏标记 `SaveService`、`SaveableModel<T>`（含 `Migrate`）、HMAC-SHA256 `IntegritySerializer`、`ICloudSaveSync`。 |
| **Config** | `HCGF.Config` | [Runtime/Config/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md) | `IConfigService`（JSON / Luban 就绪）、`IRemoteConfigService`（A/B 云控）、`ILocalizationService`。 |
| **Audio** | `HCGF.Audio` | [Runtime/Audio/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Audio/README.zh-CN.md) | BGM 淡入淡出与自动卸载、空闲优先 SFX 通道池、同音效节流、切后台/广告独立静音。 |
| **UI (MVP)** | `HCGF.UI` | [Runtime/UI/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md) | 被动 `ViewBase`、零装箱 `Presenter<TView, TArgs>`、多层遮挡剔除 `UIService`、`SafeAreaFitter`、红点前缀树 `IRedDotService`、优先级 `IPopupQueue`。 |
| **Platform** | `HCGF.Platform` | [Runtime/Platform/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md) | 跨端统一契约（平台/广告/内购/震动/埋点/录屏/侧边栏）与原生 App/编辑器默认实现。 |
| **Platform.WeChat** | `HCGF.Platform.WeChat` | [Runtime/Platform.WeChat/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.zh-CN.md) | `WeChatWASM.WX` 适配：同步存储、胶囊安全区、内存预警、多广告位、震动。 |
| **Platform.Douyin** | `HCGF.Platform.Douyin` | [Runtime/Platform.Douyin/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.zh-CN.md) | `TTSDK.TT` 适配：同步存储、广告、`DouyinGameRecorderService` 录屏、`DouyinSidebarService` 侧边栏复访。 |
| **Bootstrap** | `HCGF.Bootstrap` | [Runtime/Bootstrap/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md) | `FrameworkSettings`、可重试有序启动管线 `BootPipeline`、`FrameworkLifetimeScope`。 |
| **Editor** | `HCGF.Editor` | [Editor/README.zh-CN.md](../Packages/com.hcgf.framework/Editor/README.zh-CN.md) | 一键切换 App / 微信 / 抖音配置、预设资产生成与 `MiniGameAssetValidator` 资源质检。 |

---

## 4. 第二层：游戏模板特性套件与示例文档（`Assets/`）

| 套件 / 模块 | 程序集 | 模块文档 | 核心职责 |
|---|---|---|---|
| **Template.Economy** | `HCGF.Template.Economy` | [Economy/README.zh-CN.md](../Assets/Template/Modules/Economy/README.zh-CN.md) | 字符串 ID 通用背包 `InventoryModel`、离线体力恢复、`GrantRewardBundleCommand`、`ItemChangedEvent`。 |
| **Template.Monetization** | `HCGF.Template.Monetization` | [Monetization/README.zh-CN.md](../Assets/Template/Modules/Monetization/README.zh-CN.md) | `NoAds` 权益、`HybridAdsGate`（去广告+云控门禁）、激励视频/IAP 命令、自动经济漏斗埋点。 |
| **Template.LiveOps** | `HCGF.Template.LiveOps` | [LiveOps/README.zh-CN.md](../Assets/Template/Modules/LiveOps/README.zh-CN.md) | 关卡进度与连胜、7 日循环签到、纯事件驱动每日任务、离线挂机收益（全部自动联动红点树）。 |
| **Template.UI** | `HCGF.Template.UI` | [UI/README.zh-CN.md](../Assets/Template/Modules/UI/README.zh-CN.md) | `RedDotBadgeWidget`、`LocalizedTextWidget`、零预制体 `ToastService`、对象池化 `FlyingRewardService`。 |
| **Template.Debug** | `HCGF.Template.Debug` | [Debug/README.zh-CN.md](../Assets/Template/Modules/Debug/README.zh-CN.md) | 仅开发期编译的悬浮 FPS/内存状态条与 GM 作弊面板（Release 0 字节）。 |
| **业务起步工程** | `Game.Bootstrap` / `Game.Core` / `Game.Gameplay` / `Game.Features` | [Assets/Game/README.zh-CN.md](../Assets/Game/README.zh-CN.md) | 严格按三层目录规范组织的零美术资源可运行混合休闲起步工程，完整串联 L1 框架与全部 5 个 L2 模板套件。 |
