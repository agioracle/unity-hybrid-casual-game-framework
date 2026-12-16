# HCGF Project Directory Structure Specification

English | [简体中文](PROJECT_STRUCTURE.zh-CN.md)

The root hosts neutral startup and creation tools. Full gameplay and directory examples refer to `Samples/Classic`. New projects create populated folders on demand and default to a settings table and startup text. See [Quickstart](QUICKSTART.md).

Built on the **HCGF Framework (UPM Package) + Game Template Feature Kits** three-tier architecture, this specification is tailored for **lean Hybrid-Casual teams (without a dedicated Technical Artist)** targeting **Native Mobile Apps (iOS/Android)**, **WeChat Mini Games**, and **Douyin Mini Games**.

---

### 1. Complete Directory Tree

```text
<GameProjectRoot>/
├── Sources/                              # [Outside Unity] Source assets (no .meta generated, fast platform switching)
│   ├── ConfigSource/                     # Design source tables (one format per game, JSON or Excel) & export scripts
│   │   ├── JSON/                         # schema.json, *.json, Localization/ (JSON mode)
│   │   └── Luban/                        # Tools/, luban.conf, Excels/ (Excel mode)
│   └── ArtSource/                        # Raw DCC source files (PSD / Blend / Max / AEP / uncompressed master audio)
│
├── Packages/
│   ├── manifest.json                     # UPM dependencies (YooAsset / VContainer / UniTask / R3.Unity / HCGF)
│   └── com.hcgf.framework/               # [Tier 1 Framework] Pure domain-agnostic UPM package (zero game logic)
│
├── Assets/
│   ├── Editor/                           # Editor-only project tools, independent of game assemblies
│   ├── Game/                             # [Tier 3 Concrete Game] Project-specific code & assets (90% of daily work)
│   │   ├── Bootstrap/                    # Root composition: GameLifetimeScope, GameEntry, GameFlowNavigator
│   │   ├── Core/                         # Cross-feature contracts (shared interfaces, events, constants)
│   │   │   └── Configs/
│   │   │       └── Generated/            # Auto-generated C# config schemas (never hand-edit)
│   │   ├── Scenes/
│   │   │   └── Boot.unity                # [ONLY scene in Build Settings] Minimal boot scene (Main Camera + GameLifetimeScope)
│   │   ├── Data/                         # [In-Package Configs] Replaces Resources/ with zero async IO overhead
│   │   │   ├── ConfigManifest.asset      # Unified config manifest SO (auto-refreshed by editor tool, assigned on GameLifetimeScope)
│   │   │   └── Configs/
│   │   │       ├── Tables/               # Exported numeric tables (*.json / *.bytes / *.asset)
│   │   │       └── Localization/         # Exported localization tables (loc_en.json / loc_zh.json)
│   │   ├── Art/                          # [Art Sub-Assets · Never loaded directly as MainAssets]
│   │   │   ├── Models/                   # FBX / Mesh / AnimationClip
│   │   │   ├── Materials/                # Material / Shader
│   │   │   ├── Textures/                 # Loose sprites for SpriteAtlases & model textures
│   │   │   └── Audio/                    # Compressed SFX (ADPCM) & BGM (Vorbis)
│   │   ├── Shared/                       # [Shared Entry Assets · Sibling to Features · Tag: boot/common]
│   │   │   ├── Scripts/                  # Shared UI widgets reused across features (e.g., ConfirmPopup)
│   │   │   └── Prefabs/                  # Shared popups, Toast, FlyingReward prefabs, common fonts & base atlases
│   │   ├── Features/                     # [Vertical Feature Slices · Code + Feature Prefabs co-located · Zero peer refs]
│   │   │   ├── Home/                     # Lobby (Tag: boot, first-screen required)
│   │   │   │   ├── Scripts/              # HomeState / HomeView / HomePresenter
│   │   │   │   └── Prefabs/              # HomeView.prefab
│   │   │   ├── Gameplay/                 # Core gameplay (isolated Game.Gameplay.asmdef, zero meta UI coupling)
│   │   │   │   ├── Game.Gameplay.asmdef
│   │   │   │   ├── Scripts/              # Split coarsely into Core/ · Entities/ · UI/ when large
│   │   │   │   ├── Prefabs/              # Tag: feature_gameplay (HUD, pooled entities, gameplay VFX)
│   │   │   │   ├── Levels/               # [Option B: Level Prefab subpackages] Level_01.prefab..N (Tag: level_XX)
│   │   │   │   └── Scenes/               # [Option A: 3D/baked-lightmap scene subpackages · NEVER in Build Settings]
│   │   │   ├── Result/                   # Level outcome (Tag: feature_result: Scripts/ + Prefabs/)
│   │   │   ├── HeroUpgrade/              # Pure logic progression slice (Scripts/ only)
│   │   │   └── Shop/                     # Pluggable shop & IAP slice (Tag: feature_shop: Scripts/ + Prefabs/)
│   │   ├── Editor/                       # Optional game tools such as a level editor
│   │   └── Tests/                        # Game EditMode unit tests + PlayMode end-to-end regression tests
│   │
│   ├── Template/                         # [Tier 2 Feature Kits] Cross-project Hybrid-Casual monetization & LiveOps kits
│   │   ├── Modules/
│   │   │   ├── Economy/                  # String-ID inventory / offline energy regen
│   │   │   ├── Monetization/             # Ads / IAP / economy analytics bridge
│   │   │   ├── LiveOps/                  # Level progression / 7-day check-in / daily quests / offline earnings
│   │   │   ├── UI/                       # Toast / flying rewards / red-dot & localization widgets
│   │   │   └── Debug/                    # Dev-only GM overlay (0 bytes in Release)
│   │   └── Tests/
│   │
│   ├── Settings/                         # Multi-platform presets & engine settings (never under Resources/)
│   │   ├── FrameworkSettings_App.asset       # Native App preset
│   │   ├── FrameworkSettings_MiniGame.asset  # Mini-Game preset
│   │   ├── YooAsset/                         # YooAsset Collector config
│   │   └── Rendering/                        # URP Pipeline / Renderer assets
│   │
│   ├── ThirdParty/                       # Non-UPM third-party packages
│   ├── Packages/                         # NuGetForUnity managed libraries (e.g., R3)
│   ├── Plugins/                          # Native plugins (Android .aar / iOS .mm / WebGL .jslib)
│   └── link.xml                          # IL2CPP managed stripping whitelist
│
├── Tools/                                # CI/CD build & mini-game export scripts
├── ProjectSettings/
├── AGENTS.md                             # Engineering guide & hard constraints for AI agents and developers
└── .gitignore / .gitattributes           # Git LFS rules & Force Text / YAML merge conventions
```

