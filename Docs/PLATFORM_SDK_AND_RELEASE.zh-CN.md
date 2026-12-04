# HCGF 多端 SDK 对接、小游戏隔离工程与提审发布手册

[English](PLATFORM_SDK_AND_RELEASE.md) | 简体中文

本手册覆盖混合休闲项目从开发联调走向正式商业化上线的全流程：**原生 App 三方 SDK 替换**、**微信/抖音隔离工程同步与自动化测试导出**、**平台提审必过合规红线**与**发版前最终核对单**。

---

## 1. 原生 App（iOS / Android）接入正式商业化 SDK

编辑器与 Development 构建下，`PlatformInstaller` 注册本地桩实现（`MockAdProvider`、`MockIapService`、`DebugAnalyticsService`）。在 **Release 构建**中，两者的默认策略均为 `ReleaseMockPolicy.FailClosedInRelease`——运行时**安全拒绝（绝不免费白嫖或发放模拟广告奖励）**，同时**不阻断“先只接广告测试玩法、暂未接入 IAP”的测试发版**。待对应商业化通道准备正式上线时，将 `PlatformSettings.releaseAdsPolicy` / `releaseIapPolicy` 切换为 `ReleaseMockPolicy.RequireProductionAdapter`，`HcgfBuildPreprocessor` 即会在未配置真实适配器时阻断 Release 构建。纯 IAA 项目也可显式注册 `NullIapService`。

接入正式 SDK 时，只需在 `GameLifetimeScope.ConfigureGame(builder)` 末尾注册真实适配器覆盖默认实现（VContainer 对同一接口取最后一次注册生效）：

### 1.1 聚合广告对接（`IAdProvider` — AppLovin MAX / LevelPlay / GroMore）
只需实现底层 `IAdProvider`，上层的并发防重入、`AudioInterruptEvent` 静音恢复、插屏冷却频控、`NoAds` 免广告拦截与漏斗埋点均由 `AdsService` 与 `MonetizationService` 自动接管：
```csharp
builder.Register<AppLovinMaxAdProvider>(Lifetime.Singleton).As<IAdProvider>();
```

### 1.2 内购、幂等发货与挂起订单恢复（`IIapService` + `IHttpService`）
仅关闭网络重试（`allowRetry: false`）**不足以**防止商店重放订单或“扣款成功但落盘前闪退”导致的重复发奖与丢单。HCGF 在 `IIapService` 与 `MonetizationService` 之间定义了最小交易闭环协议：
1. **持久化去重**：基于 `MonetizationModel.HasProcessedTransaction(txId)` 拦截同一订单重放，绝不重复发货；
2. **先发货落盘**：发放道具/权益后立即执行 `SaveService.SaveDirty()` 落盘；
3. **落盘后完单**：持久化完成后再调用 `IIapService.ConfirmPurchaseAsync(txId)` 通知平台完单（Acknowledge / FinishTransaction）；
4. **挂起单恢复**：启动/登录时调用 `_monetization.RecoverPendingPurchasesAsync(...)` 拉取 `IIapService.QueryPendingPurchasesAsync()` 中的未完结订单并幂等补发。

向后端发送内购凭据校验请求时，同样保持 `allowRetry: false`（`IHttpService.PostJsonAsync` 默认值）并配合服务端订单号幂等校验：
```csharp
var verifyRes = await _http.PostJsonAsync<ReceiptVerifyReq, ReceiptVerifyResp>(
    "/api/v1/iap/verify",
    new ReceiptVerifyReq { productId = productId, receipt = rawReceipt },
    allowRetry: false,
    cancellationToken: ct);
```
在登录成功或点击 iOS “恢复购买”按钮后，调用 `_monetization.RestoreEntitlements(ownedProductIds)` 同步免广告与终身卡权益，并调用 `_monetization.RecoverPendingPurchasesAsync(...)` 恢复未完结订单。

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

每次主干代码、配置或资源更新后，在仓库根目录一键同步：
```bash
# 同步全部隔离工程（自动保护 WX-WASM-SDK-V2、WebGLTemplates 与 com.bytedance.starksdk）
./Tools/sync_isolated_projects.sh all

# 仅预览变更差异（不改动任何文件）
./Tools/sync_isolated_projects.sh --dry-run all
```

### 命令行静默回归验证（不抢占主工程桌面 Unity 编辑器锁）
```bash
UNITY="/Applications/Unity/Hub/Editor/2022.3.62f3/Unity.app/Contents/MacOS/Unity"

# 1. 在微信隔离工程运行 EditMode 与 PlayMode 真 SDK 测试套件
"$UNITY" -batchmode -nographics -projectPath IsolatedProjects/WeChatMiniGame -runTests -testPlatform EditMode -testResults IsolatedProjects/WeChatMiniGame/VerificationLogs/editmode.xml -logFile -
"$UNITY" -batchmode -nographics -projectPath IsolatedProjects/WeChatMiniGame -runTests -testPlatform PlayMode -testResults IsolatedProjects/WeChatMiniGame/VerificationLogs/playmode.xml -logFile -

# 2. 执行构建前置资源与 IL2CPP DI 质检门禁
"$UNITY" -batchmode -nographics -quit -projectPath IsolatedProjects/WeChatMiniGame -executeMethod HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssets -logFile -
```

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
