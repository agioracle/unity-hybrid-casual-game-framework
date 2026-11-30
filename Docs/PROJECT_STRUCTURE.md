# HCGF Game Project Directory Structure Specification

English | [简体中文](PROJECT_STRUCTURE.zh-CN.md)

This specification defines the recommended **modular, collaboration-friendly directory structure** for Unity Hybrid-Casual games built on **HCGF** (`Packages/com.hcgf.framework`) and its reusable **Game Template Feature Kits** (`Assets/Template`), targeting **Native Mobile Apps (iOS/Android)**, **WeChat Mini Games**, and **Douyin Mini Games**.

---

## 1. Complete Directory Tree

```text
<GameProjectRoot>/
├── Sources/                              # [Outside Unity] Raw source files that Unity must NOT import (no .meta, fast platform switches)
│   ├── ConfigSource/                     # Design spreadsheets (Excel / Luban schemas) & export scripts
│   └── ArtSource/                        # Raw DCC files (PSD / Blend / Max / AEP / uncompressed master audio)
│
├── Packages/
│   ├── manifest.json                     # UPM dependencies (YooAsset, VContainer, UniTask, R3.Unity, HCGF)
│   └── com.hcgf.framework/               # [Tier 1: Framework] Pure domain-agnostic UPM package (zero game logic)
│
├── Assets/
│   ├── Game/                             # [Tier 3: Concrete Game] Game-specific code & assets (90% of daily team work)
│   │   ├── Bootstrap/                    # Root composition: GameLifetimeScope, GameEntry
│   │   ├── Core/                         # Cross-feature contracts (shared events, constants, interfaces)
│   │   │   └── Configs/
│   │   │       └── Generated/            # Auto-generated C# config schemas from ConfigSource (never hand-edit)
│   │   ├── Features/                     # Vertical Feature Slices (one feature = one self-contained folder)
│   │   │   ├── Home/                     # HomeState / HomeView / HomePresenter
│   │   │   ├── Gameplay/                 # Core loop (Session, UndoableCommand, HUD, entity logic)
│   │   │   ├── Result/                   # ResultState / ResultPopupView / ResultPopupPresenter
│   │   │   ├── HeroUpgrade/              # Meta progression (Model / Service / View / Presenter)
│   │   │   └── Shop/                     # Shop & IAP packs (pluggable vertical slice)
│   │   ├── Scenes/
│   │   │   └── Boot.unity                # [ONLY scene in Build Settings] Minimal boot scene (Main Camera + GameLifetimeScope)
│   │   ├── Data/                         # [In-Package Config Data — No Hot-Update] Replaces Resources/, zero async I/O
│   │   │   ├── ConfigManifest.asset      # Central ScriptableObject holding config asset references (auto-updated on export)
│   │   │   └── Configs/
│   │   │       ├── Tables/               # Exported design tables (*.json / *.bytes / *.asset)
│   │   │       └── Localization/         # Exported localization tables (loc_en.json / loc_zh.json)
│   │   ├── Art/                          # [Unity-Imported Sub-Assets] Need Importer/GUID, referenced by Prefabs/Scenes/Atlases
│   │   │   ├── Models/                   # FBX / Mesh / AnimationClip
│   │   │   ├── Materials/                # Material / Shader
│   │   │   ├── Textures/                 # Source sprites for SpriteAtlas & model textures
│   │   │   └── Audio/                    # Compressed SFX (ADPCM) & BGM (Vorbis)
│   │   ├── Bundles/                      # [Runtime Loading Entrypoints] YooAsset Collector root (MainAssets only)
│   │   │   ├── Boot/                     # Tag: boot (First-screen essentials: HomeView, shared font/atlas, keep <4 MB)
│   │   │   ├── Common/                   # Tag: common (Shared popups, Toast, common UI widgets & VFX)
│   │   │   ├── Features/                 # Tag: feature_<name> (Per-feature UI prefabs & VFX)
│   │   │   │   ├── Home/
│   │   │   │   ├── Gameplay/
│   │   │   │   ├── Result/
│   │   │   │   └── Shop/
│   │   │   ├── Scenes/                   # [Scene Subpackages — NOT in Build Settings] 3D / baked-lighting .unity scenes
│   │   │   │   ├── Home_3D.unity         # Tag: scene_home
│   │   │   │   └── Level_01/             # Tag: level_01 (Level_01.unity + LightingData.asset)
│   │   │   └── Levels/                   # [Prefab Subpackages] 2D / light-3D level prefabs (Level_01.prefab..N)
│   │   ├── Editor/                       # Project-specific editor tools (config exporter, level validator, CI build entry)
│   │   └── Tests/                        # Game EditMode unit tests & PlayMode integration tests
│   │
│   ├── Template/                         # [Tier 2: Game Template Kits] Reusable hybrid-casual business modules
│   │   ├── Modules/
│   │   │   ├── Economy/                  # String-ID InventoryModel, Energy regen, EconomyService
│   │   │   ├── Monetization/             # NoAds entitlement, Rewarded/Interstitial/IAP, funnel analytics
│   │   │   ├── LiveOps/                  # Progression, 7-day Check-In, Event-driven Quests, Offline Earnings
│   │   │   ├── UI/                       # RedDotBadgeWidget, LocalizedTextWidget, Toast, FlyingReward bursts
│   │   │   └── Debug/                    # Dev-only GM / FPS / Memory overlay (0 bytes in Release)
│   │   └── Tests/
│   │
│   ├── Settings/                         # Project & multi-platform settings assets (never inside Resources/)
│   │   ├── FrameworkSettings_App.asset       # Generated via HCGF menu
│   │   ├── FrameworkSettings_MiniGame.asset  # Generated via HCGF menu
│   │   ├── YooAsset/                         # YooAsset Collector settings
│   │   └── Rendering/                        # URP Pipeline / Renderer assets
│   │
│   ├── ThirdParty/                       # Non-UPM third-party plugins (e.g., PrimeTween, art plugins)
│   ├── Packages/                         # NuGetForUnity managed DLLs (e.g., R3)
│   ├── Plugins/                          # Native plugins (Android .aar / iOS .mm / WebGL .jslib)
│   └── link.xml                          # Global IL2CPP managed stripping whitelist
│
├── Tools/                                # CI/CD scripts, mini-game batch export & upload automation
├── ProjectSettings/
├── AGENTS.md                             # AI coding assistant development guide & hard constraints
└── .gitignore / .gitattributes           # Git LFS & Force Text rules
```

