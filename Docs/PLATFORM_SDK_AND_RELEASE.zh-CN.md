# HCGF 多端 SDK 对接、小游戏隔离工程与提审发布手册

[English](PLATFORM_SDK_AND_RELEASE.md) | 简体中文

本手册覆盖混合休闲项目从开发联调走向正式商业化上线的全流程：**原生 App 三方 SDK 替换**、**微信/抖音隔离工程同步与自动化测试导出**、**平台提审必过合规红线**与**发版前最终核对单**。

---

## 1. 原生 App（iOS / Android）接入正式商业化 SDK

`PlatformInstaller` 默认安装宿主与广告，不注册或初始化支付。纯 IAA 无需 NullIap；IAP-only 可用 `installAds: false`。广告替身仍受 ReleaseMockPolicy 约束。新的支付路径必须显式安装已核验的 Purchases 处理器，旧 IIapService 不再驱动模板发货。

接入正式 SDK 时，只需在 `GameLifetimeScope.ConfigureGame(builder)` 末尾注册真实适配器覆盖默认实现（VContainer 对同一接口取最后一次注册生效）：

### 1.1 聚合广告对接（`IAdProvider` — AppLovin MAX / LevelPlay / GroMore）
只需实现底层 `IAdProvider`，上层的并发防重入、`AudioInterruptEvent` 静音恢复、插屏冷却频控、`NoAds` 免广告拦截与漏斗埋点均由 `AdsService` 与 `MonetizationService` 自动接管：
```csharp
builder.Register<AppLovinMaxAdProvider>(Lifetime.Singleton).As<IAdProvider>();
```

### 1.2 核验购买与可恢复发货

参见 [Purchases 契约](../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md)。持久意图先于渠道调用；原归属核验先于发货；奖励、权益映射和账本同批提交；提交后才能确认。UI 取消不丢订单。停售保留 `RecoverPendingPurchasesAsync(ct)`。

HTTP 非幂等 POST 仍保持默认 `allowRetry: false`，恢复协调器仅重放已持久化的同一请求。不得调用旧的直接字符串权益恢复接口，也不得由当前登录或商品 ID 猜测交易归属。生产渠道尚未选定，参考协议测试不能代替商店沙箱和真机验收。

### 1.3 对接权威服务端时间防改表作弊（`ITimeService`）
后端登录返回服务器 UTC 秒级时间戳后立即调用：
```csharp
_time.SyncServerTime(loginResp.serverUtcSeconds);
```
`SystemTimeService` 将立即切换为基于 `Time.realtimeSinceStartupAsDouble` 的单调递增时钟，彻底封堵玩家手动调快系统时间刷体力与签到的漏洞。

---

## 2. 微信 / 抖音小游戏隔离工程工作流

### 为什么必须使用隔离工程
微信（`WX-WASM-SDK-V2`）与抖音（`com.bytedance.starksdk`）均会注入专属 WebGL 模板、`.jslib` 桥接文件与打包拦截器，**混装在同一 Unity 工程中必然互相覆盖报错**。

### 标准隔离目录与一键单向同步脚本
主干仓库（`Assets/` + `Packages/`）始终保持零小游戏 SDK 污染，在 `.gitignore` 忽略的 `IsolatedProjects/` 下维护各平台独立导出工程：

```text
<RepoRoot>/
├── Packages/com.hcgf.framework/           # L1 框架权威源码
├── Assets/{Game,Template,Settings}/       # L2 模板与 L3 业务权威源码
├── Tools/sync_isolated_projects.sh        # 单向安全同步脚本（绝不覆盖各端专属 SDK！）
└── IsolatedProjects/
    ├── WeChatMiniGame/                    # 仅安装微信 WX-WASM-SDK-V2
    └── DouyinMiniGame/                    # 仅安装抖音 com.bytedance.starksdk + unitytools
```

每次主干更新后，先生成并审查同步计划，再应用精确的文件哈希。脚本不再直接覆盖隔离工程。SDK、缓存和平台验证目录保持独立；每次覆盖前保留备份。

```bash
python3 Tools/verify_minigames.py plan-sync --plan /tmp/hcgf-sync.json
# 审查 changes 后执行；任何源/目标变化都会要求重新生成计划
python3 Tools/verify_minigames.py apply-sync --plan /tmp/hcgf-sync.json
python3 Tools/verify_minigames.py test
python3 Tools/verify_minigames.py validate
python3 Tools/verify_minigames.py export
```

`--target wechat|douyin` 可选择单端。工具检查 Unity 版本、Editor 占用、SDK 隔离和同步路径；不删除锁文件，不停止用户 Editor。退出后残留的锁文件只有在进程与文件占用均排除后才允许由 Unity 自行处理。测试 XML 缺失、零测试、跳过或失败都不会通过。结构化结果与日志保存在 `IsolatedProjects/VerificationLogs/`。PlayMode 使用注入的临时存储，不清空设备 PlayerPrefs；SDK 存储由专用适配器测试验证。构建产物和开发者工具运行结果仍需单独验收。

