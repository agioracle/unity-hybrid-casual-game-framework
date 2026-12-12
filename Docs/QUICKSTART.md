# HCGF Quickstart Guide

English | [简体中文](QUICKSTART.zh-CN.md)

Get the HCGF framework, Feature Kits, and starter game running in **Unity 2022.3.62f3** in under 5 minutes, then learn the standard workflow for building features and switching between Native App, WeChat Mini Game, and Douyin Mini Game profiles.

---

## 1. Prerequisites & Opening the Project

1. Install **Unity 2022.3.62f3** (include **Android**, **iOS**, and **WebGL** build support modules as needed).
2. Open the repository root in Unity Hub (`ProjectSettings/ProjectVersion.txt` locks the version to `2022.3.62f3`).
3. Wait for UPM package resolution (`UniTask`, `VContainer`, `YooAsset`, `R3.Unity`, `Test Framework`).
   - Core `R3 1.3.1` NuGet DLLs are pre-bundled under `Assets/Packages/`, so fresh clones open with zero Safe Mode errors.

---

### Start with a counter

Open `Assets/Game/Scenes/Boot.unity` and choose **HCGF → Samples → Play Counter**. Click +1, stop and launch the menu again to verify persistence. This Editor-only path uses separate saves. Normal Play starts the full game.

Read `CounterEntry`, `CounterView`, `CounterPresenter` and `CounterModel`. Compare installed modules in [EditorSampleInstaller](../Assets/Game/Bootstrap/EditorSampleInstaller.cs).

### Pick a gameplay example

Launch from **HCGF → Samples** with Boot active. Each sample has its own saves. Ads use the Editor mock. All three examples omit purchases.

| Menu | Try it | Code to inspect |
| --- | --- | --- |
| Play Merge | Join two equal tiles in one row or column to reach 32. Try undo, redo and reopening | `MergeBoard` persists the board and keeps undo history within the session |
| Play Runner | Switch lanes to dodge red tiles. Checkpoints occur every five rows. Revive once per run with an ad | `RelayRun` commits the revive flag and ad proof together |
| Play Idle | Harvest flour, upgrade the mill and double the last harvest. Production caps at eight hours | `MillService` settles production at the old rate and pays for the upgrade in one batch |

### Pick a module combination

Run `python3 Tools/verify_combinations.py --list` for exact dependencies. The Editor menu selects registrations in the full checkout. Composition tests create separate projects containing only the selected modules.

| Need | Test cases |
| --- | --- |
| Boot alone or custom assets | `core`, `custom-assets` |
| Local progress or independent live events | `merge`, `liveops` |
| Ads alone or purchases alone | `iaa`, `iap` |
| Account and cloud saves without commerce | `online` |
| Ads, purchases, economy and cloud saves | `hybrid` |

Run `python3 Tools/verify_combinations.py --case iaa --case hybrid` to check dependencies on both sides of a migration. Preserve the game ID, owner namespace and historical saves. Verify account binding, legacy transaction reconciliation and pending order recovery separately before enabling sales. Omit `--case` for the full pre-merge matrix.

## 2. Run the Built-in Hybrid-Casual Starter Game (2 Minutes)

1. Open `Assets/Game/Scenes/Boot.unity` (the **only** scene in `Build Settings`, containing `Main Camera` + `Game.Bootstrap.GameLifetimeScope` — see [Assets/Game/README.md](../Assets/Game/README.md)).
2. Press **Play**:
   - **Home Lobby (`HomePresenter`)**: Observe live R3 currency balances (`Coins / Gems / Energy`), toggle **LANG: EN / ZH** (`ILocalizationService`), click **CLAIM DAILY BONUS** (`ICheckInService` + `IFlyingRewardService` + `IToastService`), upgrade hero power (`IHeroUpgradeService`), claim ready quests (`IQuestService` + `RedDotBadgeView`), or open the **Shop Popup** (`ShopPopupPresenter`).
   - **Gameplay (`GameplayState`)**: Spend 5 Energy to enter Boss combat; tap **ATTACK** (spawning pooled `FloatingDamageText` via `IGameObjectPool`) and test **UNDO MOVE** (`CommandHistory`).
   - **Result (`ResultPopupPresenter`)**: Watch a simulated **x3 Rewarded Ad** (`IMonetizationService.ShowRewardedAsync`), pass through post-level interstitial gating (`TryShowInterstitialAsync`), and return to Home.
   - **GM Debug Overlay**: Click the top-left `GM | 60 FPS` pill to invoke commands registered on `IDebugCommandRegistry` (`+500 Coins`, `+10 Energy`, `Win Current Level`, `Trigger LowMemory Trim`, `Reset All Saves`).

---

## 3. Run Unit & Integration Tests

1. Open **Window -> General -> Test Runner**.
2. Run **EditMode** tests (`HCGF.Tests`, `HCGF.Template.Tests`, and `Game.Tests`).
3. Switch to **PlayMode** and run `BootScene_EndToEnd_FullHybridCasualLoop` (`Game.Tests.PlayMode`) to verify the full boot-to-gameplay loop automatically.

