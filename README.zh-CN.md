# HCGF · Unity 混合休闲游戏框架

[English](README.md)

HCGF 使用 Unity **2022.3.62f3**，支持 Android、iOS、微信小游戏和抖音小游戏。先实现离线玩法，再按需添加经济系统、运营活动、广告、内购和云存档。仓库包含一个未初始化的 Unity 工程和一个可独立运行的示例工程。

[2.3 模块拆分方案](Docs/MODULES_23.zh-CN.md)说明模块选择、模块增装和测试方法。

初始化前，`Assets/Game` 只有带相机的 `Scenes/Boot.unity` 和 Unity 元数据。此时点击 Play 不会显示游戏界面。创建完成并等待编译后，重新打开 Boot 场景再运行。

## 先选对要打开的工程

| 目标 | 打开位置 | 第一步 |
|---|---|---|
| 体验游戏 | [Samples](Samples/README.zh-CN.md) | 加载 `Assets/Game/Scenes/Boot.unity`，点击 Play。保留上级仓库目录。 |
| 开发新游戏 | 仓库根目录的全新副本 | 在副本中执行一次 **HCGF → Create Game**。向导直接改写当前工程。 |
| 迭代框架 | 未初始化的仓库 | 使用隔离验证。根工程不生成游戏清单，不安装平台 SDK。 |

使用 Git LFS 检出仓库，等待 Unity 按锁文件还原依赖。创建游戏和导出配置表需要 Python 3.9 或更高版本。默认的 JSON 模式无需安装 Excel 工具。

## 从这里开始

- [首次运行](Docs/QUICKSTART.zh-CN.md)带你建项、修改首屏文字、创建平台副本并预览升级。[模块选择](Docs/INTRODUCTION.zh-CN.md)说明每个选项实际安装的能力。
- Create Game 第二步 **Features** 只需选择可选功能。新工程已包含 Audio、HTTP、Utility AI 和 Rewind。远程配置、账户、云存档、内购和调试工具按需安装。
- 初始化后需要新增功能时，在游戏主工程打开 **HCGF → Manage Modules**，按[增量安装指南](Docs/INTRODUCTION.zh-CN.md)预览并应用变更。
- 跟随[功能开发实战](Docs/FEATURE_COOKBOOK.zh-CN.md)制作计分界面，配合查阅[目录规范](Docs/PROJECT_STRUCTURE.zh-CN.md)、[配置管线](Docs/CONFIG_PIPELINE.zh-CN.md)与[资源管理](Docs/ASSET_AND_YOOASSET_GUIDE.zh-CN.md)。
- [架构设计](Docs/ARCHITECTURE.zh-CN.md)说明启动、状态、存档和交易边界。开发时可对照 [API 速查](Docs/CHEATSHEET.zh-CN.md)。
- [验证和恢复](Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)说明回归证据要求。[平台交付](Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)列出发布前的接入与验收工作。贡献者和 AI Agent 请先读 [AGENTS.md](AGENTS.md)。

## 保持框架未初始化并验证示例

在未初始化的仓库根目录执行。最后一条命令使用 macOS Unity Hub 安装的编辑器和临时副本，在 `IsolatedProjects/VerificationLogs/` 保留报告。

```sh
python3 Tools/verification/verify_dependencies.py
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

示例使用本地资源和模拟服务。公开发行前需准备项目自己的平台资质、真实服务实现、存档设置、资源分发和设备验收记录。仓库许可见 [LICENSE](LICENSE)。