---

## 2. Core Boundaries & Conventions

### 2.1 Scene Organization & Scene-Based Subpackaging
| Scene Category | Path | Included in `Build Settings` | Responsibility & Packaging |
| :--- | :--- | :---: | :--- |
| **Boot Scene (Single)** | `Assets/Game/Scenes/Boot.unity` | **Yes (ONLY scene)** | Contains only `Main Camera` + `GameLifetimeScope`. Keeps mini-game main subpackage tiny (`< 4 MB`) and eliminates scene merge conflicts. |
| **Business / Level Scenes** | `Assets/Game/Bundles/Scenes/` | **No (Strictly Forbidden)** | Packaged by YooAsset into per-scene subpackages and loaded/unloaded at runtime via `ISceneService` (`YooSceneService`). Putting them in `Build Settings` would force all levels into the main package. |

Choose either strategy (or combine both) depending on your game:
- **Strategy A — Multi-`.unity` Scene Subpackages** (recommended for 3D hybrid-casual games with baked Lightmaps, NavMesh, or per-level lighting): place each scene under `Assets/Game/Bundles/Scenes/Level_XX/` with tag `level_XX`, load via `ISceneService.LoadSceneAsync(..., LoadSceneMode.Single/Additive)` (which automatically calls `UnloadUnusedAsync()` to free previous level memory), and attach an optional child `LifetimeScope` per scene.
- **Strategy B — Single Persistent Scene + Level Prefab Subpackages** (recommended for 2D match/merge/puzzle or light 3D without baked lighting): stay in `Boot.unity` permanently and package levels as `Assets/Game/Bundles/Levels/Level_XX.prefab` for millisecond level swaps.

### 2.2 Config Data Pipeline (In-Package Mode — No Hot-Update)
```text
Sources/ConfigSource/ (Excel / Luban source files)
   │
   ├─[Export]─▶ Assets/Game/Core/Configs/Generated/*.cs           (Strong-typed C# schemas in Game.Core)
   ├─[Export]─▶ Assets/Game/Data/Configs/{Tables,Localization}/   (Exported .json / .bytes / .asset data)
   └─[Sync]───▶ Assets/Game/Data/ConfigManifest.asset             (Auto-populated reference manifest)
```
- **Zero `Assets/Resources/`**: Avoids Unity's global Resources lookup table overhead at boot and complies with `HCGF/Validate Mini-Game Assets`.
- **Future-Proof**: Game code reads configs exclusively through `IConfigService.Get<T>()`. Upgrading later to CDN or YooAsset config hot-update only swaps the `IConfigService` loader with zero business-code changes.

