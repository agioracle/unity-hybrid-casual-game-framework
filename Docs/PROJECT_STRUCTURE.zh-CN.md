# 确定修改位置

[English](PROJECT_STRUCTURE.md)

修改文件前，先根据下表中的标记文件判断工程类型。下文的 `Assets/` 路径相对于该 Unity 工程。请在包含 `Tools/` 的根目录执行工具命令。

| 工作区 | 识别依据 | 适合写入的内容 |
|---|---|---|
| 框架根工程 | 有 `Tools/creation/host-seed.json` 与创建向导，无项目清单 | 框架机制、中性启动输入、工具与回归测试。 |
| 示例工程 | `Samples/Packages/manifest.json` 引用上级两个本地包 | 完整演示、预制体、示例规则、测试数据和断言。 |
| 游戏主工程 | 有 `game-profile.json`、`game-platforms.json`，无平台标记 | 跨平台游戏源码、设置、配置源和游戏工具。 |
| 游戏平台副本 | `IsolatedProjects/Profiles/<target>/.hcgf-profile.json` | 仅平台专属 SDK 输入与本地构建产物。 |
| SDK 验证工程 | `IsolatedProjects/WeChatMiniGame` 或 `DouyinMiniGame` | 框架验证所需的 SDK、平台测试与导出器。 |

宿主的 `Assets/Game` 只保留相机版 Boot 和元数据。修改[游戏模板](../Tools/creation/templates/Game)时，保留脚本、字体、文件夹和配置绑定的 GUID。创建器用模板替换场景内容，保留宿主场景的 GUID，按模块渲染安装代码、程序集引用与启动测试。JSON 和 Excel 模式通过导出器生成 Core 和 Data。2.3 的 `none` 保留 Game.Core，仅省略 Core/Configs、Data 和配置启动步骤。以下依赖图适用于建项后的游戏。

## 沿单向依赖组织代码

```text
Assets/Game/Bootstrap       Game.Bootstrap
    ↓
Assets/Game/Features        Game.Features, optional Game.Gameplay
    ↓
Assets/Game/Core            Game.Core
    ↓
Assets/Template/Modules     selected HCGF.Template.* kits
    ↓
Packages/com.hcgf.framework HCGF.* runtime assemblies
```

图示表示允许的依赖方向。直接引用所用契约，省略不需要的层。无论是否使用配表，共享接口都放在 `Game.Core` 中。即使功能共用一个 asmdef，也避免同级功能直接相互引用。

- **框架**。运行代码放在 `Packages/com.hcgf.framework/Runtime/<Module>`，公共校验放在包内 `Editor/`，框架测试放在包内 `Tests/`。具体货币、界面、关卡规则和对 Assets 的引用留在包外。
- **套件**。Economy、Monetization、LiveOps、UI、Debug 只提供通用机制。奖励数量、功能联动和定价放在 Game。保留程序集边界，包括独立的 Entitlements 程序集。
- **游戏**。`Bootstrap/` 存放依赖装配、启动入口、导航装配和配表启动步骤。`Core/` 存放接口、共享事件与配置类型。勿改 `Core/Configs/Generated/` 中的生成文件。

## 放置具体功能

按需创建 `Assets/Game/Features/<Name>/Scripts/` 和 `Prefabs/`。大型功能可增加 `Scripts/Core`、`Scripts/UI`、`Scripts/Entities`、`Scenes` 或 `Levels`。出现第二个使用方后，再将复用组件提取到 `Assets/Game/Shared/`。游戏专用编辑工具放在 `Assets/Game/Editor/` 的 Editor 专用程序集。

在 Build Settings 中只启用 `Assets/Game/Scenes/Boot.unity`。建项后在 Boot 中保留相机和 `GameLifetimeScope`。通过已注册的 `ISceneService` 加载玩法场景。

将导入的美术资源放在 `Art/`，运行时配置表放在 `Data/`。美术原稿和配置源文件放在 Assets 外，分别存入 `Sources/ArtSource/` 和 `Sources/ConfigSource/`。禁止新增 `Resources` 目录。移动 Unity 资源时，一并移动对应的 `.meta` 文件。

测试放在 `Tests/Editor/` 或 EditMode 测试程序集，以及 `Tests/PlayMode/`。可选结构参考[示例工程](../Samples/Assets/Game)。Startup 和 PlayMode 测试随游戏生成。

## 维护工具边界

`Assets/Editor/` 编译为 `HCGF.Project.Editor`，不依赖游戏程序集。创建向导用于初始化前，平台同步用于游戏主工程，配置菜单取决于建项模式。`StarkBuilderSetting.asset` 及其元数据只放在抖音副本。

- [create_game.py](../Tools/create_game.py)、[sync_profiles.py](../Tools/sync_profiles.py) 和 [upgrade_game.py](../Tools/upgrade_game.py) 是游戏操作入口。`creation/` 管理模块目录、宿主摘要与代码片段。`common/` 管理文件事务与 SDK 检查。
- `verification/` 存放验证入口、固定契约、共享报告逻辑和平台导出器。`tests/` 存放工具测试、探针与裁剪组合夹具。`reference_backend/` 提供本机模拟。同步排除框架自带工具，保留游戏自建工具。
- 维护受管启动输入时，核查[宿主摘要](../Tools/creation/host-seed.json)和[初始化事务](../Tools/create_game.py)。逐项评审预期摘要变化，再执行干净建项验证。不要靠重写摘要绕过自定义文件保护。

缓存、备份、构建产物、凭证和测试数据库均不纳入源码。可重复检查见[验证指南](TROUBLESHOOTING_AND_QA.zh-CN.md)。
