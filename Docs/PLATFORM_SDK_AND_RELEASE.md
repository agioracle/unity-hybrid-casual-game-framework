# Platform SDK Setup and Release Guide

[简体中文](PLATFORM_SDK_AND_RELEASE.zh-CN.md)

This guide covers syncing a main game to isolated platform target copies, installing per-platform SDKs, configuring `FrameworkSettings` overrides, mini-game WebGL settings, replacing development providers, and verifying release gates.

## Target copies and sync workflow

HCGF separates your **main game** (has `game-profile.json`, no platform SDKs) from per-platform **target copies** under `TargetPlatforms/{GameName}_{PlatformName}` (each marked by `.hcgf-profile.json`). Target copies keep platform-specific SDKs isolated so WeChat and Douyin never collide in one Unity project.

The folder prefix comes from **Game Name** (CLI `--name`), stored as `displayName` in `game-profile.json`. Chinese characters, spaces and underscores are preserved. Selecting all four platforms for `Orbit` produces this layout in the main game.

```text
TargetPlatforms/
├── Orbit_Android/
├── Orbit_iOS/
├── Orbit_WeChat/
└── Orbit_Douyin/
```

Start each sync from the main game. Reserve `IsolatedProjects/` for testing and verification.

1. In the main game, open **HCGF → Sync to Target Platforms**, select target platforms, and click **Sync All** (or run `python3 Tools/sync_profiles.py --add WeChat` from the shell). Close all target Unity Editors first; sync refuses to run if `Temp/UnityLockfile` exists.
2. Check `.hcgf/last-sync.json` (or the sync window) for per-target status (`verified`, `updated`, `removed`, and backup paths).
3. Open `TargetPlatforms/{GameName}_{PlatformName}` in Unity 2022.3.62f3. On first open, `PlatformSyncWindow.ApplyOnOpen()` applies the target's build profile and scripting defines automatically; wait for recompilation to finish.
4. Edit shared code, scenes, tables, and settings **only in the main game**, then run **Sync All** again. Sync overwrites or deletes managed shared files in target copies while preserving target-local SDK files.

If a sync is interrupted, close Unity and recover with `python3 Tools/sync_profiles.py --recover <Target>` (see [TROUBLESHOOTING.md](TROUBLESHOOTING.md)).

### Migrate existing platform copies

Close all target Editors and run **Sync All** from the main game. For `Orbit`, sync checks the platform marker and game ID, then moves the entire `IsolatedProjects/Profiles/WeChat` project to `TargetPlatforms/Orbit_WeChat`, including local SDKs and settings. Do not rerun **Create Game**.

Check each platform’s `action` and `output` in `.hcgf/last-sync.json`, then click **Open** in the sync window to use the new path. Other platforms continue syncing if one migration fails. See [Troubleshooting](TROUBLESHOOTING.md) for conflicts and interrupted syncs.

## Per-target SDK setup

Install each platform SDK **only** in its own target copy. Never install both WeChat and Douyin SDKs in the same Unity project.

| Target | Required Unity module & SDK | Automatic profile & package notes | Device acceptance path |
|---|---|---|---|
| **Android** | Android Build Support | IL2CPP, ARM64, Medium managed stripping. Clears mini-game defines. | Install release APK/AAB, upgrade over prior build, test background/resume. |
| **iOS** | iOS Build Support, Xcode | Medium managed stripping. Sets `iOSTargetOSVersionString` to `15.0` if lower. `IosPackageBuildProcessor` unlinks `com.hcgf.framework` from Xcode's native Frameworks phase. | Compile arm64 in Xcode, check signing, install on device, test StoreKit sandbox if IAP is enabled. |
| **WeChat** | WebGL Build Support, `Assets/WX-WASM-SDK-V2` (`Wx.asmdef` / `wx-runtime.dll`), `Assets/WebGLTemplates` | Single-threaded WebGL, High stripping, `HCGF_WECHAT_MINIGAME`. Sync rebinds stock Boot to `FrameworkSettings_MiniGame.asset`. | Confirm SDK detection, export mini-game, test in WeChat DevTools and on device. |
| **Douyin** | WebGL Build Support, `Packages/com.bytedance.starksdk` (`TTSDK.asmdef` / `com.bytedance.ttsdk.ref` / `ttsdk.dll`), local `Assets/Editor/StarkBuilderSetting.asset` | Single-threaded WebGL, High stripping, `HCGF_DOUYIN_MINIGAME`. Adds `com.unity.nuget.newtonsoft-json` `3.2.1`. Omits `com.bytedance.starksdk.unitytools` for TTSDK 6.2.0+. Rebinds stock Boot to `FrameworkSettings_MiniGame.asset`. | Confirm SDK detection and local Stark settings, export, test in Douyin DevTools and on device. |

When syncing WeChat or Douyin, if a donor project exists under `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame`, `Tools/sync_profiles.py` can provision the SDK inputs into a new target copy. Keep `StarkBuilderSetting.asset` and its `.meta` local to the Douyin copy; the main project supplies `Assets/Editor.meta`.

