# HCGF 核心契约、启动时序与事件速查表

[English](CHEATSHEET.md) | 简体中文

根工程只提供中性启动与建项工具。下文的完整目录和业务示例对应 `Samples/Classic`。新工程按选项创建有内容的目录，默认配置为 settings 表和启动文案。见[快速上手](QUICKSTART.zh-CN.md)。

面向人类开发者与 AI Agent 的一页纸速查表。在编写启动步骤、UI 窗口、跨模块事件或接入第三方 SDK 前请先查阅本表。

---

## 1. 启动管线生命周期时序（`BootOrder`）

`BootPipeline`（`IAsyncStartable`）按 `Order` 升序依次执行所有 `IBootStep`，全部成功后移交控制权给 `IGameEntry.OnBootCompletedAsync`。

| `Order` | 步骤 / 常量 | 失败自动重试 | 本阶段完成后就绪的能力 | 高频踩坑禁区 |
|---:|---|:---:|---|---|
| `0` | `PlatformBootStep` | No / 否 | Platform host / 平台宿主 | Does not initialize ads or purchases / 不初始化广告或支付 |
| `1` | `SafeAreaBootStep` | 否 | 平台初始化后绑定 UI 安全区 | 由完整预设显式安装；最小组合可省略。 |
| `1` | `AdsBootStep` (optional / 可选) | No / 否 | Ads initialization attempt / 广告初始化结果 | Query `IAdsReadiness`; failure only disables ads / 失败仅限制广告 |
| `10` | `SessionBootStep` | No / 否 | Local stable owner / 本地稳定主体 | No online authentication / 不表示在线认证 |
| `20` | `AccountBindingBootStep` (optional / 可选) | No / 否 | Persisted offline account binding / 离线账号绑定 | Login again for online proof / 在线操作须重新认证 |
| `100` | `BootOrder.Assets`（`AssetsBootStep`） | **是** | `IAssetService`（`YooAssetService`）资源清单与首屏 Tag 就绪 | **严禁**在 `Order 100` 之前打开 UI 或预热对象池。 |
| `199` | `BootOrder.Config - 1`（`GameConfigBootStep`） | 否 | 向 `IConfigService` 注册配置解析委托、注入多语言字典 | 解析器注册**必须**早于 `BootOrder.Config (200)`。 |
| `200` | `BootOrder.Config`（`ConfigBootStep`） | **是** | `IConfigService.Get<T>()` 强类型表与 `IRemoteConfigService` 云控拉取完成 | 严禁在服务构造函数中调用 `IConfigService.Get<T>()`。 |
| `300` | `BootOrder.Save`（`SaveBootStep`） | 否 | 身份 → 导入/恢复 → `ISaveService.LoadAll()`（先安装全部数据，再刷新投影） | **严禁在构造函数或 `IInitializable` 中读取存档当前值**（此时尚未加载，读到全是默认值）；应在 `IGameEntry` / `OnOpenAsync` 读取或用 `Observe()` 响应式订阅。 |
| `400` | `BootOrder.Services` | 自定义 | 依赖存档与配置就绪后的自定义登录/业务初始化步骤 | 依赖存档的自定义 `IBootStep` 请设 `Order >= 301`。 |
| `1000` | `BootOrder.Game` -> `IGameEntry.OnBootCompletedAsync` | — | 全系统就绪；启动事件协调器、注册 GM 命令并切入 `HomeState` | 漏注册 `IGameEntry` 会在容器构建时立即快速报错拦截。 |

---

## 2. UI 层级与 `UIWindowConfig` 选型矩阵

| `UILayer` | SortingOrder | 响应返回键 (`Escape`) | 适用场景 | 推荐 `UIWindowConfig` 配置 |
|---|---:|:---:|---|---|
| `Background` | `0` | 是 | 动态大厅背景层 | `Fullscreen = false, CacheOnClose = true, CloseOnBack = false` |
| `Screen` | `1000` | 是 | 主界面与战斗 HUD（`HomeView`、`GameplayHudView`） | `Fullscreen = true, CacheOnClose = true, CloseOnBack = false` |
| `Popup` | `2000` | **是** | 模态业务弹窗（商店、结算、签到、设置） | 高频弹窗 `CacheOnClose = true`；重型/低频弹窗 `CacheOnClose = false`；`Fullscreen = false` |
| `Overlay` | `3000` | 否 | 无模态全屏动效层（飞金币 `FlyingRewardService`、新手引导手指） | 由专属服务托管或 `CloseOnBack = false` |
| `Toast` | `4000` | 否 | 非阻塞轻提示条（`ToastService`） | 由 `IToastService` 托管 |
| `Loading` | `5000` | 否 | 切关过场帘幕、全屏网络菊花锁 | `Fullscreen = true, CloseOnBack = false` |

### `Presenter<TView>` 订阅生命周期三件套

| 成员属性 | 生命周期 | 应当放入的操作 |
|---|---|---|
| `Bindings` | 与 `View` 实例同寿命（仅在 `OnBind()` 绑定一次） | `View.PlayButton.OnClickAsObservable().Subscribe(...).AddTo(Bindings)` |
| `OpenBindings` | 每次窗口关闭自动清空（在 `OnOpenAsync` 中绑定） | `_model.Observe(...).Subscribe(...).AddTo(OpenBindings)`、`_bus.Subscribe<...>(...).AddTo(OpenBindings)` |
| `OpenToken` | 窗口开始关闭时自动触发 `Cancel()` | `await _monetization.ShowRewardedAsync("x3", operationId, prepareReward, OpenToken)` |

