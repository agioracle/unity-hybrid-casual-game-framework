# 快速上手

[English](QUICKSTART.md)

从干净的 HCGF 检出目录出发，完成建项初始化、验证首次配表修改、运行生成的 PlayMode 测试，并同步出一个目标平台工程。面向初次接触 HCGF 的 Unity 开发者以及执行建项任务的编程代理。

如果只想直接体验完整的参考示例，请用 Unity **2022.3.62f3** 直接打开 [Samples](../Samples/README.zh-CN.md)，不要初始化框架根目录。

## 核心术语

- **框架根工程（Framework root）**：尚未初始化的框架检出目录，包含 `Tools/creation/host-seed.json` 与建项向导，不含 `game-profile.json`。`Assets/Game` 中仅包含仅带相机的 `Scenes/Boot.unity` 及其 `.meta` 文件。
- **游戏主工程（Main game）**：已完成初始化的副本，根目录包含 `game-profile.json`（`platform: "Shared"`）和 `game-platforms.json`。所有共享代码、资源与配置表都在这里编辑。
- **平台副本（Target copy）**：位于 `TargetPlatforms/{GameName}_{PlatformName}`，以 `.hcgf-profile.json` 标记。共享文件从主工程同步，平台专属 SDK 和构建产物保留在副本中。
- **套件（Kit）**：位于 `Assets/Template/Modules/<Kit>` 下的可选功能模块。

## 1. 准备独立工作副本

1. 启用 Git LFS，将框架复制或克隆到独立目录。保留隐藏文件、`LICENSE`、Unity `.meta` 文件、`Packages/`、`Sources/` 和 `Tools/`；排除 `Library/`、`Temp/`、日志、已有的 `TargetPlatforms/` 和 `IsolatedProjects/`。
2. 安装 Unity **2022.3.62f3** 及目标平台对应的 Build Support 模块。
3. 安装 Python 3.9 或更高版本（建项、导表与同步脚本均依赖它）。如果 Unity 找不到 Python，请在启动 Unity 前将环境变量 `HCGF_PYTHON` 指向解释器路径。仅使用 Excel/Luban 时才需安装 `openpyxl==3.1.5` 和 `.NET 10`（可用 `HCGF_DOTNET` 指定路径），详见 [CONFIG_PIPELINE.zh-CN.md](CONFIG_PIPELINE.zh-CN.md)。
4. 初始化前先提交一个干净的基准版本，便于核对生成内容。

## 2. 初始化游戏（仅执行一次）

初始化会就地改写当前副本：替换启动模板文件、从 `Assets/Template/Modules/` 移除未选套件，并将已校验的套件源码缓存到 `Tools/creation/offline/`。以下两种方式任选**其一**。

### 方式 A：Unity Editor 向导

用 Unity 打开该副本，等待编译完成，然后打开 **HCGF → Create Game**。

1. **1 / 3    Project** — 填写 **Game Name**（1–80 个字符，如 `Orbit`）和 **Game ID**（永久小写存档 ID，如 `com.studio.orbit`）。**Target Platforms** 可暂不勾选，或直接勾选要立即生成的平台副本。点击 **Next**。
2. **2 / 3    Features** — 保持 **Configuration** 为 `JSON`、**Local services** 为 `Tables And Localization`。展开 **Included framework** 可查看内置模块。按需勾选可选模块（详见 [MODULES.zh-CN.md](MODULES.zh-CN.md)）；**Automatic dependencies** 会列出自动补齐的依赖及原因。点击 **Preview**。
3. **3 / 3    Review** — 核对输出路径、**Local services**、**Platform copies**、**Your selection**、**Automatic dependencies**、**Shared template folders** 以及模拟适配器警告。点击 **Initialize project**，等待 Unity 重新编译。

### 方式 B：命令行

先关闭 Unity（检测到 `Temp/UnityLockfile` 时 CLI 会拒绝运行）。在游戏副本根目录执行：

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

需要可选模块时可附加 `--module <id>`（如 `--module ads`）；需要同时生成平台副本时可附加 `--platform <target>`（`Android`、`iOS`、`WeChat`、`Douyin`）。

### 初始化生成的内容

