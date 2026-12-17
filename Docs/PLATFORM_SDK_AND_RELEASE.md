# Deliver a game to a platform

[简体中文](PLATFORM_SDK_AND_RELEASE.zh-CN.md)

Record the game, target platform, build configuration and installed capabilities. Before release, collect test evidence for each selected capability on that configuration. Report framework regression results, developer tool checks, device tests and channel approval separately.

## A. Prepare a game target

1. In the initialized main game run **HCGF → Sync to Target Platforms → Sync All** with targets closed. Check `.hcgf/last-sync.json` for each result. Open the successful `IsolatedProjects/Profiles/{Android,iOS,WeChat,Douyin}` copy. On first open wait for profile application and recompilation.
2. Check that Boot references the matching `Assets/Settings/FrameworkSettings_App.asset` or `FrameworkSettings_MiniGame.asset`. Check game ID, project-specific integrity salt, environment endpoints and runtime adapters. Sync can replace or delete managed files. Keep shared changes in the main game.
3. Install only the SDK for that target in its copy. Keep release credentials outside the repository. A new copy can reuse the SDK from a matching project. Unity can open the project even when it uses fallback services. Check which adapter runs before you interpret the results.

| Target | Inspect | Acceptance path |
|---|---|---|
| Android | Android Build Support, IL2CPP, package identity and signing | Install release candidate, update over previous build, background and resume. |
| iOS | iOS Build Support, Xcode, deployment target 15.0+ in generated projects | Compile arm64, check signing, install on device and exercise store sandbox when needed. |
| WeChat | WebGL, `Assets/WX-WASM-SDK-V2`, `Wx.asmdef` | Check the WeChat profile and SDK detection, then export and open in WeChat tools. |
| Douyin | WebGL, `Packages/com.bytedance.starksdk`, `TTSDK.asmdef` | Check the Douyin profile, local Stark settings and SDK detection. Inspect the export in Douyin tools. |

The [profile code](../Packages/com.hcgf.framework/Editor/PlatformBuildMenu.cs) selects `HCGF_WECHAT_MINIGAME` or `HCGF_DOUYIN_MINIGAME`. The corresponding `HCGF_WECHAT_SDK_INSTALLED` or `HCGF_DOUYIN_SDK_INSTALLED` follows SDK detection. Investigate missing assemblies instead of forcing defines. Douyin copies use `Newtonsoft.Json` 3.2.1. The copier omits the separate UnityTools package for TTSDK 6.2.0 and later. Keep `StarkBuilderSetting.asset` and its .meta local. The main project supplies `Assets/Editor.meta`. Sync stops on a conflict with an unmanaged local copy.

Mini-games use High managed stripping, engine stripping and single-threaded WebGL. They use `ExplicitlyThrownExceptionsOnly` and 256 MB of initial memory. The build disables Unity compression and data caching. Keep Unity callbacks on the PlayerLoop.

Test the converted package. Check background and foreground transitions, the capsule safe area, storage quotas and permission denial. Test weak connections, low memory and process termination.

### Configure a target without duplicating the preset

1. In the initialized main project select `Assets/Settings/FrameworkSettings_App.asset` for Android or iOS, or `FrameworkSettings_MiniGame.asset` for WeChat or Douyin. The Inspector automatically checks Boot in Edit Mode. Use **Refresh Boot status** to retry. In a platform copy, select the preset used by Boot to review the effective read-only settings. See the [Inspector guide](../Packages/com.hcgf.framework/Editor/README.md) for the difference between selected modules and registered services. **Show all modules** exposes optional settings without installing services.
2. Use **Create WeChat overrides** or the matching target button. Save `Assets/Settings/Platforms/<target>.asset` and its Unity metadata in the main project. Frame rate 0 inherits the base value. An unchecked group inherits the preset. A checked group replaces the entire group, including empty values. API and CDN addresses, rewarded ads and interstitials are independent groups.
3. For example, add `revive` to **Required Rewarded Placements** in the MiniGame preset. Enable **Override Rewarded** in each target asset and map `revive` to that platform's unit ID. A default ID can satisfy a required placement. During release validation an installed ad service with required placements or `RequireProductionAdapter` must have valid IDs and complete, unique mappings per format. A banner ID alone cannot pass. Verify real ad readiness on each device.
4. Save and run **Sync All**. Sync binds the selected override to the stock scope in the target scene. Boot applies it to a private copy. The main scene, base settings, game ID and save salt stay unchanged. Remove the override in Unity and sync again to restore inheritance. A custom Boot reference is preserved. Resolve a conflicting binding explicitly before retrying.

