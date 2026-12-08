# HCGF Platform SDK Integration & Mini-Game Release Guide

English | [简体中文](PLATFORM_SDK_AND_RELEASE.zh-CN.md)

Production handbook covering **Native App (iOS / Android) SDK integration**, **isolated WeChat & Douyin Mini-Game build workspaces**, **store/platform review compliance**, and **pre-release checklists**.

---

## 1. Replacing Prototype Mocks on Native Apps (iOS / Android)

`PlatformInstaller` installs host services and ads by default, without registering or initializing IAP. IAA needs no NullIap; IAP-only can use `installAds: false`. Ad mocks remain governed by ReleaseMockPolicy. Purchases require the explicit verified processor; legacy IIapService no longer drives template fulfillment.

Register your concrete SDK adapters at the end of `ConfigureGame(builder)` (in VContainer, the last registration for an interface wins):

### 1.1 Mediation Ads (`IAdProvider` — AppLovin MAX / LevelPlay / AdMob)
Implement `IAdProvider` only—`AdsService` and `MonetizationService` automatically handle concurrency locks, `AudioInterruptEvent`, cooldowns, `NoAds` entitlements, and analytics:
```csharp
builder.Register<AppLovinMaxAdProvider>(Lifetime.Singleton).As<IAdProvider>();
```

### 1.2 Verified purchases and recoverable fulfillment

See the [Purchases contract](../Packages/com.hcgf.framework/Runtime/Purchases/README.md). Persist intent before dispatch, verify original ownership before fulfillment, commit reward/entitlement mapping/ledger together, then confirm. UI cancellation preserves accepted orders. Keep `RecoverPendingPurchasesAsync(ct)` available after stopping sales.

Keep non-idempotent HTTP POST retries disabled by default. The recovery coordinator replays only an already journaled exact request. Never restore entitlements from an arbitrary string list or infer transaction ownership from the current login/product ID. Production channels are unselected; reference protocol checks do not replace store-sandbox or device acceptance.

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

After trunk changes, generate and review a sync plan, then apply its exact file hashes. The script no longer overwrites isolated projects immediately. SDKs, caches and platform verification directories remain independent; overwritten files are backed up.

```bash
python3 Tools/verify_minigames.py plan-sync --plan /tmp/hcgf-sync.json
# Review changes first; changed source/target inputs invalidate this plan
python3 Tools/verify_minigames.py apply-sync --plan /tmp/hcgf-sync.json
python3 Tools/verify_minigames.py test
python3 Tools/verify_minigames.py validate
python3 Tools/verify_minigames.py export
```

Select one platform with `--target wechat|douyin`. The runner checks Unity version, Editor ownership, SDK isolation and sync paths; it never deletes locks or stops user Editors. A stale lock is left for Unity to handle only after both process and open-file checks rule out an owner. Missing XML, zero tests, skipped tests and failures cannot pass. JSON reports and logs live in `IsolatedProjects/VerificationLogs/`. PlayMode uses injected temporary storage without clearing device PlayerPrefs; dedicated adapter tests cover SDK storage. SDK exports have separate reports; developer-tool runtime checks still require separate acceptance.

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

### Export and interaction evidence

`export` uses each isolated project's existing platform BatchExporter; missing exporters report Blocked. WeChat uses `-quit`; the async Douyin entry point exits itself. Reports capture source hashes within the sync scope, exporter hash, logs and key artifact hashes/sizes. Missing or stale WASM/data cannot pass. Refresh developer tools and verify runtime behavior after export. The command exports local test builds only; it does not upload.

Official WeChat CLI 0.3.11 currently reports `canvas not found` for `automation_game_action` on this Unity canvas. Do not modify the SDK/canvas to fabricate success. Retain CLI screenshots/logs and use native window input; verify Home, gameplay, result and return screens together with FSM logs in the window console. Re-establish screenshot/log baselines after refresh or export. Real payments, cloud and device acceptance remain separate.

The runner defaults `--timeout-seconds` to 1800 per Unity process. Timeout terminates only its own child and leaves lock files intact; timeout, interruption and mid-run preflight failures cannot pass.
