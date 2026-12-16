# 如何选择游戏配置

[English](INTRODUCTION.md)

编写游戏代码前，先预览模块选择结果。[模块目录](../Tools/creation/game_modules.json)和[依赖解析器](../Tools/creation/game_plan.py)共同决定要安装哪些模块。界面、奖励规则、关卡数据和生产环境的服务接入由游戏实现。

## 从玩家操作出发

| 玩家目标 | 建议预览的参数 | 游戏侧仍需完成 |
|---|---|---|
| 玩单关离线游戏 | `--config none` | 玩法规则、输入、状态和表现。 |
| 消耗金币并领取任务奖励 | `--module economy --module quests` | 道具 ID、任务定义、原子发奖和界面。 |
| 离线优先，按需展示广告 | `--module ads` | 广告位、就绪判断和真实提供方。 |
| 销售永久去广告权益 | `--module ads --module iap` | 账号归属、商店验证、恢复与广告抑制规则。 |
| 同平台同步进度 | `--module cloud` | 登录、可靠传输、冲突界面和迁移策略。 |

## 解析器如何装配

- 向导工程固定包含 `core`、`platform`、`session`、`save`、`assets`、`ui`，提供启动、本地身份、存档、资源访问、对象池与安全区 UI。必选和内部 ID 不能通过 `--module` 指定。
- `json`（默认）和 `excel` 启用 `config → remote`。`none` 省去本地表与多语言。即使没有本地表，广告也能依赖远程参数服务。
- `economy` 管理字符串 ID 的余额和恢复。`checkin` 与 `quests` 分别维护签到、任务领取状态。`feedback` 提供提示和飞行动效服务。展示资源和奖励方案由游戏提供。
- `ads → remote + entitlements`，`iap → account + entitlements`，`account → debug`，`cloud → account + network`。单选内购不会启用广告或普通进度同步。构建前核对 `simulations`。
- `network` 提供 HTTP，`audio` 需要资源地址，`debug` 添加开发工具。`utility-ai` 与 `rewind` 是代码库，由游戏构造评分输入与时间线帧。

## 读懂结果

对照 `game-profile.json` 中的 `requestedModules`、`resolvedModules` 和 `dependencies`。`kits` 与 `assemblies` 描述文件和编译依赖。同一程序集中的安装器不会因此全部运行。检查 `GameLifetimeScope.InstallFrameworkModules` 和 `SelectionInstaller.cs` 确认实际注册。

初始化前通过预览调整选择。初始化后如需扩展，显式修改装配入口并测试依赖。单改 JSON 无法生成文件或改变 DI。广告版升级见[首次运行](QUICKSTART.zh-CN.md)。更小的嵌入组合可用 `python3 Tools/verification/verify_combinations.py --list` 查看。

## 模块源码与使用说明

以下链接指向完整框架。初始化会移除未选套件，查阅其他套件时请回到未初始化的仓库。

- **启动与基础设施** [Core](../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.zh-CN.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)
- **表现与数据** [Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.zh-CN.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)
- **网络与交易** [Network](../Packages/com.hcgf.framework/Runtime/Network/README.zh-CN.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.zh-CN.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md)
- **设备适配** [Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.zh-CN.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.zh-CN.md)
- **玩法库** [UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.zh-CN.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.zh-CN.md)
- **模板套件** 在 `Assets/Template/Modules/<kit>/` 查阅已安装套件的 README。可选目录为 Economy、LiveOps、Monetization、UI、Debug。
