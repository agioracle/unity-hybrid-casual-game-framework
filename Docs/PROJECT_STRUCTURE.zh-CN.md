# HCGF 游戏项目目录结构规范

[English](PROJECT_STRUCTURE.md) | 简体中文

本规范基于 **HCGF 框架（UPM 包）+ Template 业务套件** 的三层架构，定义了面向 **原生移动端 App（iOS/Android）**、**微信小游戏** 与 **抖音小游戏** 的模块化、高内聚、便于多人并行协作的 Unity 混合休闲游戏项目目录结构。

---

### 一、完整目录树

```text
<GameProjectRoot>/
├── Sources/                              # [Unity 工程外] 所有无需 Unity 导入的源资产（不生成 .meta，不拖慢切平台）
│   ├── ConfigSource/                     # 策划源表（Excel / Luban schema）与导表脚本
│   └── ArtSource/                        # 美术 DCC 源工程（PSD / Blend / Max / AEP / 原始未压缩音频）
│
├── Packages/
│   ├── manifest.json                     # UPM 依赖声明（锁定 YooAsset / VContainer / UniTask / R3.Unity / HCGF）
│   └── com.hcgf.framework/               # [L1 框架层] 纯领域无关基础框架（UPM 包，禁止写入业务代码）
│
├── Assets/
│   ├── Game/                             # [L3 业务层] 本项目独有代码与资产（团队日常 90% 的工作区）
│   │   ├── Bootstrap/                    # 顶层装配根：GameLifetimeScope、GameEntry
│   │   ├── Core/                         # 业务公共契约（跨特性共享的事件、常量、接口）
│   │   │   └── Configs/
│   │   │       └── Generated/            # 导表工具全量覆盖生成的 C# 配置 Schema（禁止手改）
│   │   ├── Features/                     # 按业务特性纵切（每人负责独立特性目录，并行零冲突）
│   │   │   ├── Home/                     # 大厅（HomeState / HomeView / HomePresenter）
│   │   │   ├── Gameplay/                 # 核心玩法（Session / UndoableCommand / HUD / 实体逻辑）
│   │   │   ├── Result/                   # 结算（ResultState / ResultPopupView / ResultPopupPresenter）
│   │   │   ├── HeroUpgrade/              # 局外养成（Model / Service / View / Presenter）
│   │   │   └── Shop/                     # 商店与礼包（整目录可插拔）
│   │   ├── Scenes/
│   │   │   └── Boot.unity                # [Build Settings 唯一勾选] 极简启动入口场景（仅 Main Camera + GameLifetimeScope）
│   │   ├── Data/                         # [配置数据区 · 随包发布] 替代 Resources/，零异步 IO 开销
│   │   │   ├── ConfigManifest.asset      # 统一配置清单 SO（由导表脚本自动刷新引用，挂载在 GameLifetimeScope）
│   │   │   └── Configs/
│   │   │       ├── Tables/               # 导出的数值表数据（*.json / *.bytes / *.asset）
│   │   │       └── Localization/         # 导出的多语言文本表（loc_zh.json / loc_en.json）
│   │   ├── Art/                          # [Unity 美术子资产] 需 Importer/GUID 但不直接按路径加载的资源
│   │   │   ├── Models/                   # FBX / Mesh / AnimationClip
│   │   │   ├── Materials/                # Material / Shader
│   │   │   ├── Textures/                 # 供 SpriteAtlas 合图的散图与模型贴图
│   │   │   └── Audio/                    # 经 AudioImporter 压缩（ADPCM/Vorbis）的音效与 BGM
│   │   ├── Bundles/                      # [资源加载入口区] YooAsset Collector 扫描目录（仅放 MainAsset 入口）
│   │   │   ├── Boot/                     # Tag: boot（首屏必需：HomeView、公共字体、基础图集，严控 <4MB）
│   │   │   ├── Common/                   # Tag: common（通用弹窗、Toast、公共 UI 控件与公共特效）
│   │   │   ├── Features/                 # Tag: feature_<name>（各特性 UI Prefab 与专属特效）
│   │   │   │   ├── Home/
│   │   │   │   ├── Gameplay/
│   │   │   │   ├── Result/
│   │   │   │   └── Shop/
│   │   │   ├── Scenes/                   # [按场景分包 · 不进 Build Settings] 3D/含烘焙光照的业务与关卡 .unity 场景
│   │   │   │   ├── Home_3D.unity         # Tag: scene_home
│   │   │   │   └── Level_01/             # Tag: level_01（Level_01.unity + LightingData.asset）
│   │   │   └── Levels/                   # [按 Prefab 分包] 2D/轻度 3D 关卡 Prefab（Level_01.prefab..N）
│   │   ├── Editor/                       # 本项目专属编辑器工具（导表菜单、关卡校验、批处理打包）
│   │   └── Tests/                        # 业务 EditMode 单元测试 + PlayMode 流程回归测试
│   │
│   ├── Template/                         # [L2 模板层] 跨项目复用的混合休闲商业化套件
│   │   ├── Modules/
│   │   │   ├── Economy/                  # 通用货币 / 背包 / 离线体力恢复
│   │   │   ├── Monetization/             # 广告 / 内购 / 经济埋点桥接
│   │   │   ├── LiveOps/                  # 关卡进度 / 7日签到 / 每日任务 / 离线收益
│   │   │   ├── UI/                       # Toast / 飞币动画 / 红点与多语言组件
│   │   │   └── Debug/                    # GM 调试浮窗（Release 自动零开销编译剥离）
│   │   └── Tests/
│   │
│   ├── Settings/                         # 工程与多端配置资产（不放进 Resources/）
│   │   ├── FrameworkSettings_App.asset       # App 端预设
│   │   ├── FrameworkSettings_MiniGame.asset  # 小游戏端预设
│   │   ├── YooAsset/                         # YooAsset Collector 配置
│   │   └── Rendering/                        # URP Pipeline / Renderer 资产
│   │
│   ├── ThirdParty/                       # 非 UPM 第三方插件（如 PrimeTween / 美术插件）
│   ├── Packages/                         # NuGetForUnity 托管库（如 R3）
│   ├── Plugins/                          # 原生插件（Android .aar / iOS .mm / WebGL .jslib）
│   └── link.xml                          # IL2CPP 全局防裁剪白名单
│
├── Tools/                                # CI/CD 构建脚本、小游戏自动导出与发布脚本
├── ProjectSettings/
├── AGENTS.md                             # AI 编程助手项目开发指引与硬约束
└── .gitignore / .gitattributes           # Git LFS 规则与 Force Text 约定
```

