# HCGF 架构设计与多端工程指南

[English](ARCHITECTURE.md) | 简体中文

根工程只提供中性启动与建项工具。下文的完整目录和业务示例对应 `Samples/Classic`。新工程按选项创建有内容的目录，默认配置为 settings 表和启动文案。见[快速上手](QUICKSTART.zh-CN.md)。

## 1. 架构目标与多端核心约束

混合休闲游戏兼具**超休闲的 3 秒即玩体验（60 FPS 爽感）**与**中重度外围留存变现（多货币、体力、养成、任务签到、IAA+IAP）**。使用同一套代码同时发布 **iOS/Android App**、**微信小游戏** 与 **抖音小游戏**，必须满足以下硬约束：

1. **单线程 WASM 执行**：微信与抖音运行在 WebGL/WASM 环境，`System.Threading.Thread`、阻塞 `.Result/.Wait()` 与 `Task.Run` 会导致卡死或崩溃。HCGF 所有异步流程统一基于 `UniTask` 跑在主线程 `PlayerLoop`。
2. **严控首包体积（`<4 MB` 主包）**：启动场景严禁放重型资源；Web 模式下采用按需流式下载（`bootDownloadTags = []`）配合 `IPreloadService` 后台静默预拉取。
3. **严格内存水位控制（iOS 小游戏 `256–512 MB`）**：WebGL 线性内存只增不减。资源通过 `AssetLease<T>` 严格引用计数，`MemoryPressureService` 响应 `Application.lowMemory` 与 `WX.OnMemoryWarning` 联动清理缓存并调用 `TriggerGC()`。
4. **切后台同步落盘**：小游戏玩家常直接上滑杀进程，`SaveService` 基于脏标记在 `AppPauseEvent`（桥接 `OnApplicationPause`、`WX.OnHide`、`TT.OnHide`）时通过同步存储 API 立即写入。
5. **胶囊按钮与刘海安全区**：`SafeAreaFitter` 通过 `IPlatformService.GetSafeArea()` 自动避让微信/抖音右上角原生胶囊菜单。

---

## 2. 三层单向模块依赖

- **第一层 — 底层框架包（`Packages/com.hcgf.framework`，v0.2.0）**：纯机制、零业务枚举与预制体依赖，跨项目通过 UPM 共享。
- **第二层 — 游戏模板套件（`Assets/Template/Modules/`）**：按需安装的业务套件；跨套件业务由 Game 协调，必需变更在同一批次完成，EventBus 用于事实通知，CommandBus 仅在需要拦截管线时安装。

- **第三层 — 具体游戏（`Assets/Game/`）**：Bootstrap 组合模块；Features 通过 Game.Core 共享契约或事件协作，不向框架注入业务规则。图示为分层关系，具体依赖以 `.asmdef` 为准；LiveOps 依赖 Save，不依赖 UI，最小 Bootstrap 不依赖完整模块。

```mermaid
flowchart TD
    Game["Game: Bootstrap / Features / Core"] --> Kits["Template: optional feature kits"]
    Game --> Preset["HCGF.Bootstrap.Preset: full composition"]
    Game --> Bootstrap["HCGF.Bootstrap: minimal composition"]
    Preset --> Bootstrap
    Preset --> Modules["Installed framework modules"]
    Kits --> Modules
    Modules --> Core["HCGF.Core"]
    Bootstrap --> Core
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
    Service->>Model: Mutate / SaveBatch（提交后安装 DTO）
    Model-->>Presenter: ReadOnlyReactiveProperty<long> 推送新余额
    Presenter-->>View: 更新界面文本
    Service->>Bus: Publish(ItemChangedEvent)
```

### 防代码膨胀与防过度复杂两条铁律
1. **克制使用 VContainer（粗粒度注入原则）**：仅将模块级服务（`IEconomyService`、`ILiveOpsService`）、持久化 `Model`、顶层窗口 `Presenter` 与宏观 `GameState` 注册进容器；**严禁**对高频战斗实体（子弹、怪物、特效、飘字）或被动 `ViewBase` 预制体做依赖注入（`UIService` 不调用 `InjectGameObject`，`GameObjectPool` 直接使用原生 `Object.Instantiate`）。DI 解析的参数构造函数必须直接标记 `[Preserve]` / `[Inject]`，仅标在类上不足以保留参数构造；`Assets/link.xml` 无需锁定整个业务程序集。
2. **克制使用 Command 模式（二八法则）**：
   - **90% 的常规业务操作**（扣货币、领签到、升属性、买免广告）直接调用 **Domain Service 普通方法**——`F12` 一键直达逻辑，彻底消除大量 `struct Command` 在 IL2CPP 下的泛型机器码膨胀与样板代码。
   - **仅 10% 特定场景使用 `HCGF.Core.Commands`**：需要撤销/重做/回放的操作使用 **`IUndoableCommand` + `CommandHistory`**；需要严格串行排队的异步演出使用 **`IAsyncCommand` + `AsyncCommandQueue`**；`ICommandBus` 仅在明确需要审计、节流或遥测拦截管线时安装。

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

