# HCGF 混合休闲游戏框架总览与模块索引

[English](INTRODUCTION.md) | 简体中文

根工程只提供中性启动与建项工具。下文的完整目录和业务示例对应 `Samples/Classic`。新工程按选项创建有内容的目录，默认配置为 settings 表和启动文案。见[快速上手](QUICKSTART.zh-CN.md)。

**HCGF（Hybrid-Casual Game Framework）** 是一套面向 **Unity `2022.3.62f3`** 的模块化、可复用、高性能三层架构框架与游戏模板，专为一套代码同时交付 **iOS / Android 原生 App**、**微信小游戏** 与 **抖音小游戏** 的混合变现休闲项目而设计。

---

## 1. 三层单向模块化设计理念

为了在多款新立项游戏中既保持底层基础设施的统一演进，又允许每个项目自由定制数值、养成、UI 与活动而不侵入框架源码，HCGF 严格划分为单向依赖的三层：

1. **第一层（L1）：领域无关基础框架包（`Packages/com.hcgf.framework`，v0.2.0）**
   - 以内嵌 UPM 包维护，**零业务枚举、零美术 Prefab、零玩法假设**。
   - 沉淀装配根隔离的 VContainer 绑定、UniTask 主线程异步管线、YooAsset 资源/低内存/后台预下载、被动视图 MVP UI + 红点树 + 弹窗队列、脏标记 `.bak` 双槽 + HMAC 防篡改存档、WebGL 安全 HTTP、通道池音频，以及 App/微信/抖音跨端适配器。
2. **第二层（L2）：无策略耦合的可插拔模板套件（`Assets/Template/Modules/`）**
   - 拆分为 5 个互不依赖的独立 `.asmdef` 套件（`Economy`、`Monetization`、`LiveOps`、`UI`、`Debug`）。
   - 仅沉淀通用状态机与商业化机制，不硬编码具体奖励公式或关卡结构；不需要某个套件时，删掉对应安装行与目录即可零报错裁剪。
3. **第三层（L3）：具体游戏业务纵切层（`Assets/Game/`）**
   - 包含唯一根装配区 `Bootstrap/`、跨特性契约与导表结构 `Core/`、公共复用入口资产 `Shared/`，以及同级互不引用的业务纵切 `Features/<Name>/`（`Home`、`Gameplay`、`Result`、`HeroUpgrade`、`Progression`、`Shop`）。

---

## 2. 核心工程与实战文档导航

- **[5 分钟快速上手指南](QUICKSTART.zh-CN.md)** — 打开工程运行内置示例、执行单元测试、按标准范式开发新模块并切换多端配置。
- **[核心契约、启动时序与事件速查表](CHEATSHEET.zh-CN.md)** — 一页纸速查 `BootOrder` 启动时序、`UILayer` 层级配置、内置 `struct` 事件与扩展点。
- **[架构设计与多端工程指南](ARCHITECTURE.zh-CN.md)** — 依赖拓扑图、MVP + Domain Service + R3 单向数据流、uGUI 渲染优化与小游戏性能清单。
- **[游戏项目目录结构规范](PROJECT_STRUCTURE.zh-CN.md)** — 场景分包策略、配置数据流、美术子资产与 YooAsset 收集入口归位表、`.asmdef` 规划。
- **[业务研发实战手册 (Cookbook)](FEATURE_COOKBOOK.zh-CN.md)** — 新增业务特性、弹窗队列编排、对象池/悔步命令、导表云控与存档版本迁移的代码配方。
- **[YooAsset 分包、热更与小游戏字体指南](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)** — 从零资源演示切换至真实 YooAsset 资源包、微信/抖音缓存接入与 TMP 中文字体方案。
- **[多端 SDK 对接与小游戏提审发布手册](PLATFORM_SDK_AND_RELEASE.zh-CN.md)** — 真机广告/内购/埋点 SDK 对接、隔离工程同步构建脚本与微信/抖音提审必查项。
- **[常见故障排错与跨职能 QA 验收清单](TROUBLESHOOTING_AND_QA.zh-CN.md)** — WebGL / IL2CPP / DI 高频排障字典，以及美术、策划、QA 上线验收卡。

---

## 3. 第一层（L1）：框架模块文档索引（`Packages/com.hcgf.framework`）