---

### 二、关键分层与边界约定

#### 1. 场景组织与按场景分包策略
| 场景类型 | 存放路径 | 是否进 `Build Settings` | 职责与分包行为 |
| :--- | :--- | :---: | :--- |
| **启动主场景（唯一）** | `Assets/Game/Scenes/Boot.unity` | **是（唯一勾选）** | 仅挂 `Main Camera` + `GameLifetimeScope`，保证小游戏首包极速启动；上线前几乎零改动，消除主场景合并冲突 |
| **业务/关卡场景（可多个）** | `Assets/Game/Bundles/Scenes/` | **否（严禁勾选）** | 由 YooAsset 按场景打分包（避免被强行打进首包），运行时通过框架 `ISceneService`（`YooSceneService`）动态加载与释放 |

按游戏形态二选一（或混合使用）：
- **方式 A（多 `.unity` 场景分包）**：适用于 3D 混合休闲或包含 Lightmap 烘焙光照、NavMesh、独立环境光的关卡。每个关卡放在 `Assets/Game/Bundles/Scenes/Level_XX/` 并打 `level_XX` Tag，切关调用 `ISceneService.LoadSceneAsync(..., LoadSceneMode.Single/Additive)`，框架自动调用 `UnloadUnusedAsync()` 清理旧关资源；场景内可挂子 `LifetimeScope` 继承根容器，切场景自动销毁场景级服务。
- **方式 B（单常驻场景 + 关卡 Prefab 分包）**：适用于 2D 消除/合成/轻度 3D（无烘焙光照）。全程常驻 `Boot.unity`，所有关卡以独立 `Assets/Game/Bundles/Levels/Level_XX.prefab` 按关分包，切关毫秒级响应、无场景重建开销。

#### 2. 配置数据流（随包发布 · 无热更）
```text
Sources/ConfigSource/ (Excel / Luban 源表)
   │
   ├─[一键导表]─▶ Assets/Game/Core/Configs/Generated/*.cs        （强类型 C# Schema，进 Game.Core）
   ├─[一键导表]─▶ Assets/Game/Data/Configs/{Tables,Localization}/（导出的 .json / .bytes / .asset）
   └─[自动刷新]─▶ Assets/Game/Data/ConfigManifest.asset           （自动收集上述配置引用，无需手拖）
```
- 彻底禁用 `Assets/Resources/`，避免启动期构建全局 Resources 索引树，直接通过 `HCGF/Validate Mini-Game Assets` 质检。
- 业务层统一通过 `IConfigService.Get<T>()` 读取配置；后续若演进为“CDN 配置热更”或“YooAsset 配置热更”，只需替换 `IConfigService` 数据源，业务代码零改动。

