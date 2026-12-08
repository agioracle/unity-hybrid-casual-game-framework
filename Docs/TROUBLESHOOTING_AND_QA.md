# HCGF Troubleshooting & Cross-Role QA Checklist

English | [简体中文](TROUBLESHOOTING_AND_QA.zh-CN.md)

Fast-lookup diagnostic dictionary for **Engineers & AI Coding Agents**, paired with 1-page pre-commit/pre-release checklists for **Artists**, **Designers**, and **QA** on lean teams without a dedicated Technical Artist.

---

## 1. Engineering & AI Agent Troubleshooting Dictionary

| Symptom / Error Message | Root Cause | Exact Fix |
|---|---|---|
| `VContainerException: No such constructor` or `MissingMethodException` in WebGL / IL2CPP build | IL2CPP `ManagedStrippingLevel.High` stripped a DI service's parameterized constructor (`[Preserve]` on a `class` only keeps its default parameterless constructor!). | Annotate the **parameterized constructor directly** with `[UnityEngine.Scripting.Preserve]` or `[VContainer.Inject]`, and run `HCGF -> Validate Mini-Game Assets`. |
| `SaveableModel` properties always read as `0` / `false` / default values | State was read inside a constructor or `IInitializable.Initialize()`, **before** `SaveBootStep` (`BootOrder.Save = 300`) ran `ISaveService.LoadAll()`. | Read initial hydrated values inside `IGameEntry.OnBootCompletedAsync` or `Presenter.OnOpenAsync`, or subscribe reactively via `Observe()`. |
| `InvalidOperationException: Duplicate SaveKey '...' detected` | Two `SaveableModel<T>` classes returned the same `SaveKey` (often from copy-pasting a model file). | Assign a globally unique `SaveKey` (e.g., `"game.<feature_name>"`). Never rename keys that have already shipped to production. |
| `InvalidOperationException: Already continuation registered, can not await twice` | Two concurrent callers awaited a `UniTask<T>.Preserve()` (`MemoizeSource<T>`) before it completed. | Share in-flight async creation via `UniTaskCompletionSource<T>` + `.Task.AttachExternalCancellation(ct)` (as implemented in `UIService` and `GameObjectPool`). |
| WebGL crashes with Emscripten `abort()` / `RuntimeError: unreachable` on `UniTask` cancel or save check | `PlayerSettings.WebGL.exceptionSupport` was set to `None`, causing managed `OperationCanceledException` / `try-catch` to abort WASM. | Run `HCGF -> Switch Profile -> WeChat / Douyin Mini Game (WebGL)` to set `WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly`. |
| Chinese characters render as blank spaces or `□□□` boxes in WebGL Mini Games | Unity WebGL cannot fall back to OS fonts, and built-in `LegacyRuntime.ttf` has zero CJK glyphs. | Use a static subset `TMP_FontAsset` (+ optional `WX.GetWXFont` fallback) or assign a CJK font to `TemplateUISettings.customFont`. See [ASSET_AND_YOOASSET_GUIDE.md](ASSET_AND_YOOASSET_GUIDE.md). |
| Window opens visually, but buttons do not respond to clicks | 1. Custom `ViewBase` prefab root is missing `GraphicRaycaster` or `CanvasGroup`; or<br>2. A full-screen decorative `Image` above it left `raycastTarget = true`. | Ensure prefab root has `Canvas + GraphicRaycaster + CanvasGroup`, and uncheck `Raycast Target` on non-interactive images/texts. |
| `[HCGF] SDK Conflict Detected` error dialog or broken WebGL build | Both WeChat (`WX-WASM-SDK-V2`) and Douyin (`com.bytedance.starksdk`) SDKs exist in the same Unity project. | Keep trunk `Assets/` free of mini-game SDKs; sync to `IsolatedProjects/{WeChatMiniGame,DouyinMiniGame}` via `./Tools/sync_isolated_projects.sh`. |
| Headless Unity CLI fails with `"another Unity instance is running with this project open"` | Desktop Unity Editor holds a single-instance lock on the trunk directory. | Never run `-batchmode` against an open trunk directory; run CLI tests against `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame`. |

---

## 2. Non-Coder Collaboration Cards (Lean Hybrid-Casual Teams)