---

### 2. Core Layering & Boundary Rules

#### 1. Scene Organization & Subpackage Strategy
| Scene Type | Path | In `Build Settings`? | Role & Packaging |
| :--- | :--- | :---: | :--- |
| **Boot Scene (Single)** | `Assets/Game/Scenes/Boot.unity` | **Yes (ONLY scene)** | Contains only `Main Camera` + `GameLifetimeScope`; keeps mini-game startup minimal and eliminates main-scene merge conflicts |
| **Gameplay / Level Scenes** | `Assets/Game/Features/Gameplay/Scenes/` | **No (STRICTLY FORBIDDEN)** | Packaged by YooAsset per scene and loaded/unloaded via `ISceneService` (`YooSceneService`) |

Choose per game genre (or mix):
- **Option A (Multi-`.unity` Scene Subpackages)**: Best for 3D games or levels with baked lightmaps / NavMesh. Place each level in `Assets/Game/Features/Gameplay/Scenes/Level_XX/` with tag `level_XX` and switch via `ISceneService.LoadSceneAsync(...)`.
- **Option B (Single Persistent Scene + Level Prefabs)**: Best for 2D puzzle/merge/casual 3D without baked lightmaps. Stay in `Boot.unity` and load `Assets/Game/Features/Gameplay/Levels/Level_XX.prefab` per level with millisecond transitions.

#### 2. In-Package Config Pipeline
```text
Sources/ConfigSource/ (one format per game, JSON or Excel source tables)
   │
   ├─[Export]──▶ Assets/Game/Core/Configs/Generated/*.cs        (Strongly-typed C# schemas in Game.Core)
   ├─[Export]──▶ Assets/Game/Data/Configs/{Tables,Localization}/(Exported .json / .bytes / .asset)
   └─[Refresh]─▶ Assets/Game/Data/ConfigManifest.asset           (Generated by Sources/ConfigSource/export_configs.py)
```
- `Assets/Resources/` is **strictly forbidden** (enforced by `MiniGameAssetValidator`).
- Features always read via `IConfigService.Get<T>()` and `ILocalizationService`.

