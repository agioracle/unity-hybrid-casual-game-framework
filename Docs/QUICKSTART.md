# HCGF Quickstart Guide

English | [简体中文](QUICKSTART.zh-CN.md)

Get the HCGF framework and Game Template running in **Unity 2022.3.62f3** in under 5 minutes, then learn how to scaffold your first game feature and switch between Native App, WeChat Mini Game, and Douyin Mini Game builds.

---

## 1. Prerequisites & Opening the Project

1. Install **Unity 2022.3.62f3** (with **Android**, **iOS**, and **WebGL** build support modules as needed).
2. Open the repository root folder in Unity Hub (`ProjectSettings/ProjectVersion.txt` locks the version to `2022.3.62f3`).
3. Wait for UPM package resolution (`UniTask`, `VContainer`, `YooAsset`, `R3.Unity`, `Test Framework`).
   - Core `R3 1.3.1` NuGet DLLs are pre-bundled under `Assets/Packages/`, so the project opens cleanly without entering Safe Mode.

---

## 2. Run the Built-in Hybrid-Casual Sample (2 Minutes)

1. In Unity, create a new empty scene (`File -> New Scene`).
2. Create an empty `GameObject` named `Bootstrap` and attach the component **`HCGF.Sample.SampleLifetimeScope`** ([Assets/Sample/README.md](../Assets/Sample/README.md)).
3. Press **Play**:
   - **Home Lobby**: View live R3 currency balances, click **CLAIM DAILY BONUS** (watch the Red-Dot clear, Toast appear, and flying coins burst to the HUD), or **UPGRADE POWER**.
   - **Gameplay**: Spend 5 Energy to enter Boss combat; tap **ATTACK** and test **UNDO MOVE** (`CommandHistory`).
   - **Result Popup**: Watch the simulated **x3 Rewarded Ad** (`ClaimAdRewardCommand`), then continue through `HybridAdsGate` back to Home.
   - **GM Panel**: Click the top-left `GM | 60 FPS` pill to add coins/energy, skip levels, trigger low-memory trim, or reset saves.

---

## 3. Run EditMode Unit Tests

1. Open **Window -> General -> Test Runner**.
2. Switch to the **EditMode** tab and click **Run All**.
3. Both test suites (`HCGF.Tests` for Tier 1 Framework and `HCGF.Template.Tests` for Tier 2 Template Kits) will execute and pass.

---

## 4. Build Your Own Game on Top of Framework + Template

### Step A: Create Your Root `LifetimeScope`

Create a `Boot.unity` scene with one `GameObject` carrying your subclass of `FrameworkLifetimeScope`, and assign a `FrameworkSettings` asset (generate presets via **HCGF -> Create Preset FrameworkSettings Assets**):

```csharp
using HCGF.Bootstrap;
using HCGF.Core;
using HCGF.Core.Lifecycle;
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
        // 1. Pick only the Template Feature Kits your game needs
        new EconomyInstaller().Install(builder);
        new MonetizationInstaller().Install(builder);
        new LiveOpsInstaller().Install(builder);
        new TemplateUIInstaller().Install(builder);
        new DebugToolsInstaller().Install(builder);

        // 2. Register your MVP Windows, States, Models, Commands, and Entry
        builder.RegisterWindow<MyLobbyPresenter>(new UIWindowConfig("UI/MyLobbyView", UILayer.Screen) { Fullscreen = true });
        builder.RegisterState<MyLobbyState>();
        builder.Register<MyGameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}
```

### Step B: Add a Feature Using Passive MVP + Command + R3

1. **View (`MonoBehaviour`)**: Subclass `ViewBase` on a prefab with `Canvas + GraphicRaycaster + CanvasGroup`; expose buttons and labels only.
2. **Model (`SaveableModel<TDto>`)**: Hold `[Serializable]` state + `R3.ReactiveProperty<T>`, call `MarkDirty()` on mutation, and register via `builder.RegisterSaveable<T>()`.
3. **Command (`readonly struct` + Handler)**: Mutate models strictly inside `ICommandHandler<TCmd, TRes>` registered via `builder.RegisterCommandHandlers<THandler>()`.
4. **Presenter (`Presenter<TView>` or `Presenter<TView, TArgs>`)**: Wire `View` clicks into `Bindings`, subscribe to `Model` reactive properties in `OpenBindings`, and send commands via `ICommandBus`.

---

## 5. Multi-Platform Target Switching & Isolated Mini-Game Workspaces

> **Important — Do Not Mix Mini-Game SDKs in One Unity Project**: WeChat and Douyin Mini-Game SDKs conflict (WebGL templates, `.jslib` plugins, exporter scripts) and **cannot be imported into the same Unity project simultaneously**. Maintain isolated per-platform build workspaces (e.g., separate `git worktree`s or CI build clones) where each workspace imports only its target platform's SDK:
> - **WeChat Mini-Game SDK**: [Official Installation Guide](https://developers.weixin.qq.com/minigame/dev/guide/game-engine/unity-webgl-transform/Design/SDKInstaller.html)
> - **Douyin Mini-Game SDK**: [Official Installation Guide](https://developer.open-douyin.com/docs/resource/zh-CN/mini-game/develop/guide/game-engine/rd-to-SCgame/unity-game-access/install-connect/install-sdk)

Use the **HCGF** Unity top menu bar inside each target workspace:

| Target Platform | Menu Action | Notes |
|---|---|---|
| **Android / iOS App** | `HCGF -> Switch Profile -> Native App (Android / iOS)` | Configures IL2CPP, ARM64, Medium stripping; plug in AppLovin MAX / LevelPlay behind `IAdProvider`. |
| **WeChat Mini Game** | `HCGF -> Switch Profile -> WeChat Mini Game (WebGL)` | Sets `HCGF_WECHAT_MINIGAME`, High stripping, no WASM C++ exceptions, 256 MB memory. Install `com.qq.weixin.minigame` to activate `HCGF.Platform.WeChat`. |
| **Douyin Mini Game** | `HCGF -> Switch Profile -> Douyin Mini Game (WebGL)` | Sets `HCGF_DOUYIN_MINIGAME` + WebGL mini-game settings. Install `com.bytedance.starksdk` to activate `HCGF.Platform.Douyin` (including recorder & sidebar). |
| **Asset Compliance** | `HCGF -> Validate Mini-Game Assets` | Scans `Assets/` for Read/Write textures, `>2048px` textures, long PCM audio clips, and `Resources/` leftovers before exporting. |

Next, read [INTRODUCTION.md](INTRODUCTION.md) for the full documentation map or [ARCHITECTURE.md](ARCHITECTURE.md) for deep-dive diagrams and performance rules.
