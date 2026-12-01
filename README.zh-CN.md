# HCGF — Unity 混合休闲游戏框架

[English](README.md) | 简体中文

一个模块化、可复用、高性能的 Unity (`2022.3.62f3`) 混合休闲（Hybrid-Casual）游戏框架与模板工程，原生支持一套代码多端发布：
- **原生移动端 App**（iOS & Android — IL2CPP、60–120 FPS、CDN 热更或单机内置包）
- **微信小游戏**（WebGL/WASM 单线程、`<4 MB` 首包、流式按需加载、`WX` 同步存储/登录/广告/胶囊安全区/内存预警）
- **抖音小游戏**（WebGL/WASM、`TTSDK` 同步存储/登录/广告、录屏分享、侧边栏复访入口）

---

## 核心工业级技术栈

| 层级 | 选用库 | 选型原因（混合休闲 & 小游戏） |
|---|---|---|
| **异步模型** | **UniTask** (`com.cysharp.unitask`) | 零分配结构体 `UniTask<T>`，全程运行在 Unity 主线程 `PlayerLoop`，不依赖 `Thread`，100% 兼容 WebGL / WASM。 |
| **依赖注入 (IoC)** | **VContainer** (`jp.hadashikick.vcontainer`) | 比 Zenject 快 5–10 倍，极低反射与包体开销，显式 `LifetimeScope` 作用域，对 IL2CPP 裁剪友好。 |
| **资源管理与热更** | **YooAsset** (`com.tuyoogame.yooasset` 2.3.x) | 原生覆盖编辑器模拟、单机包、App CDN 热更与微信/抖音小游戏虚拟文件系统缓存。 |
| **响应式状态绑定** | **R3** (`Cysharp.R3` + `R3.Unity`) | 新一代高性能响应式属性（`ReadOnlyReactiveProperty<T>`），实现零轮询的 Model -> Presenter 数据绑定。 |
| **配置表管线** | `IConfigService`（支持 **Luban** / JSON / 二进制） | 启动期并行异步解析配置表后立即释放原始 `TextAsset` 句柄，节省常驻内存。 |

---

## 采用的设计模式

1. **MVP 模式（Passive View）**：`SaveableModel<TData>` + 被动 `ViewBase` + 纯 C# `Presenter<TView, TArgs>`，配合 R3 单向数据流与零装箱参数传递。
2. **命令模式（双形态）**：零 GC 结构体 `ICommandBus`（支持作用域化与全局拦截器）+ `CommandHistory`（撤回/重做）+ `AsyncCommandQueue`（串行异步流程）。
3. **状态模式（`IGameStateMachine`）**：队列化异步宏观游戏流状态机（`Home -> Gameplay -> Result`）。
4. **观察者模式（`IEventBus`）**：派发期可安全退订的零分配 `struct` 事件总线。
5. **策略与适配器模式**：跨端无缝切换 App / 微信 / 抖音底层能力，业务层零平台判断。
6. **对象池模式（`Pool<T>` / `IGameObjectPool`）**：分帧预算预热（`2.5 ms/帧`）+ 作用域注入与资源句柄自动回收。
7. **责任链启动管线（`BootPipeline` + `IBootStep`）**：按序加权汇总进度，支持网络阶段自动退避重试。

---

## 仓库目录（两层模块化架构）