- `game-profile.json`（`platform: "Shared"`）和 `game-platforms.json`。
- 启动代码、`SelectionInstaller.cs`、`StarterPlayTests.cs`，以及导出的运行时配置数据（`json` 或 `excel` 模式）。
- 写入 `Assets/Settings/FrameworkSettings_App.asset` 和 `Assets/Settings/FrameworkSettings_MiniGame.asset` 的 `gameId` 及新生成的 64 位十六进制 `integritySalt`。
- `.hcgf/` 下的宿主文件备份，以及 `Tools/creation/offline/` 下的离线套件缓存。

## 3. 验证首次修改并运行测试

1. 打开 `Assets/Game/Scenes/Boot.unity` 并点击 **Play**。在启用 JSON 与 Localization 的默认配置下，启动界面会显示产品名和 `Framework ready`。停止运行。
2. 编辑 `Sources/ConfigSource/JSON/Localization/loc_en.json` 和 `Sources/ConfigSource/JSON/Localization/loc_zh.json`，将两文件中 `startup.ready` 的 `value` 改为可辨识的文本（保持 `Sources/ConfigSource/JSON/settings.json` 指向 `startup.ready`）。
3. 执行 **HCGF → Config → Export Configs**，再执行 **HCGF → Config → Validate Configs**；或在游戏主工程根目录运行：

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

4. 重新打开 `Assets/Game/Scenes/Boot.unity` 并点击 **Play**，确认界面已显示修改后的文本。
5. 打开 **Window → General → Test Runner**，切换到 **PlayMode** 标签页，运行 `StarterPlayTests.BootInteractAndReload`。该测试会连续启动两次 `Boot`，验证 `StartupView` 显示 `Application.productName`、各已选服务可正常解析，以及退出清理无残留。

> 说明：上述文案修改示例依赖 JSON（或 Excel）且启用 Localization。`Tables Only` 和 `None` 模式会直接显示 `Framework ready`。若要为 `Tables Only` 游戏补装 Localization，请使用 **HCGF → Manage Modules**。

## 4. 添加目标平台副本

先关闭所有平台副本的 Unity 编辑器。**Sync All** 和命令行的 `--add` 都会同步全部已选平台。首次建项时若未选择平台，首次添加平台时才会创建 `TargetPlatforms/`。

### Unity Editor

在游戏主工程中打开 **HCGF → Sync to Target Platforms**，勾选目标平台（如 `Android`），点击 **Sync All**。同步成功后可点击对应行的 **Open**（或 **Reveal**）。

### 命令行

在游戏主工程根目录运行：

```sh
python3 Tools/sync_profiles.py --add Android
python3 Tools/sync_profiles.py
```

检查 `TargetPlatforms/Orbit_Android` 和 `.hcgf/last-sync.json`。在无修改情况下再次同步，结果应为 `0 updated · 0 removed`。打开平台副本时会自动应用对应的 Unity 构建目标和平台设置。

## 5. 下一步

- 端到端实现一个完整功能（Model、View、Presenter 与测试）：[FEATURE_COOKBOOK.zh-CN.md](FEATURE_COOKBOOK.zh-CN.md)。
- 浏览全部模块、通过 **HCGF → Manage Modules** 后续增装模块，或将纯广告游戏升级为混合变现：[MODULES.zh-CN.md](MODULES.zh-CN.md)。
- 了解工作区划分、程序集边界与文件放置规范：[PROJECT_STRUCTURE.zh-CN.md](PROJECT_STRUCTURE.zh-CN.md)。
- 配置微信、抖音、Android 或 iOS SDK 及发布门禁：[PLATFORM_SDK_AND_RELEASE.zh-CN.md](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
- 恢复中断的建项或同步任务：[TROUBLESHOOTING.zh-CN.md](TROUBLESHOOTING.zh-CN.md)。

## 规则

- 务必在独立副本中执行初始化，切勿初始化用于运行 `Samples/` 或维护框架的检出目录，因为初始化会从 `Assets/Template/Modules/` 删除未选套件。
- 切勿对已初始化的游戏重复运行 `create_game.py`；后续增装模块请使用 **HCGF → Manage Modules** 或 `Tools/manage_modules.py`。
- 跨版本发布时必须保持 `gameId` 和 `integritySalt` 不变，修改它们会导致现有玩家存档失效。
- 将 `Tools/creation/offline/` 一并提交到主工程仓库，以便 **Manage Modules** 离线增装其他套件。
- 切勿在 `TargetPlatforms/{GameName}_{PlatformName}` 中修改共享游戏代码；所有共享改动都在主工程完成后重新同步。