存档服务现需已就绪玩家会话与确认持久化的快照存储。关联领取/奖励须使用脱离实时模型的 SaveBatch 并检查提交三态；旧的原始 KV 云适配器会被拒绝。进度重置保留商业及恢复记录。恢复、导入水位和测试存储隔离见 [Save 模块](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。关联业务必须通过当前领域入口提交，不使用分离的领奖/发奖回调。


## API 与数据兼容政策

公开 API/SPI 契约 1.0.0 已冻结，包版本仍为 0.2.0；契约冻结不等于生产发布批准。版本、冻结日期、已验证提交、CI 链接和签名清单统一保存在 [api-baseline.json](../Tools/contracts/api-baseline.json)。整个契约 1.x 系列必须保留公开/受保护签名、命名参数、默认值、枚举编号、类型约束、继承及第三方扩展义务；不承诺预冻结开发快照或独立二进制插件 ABI 兼容。

固定消费方/自定义适配器与模型位于 [契约夹具](../Tools/contracts/fixtures/FixedConsumer.cs)，固定 Unity 配置位于 [CompatibilitySettings.asset](../Packages/com.hcgf.framework/Tests/Fixtures/CompatibilitySettings.asset)。后续 1.x 实现继续验证这些夹具，不通过修改夹具掩盖回归。正常契约检查不更新基线，`--write-candidate` 拒绝覆盖冻结基线。

新增能力优先使用独立可选接口、重载和显式 Installer，不向现有第三方 SPI 强加必实现成员。保持成功/失败/取消、已受理操作恢复、通知顺序和模块缺席语义。SaveKey、持久字段、枚举编号、脚本 GUID 及 reset/sync 策略改变需要显式迁移和旧数据恢复测试。破坏性变更另立主版本，保留旧基线，提供迁移、回退边界和支持窗口；API 文本比较不能替代行为测试。新增阻塞规则同样须说明适用范围和迁移方法。

## 模块组合与恢复边界

产品模式由显式组合及 `AcceptNewPurchases` 表达，独立于 `ReleaseMockPolicy`。IAA 不安装 Purchases、Cloud 或 AccountSession；IAP-only 不安装 Ads；Hybrid 按需接入账号、云与支付适配器。安装描述与真实注册必须一致，缺失必需能力在副作用前失败；可选在线能力不可用时，仅限制依赖该能力的业务。物理裁剪覆盖最小、IAA、IAP-only、LiveOps、Hybrid 和默认完整组合，无需穷举模块幂集。

跨模型奖励、领取标记、扣款和必需任务进度在同一 SaveBatch 内准备并提交；DTO 是权威状态，R3 是只读投影，EventBus 不承担必须成功的业务效果。检查 OperationResult / SaveCommitResult；PendingRecovery 或 Indeterminate 必须恢复原操作，不能生成新 ID 重做奖励。格式升级、匿名绑定和经济权威切换是独立迁移步骤；本地 HMAC 不赋予旧 IAA 余额服务端可信性，历史资产接纳规则由游戏/后端确定。

应用使用持久匿名身份；微信/抖音账号来自平台认证解析的稳定主体，登录 code 不是玩家 ID，各平台命名空间独立。匿名迁移冻结源写入，Applied 与 Aborted 是互斥的服务端持久终态；NotFound、超时或取消等待不能解冻源。源回执、目标快照和活动指针按可恢复顺序提交，不假设跨作用域文件原子更新。普通账号切换不隐式导入匿名余额。

商业权益 schema 6 保留旧交易 ID，`SyncEligible=false`，普通云档不能恢复已撤销权益。未核对旧交易通过 IPurchaseHistoryGuard 阻止新购、重放及绑定，不得清空标记绕过检查。停售保留原主体订单恢复、确认、权益与永久凭据；模块缺席保留未知数据。存在未决操作时不能移除所属模块，也不能回滚到忽略新 schema、冻结记录或历史订单的旧二进制。

池、场景和 UI 持有者必须跟踪迟到结果并释放各自租约；窗口关闭取消调用方等待，不丢弃已受理订单。FSM 进入失败清理已取得资源，退出失败或超时保留 Faulted 和迟到清理，禁止生命周期内等待自身导航队列。只有拥有异步责任的服务需要关闭步骤，不建设通用事务或动态插件框架。

具体协议和扩展入口见 [Save](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)、[Session](../Packages/com.hcgf.framework/Runtime/Session/README.zh-CN.md)、[Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.zh-CN.md)、[Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md) 与 [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md)。生产支持范围见[发布指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md)，回归要求见[QA 指南](TROUBLESHOOTING_AND_QA.zh-CN.md)。
