# HCGF 架构设计与多端工程指南

[English](ARCHITECTURE.md) | 简体中文

## 1. 架构目标与多端核心约束

混合休闲游戏兼具**超休闲的 3 秒即玩体验（60 FPS 爽感）**与**中重度外围留存变现（多货币、体力、养成、任务签到、IAA+IAP）**。使用同一套代码同时发布 **iOS/Android App**、**微信小游戏** 与 **抖音小游戏**，必须满足以下硬约束：

1. **单线程 WASM 执行**：微信与抖音运行在 WebGL/WASM 环境，`System.Threading.Thread`、阻塞 `.Result/.Wait()` 与 `Task.Run` 会导致卡死或崩溃。HCGF 所有异步流程统一基于 `UniTask` 跑在主线程 `PlayerLoop`。
2. **严控首包体积（`<4 MB` 主包）**：启动场景严禁放重型资源；Web 模式下采用按需流式下载（`bootDownloadTags = []`）配合 `IPreloadService` 后台静默预拉取。
3. **严格内存水位控制（iOS 小游戏 `256–512 MB`）**：WebGL 线性内存只增不减。资源通过 `AssetLease<T>` 严格引用计数，`MemoryPressureService` 响应 `Application.lowMemory` 与 `WX.OnMemoryWarning` 联动清理缓存并调用 `TriggerGC()`。
4. **切后台同步落盘**：小游戏玩家常直接上滑杀进程，`SaveService` 基于脏标记在 `AppPauseEvent`（桥接 `OnApplicationPause`、`WX.OnHide`、`TT.OnHide`）时通过同步存储 API 立即写入。
5. **胶囊按钮与刘海安全区**：`SafeAreaFitter` 通过 `IPlatformService.GetSafeArea()` 自动避让微信/抖音右上角原生胶囊菜单。

---

## 2. 两层模块化依赖拓扑（框架 UPM + 模板特性套件）

- **第一层 — 底层框架包（`Packages/com.hcgf.framework`，v0.2.0）**：纯机制、零业务枚举与预制体依赖，跨项目通过 UPM 共享。
- **第二层 — 游戏模板套件（`Assets/Template/Modules/`）**：5 个独立 `.asmdef` + `IInstaller` 的可插拔业务套件，套件间仅通过 `IEventBus` / `ICommandBus` 解耦通信。

```mermaid
flowchart TD
    Game["具体游戏工程 (Assets/Game/)"] --> T_Econ["Template.Economy"]
    Game --> T_Mon["Template.Monetization"]
    Game --> T_Live["Template.LiveOps (CheckIn / Quest)"]
    Game --> T_UI["Template.UI (Toast/飞金币)"]
    Game --> T_Dbg["Template.Debug (命令注册制)"]
    Game --> Bootstrap["HCGF.Bootstrap"]

    T_Econ --> Save["HCGF.Save (+HMAC 校验)"]
    T_Mon --> Platform["HCGF.Platform"]
    T_Live --> UI["HCGF.UI (MVP/红点树/基础组件/弹窗队列)"]
    T_UI --> UI
    T_Dbg --> Save

    Bootstrap --> UI
    Bootstrap --> Network["HCGF.Network (WebGL HTTP)"]
    Bootstrap --> Audio["HCGF.Audio"]
    Bootstrap --> Config["HCGF.Config (+云控/多语言)"]
    Bootstrap --> Save
    Bootstrap --> Assets["HCGF.Assets (+低内存治理/预下载)"]
    Bootstrap --> PlatformWX["HCGF.Platform.WeChat"]
    Bootstrap --> PlatformDY["HCGF.Platform.Douyin"]

    PlatformWX --> Platform
    PlatformDY --> Platform

    UI --> Assets
    UI --> Config
    Audio --> Assets
    Config --> Assets

    Assets --> Core["HCGF.Core (DI/EventBus/作用域CommandBus/FSM/Time/Timer/Pool)"]
    Network --> Core
    Save --> Core
    Platform --> Core
    UI --> Core
    Audio --> Core
    Config --> Core
```

---

## 3. 单向 MVP + Domain Service + R3 数据流（防膨胀红线准则）

```mermaid
sequenceDiagram
    participant View as ViewBase (被动 uGUI MonoBehaviour)
    participant Presenter as Presenter<TView> (纯 C#)
    participant Service as 领域服务 (如 IEconomyService)
    participant Model as SaveableModel<T> (R3 响应式)
    participant Bus as IEventBus (任务/埋点/飞金币监听)

    View->>Presenter: Button.OnClickAsObservable()
    Presenter->>Service: _economy.TrySpend(ItemIds.Coin, cost)
    Service->>Model: TrySpendInternal() -> MarkDirty()
    Model-->>Presenter: ReadOnlyReactiveProperty<long> 推送新余额
    Presenter-->>View: 更新界面文本
    Service->>Bus: Publish(ItemChangedEvent)
```

