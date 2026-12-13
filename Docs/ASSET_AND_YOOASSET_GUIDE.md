# HCGF YooAsset, Subpackages & Mini-Game Font Guide

English | [简体中文](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)

Step-by-step production guide for graduating a game from HCGF's zero-asset procedural starter (`ProceduralSampleAssetService`) to real **YooAsset `2.3.x`** bundles, WeChat/Douyin virtual file-system caching, `<4 MB` first-package budgets, and WebGL CJK fonts.

---

## 1. Graduating from Procedural Starter to Real `YooAssetService`

The starter project overrides `GameLifetimeScope.RegisterCustomAssetBackend` so `Boot.unity` runs immediately on a fresh clone without binary prefabs. Once your real prefabs and audio exist:

1. Build or configure your YooAsset collector groups (Section 2 below).
2. Remove the `RegisterCustomAssetBackend` override in `GameLifetimeScope.cs`. Keep `GameConfigBootStep.Register(builder, Manifest)` in `ConfigureGame` to register the manifest and boot step independently. The counter uses procedural UI. Provide a matching asset or disable its menu when removing the prototype.
3. Assign `Assets/Settings/FrameworkSettings_App.asset` (for iOS/Android) or `FrameworkSettings_MiniGame.asset` (for WebGL Mini-Games) on `GameLifetimeScope` in `Boot.unity`.

---

## 2. Recommended YooAsset Collector Configuration

Align YooAsset's **AssetBundle Collector** window with [PROJECT_STRUCTURE.md](PROJECT_STRUCTURE.md) so `.cs` scripts and raw sub-assets under `Assets/Game/Art/` are never accidentally exposed as top-level addressable entries:

| Directory | `CollectorType` | `PackRule` | `AddressRule` | Tags | Purpose |
|---|---|---|---|---|---|
| `Assets/Game/Shared/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` or `AddressByFileName` | `boot;common` | Common popups, Toast, FlyingIcon prefab (`<4 MB` budget) |
| `Assets/Game/Data/Configs/Tables` | `MainAssetCollector` | `PackDirectory` | `Configs/Tables/<FileName>` | `boot` | `Configs/Tables/levels`, `Configs/Tables/shop` |
| `Assets/Game/Features/Home/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` | `boot` | First-screen Lobby UI (`UI/HomeView`) |
| `Assets/Game/Features/<Meta>/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` | `feature_<name>` | On-demand meta popups (`UI/ShopPopupView`, `UI/ResultPopupView`) |
| `Assets/Game/Features/Gameplay/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/GameplayHudView` / `UI/GameplayPausePopupView` / `VFX/<FileName>` | `feature_gameplay` | Combat HUD & pooled entities |
| `Assets/Game/Features/Gameplay/Levels` | `MainAssetCollector` | `PackSeparately` | `Levels/<FileName>` | `level_01`..`level_NN` | Per-stage prefab bundles |
| `Assets/Game/Features/Gameplay/Scenes` | `MainAssetCollector` | `PackTopDirectory` | `Scenes/<FileName>` | `level_01`..`level_NN` | Per-stage `.unity` scenes (**never check in Build Settings!**) |
| `Assets/Game/Art/Audio/BGM` | `MainAssetCollector` | `PackSeparately` | `Audio/Music/<FileName>` | `audio_bgm` | Streamed Vorbis music tracks |
| `Assets/Game/Art/Audio/SFX` | `MainAssetCollector` | `PackDirectory` | `Audio/Sfx/<FileName>` | `boot` or `feature_gameplay` | Short ADPCM sound effects |
| `Assets/Game/Art/Shaders` | `StaticAssetCollector` | `PackDirectory` | — | `boot` | Shared shader bundle preventing duplicate shader compilation across bundles |
| `Assets/Game/Art/Textures/Atlases` | `StaticAssetCollector` | `PackSeparately` | — | `boot` / `common` | Shared `SpriteAtlas` bundles |