---

## 4. Build Your Own Game on HCGF

### Step A: Configure Your Root `LifetimeScope` (`Assets/Game/Bootstrap/`)

Subclass `FrameworkLifetimeScope` in `Boot.unity` and assign a `FrameworkSettings` asset (create presets via **HCGF -> Create Preset FrameworkSettings Assets**):

```csharp
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Save;
using HCGF.Template.DebugTools;
using HCGF.Template.Economy;
using HCGF.Template.LiveOps;
using HCGF.Template.Monetization;
using HCGF.Template.UI;
using HCGF.UI;
using VContainer;

public sealed class MyGameLifetimeScope : FrameworkLifetimeScope
{
    protected override void ConfigureGame(IContainerBuilder builder)
    {
        // 1. Install only the policy-free Template Feature Kits your game needs
        new EconomyInstaller().Install(builder);
        new MonetizationInstaller().Install(builder);
        new CheckInInstaller(new CheckInSettings { cycleDays = 7 }).Install(builder);
        new QuestInstaller(new QuestSettings()).Install(builder);
        new TemplateUIInstaller().Install(builder);
        new DebugToolsInstaller().Install(builder);

        // 2. Register persistent Models, direct Domain Services, MVP Windows, States, and IGameEntry
        builder.RegisterSaveable<MyHeroModel>();
        builder.Register<MyHeroService>(Lifetime.Singleton).As<IMyHeroService>();
        builder.RegisterWindow<MyLobbyPresenter>(new UIWindowConfig("UI/MyLobbyView", UILayer.Screen) { Fullscreen = true });
        builder.RegisterState<MyLobbyState>();
        builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}
```

### Step B: Add Features Using Passive MVP + Domain Service + R3

1. **Model (`SaveableModel<TDto>`)**: Hold `[Serializable]` state + `R3.ReactiveProperty<T>`, expose `ReadOnlyReactiveProperty<T>` publicly, keep mutators `internal`, use `Mutate(data => ...)` for ordinary changes and one `SaveBatch` for related costs, claims and rewards, and declare a unique `SaveKey`.
2. **Domain Service**: Write plain C# methods (e.g., `bool TryUpgrade()`) for standard business logic—**do NOT create boilerplate `Command + Handler` pairs for normal UI actions**. Reserve `IUndoableCommand` for Undo/Redo and `AsyncCommandQueue` for serialized presentation sequences.
3. **View (`ViewBase`)**: Attach to a prefab root with `Canvas + GraphicRaycaster + CanvasGroup` and place interactive children inside a `SafeAreaFitter` container. Hold serialized widget references only—zero game logic.
4. **Presenter (`Presenter<TView>` / `Presenter<TView, TArgs>`)**: Annotate its constructor with `[UnityEngine.Scripting.Preserve]`, wire clicks in `OnBind()` (`.AddTo(Bindings)`), subscribe to model properties in `OnOpenAsync(...)` (`.AddTo(OpenBindings)`), and pass `OpenToken` to async calls.
5. **Peer Isolation**: Place cross-feature interfaces/events in `Assets/Game/Core/` so sibling folders under `Assets/Game/Features/` never reference each other directly.

For complete copy-pasteable code templates, see [Feature Development Cookbook](FEATURE_COOKBOOK.md).

---

## 5. Multi-Platform Switching & Isolated Mini-Game Workspaces

> **Important — Never Mix Mini-Game SDKs**: WeChat (`WX-WASM-SDK-V2`) and Douyin (`com.bytedance.starksdk`) SDKs conflict and **must never be imported into the same Unity project or committed to trunk `Assets/`**. Maintain isolated workspaces (`IsolatedProjects/WeChatMiniGame` and `IsolatedProjects/DouyinMiniGame`, synced via `Tools/sync_isolated_projects.sh` — see [Platform SDK & Release Guide](PLATFORM_SDK_AND_RELEASE.md)).

| Action | Unity Menu | Purpose |
|---|---|---|
| **Android / iOS App** | `HCGF -> Switch Profile -> Native App (Android / iOS)` | Sets IL2CPP, ARM64, Medium stripping, and clears mini-game defines. |
| **WeChat Mini Game** | `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)` | Sets `HCGF_WECHAT_MINIGAME`, High stripping, `ExplicitlyThrownExceptionsOnly`, 256 MB WASM heap. |
| **Douyin Mini Game** | `HCGF -> Switch Profile -> Douyin Mini Game (WebGL)` | Sets `HCGF_DOUYIN_MINIGAME` + WebGL mini-game settings; activates recorder & sidebar adapters when `TTSDK` is present. |
| **Pre-Build Guardrail** | `HCGF -> Validate Mini-Game Assets` | Audits IL2CPP DI constructors, DI boundary leaks, forbidden `Resources/`, `Build Settings` scenes, texture/audio budgets, and Release save salts. |

Next: [API & Event Cheatsheet](CHEATSHEET.md) · [Feature Development Cookbook](FEATURE_COOKBOOK.md) · [Architecture Guide](ARCHITECTURE.md)