#### 3. Art Sub-Assets vs. YooAsset Entry Assets
| Tier | Directory | In Unity? | Collected by YooAsset Directly? | Role |
| :--- | :--- | :---: | :---: | :--- |
| **Source Masters** | `Sources/ArtSource/` | No | No | Raw `.psd/.blend/.max` DCC masters (no `.meta`) |
| **Sub-Assets** | `Assets/Game/Art/` | Yes | No (pulled in automatically as dependencies) | FBX, Materials, loose Textures, AudioClips referenced by Prefabs/Atlases/Scenes; prevents cross-feature private art coupling |
| **Shared Entries** | `Assets/Game/Shared/Prefabs/` | Yes | **Yes (`Tag: boot` / `common`)** | Cross-feature popups, Toast, FlyingReward, common fonts & base atlases (strictly budgeted for `< 4 MB` mini-game main package) |
| **Feature Entries** | `Assets/Game/Features/<Name>/Prefabs/`<br>`Features/Gameplay/{Levels,Scenes}/` | Yes | **Yes (`Tag: feature_<name>` / `level_XX`)** | Feature UI prefabs, pooled gameplay entities, and levels; YooAsset Collector targets these folders directly (cleanly isolated from `.cs`/`.asmdef` and loose `Art/` assets) |

**Common Asset Placement Cheat Sheet** (create subfolders on demand — avoid empty placeholder folders):

| Asset Type | Recommended Path | YooAsset Collector Rule | Rationale |
| :--- | :--- | :--- | :--- |
| **Audio (`.wav/.mp3/.ogg`)** | `Assets/Game/Art/Audio/BGM/`<br>`Assets/Game/Art/Audio/SFX/` | `MainAssetCollector`<br>(BGM `PackSeparately`, SFX `PackDirectory`) | Loaded dynamically by address via `IAudioService`; centralizing under `Art/Audio/` simplifies compression audits and Collector rules |
| **Dynamic Icons (item/hero/shop `Sprite`)** | `Assets/Game/Shared/Icons/` (or `Shared/Sprites/`) | `MainAssetCollector` + `CollectSprite` | Loaded dynamically at runtime by config ID (e.g., `icon_coin`) rather than statically wired in prefabs |
| **Loose Sprites & `SpriteAtlas`** | Loose: `Assets/Game/Art/Textures/`<br>Atlases: `Assets/Game/Art/Textures/Atlases/` | Do **not** collect loose sprites; set `StaticAssetCollector` on Atlases | Prevents duplicating shared atlases across multiple feature bundles |
| **Fonts (`.ttf/.otf`, `TMP_FontAsset`)** | `Assets/Game/Art/Fonts/` (or `Shared/Fonts/` if hot-switched by language) | `StaticAssetCollector` (static refs) or `MainAssetCollector` (dynamic language fonts) | Isolated into a shared bundle so multi-MB CJK fonts are never duplicated |
| **Animations (`.anim`, `.controller`, `Timeline`)** | `Assets/Game/Art/Animations/` (or alongside FBX in `Art/Models/<Role>/`) | **Not collected directly** (pulled in via prefab dependencies) | Referenced by character/UI prefabs; co-locating with models simplifies art updates |
| **Shaders / Materials / `ShaderVariantCollection`** | `Assets/Game/Art/Shaders/`<br>`Assets/Game/Art/Materials/` | `StaticAssetCollector` + `PackDirectory` | Shared dependency bundle prevents duplicate shader compilation and size bloat on mini-games |
| **VFX Prefabs (`ParticleSystem`)** | Shared VFX: `Assets/Game/Shared/Prefabs/`<br>Gameplay VFX: `Assets/Game/Features/Gameplay/Prefabs/` | `MainAssetCollector` + `CollectPrefab` | Pooled dynamically via `IGameObjectPool` |
| **ScriptableObjects (`.asset`)** | Design data: `Assets/Game/Data/`<br>Global settings: `Assets/Settings/`<br>Feature-local params: `Features/<Name>/Data/` | Loaded via `ConfigManifest` or pulled in via prefab dependencies | Separates global numeric data, engine presets, and feature-scoped tuning assets |
| **Scenes, Lightmaps & NavMesh (`.unity`, `LightingData`, `NavMesh`)** | Boot: `Assets/Game/Scenes/Boot.unity`<br>Levels: `Assets/Game/Features/Gameplay/Scenes/Level_XX/` | Boot in `Build Settings`; levels via `MainAssetCollector` + `PackTopDirectory` | Gameplay/level scenes must NEVER be checked in `Build Settings` |
| **Global Engine Assets (`AudioMixer`, `URP Asset`, `VolumeProfile`, `InputAction`)** | `Assets/Settings/` (e.g., `Settings/Rendering/`, `Settings/Audio/`) | Pulled in by reference or kept in `Settings/` | Project-wide engine configuration independent of individual features |
| **Physics Materials / `RenderTexture`** | `Assets/Game/Art/Materials/` (or `Assets/Game/Shared/`) | Pulled in automatically via dependencies | Sub-assets bundled with referencing prefabs/scenes |

