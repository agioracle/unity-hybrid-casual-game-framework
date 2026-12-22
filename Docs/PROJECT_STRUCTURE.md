# Project Structure

[简体中文](PROJECT_STRUCTURE.zh-CN.md)

Identify which HCGF workspace you are in, where each kind of code and asset belongs, and how assemblies and tools stay decoupled. Read this before creating files or running scripts.

## 1. Identify the workspace

Check the marker files at the project root before making any edits. Resolve `Assets/` paths relative to that Unity project, and run tool scripts from the root that contains `Tools/`.

| Workspace | Identifying files | Write here |
|---|---|---|
| Framework root | `Tools/creation/host-seed.json` and `Assets/Editor/Creation/`, no `game-profile.json` | Framework runtime/editor code, starter templates (`Tools/creation/templates/Game`), tools, and regression tests. |
| Reference game | `Samples/Packages/manifest.json` linking both parent local packages | Full demonstrations, example prefabs, sample policies, test data, and assertions. |
| Main game | `game-profile.json` (`platform: "Shared"`) and `game-platforms.json`, no `.hcgf-profile.json` | Shared game source, settings, authoring data (`Sources/`), and game-specific tools. |
| Target copy | `TargetPlatforms/{GameName}_{PlatformName}/.hcgf-profile.json` (overrides `game-profile.json`) | Only target-owned SDK files and local build outputs. |
| SDK verification project | `IsolatedProjects/WeChatMiniGame` or `IsolatedProjects/DouyinMiniGame` | Provisioned mini-game SDKs, platform tests, and exporters for framework QA. |

In the **framework root**, `Assets/Game` contains only the camera-only `Scenes/Boot.unity` and `.meta` files. Initialization replaces the scene contents while preserving the host scene GUID, renders installers and PlayMode tests from your module selection, and runs the config exporter for `json` or `excel`. With `--config none`, generator 2.3 keeps `Game.Core` for shared contracts and omits `Core/Configs/`, `Data/`, and config boot steps.

## 2. Directory layout

An initialized **main game** uses this top-level layout:

```text
Assets/
  AssetBundleCollectorSetting.asset  Shared YooAsset collector settings (keep the matching .meta)
  Editor/                      HCGF.Project.Editor (sync, Manage Modules, config, validation)
  Game/
    Art/                       Imported art assets (fonts, sprites, audio)
    Bootstrap/                 Game.Bootstrap (DI scope, entry, asset loader, boot steps)
    Core/                      Game.Core (contracts, events, Core/Configs/Generated/)
    Data/                      Exported runtime JSON tables and ConfigManifest.asset
    Editor/                    Optional game-specific Editor-only assembly
    Features/<Name>/           Game.Features (vertical slices: Scripts/, Prefabs/)
    Scenes/Boot.unity          Sole enabled build scene
    Shared/                    Widgets and helpers shared by 2+ features
    Tests/                     EditMode (Tests/Editor/) and PlayMode (Tests/PlayMode/)
  Settings/                    FrameworkSettings_App.asset, FrameworkSettings_MiniGame.asset, Platforms/
  Template/Modules/            Selected HCGF.Template.* kits only
Packages/
  com.hcgf.framework/          Framework package (Runtime/, Editor/, Tests/)
Sources/                       Authoring sources outside Assets/ (ConfigSource/, ArtSource/)
Tools/                         CLI scripts and creation/offline/ kit cache
.hcgf/                         Local backups, sync reports, transaction journals (git-ignored)
IsolatedProjects/             Isolated tests, SDK verification projects and logs
TargetPlatforms/              Synced target copies (git-ignored)
```

## 3. One-way dependency graph

```text
Assets/Game/Bootstrap        Game.Bootstrap
    ↓
Assets/Game/Features         Game.Features (optional Game.Gameplay)
    ↓
Assets/Game/Core             Game.Core
    ↓
Assets/Template/Modules      selected HCGF.Template.* kits
    ↓
Packages/com.hcgf.framework  HCGF.* runtime assemblies
```

Dependencies flow strictly downward. Reference only the contracts a layer uses, and omit unused layers.

