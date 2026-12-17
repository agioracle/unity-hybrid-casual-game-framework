# 平台接入与交付

[English](PLATFORM_SDK_AND_RELEASE.md)

记录游戏、目标平台、构建配置和已安装的功能。发布前，必须在目标配置下逐项验证所选功能，并保留验证结果。分别记录框架回归、开发者工具交互、真机测试和渠道审核的结果。

## A. 准备游戏目标工程

1. 关闭目标副本，在已初始化的游戏主工程执行 **HCGF → Sync to Target Platforms → Sync All**。逐项查看 `.hcgf/last-sync.json`。打开成功的 `IsolatedProjects/Profiles/{Android,iOS,WeChat,Douyin}` 副本。首次打开等待平台配置生效并完成重编译。
2. 核对 Boot 引用匹配的 `Assets/Settings/FrameworkSettings_App.asset` 或 `FrameworkSettings_MiniGame.asset`。检查游戏 ID、项目存档盐、环境地址和实际适配器。同步会覆盖或删除受管文件，共享改动在主工程完成。
3. 每个平台副本只安装对应的 SDK。发布凭证保存在仓库外。新副本可复用同平台工程中的 SDK。即使工程使用了备用服务，Unity 也能打开它。分析测试结果前，先检查实际运行的适配器。

| 目标 | 检查项 | 验收路径 |
|---|---|---|
| Android | Android Build Support、IL2CPP、包名、签名 | 安装候选包、覆盖升级、切后台与恢复。 |
| iOS | iOS Build Support、Xcode，生成工程部署目标 15.0 以上 | 编译 arm64，核对签名、设备安装和必要的商店沙箱。 |
| 微信 | WebGL、`Assets/WX-WASM-SDK-V2`、`Wx.asmdef` | 核对微信配置和 SDK 检测，导出后在微信开发者工具打开。 |
| 抖音 | WebGL、`Packages/com.bytedance.starksdk`、`TTSDK.asmdef` | 核对抖音配置、本地 Stark 设置和 SDK 检测，在抖音开发者工具检查产物。 |

[平台代码](../Packages/com.hcgf.framework/Editor/PlatformBuildMenu.cs) 选择 `HCGF_WECHAT_MINIGAME` 或 `HCGF_DOUYIN_MINIGAME`，对应 `HCGF_WECHAT_SDK_INSTALLED` 或 `HCGF_DOUYIN_SDK_INSTALLED` 来自 SDK 检测。缺程序集时查明原因，勿强行添加宏。抖音副本使用 `Newtonsoft.Json` 3.2.1。复制器对 TTSDK 6.2.0 及以后版本省去单独的 UnityTools 包。`StarkBuilderSetting.asset` 及 .meta 只在抖音工程保留。父目录的 `Assets/Editor.meta` 由主工程同步。若与未托管的本地文件冲突，同步会停止。

小游戏使用 High 级别的托管代码裁剪，启用引擎裁剪和单线程 WebGL。异常支持设为 `ExplicitlyThrownExceptionsOnly`，初始内存为 256 MB。构建时关闭 Unity 压缩和数据缓存。Unity 回调在 PlayerLoop 上执行。

使用转换后的包测试。检查前后台切换、胶囊安全区、存储配额和用户拒绝授权时的行为。测试弱网、低内存和进程终止的情况。

### 在主工程配置平台差异

1. 在已初始化的主工程中，Android 和 iOS 选择 `Assets/Settings/FrameworkSettings_App.asset`，微信和抖音选择 `FrameworkSettings_MiniGame.asset`。编辑模式下 Inspector 自动检查 Boot，点击 **Refresh Boot status** 可重新检查。在平台副本中，选中 Boot 引用的预设可查看实际生效的只读配置。模块选择与服务注册的区别见 [Inspector 指南](../Packages/com.hcgf.framework/Editor/README.zh-CN.md)。**Show all modules** 可查看未启用模块的配置，勾选后不会安装模块。
2. 点击 **Create WeChat overrides** 或对应平台按钮，在主工程保存 `Assets/Settings/Platforms/<目标平台>.asset` 及 Unity 元数据。帧率为 0 时沿用预设值。未勾选的分组继承预设，勾选后整组替换，留空即可清除继承值。API 地址、CDN 地址、激励视频、插屏分别控制。
3. 例如，在 MiniGame 预设的 **Required Rewarded Placements** 中加入 `revive`。分别在微信和抖音覆盖资产中勾选 **Override Rewarded**，将 `revive` 映射到各自的广告单元 ID。默认 ID 也可满足必需广告位。已安装广告服务并声明必需广告位或启用 `RequireProductionAdapter` 时，发布检查要求 ID 有效、映射完整、同类广告位不重复。只填 Banner ID 无法通过。仍需分别在真机验证广告就绪状态。
4. 保存并执行 **Sync All**。同步工具将对应覆盖资产绑定到目标场景的标准启动作用域。Boot 在私有副本上合并配置，主场景、基础预设、游戏 ID 和存档盐保持不变。在 Unity 中删除覆盖资产后再次同步即可恢复继承。如果 Boot 已引用自定义预设，同步工具会保留引用，遇到覆盖绑定冲突时需先处理冲突。

