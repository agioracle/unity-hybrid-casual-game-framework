# HCGF Quickstart Guide

English | [简体中文](QUICKSTART.zh-CN.md)

Get the HCGF framework, Feature Kits, and starter game running in **Unity 2022.3.62f3**, then learn the standard workflow for building features and switching between Native App, WeChat Mini Game, and Douyin Mini Game profiles.

---

## 1. Prerequisites & Opening the Project

1. Install **Unity 2022.3.62f3** (include **Android**, **iOS**, and **WebGL** build support modules as needed).
2. Open the repository root in Unity Hub (`ProjectSettings/ProjectVersion.txt` locks the version to `2022.3.62f3`).
3. Wait for UPM package resolution (`UniTask`, `VContainer`, `YooAsset`, `R3.Unity`, `Test Framework`).
   - Core `R3 1.3.1` NuGet DLLs are pre-bundled under `Assets/Packages/`, so fresh clones open with zero Safe Mode errors.

---

### Initialize this checkout

1. Start with a fresh framework checkout per game, Unity 2022.3.62f3 and Python 3.9+. In **HCGF → Create Game** enter a name (defaults to the directory name) and permanent ID. Under **Target Platforms**, select any combination of Android, iOS, WeChat and Douyin, or none.
2. Choose modules and JSON, Excel or no tables. Review dependencies and platform paths, then click **Initialize project**. Initialization runs once in place and preserves Git and custom files. Resolve modified starter files first. After recompilation, play `Assets/Game/Scenes/Boot.unity`. Replace the first window in GameEntry.cs.
3. Selected copies appear in `IsolatedProjects/Profiles/<platform>`. In **HCGF → Sync to Target Platforms**, view results, open a copy or add platforms. Close target Editors, then click **Sync All** to refresh all existing and newly selected targets. Failures are reported separately. Retry after resolving them. To return, switch to the main Editor window or open the main project in Unity Hub.
4. Edit shared files in the main project. Sync compares all Assets, Packages, ProjectSettings, Sources, Tools, profiles and standard documentation. It repairs missing files, updates changes and removes deleted managed files. SDK folders and caches local to each platform are retained. Managed edits made in a copy are backed up and replaced. Keep game identity, salts and purchase evidence stable.

Excel requires openpyxl 3.1.5 and .NET 10. Set HCGF_PYTHON and HCGF_DOTNET in Unity Hub's environment if needed. Use **HCGF → Config → Export Configs** or run `python3 Sources/ConfigSource/export_configs.py` then `--check` before sync. Replace simulations before release. See the [configuration tables and localization guide](CONFIG_PIPELINE.md).

### CLI, samples and upgrades

For the same workflow from a terminal, close Unity before initialization. Alternatively run the independent generator and upgrade CLI from an uninitialized framework checkout.

```sh
python3 Tools/init_game.py --id com.studio.game --platform Android --platform WeChat --module quests
python3 Tools/sync_profiles.py
python3 Tools/sync_profiles.py --add iOS
```

Preview and create a project, create independent examples or upgrade a closed ad game to a new copy. Keep IDs, salts, GUIDs and purchase evidence stable. Merge customized wiring manually if the upgrade stops.

```sh
python3 Tools/create_game.py --id com.studio.game --output ../MyGame --module ads --preview
python3 Tools/create_game.py --id com.studio.game --output ../MyGame --module ads
python3 Tools/create_sample.py merge com.studio.merge ../Merge
python3 Tools/create_sample.py levels com.studio.levels ../Levels
python3 Tools/upgrade_game.py ../MyGame --cloud
python3 Tools/upgrade_game.py ../MyGame --cloud --output ../Hybrid
```

Use `--config json|excel|none`, `--platform Android|iOS|WeChat|Douyin` and repeat `--module` with IDs from the [catalog](../Tools/game_modules.json). Upgrades copy Assets, Packages, ProjectSettings, Sources, the profile and standard documentation. Preserve any other top-level folders separately. Positional v1 starter commands remain supported.

### Pick a module combination

Run `python3 Tools/verify_combinations.py --list` for exact dependencies. Composition tests create separate projects containing only the selected modules.

| Need | Test cases |
| --- | --- |
| Boot alone or custom assets | `core`, `custom-assets` |
| Local progress or independent live events | `merge`, `liveops` |
| Ads alone or purchases alone | `iaa`, `iap` |
| Account and cloud saves without commerce | `online` |
| Ads, purchases, economy and cloud saves | `hybrid` |

Run `python3 Tools/verify_combinations.py --case iaa --case hybrid` to check dependencies on both sides of a migration. Preserve the game ID, owner namespace and historical saves. Verify account binding, legacy transaction reconciliation and pending order recovery separately before enabling sales. Omit `--case` for the full pre-merge matrix.

## 2. Independent Levels sample (run the levels command above first)

1. Open `Assets/Game/Scenes/Boot.unity` (the **only** scene in `Build Settings`, containing `Main Camera` + `Game.Bootstrap.GameLifetimeScope` — see [Assets/Game/README.md](../Samples/Classic/Assets/Game/README.md)).
2. Press **Play**:
   - **Home Lobby (`HomePresenter`)**: Observe live R3 currency balances (`Coins / Gems / Energy`), toggle **LANG: EN / ZH** (`ILocalizationService`), click **CLAIM DAILY BONUS** (`ICheckInService` + `IFlyingRewardService` + `IToastService`), upgrade hero power (`IHeroUpgradeService`), claim ready quests (`IQuestService` + `RedDotBadgeView`), or open the **Shop Popup** (`ShopPopupPresenter`).
   - **Gameplay (`GameplayState`)**: Spend 5 Energy to enter Boss combat; tap **ATTACK** (spawning pooled `FloatingDamageText` via `IGameObjectPool`) and test **UNDO MOVE** (`CommandHistory`).
   - **Result (`ResultPopupPresenter`)**: Watch a simulated **x3 Rewarded Ad** (`IMonetizationService.ShowRewardedAsync`), pass through post-level interstitial gating (`TryShowInterstitialAsync`), and return to Home.
   - **GM Debug Overlay**: Click the top-left `GM | 60 FPS` pill to invoke commands registered on `IDebugCommandRegistry` (`+500 Coins`, `+10 Energy`, `Win Current Level`, `Trigger LowMemory Trim`, `Reset All Saves`).

---

## 3. Run Unit & Integration Tests

Run StarterPlayTests for new projects. The full business tests live in Samples/Classic and run in isolated SDK projects.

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

## 5. Platform isolation

Each copy applies its build profile on opening. iOS targets at least 15. Douyin adds Newtonsoft Json 3.2.1. Install each mini-game SDK only in its own copy. A provisioned classic SDK workspace can supply the SDK on first creation. Regression workspaces remain separate. See the [platform guide](PLATFORM_SDK_AND_RELEASE.md).
