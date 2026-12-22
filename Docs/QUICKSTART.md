# Quickstart

[简体中文](QUICKSTART.zh-CN.md)

Get from a clean HCGF checkout to a working game, verify a live data edit, run the generated PlayMode test, and sync a platform project. Written for Unity developers new to HCGF and coding agents initializing a game.

To explore a complete reference game without creating a project, open [Samples](../Samples/README.md) directly in Unity **2022.3.62f3** and leave the framework root uninitialized.

## Key terms

- **Framework root**: an uninitialized checkout containing `Tools/creation/host-seed.json` and the creation wizard, with no `game-profile.json`. `Assets/Game` holds only a camera-only `Scenes/Boot.unity` and `.meta` files.
- **Main game**: an initialized copy with `game-profile.json` (`platform: "Shared"`) and `game-platforms.json`. Edit all shared code, assets, and tables here.
- **Target copy**: a Unity project under `TargetPlatforms/{GameName}_{PlatformName}` marked by `.hcgf-profile.json`. Shared files come from the main game. Platform SDKs and build outputs stay local to each copy.
- **Kit**: an optional feature module under `Assets/Template/Modules/<Kit>`.

## 1. Prepare a working copy

1. Copy or clone the framework into a separate directory with Git LFS enabled. Keep hidden files, `LICENSE`, Unity `.meta` files, `Packages/`, `Sources/`, and `Tools/`. Exclude `Library/`, `Temp/`, logs, `TargetPlatforms/`, and `IsolatedProjects/`.
2. Install Unity **2022.3.62f3** and the build support modules for your target platforms.
3. Install Python 3.9 or later (used by the creation, config, and sync tools). If Unity cannot find Python, set the `HCGF_PYTHON` environment variable to the interpreter path before starting Unity. Excel/Luban users also need `openpyxl==3.1.5` and `.NET 10` (`HCGF_DOTNET`); see [CONFIG_PIPELINE.md](CONFIG_PIPELINE.md).
4. Commit a clean revision before initialization so you can inspect generated changes.

## 2. Create a game (initialize once)

Initialization updates the current copy in place, replaces starter files, removes unselected kits from `Assets/Template/Modules/`, and caches verified kit sources under `Tools/creation/offline/`. Choose **one** method.

### Option A: Unity Editor wizard

Open the copy in Unity, wait for compilation, and open **HCGF → Create Game**.

1. **1 / 3    Project** — Set **Game Name** (1–80 characters, e.g. `Orbit`) and **Game ID** (permanent lowercase save ID, e.g. `com.studio.orbit`). Leave **Target Platforms** unchecked for now or select targets to create immediately. Click **Next**.
2. **2 / 3    Features** — Keep **Configuration** set to `JSON` and **Local services** set to `Tables And Localization`. Expand **Included framework** to inspect built-in modules. Check optional modules you need (see [MODULES.md](MODULES.md)); **Automatic dependencies** shows any extra modules required and why. Click **Preview**.
3. **3 / 3    Review** — Check the output path, **Local services**, **Platform copies**, **Your selection**, **Automatic dependencies**, **Shared template folders**, and simulation warnings. Click **Initialize project** and wait for Unity to recompile.

### Option B: Command line

Close Unity first (the CLI refuses to run while `Temp/UnityLockfile` exists). Run from the game copy root:

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

Append `--module <id>` for optional modules (for example `--module ads`) and `--platform <target>` (`Android`, `iOS`, `WeChat`, `Douyin`) to sync target copies immediately.

### What initialization writes

- `game-profile.json` (`platform: "Shared"`) and `game-platforms.json`.
- Generated startup code, `SelectionInstaller.cs`, `StarterPlayTests.cs`, and exported config data (for `json` or `excel`).
- `gameId` and a newly generated 64-character hex `integritySalt` in both `Assets/Settings/FrameworkSettings_App.asset` and `Assets/Settings/FrameworkSettings_MiniGame.asset`.
- Backups of replaced host files under `.hcgf/` and verified kit sources under `Tools/creation/offline/`.

## 3. Make your first visible change and run tests

1. Open `Assets/Game/Scenes/Boot.unity` and press **Play**. With JSON and Localization enabled, the startup view shows your product name and `Framework ready`. Stop Play.
2. Edit `Sources/ConfigSource/JSON/Localization/loc_en.json` and `Sources/ConfigSource/JSON/Localization/loc_zh.json`. Change the `value` of `startup.ready` in both files (keep `Sources/ConfigSource/JSON/settings.json` pointing to `startup.ready`).
3. Export and validate using **HCGF → Config → Export Configs** then **HCGF → Config → Validate Configs**, or run from the main game root:

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

4. Reopen `Assets/Game/Scenes/Boot.unity` and press **Play**. Your updated text appears.
5. Open **Window → General → Test Runner**, switch to the **PlayMode** tab, and run `StarterPlayTests.BootInteractAndReload`. It boots the scene twice, checks that `StartupView` displays `Application.productName`, resolves registered services, and verifies clean shutdown.

> Note: The translation edit above requires JSON (or Excel) with Localization enabled. `Tables Only` and `None` display `Framework ready` directly. To add Localization to a `Tables Only` game, use **HCGF → Manage Modules**.

## 4. Add a target platform copy

Close all target Editors first. Both **Sync All** and the CLI option `--add` sync all selected platforms. If you left every platform unchecked during creation, the first platform you add creates `TargetPlatforms/`.

### Unity Editor

In the main game, open **HCGF → Sync to Target Platforms**, check a target (for example `Android`), and click **Sync All**. When the row succeeds, click **Open** (or **Reveal**).

### Command line

Run from the main game root:

```sh
python3 Tools/sync_profiles.py --add Android
python3 Tools/sync_profiles.py
```

Inspect `TargetPlatforms/Orbit_Android` and `.hcgf/last-sync.json`. Running a second sync with no edits reports `0 updated · 0 removed`. Opening the target copy automatically applies its Unity build target and platform settings.

## 5. Next steps

- Build a complete feature (model, view, presenter, tests): [FEATURE_COOKBOOK.md](FEATURE_COOKBOOK.md).
- Browse all modules, add modules later with **HCGF → Manage Modules**, or upgrade an ad-only game to hybrid: [MODULES.md](MODULES.md).
- Understand workspaces, assemblies, and file placement: [PROJECT_STRUCTURE.md](PROJECT_STRUCTURE.md).
- Configure WeChat, Douyin, Android, or iOS SDKs and release gates: [PLATFORM_SDK_AND_RELEASE.md](PLATFORM_SDK_AND_RELEASE.md).
- Recover an interrupted creation or sync: [TROUBLESHOOTING.md](TROUBLESHOOTING.md).

## Rules

- Always initialize a separate copy, never the framework checkout you use for `Samples/` or framework maintenance, because initialization removes unselected kits from `Assets/Template/Modules/`.
- Never rerun `create_game.py` on an already initialized game; use **HCGF → Manage Modules** or `Tools/manage_modules.py` to add modules.
- Preserve `gameId` and `integritySalt` across releases; changing them invalidates existing player saves.
- Commit `Tools/creation/offline/` with your main game so **Manage Modules** can install additional kits offline.
- Never edit shared game code inside `TargetPlatforms/{GameName}_{PlatformName}`; edit in the main game and resync.
