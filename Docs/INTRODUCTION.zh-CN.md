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

- 新工程在 **Features → Included framework** 汇总展示启动、平台、本地会话、存档、资源与对象池、安全区 UI、Audio、HTTP、Utility AI 和 Rewind。这些能力随工程提供，无需勾选。
- 可直接注入 `IAudioService` 和 `IHttpService`。播放前先向资源服务注册音频地址。HTTP 等到游戏发起请求才联网。`Game.Features` 可直接使用 Utility AI 和 Rewind，由游戏构造评分输入与时间线帧。
- `json`（默认）与 `excel` 仅启用本地表和多语言。`none` 省去这两项。
- **Online services → Remote Config** 默认关闭，三种配置源都能单独选用。创建时用 `--module remote`，以后可在 **Manage Modules** 中勾选，或用 `--add remote` 预览增装。无需账号。内置实现只保存内存覆盖值，默认不发起请求。
- `economy` 管理字符串 ID 的余额和恢复。`checkin` 与 `quests` 分别维护签到、任务领取状态。`feedback` 提供提示和飞行动效服务。展示资源和奖励方案由游戏提供。
- `ads → entitlements`，`iap → account + entitlements`，`cloud → account`。单选内购不会启用广告或普通进度同步。构建前核对 `simulations`。
- **Developer tools → Debug tools** 独立可选。需要在开发环境手动触发模拟购买、恢复订单或同步进度时，再勾选 `debug`。关闭调试工具仍会执行已启用的模拟登录和订单恢复。

## 读懂结果

**Your selection** 列出你勾选的功能。**Automatic dependencies** 只列出框架为本次操作额外添加的能力。内置能力、主动选择的功能和已安装的模块都不会重复列出。没有新增依赖时，向导隐藏这一栏。

| 操作 | Automatic dependencies 中的内容 |
|---|---|
| 只选 JSON 或 Excel | 无自动依赖。 |
| 只选 None 和 Remote Config | 无自动依赖。不会生成本地表或多语言。 |
| 选择 Advertising | 只列 Purchase entitlements。添加 Remote Config 后可额外控制插屏开关。 |
| 选择 None，同时勾选 Cloud save 和 In-app purchases | Account 只列一次，Required by 同时列出两个功能。Purchase entitlements 由 In-app purchases 引入。 |
| 已有 Advertising，在 Manage Modules 中增装 In-app purchases | 只列 Account。项目中已有 Purchase entitlements。 |

向导和命令行预览使用模块展示名称。为兼容旧项目，磁盘上的 `game-profile.json` 保留完整的依赖记录和内部 ID。

对照 `game-profile.json` 中的 `requestedModules`、`resolvedModules` 和 `dependencies`。`kits` 与 `assemblies` 描述文件和编译依赖。同一程序集中的安装器不会因此全部运行。检查 `GameLifetimeScope.InstallFrameworkModules` 和 `SelectionInstaller.cs` 确认实际注册。

## 初始化后添加模块

1. 在有 `game-profile.json` 的游戏主工程中退出 Play，打开 **HCGF → Manage Modules**。已安装项锁定。第一阶段只支持新增，不能卸载模块或切换配表来源。
2. 例如已有签到，勾选 **Quests**，点击 **Preview Changes**。核对新增依赖、模拟服务、创建和更新的文件。签到与任务共用 LiveOps，已有的套件源码会保留。点击 **Back** 可修改选择。
3. 点击 **Apply**，等待 Unity 编译。检查 `SelectionInstaller.cs`，运行 Boot 和 PlayMode 的 `StarterPlayTests`。任务服务可通过 `IQuestService` 注入。任务定义、界面和奖励仍由游戏实现。
4. 关闭平台副本，在主工程执行 **HCGF → Sync to Target Platforms**。加入内购或云存档时，验证旧档归属、迁移与订单恢复。模拟服务只供开发。若希望另建一个混合变现副本，参阅[广告版升级](QUICKSTART.zh-CN.md)。

### 命令行与旧项目

新工程使用生成器 2.2。2.0 和 2.1 工程增装或升级时仍沿用原有配表与广告依赖，Remote Config 保持内部模块。请勿手动修改版本号。

生成器从 2.1 起兼容旧创建命令中的 `--module audio`、`network`、`utility-ai`、`rewind`，这些内置项只计入解析结果。对 2.0 工程增装或升级时，工具沿用原依赖规则，保留原来的账户调试依赖。缺少的框架能力仍可按需增装。请保留原始 `generatorVersion`。

关闭游戏主工程，在其根目录执行以下命令。第一条只预览。把第二条的 `TOKEN` 换成预览返回的 `token`，保持两次选择一致。

```sh
python3 Tools/manage_modules.py --add quests --add economy
python3 Tools/manage_modules.py --add quests --add economy --apply TOKEN
```

旧版 Create Game 主工程没有这个菜单时，在含此工具且生成器版本匹配的未初始化框架根目录运行上述两条命令，两条都加 `--project ../Orbit`，替换为你的主工程路径。工具会校验原清单。它只安装所选模块，旧工程以后仍使用外部命令。请勿删除清单重新初始化。

### 哪些文件会变化

新工程应将 `Tools/creation/offline/` 随游戏纳入版本控制。这里保留经宿主哈希校验的套件和元数据，Unity 不编译此目录，平台同步也会排除它。工具只向 Assets 补齐新增套件，向程序集追加引用，更新项目清单、静态注册、必要的开发适配器和启动断言。不会重新导表、修改场景、业务入口、游戏 ID、存档盐或平台设置。

预览和应用都会校验变更。待更新的受管脚本被手改、文件或 GUID 冲突时，先保留改动，根据提示手动合并，再重新预览。将自定义注册放在 `GameLifetimeScope.ConfigureGame` 中，保留 `InstallSelection(builder)`。将自定义测试放在独立文件。写入前的备份保存在 `.hcgf/modules-*/files/before/`。写入失败会尝试回滚。若进程中断，按[故障恢复](TROUBLESHOOTING_AND_QA.zh-CN.md)操作。

更小的嵌入组合可用 `python3 Tools/verification/verify_combinations.py --list` 查看。

## 模块源码与使用说明

以下链接指向完整框架。初始化会移除未选套件，查阅其他套件时请回到未初始化的仓库。

- **启动与基础设施** [Core](../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.zh-CN.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)
- **表现与数据** [Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.zh-CN.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)
- **网络与交易** [Network](../Packages/com.hcgf.framework/Runtime/Network/README.zh-CN.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.zh-CN.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md)
- **设备适配** [Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.zh-CN.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.zh-CN.md)
- **玩法库** [UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.zh-CN.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.zh-CN.md)
- **模板套件** 在 `Assets/Template/Modules/<kit>/` 查阅已安装套件的 README。可选目录为 Economy、LiveOps、Monetization、UI、Debug。
