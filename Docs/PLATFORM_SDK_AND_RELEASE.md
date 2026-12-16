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

Use **HCGF → Sync to Target Platforms → Sync All** for game copies under `IsolatedProjects/Profiles/<platform>`. The separate paths and scripts below are for Classic regression.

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
python3 Tools/verify_minigames.py plan-sync --keep-settings --plan /tmp/hcgf-sync.json
# Review changes first; changed source/target inputs invalidate this plan
python3 Tools/verify_minigames.py apply-sync --plan /tmp/hcgf-sync.json
python3 Tools/verify_minigames.py test
python3 Tools/verify_minigames.py validate
python3 Tools/verify_minigames.py export --fresh
```

SDK regressions use the game under Samples/Classic with shared framework and kits. Use `--keep-settings` to preserve existing platform settings and save salts. Review settings migrations separately. `--fresh` copies the project into a new verification folder to avoid cached WASM. Read output in report.json for the actual build path.

Select one platform with `--target wechat|douyin`. The runner checks Unity version, Editor ownership, SDK isolation and sync paths; it never deletes locks or stops user Editors. A stale lock is left for Unity to handle only after both process and open-file checks rule out an owner. Missing XML, zero tests, skipped tests and failures cannot pass. JSON reports and logs live in `IsolatedProjects/VerificationLogs/`. PlayMode uses injected temporary storage without clearing device PlayerPrefs; dedicated adapter tests cover SDK storage. SDK exports have separate reports; developer-tool runtime checks still require separate acceptance.

---

### Verify generated projects

Run `python3 Tools/verify_generated_platforms.py --export`. This copies each provisioned SDK separately into a new economy and quests project. It applies the generated profile, runs SDK tests, PlayMode and asset checks, then exports locally. Evidence is under `IsolatedProjects/Generated-*/IsolatedProjects/VerificationLogs`. Use `--target wechat` or `--target douyin` for one platform. New Douyin projects pin Newtonsoft Json 3.2.1 for the tested SDK editor tools on first import.

With iOS Build Support and Xcode installed, run `python3 Tools/verify_ios_project.py` to export and compile an unsigned arm64 Release application. New iOS projects target at least iOS 15 because Xcode 27.1 rejects Unity 2022's iOS 12 default. The iOS postprocessor unlinks the managed HCGF source package if Unity misidentifies it as a native framework. It leaves native frameworks and files on disk intact. No installation, signing or upload is performed.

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

See the [QA guide](TROUBLESHOOTING_AND_QA.md) for Unity-canvas interaction troubleshooting and evidence collection.

The runner defaults `--timeout-seconds` to 1800 per Unity process. Timeout terminates only its own child and leaves lock files intact; timeout, interruption and mid-run preflight failures cannot pass.


## Support scope and release gates

This records the verification baseline on 2026-12-08, not production approval. Production identity/cloud and payment providers remain unselected. Missing environments remain Blocked/NotRun; relabeling commitments as experimental does not remove release requirements.

Pinned dependencies: Unity 2022.3.62f3, UniTask 2.5.10, VContainer 1.17.0, YooAsset 2.3.18, R3 NuGet 1.3.1 and R3.Unity Git commit `a8d5fb3c2d0afd124223084e94c9e0ee73497510`. `Tools/verify_dependencies.py` checks manifest/lock agreement, full Git hashes, NuGet and key GUIDs. Upgrades require behavior and serialization impact review.

| Scope | Local evidence | Still required before release |
|---|---|---|
| Core / minimal Bootstrap | Physically trimmed project compiles and boots without UI/Config/Network implementations | Target IL2CPP and device validation |
| IAA | No purchase/login/cloud initialization; trimmed project passes | Production ad configuration/provider and device behavior |
| IAP-only | No ad implementation; separate entitlements and purchases pass | Selected store ownership, recovery, confirmation and refund sandbox |
| LiveOps | No UI dependency; independent composition passes | Game rules and target-device acceptance |
| Hybrid | Local faults and real HTTP/SQLite cloud/migration/purchase/authority integration | Production authentication/backend, devices, historical asset admission and order reconciliation |
| WeChat / Douyin mini games | Separate SDK projects, tests, asset guards, High Stripping exports and IDE interaction | Real-device networking/lifecycle/minimum performance and commercial capabilities |
| Native iOS / Android | Shared kernels and SDK-free compositions; no native release/store acceptance | Toolchains, production SDKs, devices and store sandboxes |
| Subscription auto-renewal | Not an implemented commitment | Separate renewal, grace-period, revocation and platform protocol design |

Source and isolated Unity CI have passed: 213 EditMode, 4 PlayMode and 27 HTTP protocol checks per platform, five physical compositions, asset/DI and contract checks, and High Stripping exports. The 34 backend tests include 10 independent-process HTTP scenarios covering disconnect, restart, refunds and idempotent recovery. Version and remote evidence links are in the [API baseline](../Tools/contracts/api-baseline.json); compatibility policy is in the [architecture guide](ARCHITECTURE.md). CI establishes simulated integration behavior, not real-provider certification.

Developer tools verified Home→Gameplay→Result→Home on both platforms, plus WeChat attack/pause/resume. WeChat showed 0 errors / 17 warnings; Douyin had no new errors and 10 existing startup/graphics warnings. Douyin pause has not passed acceptance. IDE interaction and CI exports are separate evidence: successful export cannot replace interaction, device or store acceptance.

Before release, integrate real login-code exchange and credential refresh; verify store ownership, delayed approval, recovery/confirmation, refunds/revocation and historical-order mapping. Complete cross-device migration/cloud/authority checks and platform callback-thread acceptance. Historical IAA assets need explicit admission/conversion policy before entering authoritative economics. Auto-renewing subscriptions are not implemented. Replace starter salts, ad IDs and production configuration. Only installed capabilities impose their corresponding release gates; IAA does not need a purchase backend.

### Capacity and performance budgets

These are candidate targets. Minimum devices, operating systems and platform runtimes are unspecified, so they are neither measured results nor frozen budgets. Declare supported hardware and network conditions after measurement.

| Metric | Candidate budget/rule | Measurement |
|---|---|---|
| Business snapshot | 64 KiB representative synthetic sample; target ≤256 KiB | Serialization/signing/real persistence/peak allocations; permanent order growth needs capacity alerts and backend archival policy |
| Individual stored record | Never exceed selected `SnapshotStoreCapabilities.MaxRecordBytes` | Reject before state installation/channel dispatch; count A/B/import/owner records against total platform quota |
| Synchronous/pause save | Minimum-device p95 ≤20 ms, p99 ≤40 ms | ≥100 actual platform writes; cached readback or Editor averages do not qualify |
| UI/state GC | No extra allocation in warmed routine Tick; macro-transition leases return to baseline | Ten full cycles; pools/scenes/UI/audio/assets and peak memory |
| Shutdown | Drain accepted work; retain ownership on fault | Default FSM exit deadline 10 s, entry 60 s, explicitly configurable; OS termination cannot guarantee async drainage |
| Package/startup | Project main-package target <4 MB; minimum-device cold first-screen target <3 s | Final platform subpackage/CDN output and device timing; raw WASM total size is not main-package size |

Reports record platform, source/dependency/tool versions, artifact hashes, device/network, sample counts and percentiles. Simulated storage, Editor averages, internal mocks and Blocked/NotRun results cannot approve production release.