### 2.1 Artist Delivery Checklist (5 Rules Before Git Commit)
1. **Raw Masters Outside `Assets/`**: Put `.psd`, `.blend`, `.max`, `.aep`, and uncompressed `.wav` masters in `Sources/ArtSource/` — never inside `Assets/`.
2. **Sub-Assets vs Prefabs**: Import textures, materials, meshes, and compressed audio into `Assets/Game/Art/`; place reusable UI/VFX prefabs in `Assets/Game/Shared/Prefabs/` or `Assets/Game/Features/<Name>/Prefabs/`. Never create `Resources/` folders.
3. **Texture Budgets**: Disable **Read/Write Enabled**; clamp UI icons/sprites to `<= 1024px` and atlases/lightmaps to `<= 2048px`; trim transparent borders to reduce mobile overdraw.
4. **Audio Budgets**: Short SFX (`<= 2s`) -> `Decompress On Load` + **ADPCM**; long BGM (`> 2s`) -> `Streaming` (App) / `Compressed In Memory` (WebGL) + **Vorbis** (Force To Mono recommended for mini-games).
5. **UI Window Prefab Root**: Every window prefab root must carry `Canvas` + `GraphicRaycaster` + `CanvasGroup`, with top HUD bars placed inside a `SafeAreaFitter` child container.

### 2.2 Game Designer Checklist (Configs & Levels)
1. **Config Source of Truth**: Edit spreadsheets/JSON under `Sources/ConfigSource/`, run the export script, then click **`Game -> Refresh Config Manifest`** in Unity — never hand-edit files in `Assets/Game/Core/Configs/Generated/`.
2. **Zero-Code Currency/Item Expansion**: Add new currencies, keys, or shards by defining new string IDs in config tables (`EconomySettings.initialItems` / `ShopConfigTable`) without asking engineers to modify framework enums.
3. **Level Scene Safety**: Place level prefabs in `Features/Gameplay/Levels/` or level scenes in `Features/Gameplay/Scenes/`. **Never drag gameplay `.unity` scenes into `File -> Build Settings`** (that bloats the `< 4 MB` first package and fails the build guardrail).
4. **Live A/B Tuning Keys**: Document every `IRemoteConfigService` key default value alongside its baseline table value so offline players always get sane fallbacks.

---

## 3. QA Pre-Release Device & Mini-Game Acceptance Matrix

Run these **8 high-risk scenarios** on real iOS & Android devices (inside WeChat / Douyin apps and native APK/IPA) before signing off a release:

| # | Test Scenario | Pass Criteria |
|---:|---|---|
| 1 | **Cold Start & Weak-Network Retry** | Enters `HomeState` in `< 3s` on 4G/Wi-Fi; toggling airplane mode during boot retries cleanly without hanging at 0%. |
| 2 | **Swipe-Kill Persistence (`AppPauseEvent`)** | Claim daily check-in or upgrade hero, immediately background the app/mini-game and swipe-kill the host app; reopen and verify zero progress rollback. |
| 3 | **Rewarded Video Early Close vs Full Complete** | Closing a rewarded ad early grants **nothing** and restores BGM (`AudioListener.pause == false`); watching to completion grants the exact reward once. |
| 4 | **Post-Rewarded Interstitial Grace & `NoAds`** | Watching a rewarded ad resets interstitial cooldown (when configured) so player is not hit with back-to-back ads; purchasing `NoAds` suppresses all interstitials & banners immediately and across restarts. |
| 5 | **Capsule & Notch Safe Area** | On iPhone Dynamic Island / Notch and WeChat/Douyin Portrait mode, top-right capsule menu never overlaps currency counters, close buttons, or red-dot badges; returning from background (`OnShow`) preserves layout. |
| 6 | **Overnight Background Resume (`LiveOps`)** | Leave mini-game in background across daily reset time (or advance test server clock + background/foreground); Daily Check-In and Daily Quest red-dots refresh automatically without restarting. |
| 7 | **iOS Low-Memory Survival** | In a Development build, tap `GM -> [System] Trigger LowMemory Trim` 5 times during gameplay -> lobby transitions; zero missing sprites, zero audio mute lockups, and stable memory (`< 350 MB` on iOS mini-game). |
| 8 | **Platform-Specific Review Gates (Douyin & Release)** | On Douyin: Sidebar entry navigates to sidebar and unlocks reward upon sidebar relaunch; `< 3s` round handles recorder gracefully. On Release package: GM pill is completely absent and `Validate Mini-Game Assets` passes with `0` errors/warnings. |

## Snapshot persistence migration

The save service now requires a ready player session and a confirming snapshot store. Related claims/rewards must use a detached SaveBatch and check the three-state commit result; old raw-KV cloud adapters are rejected. Progress reset preserves commercial and recovery records. See the [Save module](../Packages/com.hcgf.framework/Runtime/Save/README.md) for recovery, import watermarks and test storage isolation. Domain API migration is still in progress.