```text
unity-hybrid-casual-game-framework/
├── Assets/
│   ├── Template/                            # 第二层：可插拔混合休闲游戏模板特性套件
│   │   ├── Modules/
│   │   │   ├── Economy/                     # 字符串 ID 通用背包、离线体力恢复、奖励包命令
│   │   │   ├── Monetization/                # NoAds 权益、HybridAdsGate、激励视频/IAP、漏斗埋点
│   │   │   ├── LiveOps/                     # 关卡进度/连胜、7 日签到、事件驱动每日任务、离线收益
│   │   │   ├── UI/                          # 红点角标、多语言文本、Toast、对象池化飞金币动效
│   │   │   └── Debug/                       # 仅开发期编译的 GM / FPS / 内存调试浮窗（Release 0 字节）
│   │   └── Tests/Editor/                    # 模板层 EditMode 集成测试
│   ├── Game/                                # 第三层：具体游戏业务层（Bootstrap / Core / Features / Scenes/Boot.unity / Data / Art / Bundles / Editor / Tests）
│   ├── Settings/                            # 多端配置预设（FrameworkSettings_App / MiniGame、YooAsset、Rendering）
│   ├── ThirdParty/                          # 非 UPM 第三方插件
│   ├── Packages/                            # 预置 R3 1.3.1 NuGet DLL（首次打开零 Safe Mode 报错）
│   ├── Plugins/                             # 原生插件（Android / iOS / WebGL .jslib）
│   └── link.xml                             # IL2CPP 代码裁剪保护清单
├── Sources/                                 # Unity 工程外：ConfigSource（策划源表）与 ArtSource（美术 DCC 源文件）
├── Tools/                                   # CI/CD 与小游戏导出脚本
├── Docs/
│   ├── INTRODUCTION.zh-CN.md                # 总介绍与全模块文档索引
│   ├── QUICKSTART.zh-CN.md                  # 5 分钟快速上手指南
│   └── ARCHITECTURE.zh-CN.md                # 架构设计、数据流图与小游戏性能优化清单
└── Packages/
    ├── manifest.json                        # UPM 依赖清单
    └── com.hcgf.framework/                  # 第一层：业务无关 UPM 框架包 (v0.2.0)
        ├── Runtime/
        │   ├── Core/                        # EventBus, 作用域 CommandBus, FSM, Pool, TimeService, OfflineRegenClock, TimerService
        │   ├── Network/                     # WebGL 安全 IHttpService（UnityWebRequest + 重试 + 幂等保护）
        │   ├── Assets/                      # YooAsset 封装、AssetLease<T>、作用域池、MemoryPressureService、PreloadService
        │   ├── Save/                        # SaveService、SaveableModel<T> (+迁移)、HMAC 防篡改、ICloudSaveSync
        │   ├── Config/                      # ConfigService、RemoteConfigService (A/B)、LocalizationService
        │   ├── Audio/                       # 空闲优先通道池 AudioService、同音效节流、切后台/广告独立静音
        │   ├── UI/                          # 被动 MVP ViewBase、零装箱 Presenter、UIService、RedDotService、PopupQueue
        │   ├── Platform/                    # 跨端能力抽象（平台/广告/内购/震动/埋点/录屏/侧边栏）
        │   ├── Platform.WeChat/             # 微信小游戏适配器（HCGF_WECHAT_MINIGAME）
        │   ├── Platform.Douyin/             # 抖音小游戏适配器（HCGF_DOUYIN_MINIGAME）
        │   └── Bootstrap/                   # FrameworkSettings、BootPipeline、FrameworkLifetimeScope
        ├── Editor/                          # 一键切换 App/微信/抖音配置 & 小游戏资源合规检查器
        └── Tests/Editor/                    # 框架层纯 EditMode 单元测试
```

---

## 文档导航

- **[项目介绍与模块文档索引](Docs/INTRODUCTION.zh-CN.md)** — 两层架构理念与全部 18 个模块的 README 索引。
- **[快速上手指南](Docs/QUICKSTART.zh-CN.md)** — 在 Unity `2022.3.62f3` 中运行示例、跑通测试、创建新游戏与切换多端配置。
- **[架构与多端工程指南](Docs/ARCHITECTURE.zh-CN.md)** — 依赖拓扑、MVP+Command+R3 时序图与小游戏上线性能清单。
- **[项目目录结构规范](Docs/PROJECT_STRUCTURE.zh-CN.md)** — 三层模块化目录树（`Sources/`、`Assets/Game/`、`Assets/Template/`、`Packages/`）、场景分包/配置/美术分层、`.asmdef` 依赖规划与多人协作门禁。
- **[AGENTS.md](AGENTS.md)** — 面向 AI 编程助手与研发团队的完整项目开发指引、框架/模板使用准则与硬性工程约束。
