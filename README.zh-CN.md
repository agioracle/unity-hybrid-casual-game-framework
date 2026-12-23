# HCGF · Unity 混合休闲游戏框架

[English](README.md)

HCGF 是面向 **Android**、**iOS**、**微信小游戏**和**抖音小游戏**的模块化 Unity **2022.3.62f3** 混合休闲游戏框架。
你可以从纯离线玩法起步，按需逐步开启配置表、多语言、经济系统、运营活动、广告、内购、账号与云存档。

## 先选对要打开的工程

本仓库根目录是一个**未初始化的框架宿主工程**，同时在 `Samples/` 目录下提供独立可运行的**示例游戏**。
初始化之前，`Assets/Game/` 中只有带相机的空场景 `Assets/Game/Scenes/Boot.unity`（直接运行不会显示游戏界面）。

| 目标 | 在 Unity 中打开 | 第一步操作 |
|---|---|---|
| **体验示例游戏** | `Samples/README.zh-CN.md` | 打开 `Assets/Game/Scenes/Boot.unity` 并点击 Play，保留父级仓库目录。 |
| **新建一款游戏** | 本仓库的**独立副本** | 执行一次 `HCGF → Create Game`（原地初始化当前副本），等待编译后重新打开 `Boot.unity` 并运行。 |
| **开发或测试 HCGF** | 未初始化的仓库根目录 | 保持根目录不含 `game-profile.json` 与平台 SDK，使用下方的隔离验证脚本。 |
| **打开平台副本** | 例如 `TargetPlatforms/Orbit_WeChat` | 在主工程中通过 **HCGF → Sync to Target Platforms** 同步，再点击 **Open**。目录名由 **Game Name** 和平台名组成。`IsolatedProjects/` 仅用于测试验证。 |

## 环境要求

- **Unity：** `2022.3.62f3`（由 Unity 按 `Packages/packages-lock.json` 自动还原依赖包）。
- **Git LFS：** 克隆仓库前需启用。
- **Python 3.9+：** 用于初始化游戏、增装模块、同步平台副本和导表。
- **可选（仅 Excel/Luban 工作流）：** `openpyxl==3.1.5` 与 .NET 10 运行时；默认 JSON 工作流无需安装。

## 文档导航

### 入门与工程结构

| 文档 | 内容说明 |
|---|---|
| [快速开始](Docs/QUICKSTART.zh-CN.md) | 运行示例、初始化新游戏（向导或 CLI）、修改并导出配置、同步平台副本以及预览广告转混变升级。 |
| [工程结构](Docs/PROJECT_STRUCTURE.zh-CN.md) | 识别五类工作区、目录布局、单向程序集依赖以及各类代码与资源的归属位置。 |
| [模块与升级](Docs/MODULES.zh-CN.md) | 完整模块目录、自动依赖解析、`game-profile.json` 说明、通过 `HCGF → Manage Modules` 增量加装与升级流程。 |

### 功能开发

| 文档 | 内容说明 |
|---|---|
| [架构设计](Docs/ARCHITECTURE.zh-CN.md) | 组合根、启动管线顺序、MVP 界面生命周期、原子存档、商业化恢复、停机与线程约束。 |
| HCGF 1.0 设计提案 | [目标架构](Docs/ARCHITECTURE_TARGET.zh-CN.md) · [实施方案](Docs/ARCHITECTURE_ROADMAP.zh-CN.md) · [设计规范](Docs/ARCHITECTURE_RULES.zh-CN.md) · [验收矩阵](Docs/ARCHITECTURE_ACCEPTANCE.zh-CN.md) |
| [功能实战手册](Docs/FEATURE_COOKBOOK.zh-CN.md) | 实现计分界面和一次性领取按钮，排查漏注册，验证重启与存档恢复。 |
| [配置表管线](Docs/CONFIG_PIPELINE.zh-CN.md) | JSON 与 Excel/Luban 配表及多语言编写、导出、绑定校验与 Remote Config 用法。 |
| [资源与 YooAsset 指南](Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md) | 资源后端、`AssetLease<T>` 租约、对象池、场景加载、迁移 YooAsset 2.3.x 与小游戏资源预算。 |
| [速查手册](Docs/CHEATSHEET.zh-CN.md) | 一页速查：Unity 菜单、常用 CLI、DI 注册模板与核心服务调用。 |

### 平台交付、测试与排错

| 文档 | 内容说明 |
|---|---|
| [平台 SDK 与发布](Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md) | 目标平台副本同步、各平台 SDK 配置、`FrameworkSettings` 平台覆盖、小游戏构建参数与发布门禁。 |
| [测试与质量保障](Docs/TESTING.zh-CN.md) | 按改动类型选择验证命令、隔离 Unity 回归脚本、CI 工作流、契约诊断与验收场景 `S01`–`S70`。 |
| [故障排查](Docs/TROUBLESHOOTING.zh-CN.md) | 按现象速查原因与修复步骤，以及中断初始化、加装模块、平台同步后的恢复命令。 |
| [AGENTS.md](AGENTS.md) | 面向 AI Agent 与框架贡献者的工程规范与任务路由（英文）。 |

## 快速验证（未初始化根目录）

在未初始化的仓库根目录执行。`verify_sample.py` 会调用 macOS Unity 2022.3.62f3 在临时副本中运行，并将证据保存在 `IsolatedProjects/VerificationLogs/`。

```sh
python3 Tools/verification/verify_dependencies.py
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

示例工程使用本地资源与开发期模拟服务。正式发布前必须配置独立平台凭证、生产级服务实现、存档/CDN 配置并完成真机验证（详见[平台 SDK 与发布](Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)）。
许可证见 [LICENSE](LICENSE)。