### Scripting defines

Managed automatically by [PlatformBuildMenu.cs](../Packages/com.hcgf.framework/Editor/PlatformBuildMenu.cs):

- **Target defines:** `HCGF_WECHAT_MINIGAME` or `HCGF_DOUYIN_MINIGAME` (set on WebGL when switching to that profile; cleared on Android/iOS).
- **SDK detection defines:** `HCGF_WECHAT_SDK_INSTALLED` and `HCGF_DOUYIN_SDK_INSTALLED` are synchronized automatically on WebGL whenever `Wx` / `wx-runtime.dll` or `TTSDK` / `com.bytedance.ttsdk.ref` / `ttsdk.dll` assemblies are detected. Do not force these defines manually—if missing, investigate the SDK import. Until an SDK is installed, Unity still opens the project using fallback services; always verify which adapter is active before interpreting test results.

### Mini-game WebGL and stripping settings

Switching to WeChat or Douyin configures WebGL `PlayerSettings` as follows:

| Setting | Value | Reason |
|---|---|---|
| Managed Stripping Level | `High` | Keeps initial package under the 4 MB budget. |
| Strip Engine Code | `true` | Removes unused Unity engine modules. |
| WebGL Exception Support | `ExplicitlyThrownExceptionsOnly` | Prevents Emscripten aborts in `UniTask` / `try-catch` without full overhead. |
| WebGL Compression Format | `Disabled` | WeChat/Douyin export tools apply their own compression. |
| WebGL Memory Size | `256` (MB) | Baseline initial heap size. |
| WebGL Data Caching | `false` | Mini-game file systems manage caching externally. |
| WebGL Threads Support | `false` | Mini-games run single-threaded; keep callbacks on the Unity PlayerLoop. |

Because Managed Stripping is `High`, every DI-resolved parameterized constructor must carry `[VContainer.Inject]` or `[UnityEngine.Scripting.Preserve]` directly on the constructor (not only on the class).

## FrameworkSettings presets and per-target overrides

Created games have two presets in `Assets/Settings/`:
- `FrameworkSettings_App.asset` (default on `Boot.unity`, used by Android and iOS)
- `FrameworkSettings_MiniGame.asset` (bound automatically by sync on WeChat and Douyin unless `Boot.unity` has a custom reference)

The Inspector inspects `Boot.unity` registrations in Edit Mode without starting Play Mode; use **Refresh Boot status** after manual scene or installer changes. See [HCGF.Editor README](../Packages/com.hcgf.framework/Editor/README.md) for the difference between **registered** and **selected** modules, and **Show all modules**.

### Configure a target override

To vary endpoints or ad unit IDs per platform without duplicating presets:

1. In the main game, select `FrameworkSettings_App.asset` (for Android/iOS) or `FrameworkSettings_MiniGame.asset` (for WeChat/Douyin).
2. Click **Create `<Target>` overrides** to create `Assets/Settings/Platforms/<Target>.asset` (`PlatformSettingsOverride`).
3. Configure override fields:
   - `targetFrameRate`: `0` inherits the base preset; any positive value overrides it.
   - Independent toggle groups: **Override Api** (`baseUrl`), **Override Cdn** (`hostServer`, `fallbackHostServer`), **Override Rewarded** (`rewardedAdUnitId`, `rewardedPlacements`), **Override Interstitial** (`interstitialAdUnitId`, `interstitialPlacements`). An unchecked group inherits the preset; a checked group replaces the entire group, including empty values.
4. Define business-required placements in the base preset (`requiredRewardedPlacements`, `requiredInterstitialPlacements`) and map platform unit IDs in each target override.
5. Save and run **Sync All**. Sync binds the override asset to the stock `Boot.unity` scope in the target copy, which applies it to a runtime copy without altering `gameId` or `save.integritySalt`. To restore inheritance, delete the override asset in the main game and sync again.

## Replacing development providers

Inspect `simulations` in `game-profile.json` and check for `Assets/Editor/Validation/DevelopmentAdapterGuard.cs`. While any development simulation is active, `DevelopmentAdapterGuard` (`callbackOrder = -1000`) aborts every non-Development build with `BuildFailedException`.

Before release:
1. Replace every mock/development provider (ads, IAP channel/verifier/authority, account authenticator, cloud save transport, account migration transport) with production implementations declaring `[ProductionAdapter]` for the target platform.
2. Remove `DevelopmentAdapterGuard.cs` only after all development providers in `game-profile.json` are replaced.
3. Replace the default `save.integritySalt` (`"hcgf-change-me-per-game"`) with a unique, nonblank project secret, and verify `gameId` matches `game-profile.json`.
4. Set `releaseAdsPolicy` and `releaseIapPolicy` to `RequireProductionAdapter` for store/mini-game releases (`AllowMockInRelease` emits a warning and must never be shipped).
5. Run **HCGF → Validate Mini-Game Assets**. `HcgfBuildPreprocessor` runs the same audit on every player build and fails Release builds on default salts, non-HTTPS production CDN URLs, incomplete ad placement mappings (banner IDs alone cannot pass), or non-production monetization/online adapters.