#### 4. Inside Each Feature Slice & Design Pattern Placement
- **Standard Feature (<= 6 scripts)**: Two-part layout `Scripts/` + `Prefabs/` (pure logic slices like `HeroUpgrade/` omit `Prefabs/`). Distinguish MVP roles via consistent suffixes (`*Model`, `*Service`, `*View`, `*Presenter`, `*State`) rather than creating single-file folders.
- **Large Feature (10+ scripts, e.g., `Gameplay/`)**: Group `Scripts/` coarsely into `Core/` (State, Session, UndoableCommand), `Entities/` (`IPoolable` pooled entities), and `UI/` (View + Presenter).
- **Promotion Rule**: Any Prefab or widget script reused by 2+ features MUST be promoted to `Assets/Game/Shared/` (sibling to `Features/`). Peer features never reference each other directly; communicate via `Assets/Game/Core/` contracts or `IEventBus` struct events.
- **WeChat / Douyin SDK Isolation**: Never import WeChat or Douyin SDKs into trunk `Assets/`; use isolated project directories or `git worktree`s per platform.

---

### 3. Assembly Definition (`.asmdef`) Dependency DAG

```text
Game.Bootstrap
   ├──▶ Game.Gameplay ──┐
   └──▶ Game.Features ──┼──▶ Game.Core (+ Shared) ──▶ HCGF.Template.* ──▶ HCGF.* (UPM Framework)
```

| Assembly | Path | Responsibility |
| :--- | :--- | :--- |
| **`Game.Core`** | `Assets/Game/Core/` | Cross-feature contracts, shared events, generated `Configs/Generated/` |
| **`Game.Gameplay`** | `Assets/Game/Features/Gameplay/` | Core gameplay & combat loop (zero dependency on meta UI) |
| **`Game.Features`** | `Assets/Game/Features/` (large meta systems may split `Game.Feature.<X>`) | Lobby, result, progression, shop, live-ops meta features |
| **`Game.Bootstrap`** | `Assets/Game/Bootstrap/` | Root composition (`GameLifetimeScope`, `GameEntry`, `GameFlowNavigator`) |
| **`HCGF.Project.Editor`** | `Assets/Editor/` | Creation, platform sync, config export and build checks. References only UniTask and HCGF.Editor |
| **`Game.Editor`** | `Assets/Game/Editor/` | Optional game-specific level and prefab editors |
| **`Game.Tests`** | `Assets/Game/Tests/Editor/` & `PlayMode/` | EditMode unit tests & PlayMode end-to-end regression tests |

---

### 4. Team Ownership & CI Guardrails

| Role | Primary Directories | Rules |
| :--- | :--- | :--- |
| **Tech Lead / Architect** | `Packages/com.hcgf.framework/`, `Assets/Template/`, `Assets/Game/{Bootstrap,Core,Shared}/`, `Assets/Game/Scenes/Boot.unity` | Guard architecture boundaries, boot budget, and validators |
| **Gameplay Engineer** | `Assets/Game/Features/Gameplay/` | Place high-frequency pooled entities in `Scripts/Entities/` via `IGameObjectPool`; no DI on entities |
| **Meta / UI Engineer** | `Assets/Game/Features/<Meta>/` | Passive `ViewBase` in `Prefabs/`; annotate DI constructors with `[Inject]` / `[Preserve]` |
| **Artist** | `Sources/ArtSource/`, `Assets/Game/Art/`, `Assets/Game/Shared/Prefabs/` | Keep raw DCC masters in `Sources/ArtSource/`, deliver sub-assets to `Assets/Game/Art/` |
| **Designer** | `Sources/ConfigSource/`, `Assets/Game/Data/`, `Assets/Game/Features/Gameplay/{Levels,Scenes}/` | Author tables in `Sources/ConfigSource/` and export to `Data/`; author levels per Prefab/Scene |

**Mandatory Engineering Guardrails**:
1. Enable `Force Text` + `Visible Meta Files`, with Git LFS rules in `.gitattributes`.
2. Run EditMode & PlayMode tests before merging to trunk.
3. Run `HCGF/Validate Mini-Game Assets` (enforced by `HcgfBuildPreprocessor`) before every build.
