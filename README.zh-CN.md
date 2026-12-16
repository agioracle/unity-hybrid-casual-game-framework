# HCGF — Unity 混合休闲游戏框架

[English](README.md) | 简体中文

一个模块化、可复用、高性能的 Unity (`2022.3.62f3`) **三层架构**混合休闲（Hybrid-Casual）游戏框架与起步工程，原生支持一套代码多端交付：
- **原生移动端 App**（iOS & Android — IL2CPP、60–120 FPS、CDN 热更或单机内置包）
- **微信小游戏**（WebGL/WASM 单线程、`<4 MB` 首包、流式按需加载、`WX` 同步存储/登录/多广告位/胶囊安全区/低内存预警）
- **抖音小游戏**（WebGL/WASM、`TTSDK` 同步存储/登录/激励与插屏广告、录屏裂变分享、侧边栏复访领奖）

用 **HCGF → Create Game** 初始化当前工程，在 **Target Platforms** 中可多选目标平台，也可留空。以后在主工程使用 **HCGF → Sync to Target Platforms → Sync All** 同步全部隔离工程。参见[快速上手](Docs/QUICKSTART.zh-CN.md)。

---

## 核心工业级技术栈

| 层级 | 选用库 | 选型原因（混合休闲 & 小游戏） |
|---|---|---|
| **异步模型** | **UniTask** (`com.cysharp.unitask`) | 零分配结构体 `UniTask<T>`，全程运行在 Unity 主线程 `PlayerLoop`，零 `Thread` 依赖，100% 兼容 WebGL / WASM。 |
| **依赖注入 (IoC)** | **VContainer** (`jp.hadashikick.vcontainer`) | 严格隔离在装配根（`*Installer` / `Bootstrap`），领域服务保持纯 C#，极低反射开销且对 IL2CPP `High` 裁剪友好。 |
| **资源管理与热更** | **YooAsset** (`com.tuyoogame.yooasset` 2.3.x) | 经 `IAssetService` 统一封装编辑器模拟、内置包、App CDN 热更与微信/抖音小游戏虚拟文件系统缓存。 |
| **响应式状态绑定** | **R3** (`Cysharp.R3` + `R3.Unity`) | 高性能 `ReadOnlyReactiveProperty<T>`，实现零每帧轮询的 Model -> Presenter 单向数据绑定。 |
| **配置表管线** | `IConfigService`（支持 **Luban** / JSON / 二进制） | 启动期并行解析配置表后立即释放原始 `TextAsset` 句柄，最小化小游戏常驻内存。 |

---

## 核心设计理念与模式

1. **三层单向依赖架构**：L1 领域无关 UPM 框架包 -> L2 无策略耦合可插拔模板套件 -> L3 具体游戏业务纵切。
2. **被动视图 MVP + 直观领域服务（反过度工程）**：
   - **Model（`SaveableModel<TData>`）**：纯 C# 状态 + R3 响应式属性 + 脏标记与 `.bak` 双槽防损坏存档。
   - **Domain Service**：90% 常规业务（扣货币、领签到、买礼包、升属性）直接调用普通接口方法（如 `IEconomyService.TrySpend`、`IMonetizationService.ShowRewardedAsync`），`F12` 一键直达逻辑，杜绝为每个按钮编写冗余 `Command + Handler`。
   - **View（`ViewBase`）**：挂载在嵌套 `Canvas` 上的纯被动组件，通过 `Canvas.enabled` 切换显隐，零业务逻辑。
   - **Presenter（`Presenter<TView, TArgs>`）**：纯 C# 协调层，区分常驻输入绑定（`Bindings`）、打开期数据订阅（`OpenBindings`）与关闭自动取消令牌（`OpenToken`）。
3. **克制的命令模式**：仅在真正需要**撤销/重做**（`IUndoableCommand` + `CommandHistory`）、**串行异步演出**（`AsyncCommandQueue`）或跨模块审计拦截（`ICommandBus`）时按需使用。
4. **队列化异步状态机（`IGameStateMachine`）**：宏观流程（`HomeState -> GameplayState -> ResultState`）串行切换防连点重入。
5. **零分配结构体事件总线（`IEventBus`）**：静态槽位索引 O(1) 派发，支持回调内安全退订与跨同级特性解耦。
6. **构建期防呆门禁（Poka-Yoke）**：`MiniGameAssetValidator` 与 `HcgfBuildPreprocessor` 在出包前自动拦截 IL2CPP DI 构造函数被裁剪、`IObjectResolver` 越界泄漏、违规 `Resources/`、多场景误勾选与 Release 默认存档盐值。

