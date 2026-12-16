# Where a change belongs

[简体中文](PROJECT_STRUCTURE.zh-CN.md)

Use the files in the table to identify the project before you edit it. Resolve `Assets/` paths from that Unity project. Run tool commands from the root that contains `Tools/`.

| Workspace | Identifying files | Write here |
|---|---|---|
| Framework root | `Tools/creation/host-seed.json` and creation wizard, no profile | Framework mechanisms, neutral startup inputs, tools and regression tests. |
| Reference game | `Samples/Packages/manifest.json` links both parent packages | Complete demonstrations, prefabs, sample policies, test data and assertions. |
| Main game | `game-profile.json` and `game-platforms.json` without a target marker | Shared game source, settings, authoring data and game tools. |
| Target copy | `IsolatedProjects/Profiles/<target>/.hcgf-profile.json` | Only target-owned SDK inputs and local build artifacts. |
| SDK verification project | `IsolatedProjects/WeChatMiniGame` or `DouyinMiniGame` | Provisioned SDKs, platform tests and exporters for framework QA. |

The host keeps only a camera in Boot and Unity metadata under `Assets/Game`. Preserve script, font, folder and configuration GUIDs in the [game templates](../Tools/creation/templates/Game). Create Game replaces scene contents while keeping the host scene GUID. It renders installers, assembly references and startup tests from the selection. JSON and Excel use the exporter to populate Core and Data. With `none`, both folders and the config boot step are omitted. The graph below describes initialized games.

## Follow one-way dependencies

```text
Assets/Game/Bootstrap       Game.Bootstrap
    ↓
Assets/Game/Features        Game.Features, optional Game.Gameplay
    ↓
Assets/Game/Core            Game.Core
    ↓
Assets/Template/Modules     selected HCGF.Template.* kits
    ↓
Packages/com.hcgf.framework HCGF.* runtime assemblies
```

These are dependency directions. Refer directly to the contracts a class consumes, and omit unused layers. `Game.Core` can be absent in no-table projects. If you need shared interfaces there, create the assembly and add explicit references. Keep independent features free of peer references even inside a shared asmdef.

- **Framework** — Runtime code lives under `Packages/com.hcgf.framework/Runtime/<Module>`, shared validation in `Editor/`, framework tests in `Tests/`. Keep concrete currencies, screens, level rules and references to Assets outside the package.
- **Kits** — Economy, Monetization, LiveOps, UI and Debug own reusable policies only where universal. Keep reward amounts, feature orchestration and pricing in Game. Preserve assembly boundaries, including the separate Entitlements assembly.
- **Game** — Put DI, entry, navigation wiring and table boot steps in `Bootstrap/`. Put contracts, shared events and configuration types in `Core/`. Keep generated files in `Core/Configs/Generated/` untouched.

## Place an individual feature

Create `Assets/Game/Features/<Name>/Scripts/` and `Prefabs/` as needed. A larger feature can add `Scripts/Core`, `Scripts/UI`, `Scripts/Entities`, `Scenes` or `Levels`. Move reused widgets to `Assets/Game/Shared/` when there is a second consumer. Project-only tools belong in an Editor-only assembly in `Assets/Game/Editor/`.

Enable only `Assets/Game/Scenes/Boot.unity` in Build Settings. After creation keep the camera and `GameLifetimeScope` in Boot. Load gameplay scenes through a registered `ISceneService`.

Put imported art in `Art/` and runtime tables in `Data/`. Keep original artwork in `Sources/ArtSource/` and table sources in `Sources/ConfigSource/`, outside Assets. Never add a `Resources` folder. When you move a Unity asset, move its `.meta` file with it.

Keep tests in `Tests/Editor/` or an EditMode test assembly and `Tests/PlayMode/`. Follow [the sample](../Samples/Assets/Game) for optional structure. Create Game generates Startup and its PlayMode tests.

## Maintain the tool boundary

`Assets/Editor/` builds as `HCGF.Project.Editor` without game dependencies. Creation is available before initialization. Platform sync belongs to the main game. Config tools depend on the selected mode. Keep `StarkBuilderSetting.asset` and its metadata in the Douyin copy.

- [create_game.py](../Tools/create_game.py), [sync_profiles.py](../Tools/sync_profiles.py) and [upgrade_game.py](../Tools/upgrade_game.py) are the public game operations. `creation/` owns the catalog, host hashes and code fragments. `common/` owns file transactions and SDK checks.
- `verification/` houses runners, fixed contracts, shared reporting and platform exporters. `tests/` owns tool tests, probes and composition fixtures. `reference_backend/` contains a local simulation. Sync excludes these framework tools while carrying custom game tools.
- When maintaining managed starter inputs, inspect the [seed list](../Tools/creation/host-seed.json) and [initialization transaction](../Tools/create_game.py). Review only intentional hash changes, then exercise a clean creation. Never refresh hashes to force custom files through initialization.

Keep caches, backups, exports, credentials and test databases out of source control. See [QA](TROUBLESHOOTING_AND_QA.md) for repeatable checks.