---

## 3. 全局内置 `struct` 事件字典（`IEventBus`）

| 所属层 / 程序集 | 事件结构体 | 触发时机 | 典型订阅方 |
|---|---|---|---|
| `HCGF.Core` | `AppPauseEvent(bool IsPaused)` | 原生切前后台、`WX.OnHide/OnShow`、`TT.OnHide/OnShow` | `SaveService`（切后台同步落盘）、`AudioService`、`UIRoot`（重算胶囊安全区）、`DailyCheckInModel`、`QuestTrackerModel` |
| `HCGF.Core` | `AppQuitEvent` | 应用退出 `OnApplicationQuit` | `SaveService.SaveDirty()` |
| `HCGF.Core` | `AudioInterruptEvent(bool Interrupted)` | `AdsService` 展示/关闭全屏广告前后 | `AudioService`（暂停/恢复 `AudioListener.pause`） |
| `HCGF.Core` | `MemoryWarningEvent(int Level)` | 小游戏低内存告警（`res.level >= 10` 时 `Level = 1`） | `MemoryPressureService.TrimMemoryAsync` |
| `HCGF.Core` | `BootProgressEvent(float Progress, string Description)` | 启动管线加权进度更新（`0..1`） | 启动加载进度条界面 |
| `HCGF.Core` | `BootFailedEvent(string Step, Exception Exception)` | 可重试启动步骤耗尽重试次数后失败 | 网络异常重试提示框 |
| `HCGF.Config` | `LanguageChangedEvent(string LanguageCode)` | `ILocalizationService.SetLanguage` 切换语言 | `LocalizedTextViewBase`、当前打开的 `Presenter` |
| `Template.Economy` | `ItemChangedEvent(string ItemId, long Delta, long Balance, string Source)` | `IEconomyService` 增减任意货币/道具 | 表现、埋点；必需的关联任务进度放入同批次 |
| `Template.Monetization` | `RewardedAdCompletedEvent(string Placement)` | 奖励批次提交后 | 表现/埋点；不得在订阅中发奖或推进必需的持久状态 |
| `Template.Monetization` | `EntitlementGrantedEvent(string EntitlementId)` | 兼容事件类型，当前内核不自动发布 | 用 HasNoAds/ObserveEntitlement 订阅提交后的投影 |
| `Template.LiveOps` | `DailyCheckInClaimedEvent(int DayNumber)` | `ICheckInService.PrepareClaim` + batch commit 成功（`1..cycleDays`） | 界面提示、签到埋点 |
| `Template.LiveOps` | `QuestClaimedEvent(string QuestId)` | `IQuestService.PrepareClaim` + batch commit 成功 | 界面提示、任务埋点 |

---

## 4. 装配根标准注册速查（`ConfigureGame`）

```csharp
// 1. 持久化数据模型（单例 + 自动注册进 ISaveService 定时/切后台落盘）
builder.RegisterSaveable<HeroUpgradeModel>();

// 2. 直观领域服务（有参构造函数务必标注 [UnityEngine.Scripting.Preserve]！）
builder.Register<ShopService>(Lifetime.Singleton).As<IShopService>();

// 3. 宏观游戏流状态（自动注册进 GameStateRegistry 工厂）
builder.RegisterState<HomeState>();

// 4. MVP 窗口（Presenter 为 Transient，自动注册进 UIRegistry）
builder.RegisterWindow<ShopPopupPresenter>(new UIWindowConfig("UI/ShopPopupView", UILayer.Popup)
{
    CacheOnClose = false,
    Fullscreen = false,
    CloseOnBack = true,
});

// 5. 游戏启动完成入口（必选 — 整个工程注册唯一一个 IGameEntry）
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
```

---

## 5. 商业化生产上线替换扩展点

| 抽象契约接口 | 默认内置实现（编辑器 / 原型期） | 生产环境替换方式（`ConfigureGame` 或 `FrameworkLifetimeScope` 重写） |
|---|---|---|
| `IAssetService` | `YooAssetService`（起步工程临时覆写为 `ProceduralSampleAssetService`） | 删除 `RegisterCustomAssetBackend` 覆写即自动启用 `YooAssetService` |
| `IYooInitParametersFactory` | `DefaultYooInitParametersFactory` | 重写 `CreateYooParametersFactory()` 接入微信/抖音 YooAsset 缓存文件系统 |
| `IAdProvider` | `MockAdProvider`（微信/抖音导入 SDK 后自动切换真机 Provider） | iOS/Android 在 `ConfigureGame` 注册 `AppLovinMaxAdProvider : IAdProvider` |
| `IPurchaseChannel` / `IPurchaseVerifier` | IAA 不安装 | `PurchaseInstaller` + `IPurchaseFulfillmentPlanner`; 旧 IIapService 回调不能代替核验 |
| `IAnalyticsService` | `DebugAnalyticsService` | 注册数数科技 ThinkingData / 引力引擎 / Firebase 埋点实现 |
| `IRemoteConfigService` | `RemoteConfigService`（内存键值表） | 登录/启动时拉取后端配置调用 `ApplyOverrides(...)` 或替换实现类 |
| `ICloudSaveTransport` / `IAccountAuthenticator` | 离线 IAA 不安装；旧入口仅 Null | `CloudSaveInstaller` / `AccountSessionInstaller`; 显式后端协议与不可变身份上下文 |
| `ITimeService` | `SystemTimeService` | 登录后调用 `_time.SyncServerTime(serverUtcSeconds)` 切换防篡改单调时钟 |