> **Sub-Asset Rule**: Leave `Assets/Game/Art/{Models,Materials,Textures}` out of YooAsset collectors—YooAsset tracks their GUID dependencies automatically when referenced by Prefabs/Scenes/Atlases.

---

## 3. Plugging In WeChat & Douyin YooAsset File Systems

On WeChat and Douyin Mini Games, standard browser IndexedDB (`CreateDefaultWebRemoteFileSystemParameters`) cannot use native `wx.env.USER_DATA_PATH` / `ttfile://user` LRU caching. Import YooAsset's official **MiniGame** extension sample inside each isolated mini-game workspace and override `CreateYooParametersFactory()` in `GameLifetimeScope`:

```csharp
using HCGF.Assets;
using YooAsset;

public sealed class MiniGameYooParametersFactory : DefaultYooInitParametersFactory
{
    protected override InitializeParameters CreateWeb(AssetSettings settings)
    {
        var remote = CreateRemoteServices(settings);
#if HCGF_WECHAT_MINIGAME && HCGF_WECHAT_SDK_INSTALLED
        var packageRoot = $"{WeChatWASM.WX.env.USER_DATA_PATH}/__GAME_FILE_CACHE/yoo";
        return new WebPlayModeParameters
        {
            WebServerFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(packageRoot, remote),
        };
#elif HCGF_DOUYIN_MINIGAME && HCGF_DOUYIN_SDK_INSTALLED
        return new WebPlayModeParameters
        {
            WebServerFileSystemParameters = TiktokFileSystemCreater.CreateFileSystemParameters("yoo", remote),
        };
#else
        return base.CreateWeb(settings);
#endif
    }
}
```

Then in `GameLifetimeScope`:
```csharp
protected override IYooInitParametersFactory CreateYooParametersFactory() => new MiniGameYooParametersFactory();
```

---

## 4. Subpackage Streaming & Background Preload Strategy (`<3s` First Screen)

1. **Zero Boot Blocking on Mini-Games**: Keep `FrameworkSettings_MiniGame.assets.bootDownloadTags = []` and `downloadAllOnBootForApp = false` so `AssetsBootStep` only fetches the lightweight manifest and enters `HomeState` in `< 3s`.
2. **Idle Lobby Preloading**: In `HomeState.EnterAsync`, enqueue upcoming tags on `IPreloadService`:
   ```csharp
   _preload.EnqueueTags("feature_gameplay", $"level_{nextLevel:D2}");
   _preload.Resume();
   ```
3. **Pause During Gameplay**: In `GameplayState.EnterAsync`, call `_preload.Pause()` so CDN downloads never compete with frame time or audio streaming.

---

## 5. WebGL & Mini-Game CJK (Chinese) Font Best Practices

> **Critical WebGL Gotcha**: Unity WebGL **cannot** read OS system fonts directly, and Unity's built-in `LegacyRuntime.ttf` contains **zero Chinese/Japanese/Korean glyphs** (rendering `□□□` boxes).

Recommended production setup:
1. **Use TextMeshPro (`TMP_FontAsset`) for Production UI**:
   - Subclass `LocalizedTextViewBase` (in `HCGF.UI`) to create a `TmpLocalizedTextView` writing to `TMP_Text.text`, and subclass `ToastViewBase` (in `HCGF.Template.UI`) for your TMP Toast prefab.
2. **Keep First-Package Font Size `< 800 KB`**:
   - Generate a **Static `TMP_FontAsset`** containing your game's localization character set (extracted from `Assets/Game/Data/Configs/Localization/*.json` + digits + ASCII, typically `1,500–2,500` glyphs -> `~500 KB` atlas), placed in `Assets/Game/Art/Fonts/` as a `StaticAssetCollector` (`Tag: boot`).
   - For player nicknames / chat containing arbitrary characters, attach a secondary dynamic fallback font or use WeChat SDK's `WX.GetWXFont` callback to hydrate dynamic `Font` / `TMP_FontAsset` after entering `HomeState`.