- **Framework (`Packages/com.hcgf.framework/`)** — Generic runtime modules live under `Runtime/<Module>`, package validation under `Editor/`, and framework tests under `Tests/`. Never reference `Assets/Game` or `Assets/Template`, and keep game-specific currencies, screens, and level rules out of the package.
- **Kits (`Assets/Template/Modules/`)** — Reusable optional kits (`Economy`, `LiveOps`, `Monetization`, `UI`, `Debug`) stay independent of each other. Keep reward amounts, pricing, placements, and feature orchestration in `Assets/Game`. Preserve the separate `HCGF.Template.Entitlements` assembly under `Assets/Template/Modules/Monetization/Entitlements/`.
- **Game (`Assets/Game/`)** — `Bootstrap/` wires DI (`GameLifetimeScope`), `IGameEntry`, navigation, and boot steps. `Core/` holds shared interfaces, `IEventBus` struct events, and config types. `Features/` holds gameplay and UI slices.

## 4. Feature placement and asset separation

1. Put each feature under `Assets/Game/Features/<Name>/Scripts/` and `Prefabs/`. Larger features may subdivide into `Scripts/Core`, `Scripts/UI`, `Scripts/Entities`, `Scenes/`, or `Levels/`.
2. Avoid peer imports between features even inside the shared `Game.Features` assembly. Communicate through narrow `Game.Core` contracts or `IEventBus` struct events.
3. Move a widget or helper to `Assets/Game/Shared/` only when a second feature consumes it.
4. Keep `Assets/Game/Scenes/Boot.unity` as the only enabled scene in Build Settings (camera + `GameLifetimeScope`). Load gameplay scenes through `ISceneService`.
5. Keep imported art in `Assets/Game/Art/` and exported runtime tables in `Assets/Game/Data/`. Keep raw artwork in `Sources/ArtSource/` and table/localization sources in `Sources/ConfigSource/`, outside `Assets/`.
6. Place tests in `Assets/Game/Tests/Editor/` (EditMode) and `Assets/Game/Tests/PlayMode/` (PlayMode). See [Samples/Assets/Game/README.md](../Samples/Assets/Game/README.md) for a full multi-feature layout.

## 5. Tool boundaries

`Assets/Editor/` compiles as `HCGF.Project.Editor` with zero dependencies on `Game.*` assemblies:

- `Assets/Editor/Creation/` exists only in the framework root (removed during initialization).
- `Assets/Editor/ManageModulesWindow.cs` and `Assets/Editor/Platforms/PlatformSyncWindow.cs` belong to the main game (disabled in target copies).
- `Assets/Editor/Config/ConfigManifestRefreshTool.cs` is included when `configSource` is `json` or `excel`.
- `Assets/Editor/Validation/DevelopmentAdapterGuard.cs` is generated when any simulated module is active.
- `Assets/Editor/StarkBuilderSetting.asset` (and its `.meta`) belongs only in the Douyin target copy.

Under `Tools/`:

| Path | Role | Synced to target copies? |
|---|---|---|
| [create_game.py](../Tools/create_game.py), [manage_modules.py](../Tools/manage_modules.py), [sync_profiles.py](../Tools/sync_profiles.py), [upgrade_game.py](../Tools/upgrade_game.py) | Public game workflow CLIs | No |
| `Tools/creation/` | Module catalog, `host-seed.json`, starter templates, and `offline/` kit cache | No |
| `Tools/common/` | Atomic file transactions and SDK preflight checks | No |
| `Tools/verification/` | Framework verification runners, frozen contracts, and platform exporters | No |
| `Tools/tests/` | Python unit tests, probes, and combination fixtures | No |
| [Tools/reference_backend/](../Tools/reference_backend/README.md) | Local HTTP simulation backend | No |
| Custom game scripts under `Tools/` | Project-specific automation added by your game | Yes |

## Rules

- Never add a `Resources/` folder anywhere under `Assets/`; load assets through `IAssetService` (see [ASSET_AND_YOOASSET_GUIDE.md](ASSET_AND_YOOASSET_GUIDE.md)).
- Never hand-edit generated files under `Assets/Game/Core/Configs/Generated/`, `Assets/Game/Data/Configs/`, or `ConfigManifest.asset`; run the config exporter instead.
- Always move Unity `.meta` files together with their assets and preserve script/font/scene GUIDs in `Tools/creation/templates/Game`.
- Never rebaseline `Tools/creation/host-seed.json` to force customized files through initialization; review only intentional starter template changes and verify with `python3 -m unittest Tools.tests.test_host_skeleton -v`.
- Keep `.hcgf/`, `TargetPlatforms/`, `IsolatedProjects/`, caches, exports, credentials, and test databases out of version control.
- For verification workflows and CI checks, see [TESTING.md](TESTING.md).