## Framework SDK verification (framework maintainers)

From an uninitialized framework checkout on macOS, use disposable copies for routine sample/creation checks (pass `--sdk-root <dir>` if `IsolatedProjects` is elsewhere, `--export` for a temporary mini-game export, or `--keep-project` to retain the workspace):

```sh
python3 Tools/verification/verify_sample.py --target wechat
python3 Tools/verification/verify_sample.py --target douyin
python3 Tools/verification/verify_sample.py --target ios
python3 Tools/verification/verify_creation.py --case generated --case workflow --case ios
```

For persistent isolated SDK verification workspaces (`IsolatedProjects/WeChatMiniGame` and `IsolatedProjects/DouyinMiniGame`, provisioned with their SDK and `Assets/MiniGameVerification/Editor` tests plus [Tools/verification/platforms/exporters](../Tools/verification/platforms/exporters)), use the reviewed sync flow in [Tools/verification/platforms/minigames.py](../Tools/verification/platforms/minigames.py). Pass `--target wechat` or `--target douyin` to narrow `check`, `plan-sync`, `test`, `validate`, or `export` (`apply-sync` always uses the targets recorded in the plan):

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check
python3 "$runner" plan-sync --plan /tmp/hcgf-review.json
# Review target, path, and before/after hashes (null "after" deletes a file).
# Use --keep-settings on plan-sync only when preserving existing isolated presets.
python3 "$runner" apply-sync --plan /tmp/hcgf-review.json
python3 "$runner" test
python3 "$runner" validate
python3 "$runner" export --fresh
```

`export --fresh` copies clean build inputs into a temporary workspace and saves exported mini-game artifacts under the new evidence directory so you can open them directly in WeChat or Douyin DevTools.

## Release gate checklist and evidence levels

Distinguish evidence levels explicitly when reporting readiness—lower levels never substitute for higher ones:

| Evidence level | What it proves | Cannot prove |
|---|---|---|
| **1. Local simulation / EditMode & PlayMode tests** | DI wiring, state machines, save atomicity, contract compliance | Real SDK callbacks, WebGL stripping, device memory |
| **2. Isolated SDK validation & batch export** | `MiniGameAssetValidator`, WebGL/iOS compilation, stripping, package output | Runtime ad fill, payment settlement, device performance |
| **3. Platform DevTools / Xcode inspection** | Export loads cleanly, capsule safe area, console/network errors | Low-end device memory, real store/channel billing |
| **4. Physical device & sandbox testing** | Cold start, save latency, background/resume, real ad/IAP/login flows | Store review approval |
| **5. Channel / store approval** | Production submission cleared for players | — |

### Pre-release checklist

- **Identity & integrity:** unique `save.integritySalt` (not default/empty), `gameId` matches `game-profile.json`, `DevelopmentAdapterGuard.cs` removed only after replacing all simulated providers, release credentials kept outside the repository.
- **Ads:** real platform unit IDs configured for all required placements, readiness/fill, cancellation, and duplicate callback handling verified on device. (Offline ad-only games do not need a purchase backend.)
- **In-app purchases:** authenticated owner binding, server-verified fulfillment, delayed approval, restore, retries, confirmation, refunds, and revocation tested in the platform sandbox. Auto-renewing subscriptions require a separate design.
- **Online & cloud:** platform login code exchange, credential refresh, same-platform device conflicts, guest import, account switch, and lost-response reconciliation verified against the real backend. Never import legacy balances into an authoritative economy without an explicit acceptance policy.
- **Mini-game runtime:** background/foreground transitions, capsule safe area, storage quotas, permission denial, weak network, low memory (`MemoryWarningEvent`), and process kill recovery verified on the converted package.
- **Performance budgets (measure on lowest supported device):**
  - Mini-game main package `< 4 MB`; cold first screen `< 3 s`.
  - Save snapshots tested at `64 KiB` (representative) and `256 KiB` (stress), fitting within `SnapshotStoreCapabilities.MaxRecordBytes` (`850 KiB` on mini-games) including both slots, migration data, and order history.
  - Synchronous save latency over `>= 100` real writes: `p95 <= 20 ms`, `p99 <= 40 ms`.
  - Recurring allocations and retained asset handles flat over 10 game loops after warm-up.

Record commit SHA, target platform, SDK and tool versions, artifact hash, device model, network condition, sample count, measured results, and unresolved risks for sign-off. See [TESTING.md](TESTING.md) for acceptance scenarios.

## Rules

- **Never put both WeChat and Douyin SDKs in one Unity project** because their WebGL templates, `.jslib` plugins, and exporters conflict.
- **Never edit shared files inside a target copy** because the next **Sync All** overwrites managed paths.
- **Never run batchmode or sync against an open Unity project** and never delete `Temp/UnityLockfile`.
- **Never ship mock providers or test IDs** and never treat local simulation or Editor tests as production release approval.
