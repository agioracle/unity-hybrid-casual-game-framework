# HCGF 游戏项目目录结构规范

[English](PROJECT_STRUCTURE.md) | 简体中文

根工程只提供中性启动与建项工具。下文的完整目录和业务示例对应 `Samples/Classic`。新工程按选项创建有内容的目录，默认配置为 settings 表和启动文案。见[快速上手](QUICKSTART.zh-CN.md)。

本规范基于 **HCGF 框架（UPM 包）+ Template 业务套件** 的三层架构，针对**无专职 TA 的混合变现休闲游戏小团队**优化，定义了面向 **原生移动端 App（iOS/Android）**、**微信小游戏** 与 **抖音小游戏** 的高内聚、可插拔、低心智负担目录结构。

---

### 一、完整目录树

```text
<GameProjectRoot>/
├── Sources/                              # [Unity 工程外] 源资产（不生成 .meta，不拖慢切平台）
│   ├── ConfigSource/                     # 策划源表（全游戏统一 JSON 或 Excel）与导表脚本
│   │   ├── JSON/                         # schema.json, *.json, Localization/ (JSON mode)
│   │   └── Luban/                        # Tools/, luban.conf, Excels/ (Excel mode)
│   └── ArtSource/                        # 美术 DCC 源工程（PSD / Blend / Max / AEP / 原始未压缩音频）
│
├── Packages/
│   ├── manifest.json                     # UPM 依赖声明（锁定 YooAsset / VContainer / UniTask / R3.Unity / HCGF）
│   └── com.hcgf.framework/               # [L1 框架层] 纯领域无关基础框架（UPM 包，禁止写入业务代码）
│
├── Assets/
│   ├── Editor/                           # 工程管理工具（仅编辑器），不依赖游戏程序集
│   ├── Game/                             # [L3 业务层] 本项目独有代码与资产（团队日常 90% 的工作区）
│   │   ├── Bootstrap/                    # 顶层装配根：GameLifetimeScope、GameEntry、GameFlowNavigator
│   │   ├── Core/                         # 业务公共契约（跨特性共享的接口、事件、常量）
│   │   │   └── Configs/
│   │   │       └── Generated/            # 导表工具全量覆盖生成的 C# 配置 Schema（禁止手改）
│   │   ├── Scenes/
│   │   │   └── Boot.unity                # [Build Settings 唯一勾选] 极简启动入口场景（仅 Main Camera + GameLifetimeScope）
│   │   ├── Data/                         # [配置数据区 · 随包发布] 替代 Resources/，零异步 IO 开销
│   │   │   ├── ConfigManifest.asset      # 统一配置清单 SO（由编辑器工具自动刷新引用，挂载在 GameLifetimeScope）
│   │   │   └── Configs/
│   │   │       ├── Tables/               # 导出的数值表数据（*.json / *.bytes / *.asset）
│   │   │       └── Localization/         # 导出的多语言文本表（loc_en.json / loc_zh.json）
│   │   ├── Art/                          # [美术交付区 · 仅放子资产，不直接作为加载入口]
│   │   │   ├── Models/                   # FBX / Mesh / AnimationClip
│   │   │   ├── Materials/                # Material / Shader
│   │   │   ├── Textures/                 # 供 SpriteAtlas 合图的散图与模型贴图
│   │   │   └── Audio/                    # 经 AudioImporter 压缩（ADPCM/Vorbis）的音效与 BGM
│   │   ├── Shared/                       # [公共入口区 · 与 Features 同级 · Tag: boot/common]
│   │   │   ├── Scripts/                  # 跨特性复用的通用 UI 组件（如通用确认框、公共控件）
│   │   │   └── Prefabs/                  # 通用弹窗、Toast、飞币 Prefab、公共字体与基础图集
│   │   ├── Features/                     # [按业务特性纵切 · 代码与专属 Prefab 内聚 · 同级禁止互引]
│   │   │   ├── Home/                     # 大厅（Tag: boot，首屏必需）
│   │   │   │   ├── Scripts/              # HomeState / HomeView / HomePresenter
│   │   │   │   └── Prefabs/              # HomeView.prefab
│   │   │   ├── Gameplay/                 # 核心玩法（独立 Game.Gameplay.asmdef，与局外商业化隔离）
│   │   │   │   ├── Game.Gameplay.asmdef
│   │   │   │   ├── Scripts/              # 大型模块按需分 Core/ · Entities/ · UI/
│   │   │   │   ├── Prefabs/              # Tag: feature_gameplay（HUD、池化实体、专属特效 Prefab）
│   │   │   │   ├── Levels/               # [方式 B：按 Prefab 分包] Level_01.prefab..N（Tag: level_XX）
│   │   │   │   └── Scenes/               # [方式 A：3D/烘焙光照按场景分包 · 严禁进 Build Settings]
│   │   │   ├── Result/                   # 结算（Tag: feature_result：Scripts/ + Prefabs/）
│   │   │   ├── HeroUpgrade/              # 局外养成（纯逻辑模块仅含 Scripts/）
│   │   │   └── Shop/                     # 商店与礼包（Tag: feature_shop：Scripts/ + Prefabs/，整目录可插拔）
│   │   ├── Editor/                       # 按需添加的游戏专属工具，如关卡编辑器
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
| **业务/关卡场景（可多个）** | `Assets/Game/Features/Gameplay/Scenes/` | **否（严禁勾选）** | 由 YooAsset 按场景打分包（避免被强行打进首包），运行时通过框架 `ISceneService`（`YooSceneService`）动态加载与释放 |

按游戏形态二选一（或混合使用）：
- **方式 A（多 `.unity` 场景分包）**：适用于 3D 混合休闲或包含 Lightmap 烘焙光照、NavMesh、独立环境光的关卡。每个关卡放在 `Assets/Game/Features/Gameplay/Scenes/Level_XX/` 并打 `level_XX` Tag，切关调用 `ISceneService.LoadSceneAsync(...)`，框架自动调用 `UnloadUnusedAsync()` 清理旧关资源。
- **方式 B（单常驻场景 + 关卡 Prefab 分包）**：适用于 2D 消除/合成/轻度 3D（无烘焙光照）。全程常驻 `Boot.unity`，所有关卡以独立 `Assets/Game/Features/Gameplay/Levels/Level_XX.prefab` 按关分包，切关毫秒级响应、无场景重建开销。

#### 2. 配置数据流（随包发布 · 无热更）
```text
Sources/ConfigSource/ (全游戏统一 JSON 或 Excel 源表)
   │
   ├─[一键导表]─▶ Assets/Game/Core/Configs/Generated/*.cs        （强类型 C# Schema，进 Game.Core）
   ├─[一键导表]─▶ Assets/Game/Data/Configs/{Tables,Localization}/（导出的 .json / .bytes / .asset）
   └─[自动刷新]─▶ Assets/Game/Data/ConfigManifest.asset           （由 Sources/ConfigSource/export_configs.py 生成绑定）
```
- 彻底禁用 `Assets/Resources/`，避免启动期构建全局 Resources 索引树，直接通过 `HCGF/Validate Mini-Game Assets` 质检。
- 业务层统一通过 `IConfigService.Get<T>()` 与 `ILocalizationService` 读取；后续演进为 CDN/YooAsset 热更时，业务代码零改动。

#### 3. 美术子资产与 YooAsset 加载入口分流
| 层级 | 目录 | 是否进 Unity | 是否由 YooAsset 直接收集 | 说明 |
| :--- | :--- | :---: | :---: | :--- |
| **源工程层** | `Sources/ArtSource/` | 否 | 否 | `.psd/.blend/.max` 等 DCC 源文件，不产生 `.meta`，程序可不拉取 |
| **子资产层** | `Assets/Game/Art/` | 是 | 否（自动作为依赖打入） | 需 Importer 压缩与稳定 GUID 的 FBX/材质/散图/音效，仅供 Prefab、场景与图集依赖，避免跨特性乱引私有散图 |
| **公共入口层** | `Assets/Game/Shared/Prefabs/` | 是 | **是（`Tag: boot` / `common`）** | 被 ≥2 个 Feature 复用的通用弹窗、Toast、飞币、公共字体与基础图集，严控首包 `< 4 MB` |
| **特性入口层** | `Assets/Game/Features/<Name>/Prefabs/`<br>`Features/Gameplay/{Levels,Scenes}/` | 是 | **是（`Tag: feature_<name>` / `level_XX`）** | 各特性专属 UI Prefab、池化实体与关卡；YooAsset Collector 仅扫描这些目录（自然隔离 `.cs` / `.asmdef` 与 `Art/` 散图） |

**常见游戏资产归位速查表**（按需建目录，无需提前建空壳）：

| 资产类型 | 推荐存放位置 | YooAsset 收集方式 | 说明 |
| :--- | :--- | :--- | :--- |
| **音频（`.wav/.mp3/.ogg`）** | `Assets/Game/Art/Audio/BGM/`<br>`Assets/Game/Art/Audio/SFX/` | `MainAssetCollector`<br>（BGM `PackSeparately`，SFX `PackDirectory`） | 音频多由 `IAudioService` 按地址动态播放，统一放在 `Art/Audio/` 方便压缩管理与一处收口 |
| **动态图标（商品/道具/头像 `Sprite`）** | `Assets/Game/Shared/Icons/`（或 `Shared/Sprites/`） | `MainAssetCollector` + `CollectSprite` | 运行时按配置表 ID（如 `icon_coin`）动态换图，集中放置并合图 |
| **静态散图 & `SpriteAtlas`** | 散图：`Assets/Game/Art/Textures/`<br>图集：`Assets/Game/Art/Textures/Atlases/` | 散图**不收集**；图集设 `StaticAssetCollector` | 散图仅被图集/Prefab 引用；图集独立成共享包防止多模块冗余打包 |
| **字体（`.ttf/.otf`、`TMP_FontAsset`）** | `Assets/Game/Art/Fonts/`（或动态切语言字体放 `Shared/Fonts/`） | `StaticAssetCollector`（静态引用）或 `MainAssetCollector`（按语言热切） | 独立成包，避免中文字体被重复复制进多个 UI 包 |
| **动画（`.anim`、`.controller`、`Timeline`）** | `Assets/Game/Art/Animations/`（或随 FBX 放 `Art/Models/<Role>/`） | **不单独收集**（随 Prefab 依赖自动打入） | 通常仅被角色/UI Prefab 引用，与模型同放更便于美术维护 |
| **Shader / 材质 / `ShaderVariantCollection`** | `Assets/Game/Art/Shaders/`<br>`Assets/Game/Art/Materials/` | `StaticAssetCollector` + `PackDirectory` | 强制打成共享依赖包，避免小游戏端 Shader 重复编译与包体膨胀 |
| **特效 Prefab（VFX / `ParticleSystem`）** | 通用特效：`Assets/Game/Shared/Prefabs/`<br>玩法专属：`Assets/Game/Features/Gameplay/Prefabs/` | `MainAssetCollector` + `CollectPrefab` | 可通过 `IGameObjectPool` 动态池化复用的入口资产 |
| **ScriptableObject（`.asset`）** | 数值表：`Assets/Game/Data/`<br>全局设置：`Assets/Settings/`<br>特性专属参数：`Features/<Name>/Data/` | 随 `ConfigManifest` 或随 Prefab 依赖自动打入 | 按“全局数值 / 引擎配置 / 模块局部参数”清晰分流 |
| **场景、烘焙光照与寻路（`.unity`、`LightingData`、`NavMesh`）** | 启动场景：`Assets/Game/Scenes/Boot.unity`<br>关卡场景：`Assets/Game/Features/Gameplay/Scenes/Level_XX/` | 启动场景进 `Build Settings`；关卡场景用 `MainAssetCollector` + `PackTopDirectory` | 业务/关卡场景严禁勾选进 `Build Settings` |
| **全局引擎资产（`AudioMixer`、`URP Asset`、`VolumeProfile`、`InputAction`）** | `Assets/Settings/`（如 `Settings/Rendering/`、`Settings/Audio/`） | 随引用打入或留置 `Settings/` | 项目级全局配置，与具体业务特性无关 |
| **物理材质 / `RenderTexture`** | `Assets/Game/Art/Materials/`（或 `Assets/Game/Shared/`） | 随引用自动打入 | 属于子资产，跟随引用它的 Prefab/场景打包 |

#### 4. Feature 内部组织与 MVP / 设计模式落地
- **标准模块（≤6 个脚本）**：采用 `Scripts/` + `Prefabs/` 两段式（纯逻辑模块可省略 `Prefabs/`），靠后缀命名（`*Model`、`*Service`、`*View`、`*Presenter`、`*State`）区分职责，不建单文件空壳目录。
- **大型模块（10+ 脚本，如 `Gameplay/`）**：在 `Scripts/` 下按 `Core/`（State、Session、UndoableCommand）、`Entities/`（`IPoolable` 池化实体）、`UI/`（View + Presenter）粗粒度划分。
- **公共上提铁律**：一旦某个 Prefab 或控件脚本被 ≥2 个 Feature 复用，立刻上提至与 `Features/` 同级的 `Assets/Game/Shared/`；同级 Feature 之间严禁互引，跨特性协作统一通过 `Assets/Game/Core/` 契约或 `IEventBus` 值类型事件解耦。
- **微信 / 抖音 SDK 隔离**：主干仓库 `Assets/` **严禁直接提交微信或抖音 SDK**；通过独立隔离目录或 `git worktree` 单独导入对应 SDK 并导出。

---

### 三、程序集（`.asmdef`）依赖规划

```text
Game.Bootstrap
   ├──▶ Game.Gameplay ──┐
   └──▶ Game.Features ──┼──▶ Game.Core (+ Shared) ──▶ HCGF.Template.* ──▶ HCGF.* (UPM Framework)
```

| 程序集 | 路径 | 职责边界 |
| :--- | :--- | :--- |
| **`Game.Core`** | `Assets/Game/Core/` | 公共契约、跨特性事件、导表生成的 `Configs/Generated/` |
| **`Game.Gameplay`** | `Assets/Game/Features/Gameplay/` | 核心玩法与战斗循环（不依赖商业化局外 UI，改局外不重编战斗） |
| **`Game.Features`** | `Assets/Game/Features/`（大型系统可拆独立 `Game.Feature.<X>`） | 大厅、结算、养成、商店、活动等局外系统 |
| **`Game.Bootstrap`** | `Assets/Game/Bootstrap/` | 唯一根装配入口（`GameLifetimeScope` + `GameEntry` + `GameFlowNavigator`） |
| **`HCGF.Project.Editor`** | `Assets/Editor/` | 建项、平台同步、导表和构建检查。仅依赖 UniTask 与 HCGF.Editor |
| **`Game.Editor`** | `Assets/Game/Editor/` | 按需创建的游戏专属编辑器工具，如关卡、Prefab 编辑器 |
| **`Game.Tests`** | `Assets/Game/Tests/Editor/` & `PlayMode/` | 业务 EditMode 单元测试与 PlayMode 端到端回归测试 |

---

### 四、多人协作职责与工程门禁

| 角色 | 主责目录（可配 `CODEOWNERS`） | 协作规则 |
| :--- | :--- | :--- |
| **主程 / 架构** | `Packages/com.hcgf.framework/`、`Assets/Template/`、`Assets/Game/{Bootstrap,Core,Shared}/`、`Assets/Game/Scenes/Boot.unity` | 守卫架构边界、首包预算、启动场景与防呆检查 |
| **核心玩法程序** | `Assets/Game/Features/Gameplay/` | 高频实体放 `Scripts/Entities/` 走 `IGameObjectPool`，不滥用 DI 与 CommandBus |
| **系统 / UI 程序** | `Assets/Game/Features/<Meta>/` | View 严格 Passive View 挂在 `Prefabs/`；DI 有参构造函数必标 `[Inject]` / `[Preserve]` |
| **美术** | `Sources/ArtSource/`、`Assets/Game/Art/`、`Assets/Game/Shared/Prefabs/` | 源文件留 `Sources/ArtSource/`，子资产交付至 `Assets/Game/Art/`，提交前跑资产质检 |
| **策划** | `Sources/ConfigSource/`、`Assets/Game/Data/`、`Assets/Game/Features/Gameplay/{Levels,Scenes}/` | 在 `Sources/ConfigSource/` 配表并导出至 `Data/`；关卡按独立 Prefab 或场景分文件制作 |

**工程与 CI 强制门禁**：
1. Unity 开启 `Force Text` + `Visible Meta Files`，通过 `.gitattributes` 对二进制大文件启用 Git LFS；
2. 合并主干前自动运行 EditMode / PlayMode 测试套件；
3. 打包前自动触发 `HcgfBuildPreprocessor` 与 `HCGF/Validate Mini-Game Assets`（校验 IL2CPP DI 构造函数、Release 默认存档盐值、贴图/音频/Resources 规范）。
