# 项目结构

[English](PROJECT_STRUCTURE.md)

快速识别当前所处的 HCGF 工作区类型，明确各类代码、资源与工具的归属位置，以及程序集之间的单向依赖边界。在新建文件或执行脚本前先核对本页。

## 1. 识别工作区类型

修改文件前，先根据根目录的标记文件判断工程类型。下文的 `Assets/` 路径均相对于该 Unity 工程，工具脚本在包含 `Tools/` 的根目录执行。

| 工作区 | 识别文件 | 适合写入的内容 |
|---|---|---|
| 框架根工程 | 有 `Tools/creation/host-seed.json` 与 `Assets/Editor/Creation/`，无 `game-profile.json` | 框架运行时/编辑器代码、启动模板（`Tools/creation/templates/Game`）、工具与回归测试。 |
| 示例工程 | `Samples/Packages/manifest.json` 引用上级两个本地包 | 完整演示、示例预制体、示例规则、测试数据与断言。 |
| 游戏主工程 | 有 `game-profile.json`（`platform: "Shared"`）和 `game-platforms.json`，无 `.hcgf-profile.json` | 跨平台游戏源码、配置、原始数据（`Sources/`）和游戏自建工具。 |
| 平台副本 | `TargetPlatforms/{GameName}_{PlatformName}/.hcgf-profile.json`（优先级高于 `game-profile.json`） | 仅限该平台专属的 SDK 文件与本地构建产物。 |
| SDK 验证工程 | `IsolatedProjects/WeChatMiniGame` 或 `IsolatedProjects/DouyinMiniGame` | 用于框架 QA 的已部署小游戏 SDK、平台测试与导出器。 |

在**框架根工程**中，`Assets/Game` 只保留仅带相机的 `Scenes/Boot.unity` 及其 `.meta` 文件。建项初始化会保留宿主场景的 GUID 并替换场景内容，按模块选择渲染安装器与 PlayMode 测试，并在 `json` 或 `excel` 模式下运行导表器。`--config none` 时，2.3 生成器会保留 `Game.Core` 供共享契约使用，仅省略 `Core/Configs/`、`Data/` 和配置启动步骤。

## 2. 目录布局

初始化后的**游戏主工程**采用如下顶层结构：

```text
Assets/
  AssetBundleCollectorSetting.asset  共享的 YooAsset 收集器配置（保留配套 .meta）
  Editor/                      HCGF.Project.Editor（平台同步、Manage Modules、导表校验、发布守卫）
  Game/
    Art/                       已导入的美术资源（字体、贴图、音频）
    Bootstrap/                 Game.Bootstrap（DI 容器、入口、资源加载器、启动步骤）
    Core/                      Game.Core（共享契约、事件、Core/Configs/Generated/）
    Data/                      导出的运行时 JSON 表与 ConfigManifest.asset
    Editor/                    可选的游戏专用 Editor 程序集
    Features/<Name>/           Game.Features（按功能垂直组织：Scripts/、Prefabs/）
    Scenes/Boot.unity          唯一启用的构建场景
    Shared/                    被两个及以上功能复用的组件与辅助类
    Tests/                     EditMode（Tests/Editor/）与 PlayMode（Tests/PlayMode/）
  Settings/                    FrameworkSettings_App.asset、FrameworkSettings_MiniGame.asset、Platforms/
  Template/Modules/            仅保留已选的 HCGF.Template.* 套件
Packages/
  com.hcgf.framework/          框架核心包（Runtime/、Editor/、Tests/）
Sources/                       Assets 之外的制作源文件（ConfigSource/、ArtSource/）
Tools/                         CLI 脚本与 creation/offline/ 套件缓存
.hcgf/                         本地备份、同步报告与事务日志（不纳入版本控制）
IsolatedProjects/             隔离测试、SDK 验证工程与验证日志
TargetPlatforms/              同步生成的平台副本（不纳入版本控制）
```

## 3. 单向依赖图

```text
Assets/Game/Bootstrap        Game.Bootstrap
    ↓
Assets/Game/Features         Game.Features（可选 Game.Gameplay）
    ↓
Assets/Game/Core             Game.Core
    ↓
Assets/Template/Modules      已选的 HCGF.Template.* 套件
    ↓
Packages/com.hcgf.framework  HCGF.* 运行时程序集
```

依赖只能严格向下流动。直接引用当前层所需的契约，省略不需要的中间层。