For existing projects, update the framework package, the matching creation and sync tools and `Assets/Editor/Platforms/SettingsProfile.cs` with its metadata together. Merge local changes. Keep both existing presets, GUIDs, game profile and save salt. Without an override the previous settings remain active. Never rerun Create Game. The standard session game ID must match `game-profile.json`. Migrate existing saves before changing identity. SDK-specific files still belong in the target copy.

## B. Check framework SDK integration

Use an uninitialized checkout with the macOS Unity Hub editor. The dedicated, closed SDK projects are `IsolatedProjects/WeChatMiniGame` and `IsolatedProjects/DouyinMiniGame`. Provision the matching SDK plus `Assets/MiniGameVerification/Editor` tests and exporter for each. The [exporter sources](../Tools/verification/platforms/exporters) live outside runtime code. Never put both SDKs in one editor project.

For routine sample verification use disposable copies. Add `--sdk-root /path/to/parent` to select the directory containing `IsolatedProjects`. Add `--export` for a temporary mini-game export or `--keep-project` to retain the workspace. The iOS route exports and compiles an unsigned Release app.

```sh
python3 Tools/verification/verify_sample.py --target wechat
python3 Tools/verification/verify_sample.py --target douyin
python3 Tools/verification/verify_sample.py --target ios
python3 Tools/verification/verify_creation.py --case generated
python3 Tools/verification/verify_creation.py --case workflow
python3 Tools/verification/verify_creation.py --case ios
```

For persistent verification projects use a reviewed sync. Run these commands from the framework root. Use a unique plan filename for each review.

By default, the commands below target both platforms. For one platform, add `--target wechat` or `--target douyin` to `check`, `plan-sync`, `test`, `validate` and `export`. The `apply-sync` command uses the targets in the saved plan. A command-line target cannot narrow that plan.

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check
python3 "$runner" plan-sync --plan /tmp/hcgf-review.json
```

Inspect target, path and before/after hashes. A null after value deletes a file. The plan takes framework and kit code from the root, game, settings and link.xml from Samples. Generate with `--keep-settings` when retaining the two existing framework presets. Candidate CI compares the default plan without this flag. Resolve drift deliberately.

Only apply the exact authorized plan. Changed inputs require a new review. After tests and validation pass, `export --fresh` creates isolated build inputs and keeps builds under the new export report directory. Use its output path in the IDE.

```sh
python3 "$runner" apply-sync --plan /tmp/hcgf-review.json
python3 "$runner" test
python3 "$runner" validate
python3 "$runner" export --fresh
```

## C. Release decision

- Inspect `game-profile.json` simulations and [the build checks](../Packages/com.hcgf.framework/Editor/MiniGameAssetValidator.cs). Replace all active mock providers and test IDs before retiring DevelopmentAdapterGuard. Verify a non-development build uses the intended adapters. Reject default or empty integrity salts.
- Ads require real placements, readiness, cancellation and duplicate callback tests. An offline ad-only game does not require a purchase backend. Store builds require authenticated owner binding, verified fulfillment, delayed approval, restore, retries, confirmation, refunds and revocation in the selected sandbox. Auto-renewing subscriptions need a separate design.
- For online features verify platform login code exchange, credential refresh, same-platform device conflicts, guest import, account switches and lost responses against the actual backend. Never import legacy balances into an authoritative economy without an explicit acceptance policy.

### Candidate budgets to measure

Use the lowest supported device. Target a mini-game main package below 4 MB and cold first screen below 3 s. Measure 64 KiB representative and 256 KiB stress snapshots. Fit each record within `SnapshotStoreCapabilities.MaxRecordBytes` and budget for both slots, migration and order history. Over at least 100 real writes target synchronous save p95 ≤ 20 ms and p99 ≤ 40 ms. After warm-up inspect recurring allocations and retained handles over ten game loops.

Record commit, target, SDK and tool versions, artifact hash, device, network, sample count, results and unresolved risks. These budgets are targets. Only measured evidence can support sign-off. [QA scenarios](TROUBLESHOOTING_AND_QA.md).