---

## 仓库目录结构（三层架构）

```text
unity-hybrid-casual-game-framework/
├── Packages/
│   ├── manifest.json                        # 锁定的 UPM 依赖清单（UniTask / VContainer / YooAsset / R3.Unity）
│   └── com.hcgf.framework/                  # [L1 框架层] 领域无关 UPM 基础框架包 (v0.2.0)
│       ├── Runtime/                         # Core, Network, Assets, Save, Config, Audio, UI, Platform(.WeChat/.Douyin), Bootstrap
│       ├── Editor/                          # 多端配置一键切换 & MiniGameAssetValidator + 构建前置强门禁
│       └── Tests/Editor/                    # 框架层 EditMode 单元测试（HCGF.Tests）
├── Assets/
│   ├── Template/                            # [L2 模板层] 零业务策略耦合的可插拔商业化特性套件
│   │   ├── Modules/
│   │   │   ├── Economy/                     # 字符串 ID 通用背包、原子组合扣费 TrySpendBundle、多资源离线/在线恢复
│   │   │   ├── Monetization/                # 通用激励视频回调、内购与非消耗权益、插屏频控门禁与防回拨冷却
│   │   │   ├── LiveOps/                     # 支时区每日签到（CheckIn）与每日任务（Quest）纯状态机内核 + 红点联动
│   │   │   ├── UI/                          # 支持自定义 Prefab 的 ToastService 与贝塞尔飞币 FlyingRewardService
│   │   │   └── Debug/                       # 可扩展命令注册表 IDebugCommandRegistry + 开发期 GM 浮窗（Release 0 字节）
│   │   └── Tests/Editor/                    # 模板层独立性单元测试（HCGF.Template.Tests）
│   ├── Game/                                # 中性启动工程与建项工具
│   ├── Settings/                            # 多端配置预设（FrameworkSettings_App / MiniGame）
│   ├── Packages/                            # 预置 R3 1.3.1 NuGet DLL（克隆后首次打开零 Safe Mode 报错）
│   └── link.xml                             # 极简 IL2CPP 防裁剪配置
├── Sources/                                 # Unity 工程外：ConfigSource（策划源表与导表脚本）与 ArtSource（美术 DCC 源文件）
├── Samples/Classic/                         # 独立示例与业务测试，使用 Tools/create_sample.py 生成
├── Tools/                                   # 小游戏隔离工程同步与 CI/CD 辅助脚本
├── .agents/skills/                          # 项目级 AI Agent 技能包（新建特性脚手架、配表流、小游戏隔离验证）
├── Docs/                                    # 中英双语完整工程文档、实战 Cookbook 与上线验收清单
└── AGENTS.md                                # 面向 AI 编程助手与研发团队的权威开发规范与硬性约束
```

---

## 文档全景导航

- **[框架总览与全模块索引](Docs/INTRODUCTION.zh-CN.md)** — 三层架构定位与全部 18 个子模块文档入口。
- **[5 分钟快速上手指南](Docs/QUICKSTART.zh-CN.md)** — 运行内置游戏闭环、执行测试、开发首个模块与多端切换。
- **[核心契约、启动时序与事件速查表](Docs/CHEATSHEET.zh-CN.md)** — 一页纸掌握 `BootOrder` 时序、`UILayer` 选型矩阵、全局事件字典与扩展点。
- **[架构设计与多端工程指南](Docs/ARCHITECTURE.zh-CN.md)** — 依赖拓扑、MVP + Domain Service + R3 数据流与小游戏渲染/内存优化。
- **[游戏项目目录结构规范](Docs/PROJECT_STRUCTURE.zh-CN.md)** — 场景分包、配置数据流、美术资产归位表、`.asmdef` 边界与协作门禁。
- **[业务研发实战手册 (Cookbook)](Docs/FEATURE_COOKBOOK.zh-CN.md)** — 新建业务模块、弹窗队列编排、高频对象池、配置导表与存档迁移标准配方。
- **[YooAsset 分包、热更与小游戏字体指南](Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md)** — 从零资源原型平滑切换至真实 YooAsset 资源包、小游戏缓存与 TMP 中文字体方案。
- **[多端 SDK 对接与小游戏提审发布手册](Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)** — 真机广告/内购/埋点接入、微信抖音隔离工程同步导出与平台过审红线。
- **[常见故障排错与跨职能 QA 验收清单](Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)** — WebGL/IL2CPP/DI 高频报错速查，以及美术/策划/QA 提测上线核对表。
- **[AGENTS.md](AGENTS.md)** — AI Agent 与人类开发者共同遵循的硬性工程红线。