### 防代码膨胀与防过度复杂两条铁律
1. **克制使用 VContainer（粗粒度注入原则）**：仅将模块级服务（`IEconomyService`、`ILiveOpsService`）、持久化 `Model`、顶层窗口 `Presenter` 与宏观 `GameState` 注册进容器；**严禁**对高频战斗实体（子弹、怪物、特效、飘字）或被动 `ViewBase` 预制体做依赖注入（`UIService` 不调用 `InjectGameObject`，`GameObjectPool` 直接使用原生 `Object.Instantiate`）。DI 实例类通过 `[Preserve]` / `[Inject]` 精确标记，`Assets/link.xml` 无需锁定业务程序集，保障小游戏 `High` Stripping 最大化裁剪无用代码。
2. **克制使用 Command 模式（二八法则）**：
   - **90% 的常规业务操作**（扣货币、领签到、升属性、买免广告）直接调用 **Domain Service 普通方法**——`F12` 一键直达逻辑，彻底消除大量 `struct Command` 在 IL2CPP 下的泛型机器码膨胀与样板代码。
   - **仅 10% 特定场景使用 `HCGF.Core.Commands`**：需要撤销/重做/回放的操作使用 **`IUndoableCommand` + `CommandHistory`**；需要严格串行排队的异步演出使用 **`IAsyncCommand` + `AsyncCommandQueue`**；`ICommandBus` 仅作为需要跨未知模块解耦触发时的可选工具。

---

## 4. UI 渲染性能优化机制

1. **多层嵌套 `Canvas`（`UIRoot`）**：`Background / Screen / Popup / Overlay / Toast / Loading` 独立合批，HUD 倒计时刷新不会导致底层界面重建。
2. **`Canvas.enabled` 显隐切换（`ViewBase`）**：替代 `GameObject.SetActive`，规避 `OnEnable/OnDisable` GC 与 Layout 重排。
3. **全屏窗口遮挡剔除（`UIService.RefreshCoverage`）**：打开 `Fullscreen = true` 界面时自动关闭下层窗口渲染，消除隐藏界面的 Overdraw。
4. **过渡输入锁与重入保护**：引用计数遮罩防止动画期间连点；关闭动画中重新打开同一窗口会安全等待关闭完成后再开。

---

## 5. 多端适配对照矩阵

| 能力 | 原生 App (iOS / Android) | 微信小游戏 (`HCGF_WECHAT_MINIGAME`) | 抖音小游戏 (`HCGF_DOUYIN_MINIGAME`) |
|---|---|---|---|
| **资源模式** | `Offline` 或 `Host`（CDN 热更） | `Web`（`WebPlayModeParameters` + `WX` 缓存） | `Web`（`WebPlayModeParameters` + `TT` 缓存） |
| **启动下载** | `downloadAllOnBootForApp` 或 `bootDownloadTags` | `[]`（按需流式加载，保障 `<3s` 首屏） | `[]`（按需流式加载，保障 `<3s` 首屏） |
| **KV 存储** | `PlayerPrefsStorage` | `WeChatStorage` (`WX.StorageSetStringSync`) | `DouyinStorage` (`TT.Save`) |
| **切后台/低内存** | `OnApplicationPause` + `Application.lowMemory` | `WX.OnHide` + `WX.OnMemoryWarning` | `TT.GetAppLifeCycle().OnHide` + `Application.lowMemory` |
| **安全区** | `Screen.safeArea` | `WX.GetWindowInfo` + 胶囊坐标避让 | `TT.GetSystemInfo().safeArea` + 顶部避让 |
| **广告** | `IAdProvider`（对接 MAX / LevelPlay） | `WeChatAdProvider`（多广告位 + 错误兜底） | `DouyinAdProvider`（多广告位 + 错误兜底） |
| **特有留存能力** | 默认空实现 | 默认空实现 | `DouyinGameRecorderService` 录屏 + `DouyinSidebarService` 侧边栏 |

---

## 6. 生产上线性能优化清单

- **热路径零分配**：`EventBus` 事件与 `CommandBus` 命令均为 `readonly struct`；临时集合用 `ListPool<T>`；`Log.Verbose/Info` 在 Release 自动编译期剔除。
- **分帧预热对象池**：关卡进入阶段调用 `pool.PrewarmAsync(loc, count, ct)`，按 `2.5 ms/帧` 自动分帧防止 WebGL 掉帧。
- **音频与资源质检**：出包前运行 `HCGF -> Validate Mini-Game Assets` 排查 Read/Write 纹理、超大贴图、PCM 长音频与 `Resources/` 残留。
- **启用 VContainer Source Generator**：上线版本推荐挂载 `VContainer.SourceGenerator.dll` 将构造注入转为静态工厂委托，进一步缩减 IL2CPP 包体与启动耗时。

启动程序集分为 `HCGF.Bootstrap`（Core/UniTask/VContainer）和 `HCGF.Bootstrap.Preset`（完整模块及配置）。仅需基础启动时继承 `MinimalFrameworkLifetimeScope`；默认示例仍继承完整预设的 `FrameworkLifetimeScope`。裁剪未选模块时也需排除完整预设及相关 Editor/测试/示例依赖。

## 快照存档迁移

存档服务现需已就绪玩家会话与确认持久化的快照存储。关联领取/奖励须使用脱离实时模型的 SaveBatch 并检查提交三态；旧的原始 KV 云适配器会被拒绝。进度重置保留商业及恢复记录。恢复、导入水位和测试存储隔离见 [Save 模块](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。领域 API 迁移仍在实施。
