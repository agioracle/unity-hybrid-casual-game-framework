# HCGF Platform SDK Integration & Mini-Game Release Guide

English | [简体中文](PLATFORM_SDK_AND_RELEASE.zh-CN.md)

Production handbook covering **Native App (iOS / Android) SDK integration**, **isolated WeChat & Douyin Mini-Game build workspaces**, **store/platform review compliance**, and **pre-release checklists**.

---

## 1. Replacing Prototype Mocks on Native Apps (iOS / Android)

In the Editor and Development builds, `PlatformInstaller` binds local fallbacks (`MockAdProvider`, `MockIapService`, `DebugAnalyticsService`). In **Release builds**, both Mocks default to `ReleaseMockPolicy.FailClosedInRelease` — they **never grant free purchases or fake ad rewards**, while still allowing ad-only gameplay validation builds to ship before IAP is integrated. When a channel is ready for commercial launch, switch `PlatformSettings.releaseAdsPolicy` / `releaseIapPolicy` to `ReleaseMockPolicy.RequireProductionAdapter` so `HcgfBuildPreprocessor` blocks Release builds if no production adapter is present. For pure IAA builds, you may also register `NullIapService` explicitly.

Register your concrete SDK adapters at the end of `ConfigureGame(builder)` (in VContainer, the last registration for an interface wins):

### 1.1 Mediation Ads (`IAdProvider` — AppLovin MAX / LevelPlay / AdMob)
Implement `IAdProvider` only—`AdsService` and `MonetizationService` automatically handle concurrency locks, `AudioInterruptEvent`, cooldowns, `NoAds` entitlements, and analytics:
```csharp
builder.Register<AppLovinMaxAdProvider>(Lifetime.Singleton).As<IAdProvider>();
```

### 1.2 In-App Purchases, Idempotent Fulfillment & Recovery (`IIapService` + `IHttpService`)
Disabling HTTP retries (`allowRetry: false`) alone does **not** prevent duplicate grants from store transaction replays or crashes between payment and local save. HCGF enforces a minimal closed-loop transaction protocol across `IIapService` and `MonetizationService`:
1. **Deduplicate** by persisted `TransactionId` (`MonetizationModel.HasProcessedTransaction`) so store replays never double-grant.
2. **Grant & Persist** via `SaveService.SaveDirty()` **before** acknowledging the store.
3. **Confirm** via `IIapService.ConfirmPurchaseAsync(transactionId)` only after persistence succeeds.
4. **Recover** unfinished transactions on startup/login via `_monetization.RecoverPendingPurchasesAsync(...)` (which queries `IIapService.QueryPendingPurchasesAsync()`).

When verifying receipts over HTTP, also keep `allowRetry: false` (the default on `IHttpService.PostJsonAsync`) alongside server-side transaction ID deduplication:
```csharp
var verifyRes = await _http.PostJsonAsync<ReceiptVerifyReq, ReceiptVerifyResp>(
    "/api/v1/iap/verify",
    new ReceiptVerifyReq { productId = productId, receipt = rawReceipt },
    allowRetry: false,
    cancellationToken: ct);
```
On startup / login, call `_monetization.RestoreEntitlements(ownedProductIds)` to restore `NoAds` and VIP passes, and `_monetization.RecoverPendingPurchasesAsync(...)` to fulfill any pending orders.

### 1.3 Authoritative Server Time (`ITimeService`)
After backend login returns a server timestamp, call:
```csharp
_time.SyncServerTime(loginResp.serverUtcSeconds);
```
`SystemTimeService` immediately switches from `DateTimeOffset.UtcNow` to monotonic `Time.realtimeSinceStartupAsDouble`, preventing device clock tampering on stamina regen and daily check-ins.

---

## 2. Isolated WeChat & Douyin Mini-Game Workspace Workflow

### Why Isolation Is Mandatory
WeChat (`WX-WASM-SDK-V2`) and Douyin (`com.bytedance.starksdk`) both inject global WebGL templates, `.jslib` bridges, and custom build hooks that **overwrite and break each other** if imported into the same Unity project.

### Directory Layout & One-Command Sync
Keep trunk (`Assets/` + `Packages/`) 100% free of mini-game SDKs, and maintain dedicated isolated projects under `IsolatedProjects/` (ignored by `.gitignore`):

```text
<RepoRoot>/
├── Packages/com.hcgf.framework/           # Authoritative Tier 1 source
├── Assets/{Game,Template,Settings}/       # Authoritative Tier 2 & Tier 3 source
├── Tools/sync_isolated_projects.sh        # One-way sync script (preserves platform SDKs!)
└── IsolatedProjects/
    ├── WeChatMiniGame/                    # Imports WX-WASM-SDK-V2 (.unitypackage / UPM) ONLY
    └── DouyinMiniGame/                    # Imports com.bytedance.starksdk + unitytools ONLY
```