- **框架包（`Packages/com.hcgf.framework/`）** — 通用运行时模块位于 `Runtime/<Module>`，公共编辑器校验位于 `Editor/`，框架测试位于 `Tests/`。严禁引用 `Assets/Game` 或 `Assets/Template`，也不要将具体货币、界面或关卡规则放进包内。
- **套件（`Assets/Template/Modules/`）** — 可选套件（`Economy`、`LiveOps`、`Monetization`、`UI`、`Debug`）彼此独立。奖励数值、定价、广告位映射与功能编排归属 `Assets/Game`。保持 `Assets/Template/Modules/Monetization/Entitlements/` 下的独立 `HCGF.Template.Entitlements` 程序集边界。
- **游戏层（`Assets/Game/`）** — `Bootstrap/` 负责 DI 装配（`GameLifetimeScope`）、`IGameEntry`、导航与启动步骤；`Core/` 存放共享接口、`IEventBus` 值类型事件与配置类型；`Features/` 存放具体玩法与界面模块。

## 4. 功能放置与源文件分离

1. 按功能在 `Assets/Game/Features/<Name>/Scripts/` 和 `Prefabs/` 下垂直组织代码与预制体。较大型功能可细分为 `Scripts/Core`、`Scripts/UI`、`Scripts/Entities`、`Scenes/` 或 `Levels/`。
2. 即使多个功能共用 `Game.Features` 程序集，也应避免同级功能直接互相引用；通过精简的 `Game.Core` 契约或 `IEventBus` 结构体事件通信。
3. 仅当出现第二个使用方时，再将复用组件提取到 `Assets/Game/Shared/`。
4. 在 Build Settings 中只启用 `Assets/Game/Scenes/Boot.unity`（仅保留相机与 `GameLifetimeScope`），玩法场景统一通过 `ISceneService` 加载。
5. 导入后的美术资源放入 `Assets/Game/Art/`，导出的运行时表放入 `Assets/Game/Data/`；美术原稿放在 `Sources/ArtSource/`，配置表与翻译源文件放在 `Sources/ConfigSource/`，均位于 `Assets/` 之外。
6. 测试放在 `Assets/Game/Tests/Editor/`（EditMode）和 `Assets/Game/Tests/PlayMode/`（PlayMode）。完整的多功能目录结构可参考 [Samples/Assets/Game/README.zh-CN.md](../Samples/Assets/Game/README.zh-CN.md)。

## 5. 工具边界

`Assets/Editor/` 编译为 `HCGF.Project.Editor`，不依赖任何 `Game.*` 程序集：

- `Assets/Editor/Creation/` 仅存在于框架根工程（初始化后自动移除）。
- `Assets/Editor/ManageModulesWindow.cs` 与 `Assets/Editor/Platforms/PlatformSyncWindow.cs` 属于游戏主工程（在平台副本中禁用）。
- `Assets/Editor/Config/ConfigManifestRefreshTool.cs` 在 `configSource` 为 `json` 或 `excel` 时包含。
- `Assets/Editor/Validation/DevelopmentAdapterGuard.cs` 在启用任意模拟模块时生成。
- `Assets/Editor/StarkBuilderSetting.asset`（及其 `.meta`）只存放在抖音平台副本中。

`Tools/` 目录分工如下：

| 路径 | 职责 | 是否同步到平台副本 |
|---|---|---|
| [create_game.py](../Tools/create_game.py)、[manage_modules.py](../Tools/manage_modules.py)、[sync_profiles.py](../Tools/sync_profiles.py)、[upgrade_game.py](../Tools/upgrade_game.py) | 面向游戏的公开 CLI 入口 | 否 |
| `Tools/creation/` | 模块目录、`host-seed.json`、启动模板与 `offline/` 套件缓存 | 否 |
| `Tools/common/` | 原子文件事务与 SDK 预检 | 否 |
| `Tools/verification/` | 框架验证运行器、冻结契约与平台导出器 | 否 |
| `Tools/tests/` | Python 单元测试、探针与组合夹具 | 否 |
| [Tools/reference_backend/](../Tools/reference_backend/README.zh-CN.md) | 本地 HTTP 模拟后端 | 否 |
| `Tools/` 下的游戏自建脚本 | 游戏项目自行添加的自动化脚本 | 是 |

## 规则

- 严禁在 `Assets/` 下创建任何 `Resources/` 目录；所有资源均通过 `IAssetService` 加载（详见 [ASSET_AND_YOOASSET_GUIDE.zh-CN.md](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)）。
- 严禁手改 `Assets/Game/Core/Configs/Generated/`、`Assets/Game/Data/Configs/` 或 `ConfigManifest.asset` 中的生成文件，必须通过导表脚本生成。
- 移动 Unity 资源时务必连同 `.meta` 文件一起移动，并保持 `Tools/creation/templates/Game` 中脚本、字体与场景的 GUID 稳定。
- 切勿通过重写 `Tools/creation/host-seed.json` 强行让自定义文件通过初始化；仅评审预期的模板改动，并用 `python3 -m unittest Tools.tests.test_host_skeleton -v` 验证。
- 不要将 `.hcgf/`、`TargetPlatforms/`、`IsolatedProjects/`、缓存、导出包、密钥或测试数据库纳入版本控制。
- 验证流程与 CI 检查详见 [TESTING.zh-CN.md](TESTING.zh-CN.md)。