---

## 3. 微信 / 抖音小游戏提审必过合规红线

### 3.1 微信小游戏提审核心检查项
1. **主包 / 首包 `< 4 MB`**：`Boot.unity` 保持极简（仅相机 + `GameLifetimeScope`），`Assets/Resources/` 必须为空，在微信转换面板启用**代码分包**与**游戏资源分包/CDN 托管**。
2. **右上角原生胶囊按钮零遮挡**：所有顶部货币栏、暂停键、设置按钮**必须**放置在 `SafeAreaFitter` 容器内（`WeChatPlatformService.GetSafeArea()` 已自动计算胶囊底边 `+ 4px` 避让）。
3. **iOS 内存峰值控制（初始堆 `256 MB`）**：`Switch Profile -> WeChat Mini Game` 已默认锁定 `256 MB` 初始堆；提审前务必在 iOS 真机测试连续切关 10 次不触发 Jetsam 闪退。

### 3.2 抖音小游戏提审强制要求（漏接必被拒审！）
字节跳动审核团队对以下两项平台能力有严格的真机必测要求：
1. **侧边栏复访入口（`ISidebarService` — 必接审核项）**：
   - 当 `_sidebar.IsSupported == true` 时，在大厅展示“入口有礼 / 侧边栏奖励”图标。
   - 当 `!_sidebar.LaunchedFromSidebar` 时，弹窗按钮文案显示“去侧边栏”，点击调用 `await _sidebar.NavigateToSidebarAsync(OpenToken)` 一键跳转抖音侧边栏。
   - 当玩家从侧边栏热启动回游（监听 `AppPauseEvent(false)` 重新读取 `_sidebar.LaunchedFromSidebar == true`）或冷启动进入时，按钮变为“领取奖励”并发放每日复访奖励。
2. **录屏分享合规（`IGameRecorderService` — 时长下限要求）**：
   - 进关卡调用 `_recorder.StartRecording(120)`，结算退出调用 `_recorder.StopRecording()`（`GameplayState` 已内置示范）。
   - **注意字节规定录屏时长 `< 3 秒` 无法生成有效分享视频**：若玩家秒过关或秒失败（时长不足 3 秒），结算界面应隐藏“分享录屏”按钮或弹出友好 Toast（如“对局不足 3 秒暂无法生成录屏”），严禁点击无反应。

---

## 4. 正式上线前最终核对单（Go-Live Checklist）

- [ ] **替换存档签名密钥**：已将 `FrameworkSettings_App.asset` 与 `FrameworkSettings_MiniGame.asset` 中的 `SaveSettings.integritySalt` 从默认 `"hcgf-change-me-per-game"` 修改为本项目专属随机密钥。
- [ ] **门禁扫描零告警**：运行 `HCGF -> Validate Mini-Game Assets` 输出 **`0 error(s), 0 warning(s)`**。
- [ ] **构建场景唯一性**：`File -> Build Settings` 中**仅勾选** `Assets/Game/Scenes/Boot.unity` 一个场景。
- [ ] **全套测试全绿**：`HCGF.Tests`、`HCGF.Template.Tests`、`Game.Tests` 与 `Game.Tests.PlayMode` 全部通过（`0` 失败）。
- [ ] **正式广告位 ID 已填入**：`PlatformSettings` 中的 `rewardedAdUnitId`、`interstitialAdUnitId` 及各 `rewardedPlacements` 已填入微信流量主 / 抖音穿山甲 / MAX 正式广告位 ID。
- [ ] **关闭 Development Build**：正式导出时取消勾选 `Development Build`，确保 `GMDebugOverlay` 自动剥离为 0 字节空操作且 `Log.Verbose/Info` 编译期剔除。

### 导出和交互证据

`export` 使用隔离工程已有的平台 BatchExporter；缺失时报告 Blocked。微信同步入口带 `-quit`，抖音异步入口自行退出。报告记录同步范围源码哈希、导出器哈希、日志与关键产物哈希/大小；缺失或时间早于本次导出的 WASM/data 不能通过。导出通过后仍需刷新开发者工具并验证运行。该命令只导出本地测试包，不上传。

微信官方 CLI 0.3.11 在当前 Unity 画布上 `automation_game_action` 报 `canvas not found`；不要修改 SDK/Canvas 来伪造通过。保留 CLI 截图/日志能力，改用原生窗口输入，并同时核对主界面、战斗、结算、返回画面与窗口控制台 FSM 日志。刷新/重新导出后重新建立截图和日志基线。真实支付、云和真机另行验收。

验证 runner 的 `--timeout-seconds` 默认 1800，按每个 Unity 进程计时。超时仅终止自己启动的进程，不删除锁文件；超时、中断或中途预检失败均记录为未通过。