Run from repository root whenever trunk code, configs, or assets change:
```bash
# Sync both isolated mini-game workspaces (safe: never deletes WX-WASM-SDK-V2 or com.bytedance.starksdk)
./Tools/sync_isolated_projects.sh all

# Preview changes without modifying files
./Tools/sync_isolated_projects.sh --dry-run all
```

### Headless CLI Verification (Without Locking Trunk Editor)
```bash
UNITY="/Applications/Unity/Hub/Editor/2022.3.62f3/Unity.app/Contents/MacOS/Unity"

# 1. Run EditMode & PlayMode tests against real WeChat SDK
"$UNITY" -batchmode -nographics -projectPath IsolatedProjects/WeChatMiniGame -runTests -testPlatform EditMode -testResults IsolatedProjects/WeChatMiniGame/VerificationLogs/editmode.xml -logFile -
"$UNITY" -batchmode -nographics -projectPath IsolatedProjects/WeChatMiniGame -runTests -testPlatform PlayMode -testResults IsolatedProjects/WeChatMiniGame/VerificationLogs/playmode.xml -logFile -

# 2. Run Pre-Build Asset & IL2CPP DI Guardrail
"$UNITY" -batchmode -nographics -quit -projectPath IsolatedProjects/WeChatMiniGame -executeMethod HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssets -logFile -
```

---

## 3. Platform Review & Store Compliance Redlines

### 3.1 WeChat Mini Game (微信小游戏) Review Checklist
1. **First Subpackage `< 4 MB`**: Keep `Boot.unity` minimal (`Main Camera` + `GameLifetimeScope`), `Assets/Resources/` empty, and enable WASM code splitting / subpackage data loading (`assetLoadType = 1` or CDN streaming) in the WeChat Exporter.
2. **Top-Right Capsule Button Clearance**: Every top-bar HUD (`Coins`, `Pause`, `Settings`) MUST sit inside a `SafeAreaFitter` container (`WeChatPlatformService.GetSafeArea()` automatically insets below `WX.GetMenuButtonBoundingClientRect().bottom + 4px`).
3. **Memory Ceiling (`<= 256 MB` Initial Heap)**: `PlatformBuildMenu.SwitchToWeChatMiniGame()` sets `PlayerSettings.WebGL.memorySize = 256`. Test low-memory shedding on iPhone devices before submission.

### 3.2 Douyin Mini Game (抖音小游戏) Mandatory Review Requirements
ByteDance reviewers **reject** Douyin Mini Game submissions that omit or mis-implement these two platform features:
1. **Sidebar Revisit Reward (`ISidebarService` — 侧边栏复访必接)**:
   - Show a "Sidebar Reward" button in Lobby when `_sidebar.IsSupported` is `true`.
   - When `!_sidebar.LaunchedFromSidebar`, guide the user with a button calling `await _sidebar.NavigateToSidebarAsync(OpenToken)`.
   - When `_sidebar.LaunchedFromSidebar` is `true` (checked on `OnOpenAsync` and `AppPauseEvent(false)`), unlock the daily reward claim button!
2. **Gameplay Video Recorder Sharing (`IGameRecorderService` — 录屏分享要求)**:
   - Call `_recorder.StartRecording(120)` when entering gameplay and `_recorder.StopRecording()` on level end (`GameplayState` already wires this).
   - Douyin requires recorded clips to be **at least 3 seconds long**; if a level finishes in `< 3s`, hide the "Share Video" button (`_recorder.HasRecordedClip` + elapsed duration check) or prompt the user cleanly instead of failing silently.

---

## 4. Final Pre-Release Go-Live Checklist

- [ ] **Unique Save Salt**: Changed `SaveSettings.integritySalt` in both `FrameworkSettings_App.asset` and `FrameworkSettings_MiniGame.asset` from `"hcgf-change-me-per-game"` to a project-unique secret.
- [ ] **Zero Guardrail Errors**: `HCGF -> Validate Mini-Game Assets` reports **`0 error(s), 0 warning(s)`**.
- [ ] **Single Boot Scene**: `File -> Build Settings` has **only** `Assets/Game/Scenes/Boot.unity` enabled.
- [ ] **All Tests Green**: `HCGF.Tests`, `HCGF.Template.Tests`, `Game.Tests`, and `Game.Tests.PlayMode` pass with `0` failures.
- [ ] **Ad Unit IDs Populated**: `PlatformSettings.rewardedAdUnitId`, `interstitialAdUnitId`, and `rewardedPlacements` contain production ad unit IDs (not test/empty IDs).
- [ ] **GM Overlay Stripped**: Export with `Development Build` **unchecked** so `HCGF.Template.Debug` compiles to `NullDebugCommandRegistry` (`0` UI overhead).