### 2.3 Three-Tier Art Asset Separation
| Tier | Directory | Imported by Unity | Loaded Directly by Path | Purpose |
| :--- | :--- | :---: | :---: | :--- |
| **Raw DCC Sources** | `Sources/ArtSource/` | No | No | `.psd`, `.blend`, `.max`, `.aep`, master audio. No `.meta` files; programmers do not need to sync. |
| **Unity Sub-Assets** | `Assets/Game/Art/` | Yes | No | Imported FBX, materials, shaders, textures/sprites for `SpriteAtlas`, compressed audio. Referenced by Prefabs/Scenes via GUID. |
| **Runtime Entrypoints** | `Assets/Game/Bundles/` | Yes | Yes | YooAsset Collector MainAssets (UI prefabs, scenes, level prefabs, atlases), tagged for boot/subpackage streaming. |

### 2.4 Vertical Feature Slices & Mini-Game SDK Isolation
- **Feature Slices**: Keep each feature's `Model`, `Service`, `View`, `Presenter`, and `State` together under `Assets/Game/Features/<FeatureName>/`. Peer features never reference each other directly; cross-feature communication uses `IEventBus` struct events or `Game.Core` contracts.
- **WeChat / Douyin SDK Isolation**: Never commit WeChat (`WX-WASM-SDK-V2`) or Douyin (`com.bytedance.starksdk`) SDKs into the main trunk `Assets/`. Maintain isolated export branches or `git worktree`s (e.g., `../<Game>-WeChat`, `../<Game>-Douyin`) with only one platform SDK per workspace; `PlatformBuildMenu` automatically syncs SDK defines and flags conflicts.

---

## 3. Assembly Definition (`.asmdef`) Dependency DAG

```text
Game.Bootstrap
   ├──▶ Game.Gameplay ──┐
   └──▶ Game.Features ──┼──▶ Game.Core ──▶ HCGF.Template.* ──▶ HCGF.* (UPM Framework)
```

| Assembly | Folder | Responsibility |
| :--- | :--- | :--- |
| **`Game.Core`** | `Assets/Game/Core/` | Shared contracts, cross-feature struct events, generated config schemas (`Configs/Generated/`). |
| **`Game.Gameplay`** | `Assets/Game/Features/Gameplay/` | Core loop & combat/puzzle logic (isolated from meta UI so UI edits do not recompile gameplay). |
| **`Game.Features`** | `Assets/Game/Features/` (split `Game.Feature.<X>` for large systems) | Home, Result, HeroUpgrade, Shop, and other meta features. |
| **`Game.Bootstrap`** | `Assets/Game/Bootstrap/` | Sole top-level composition root (`GameLifetimeScope` + `GameEntry`). |
| **`Game.Editor`** | `Assets/Game/Editor/` | Editor-only exporters, manifest sync, validators, and CI build scripts. |
| **`Game.Tests`** | `Assets/Game/Tests/` | EditMode unit tests and PlayMode integration tests. |

---

## 4. Team Collaboration & CI Guardrails

| Role | Primary Ownership (`CODEOWNERS`) | Key Rules |
| :--- | :--- | :--- |
| **Tech Lead / Architect** | `Packages/com.hcgf.framework/`, `Assets/Template/`, `Assets/Game/Bootstrap/`, `Assets/Game/Core/`, `Assets/Game/Scenes/Boot.unity` | Guard architecture boundaries, boot scene cleanliness, and build guardrails. |
| **Gameplay Engineer** | `Assets/Game/Features/Gameplay/` | Use `IGameObjectPool` for high-frequency entities; avoid DI/CommandBus overhead in hot loops. |
| **Meta / UI Engineer** | `Assets/Game/Features/<Meta>/` | Keep Views strictly Passive; annotate parameterized DI constructors with `[Inject]` / `[Preserve]`. |
| **Art / Tech Art** | `Sources/ArtSource/`, `Assets/Game/Art/`, `Assets/Game/Bundles/` | Keep raw DCC files in `Sources/ArtSource/`; run `HCGF/Validate Mini-Game Assets` before committing. |
| **Game Designer** | `Sources/ConfigSource/`, `Assets/Game/Data/`, `Assets/Game/Bundles/{Scenes,Levels}/` | Edit tables in `Sources/ConfigSource/` and run one-click export; author levels as independent scenes/prefabs. |

### Mandatory Pre-Commit & Pre-Build Gates
1. Unity settings: `Asset Serialization = Force Text`, `Version Control = Visible Meta Files`, Git LFS enabled for binary art/audio/font assets.
2. All `EditMode` and `PlayMode` tests green before merging to trunk.
3. Zero errors from `HCGF/Validate Mini-Game Assets` and `HcgfBuildPreprocessor` (IL2CPP DI constructor check, Release default `integritySalt` check, texture Read/Write & size, PCM audio, and `Resources/` ban).