#### 3. 美术资源三层分流（消除包体膨胀与导入卡顿）
| 层级 | 目录 | 是否进 Unity | 是否作为加载入口 | 说明 |
| :--- | :--- | :---: | :---: | :--- |
| **源工程层** | `Sources/ArtSource/` | 否 | 否 | `.psd/.blend/.max` 等 DCC 源文件，不产生 `.meta`，程序可不拉取 |
| **子资产层** | `Assets/Game/Art/` | 是 | 否 | 需 Importer 压缩与稳定 GUID 的 FBX/材质/散图/音效，仅供 Prefab、场景与图集依赖 |
| **加载入口层** | `Assets/Game/Bundles/` | 是 | 是 | YooAsset Collector 扫描的 MainAsset（UI Prefab、业务场景、关卡 Prefab、图集），按首包/分包清晰打 Tag |

#### 4. 业务特性纵切与小游戏 SDK 物理隔离
- **Feature Slice**：每个业务模块集中在 `Assets/Game/Features/<FeatureName>/` 下（含 `Model` / `Service` / `View` / `Presenter` / `State`），禁止同级 Feature 直接互引；跨特性协作统一通过 `IEventBus` 值类型事件或 `Game.Core` 公共契约解耦。
- **微信 / 抖音 SDK 隔离**：主干仓库 `Assets/` **严禁直接提交微信或抖音 SDK**；通过独立分支或 `git worktree`（如 `../<Game>-WeChat`、`../<Game>-Douyin`）单独导入对应 SDK 并导出，由 `PlatformBuildMenu` 自动同步宏并拦截双 SDK 冲突。

---

### 三、程序集（`.asmdef`）依赖规划

```text
Game.Bootstrap
   ├──▶ Game.Gameplay ──┐
   └──▶ Game.Features ──┼──▶ Game.Core ──▶ HCGF.Template.* ──▶ HCGF.* (UPM Framework)
```

| 程序集 | 路径 | 职责边界 |
| :--- | :--- | :--- |
| **`Game.Core`** | `Assets/Game/Core/` | 公共契约、跨特性事件、导表生成的 `Configs/Generated/` |
| **`Game.Gameplay`** | `Assets/Game/Features/Gameplay/` | 核心玩法与战斗循环（不依赖商业化局外 UI，改局外不重编战斗） |
| **`Game.Features`** | `Assets/Game/Features/`（大型系统可拆独立 `Game.Feature.<X>`） | 大厅、结算、养成、商店、活动等局外系统 |
| **`Game.Bootstrap`** | `Assets/Game/Bootstrap/` | 唯一根装配入口（`GameLifetimeScope` + `GameEntry`） |
| **`Game.Editor`** | `Assets/Game/Editor/` | Editor-only：导表、自动更新 `ConfigManifest.asset`、关卡校验、CI 打包 |
| **`Game.Tests`** | `Assets/Game/Tests/` | 业务单元测试与流程回归测试 |

---

### 四、多人协作职责与工程门禁

| 角色 | 主责目录（可配 `CODEOWNERS`） | 协作规则 |
| :--- | :--- | :--- |
| **主程 / 架构** | `Packages/com.hcgf.framework/`、`Assets/Template/`、`Assets/Game/Bootstrap/`、`Assets/Game/Core/`、`Assets/Game/Scenes/Boot.unity` | 守卫架构边界、启动场景与防呆检查 |
| **核心玩法程序** | `Assets/Game/Features/Gameplay/` | 高频实体走 `IGameObjectPool`，不滥用 DI 与 CommandBus |
| **系统 / UI 程序** | `Assets/Game/Features/<Meta>/` | View 严格 Passive View；DI 有参构造函数必标 `[Inject]` / `[Preserve]` |
| **美术** | `Sources/ArtSource/`、`Assets/Game/Art/`、`Assets/Game/Bundles/` | 源文件留 `Sources/ArtSource/`，交付进 `Art/` 与 `Bundles/`，提交前跑资产质检 |
| **策划** | `Sources/ConfigSource/`、`Assets/Game/Data/`、`Assets/Game/Bundles/{Scenes,Levels}/` | 在 `Sources/ConfigSource/` 配表并一键导出至 `Data/`；关卡按独立场景或 Prefab 分文件制作 |

**工程与 CI 强制门禁**：
1. Unity 开启 `Force Text` + `Visible Meta Files`，对二进制大文件启用 Git LFS；
2. 合并主干前自动运行 EditMode / PlayMode 测试套件；
3. 打包前自动触发 `HcgfBuildPreprocessor` 与 `HCGF/Validate Mini-Game Assets`（校验 IL2CPP DI 构造函数、Release 默认存档盐值、贴图/音频/Resources 规范）。