| 模块 | 程序集 | 模块文档 | 核心职责 |
|---|---|---|---|
| **Core** | `HCGF.Core` | [Runtime/Core/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md) | `EventBus`、`CommandHistory`、`AsyncCommandQueue`、作用域 `CommandBus`、`GameStateMachine`、`ITimeService`、`OfflineRegenClock`、`TimerService`、`Pool<T>`、`IKeyValueStorage`、`Log`。 |
| **Rewind** | `HCGF.Rewind` | [Runtime/Rewind/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Rewind/README.zh-CN.md) | 固定步快照、非破坏预览和分支提交。 |
| **UtilityAI** | `HCGF.UtilityAI` | [Runtime/UtilityAI/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.zh-CN.md) | 固定值与曲线评分、动作切换与执行。 |
| **Network** | `HCGF.Network` | [Runtime/Network/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Network/README.zh-CN.md) | WebGL/WASM 安全 `IHttpService`（`UnityWebRequest` + 瞬态重试 + 非幂等 `POST` 防重发）。 |
| **Assets** | `HCGF.Assets` | [Runtime/Assets/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md) | YooAsset 2.3.x 外观（`AssetLease<T>`）、`ISceneService`、分帧预热 `GameObjectPool`、`IMemoryPressureService`、`IPreloadService`。 |
| **Save** | `HCGF.Save` | [Runtime/Save/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md) | 脏标记 `SaveService`、`.bak` 双槽回滚 `SaveableModel<T>`（含 `Migrate`）、HMAC-SHA256 `IntegritySerializer`、`ICloudSaveSync`。 |
| **Config** | `HCGF.Config` | [Runtime/Config/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md) | `IConfigService`（JSON / Luban 就绪）、`IRemoteConfigService`（A/B 云控覆盖）、`ILocalizationService`。 |
| **Audio** | `HCGF.Audio` | [Runtime/Audio/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Audio/README.zh-CN.md) | BGM 淡入淡出与自动卸载、空闲优先 SFX 通道池、同音效节流、切后台/广告独立静音。 |
| **UI (MVP)** | `HCGF.UI` | [Runtime/UI/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md) | 被动 `ViewBase`、`Presenter<TView, TArgs>`、多层遮挡剔除 `UIService`、`SafeAreaFitter`、红点树 `IRedDotService`、`RedDotViewBase`、`LocalizedTextViewBase`、`IPopupQueue`。 |
| **Platform** | `HCGF.Platform` | [Runtime/Platform/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md) | 跨端统一契约（平台/广告/内购/震动/埋点/录屏/侧边栏）与原生 App/编辑器默认实现。 |
| **Platform.WeChat** | `HCGF.Platform.WeChat` | [Runtime/Platform.WeChat/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.zh-CN.md) | `WeChatWASM.WX` 适配：同步存储、胶囊安全区、内存预警、多广告位激励/插屏、震动。 |
| **Platform.Douyin** | `HCGF.Platform.Douyin` | [Runtime/Platform.Douyin/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.zh-CN.md) | `TTSDK.TT` 适配：同步存储、激励/插屏广告、`DouyinGameRecorderService` 录屏、`DouyinSidebarService` 侧边栏复访。 |
| **Bootstrap** | `HCGF.Bootstrap` | [Runtime/Bootstrap/README.zh-CN.md](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md) | `FrameworkSettings`、可重试加权启动管线 `BootPipeline`、`FrameworkLifetimeScope`。 |
| **Editor** | `HCGF.Editor` | [Editor/README.zh-CN.md](../Packages/com.hcgf.framework/Editor/README.zh-CN.md) | 一键切换 App / 微信 / 抖音配置、预设资产生成、`MiniGameAssetValidator` 与构建前置强门禁 `HcgfBuildPreprocessor`。 |

---

## 4. 第二层与第三层（L2 & L3）：模板套件与示例工程索引（`Assets/`）

| 套件 / 模块 | 程序集 | 模块文档 | 核心职责 |
|---|---|---|---|
| **Template.Economy** | `HCGF.Template.Economy` | [Economy/README.zh-CN.md](../Assets/Template/Modules/Economy/README.zh-CN.md) | 字符串 ID 通用背包 `InventoryModel`、`IEconomyService`（`Grant` / `TrySpend` / 原子 `TrySpendBundle`）、多资源 `RegenRule` 与动态上限、`ItemChangedEvent`。 |
| **Template.Monetization** | `HCGF.Template.Monetization` | [Monetization/README.zh-CN.md](../Assets/Template/Modules/Monetization/README.zh-CN.md) | 无业务耦合 `IMonetizationService`：`ShowRewardedAsync(placement, operationId, prepareReward)`、`PurchaseProductAsync`、非消耗权益（`HasNoAds`）、插屏门禁与防时间回拨冷却。 |
| **Template.LiveOps** | `HCGF.Template.LiveOps` | [LiveOps/README.zh-CN.md](../Assets/Template/Modules/LiveOps/README.zh-CN.md) | 支持自定义时区与跨点重置的独立每日签到（`DailyCheckInModel`）与每日任务（`QuestTrackerModel`）内核，提供独立于 UI 的响应式领取状态与切前台跨天刷新。 |
| **Template.UI** | `HCGF.Template.UI` | [UI/README.zh-CN.md](../Assets/Template/Modules/UI/README.zh-CN.md) | 支持替换生产 Prefab 的 `ToastViewBase` / `IToastService` 与贝塞尔曲线飞币 `IFlyingRewardService`（支持单颗/全部到账回调）。 |
| **Template.Debug** | `HCGF.Template.Debug` | [Debug/README.zh-CN.md](../Assets/Template/Modules/Debug/README.zh-CN.md) | 可扩展命令注册表 `IDebugCommandRegistry` + 开发期可折叠 FPS/内存/GM 调试浮窗（Release 编译为 0 字节）。 |
| **业务起步工程 (L3)** | `Game.Bootstrap` / `Game.Core` / `Game.Gameplay` / `Game.Features` | [Assets/Game/README.zh-CN.md](../Samples/Classic/Assets/Game/README.zh-CN.md) | 同级特性零互引的零美术资源可运行混合休闲起步工程，完整演示 `Boot -> Home -> Shop -> Gameplay -> Result` 全链路。 |