已有项目升级时，一起更新框架包、配套创建与同步工具，以及 `Assets/Editor/Platforms/SettingsProfile.cs` 和对应元数据。合并本地改动，保留原来的两份预设、GUID、游戏档案和存档盐。没有覆盖资产时继续使用原配置。不要重新执行 Create Game。标准会话的游戏 ID 必须与 `game-profile.json` 一致。变更身份前需安排存档迁移。SDK 专属文件仍由平台副本维护。

## B. 验证框架的 SDK 接入

使用未初始化的框架和 macOS Unity Hub 编辑器。专用 SDK 工程分别为 `IsolatedProjects/WeChatMiniGame`、`IsolatedProjects/DouyinMiniGame`。先关闭工程，各自准备对应 SDK、`Assets/MiniGameVerification/Editor` 专项测试和导出器。[导出器源码](../Tools/verification/platforms/exporters) 位于运行代码之外。禁止在同一 Unity 工程装入双 SDK。

日常示例验证使用临时副本。可加 `--sdk-root /path/to/parent` 指向包含 `IsolatedProjects` 的目录。小游戏加 `--export` 验证临时导出，加 `--keep-project` 留下副本。iOS 路径导出并编译无签名 Release 应用。

```sh
python3 Tools/verification/verify_sample.py --target wechat
python3 Tools/verification/verify_sample.py --target douyin
python3 Tools/verification/verify_sample.py --target ios
python3 Tools/verification/verify_creation.py --case generated
python3 Tools/verification/verify_creation.py --case workflow
python3 Tools/verification/verify_creation.py --case ios
```

长期保留的验证工程需先审查同步计划。从框架根目录执行，每次评审使用独立计划文件。

以下命令默认处理两个平台。只验证一个平台时，给 `check`、`plan-sync`、`test`、`validate` 和 `export` 都加上 `--target wechat` 或 `--target douyin`。`apply-sync` 按保存的计划选择目标，不能通过命令行参数缩小计划范围。

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check
python3 "$runner" plan-sync --plan /tmp/hcgf-review.json
```

核对目标、路径和前后摘要。after 为 null 表示将删除该文件。框架包和套件来自根目录，游戏、设置和 link.xml 来自 Samples。需保留现有两份框架预设时，在生成计划时加 `--keep-settings`。候选 CI 比较不带该选项的默认计划，需单独解决差异。

只应用审查并获准的原计划。输入变化后重新评审。测试及资产检查通过后，`export --fresh` 隔离构建输入，并在新导出报告目录保留产物。开发者工具打开报告记录的输出路径。

```sh
python3 "$runner" apply-sync --plan /tmp/hcgf-review.json
python3 "$runner" test
python3 "$runner" validate
python3 "$runner" export --fresh
```

## C. 发布判定

- 审查 `game-profile.json` 的 simulations 和[构建检查](../Packages/com.hcgf.framework/Editor/MiniGameAssetValidator.cs)。替换所有实际使用的模拟服务和测试 ID 后，才可移除 DevelopmentAdapterGuard。验证非开发包确实使用目标适配器。默认或空存档盐不可发布。
- 广告需验证真实广告位、就绪状态、取消和重复回调。离线纯广告游戏无需支付后端。接入商店时须在对应沙箱验证账号归属、验单履约、延迟批准、恢复、重试、确认、退款与撤销。自动续订订阅需要单独设计。
- 在线功能对真实后端验证平台登录码交换、凭证刷新、平台内跨设备冲突、游客导入、切号和响应丢失。历史余额进入权威经济系统之前必须制定接纳规则。

### 需实测的候选预算

在最低支持机型上，小游戏目标主包小于 4 MB，冷启动首屏小于 3 秒。用 64 KiB 代表样本和 256 KiB 压力样本测快照。每条记录不超过 `SnapshotStoreCapabilities.MaxRecordBytes`，总空间另计双槽、迁移与订单历史。真实写入至少 100 次，同步保存目标 p95 ≤ 20 ms、p99 ≤ 40 ms。预热后跑十轮游戏，检查每帧新增分配和残留句柄。

记录提交、目标、SDK 与工具版本、产物哈希、设备、网络、样本量、结果和未决风险。上述预算是目标，签署验收需要实测证据。见[验收场景](TROUBLESHOOTING_AND_QA.zh-CN.md)。
