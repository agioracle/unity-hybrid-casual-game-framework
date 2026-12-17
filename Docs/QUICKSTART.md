# From a clean checkout to the first playable change

[简体中文](QUICKSTART.zh-CN.md)

**To play the example**, open [Samples](../Samples/README.md) directly.

In 2.3, **Local services** defaults to tables and localization. For ads alone choose Advertising. For a no-ads purchase add In-app purchases and Permanent entitlements. The upgrade command below selects both.

**To create a game**, use a separate copy of the framework. Initialization replaces starter files and removes unselected kits in that copy.

Before initialization, `Assets/Game` contains only the camera scene `Scenes/Boot.unity` and Unity metadata. Play shows no game UI yet. After creation and compilation, reopen Boot and press Play.

## 1. Prepare the working copy

1. Check out a fresh copy with Git LFS. Keep hidden files, `LICENSE`, Unity metadata, Packages, Sources and Tools. Exclude Library, Temp, logs and existing isolated projects. Save a clean revision before initialization.
2. Install Unity **2022.3.62f3** and the build modules for your targets. For the simplest setup, use JSON and Python 3.9 or later. If Unity cannot find Python, set `HCGF_PYTHON` to the interpreter path before you start Unity. Only Excel users need the [Excel tools](CONFIG_PIPELINE.md).
3. Open the folder that contains `Assets`, `Packages` and `ProjectSettings`. Wait for compilation to finish. If you find `.hcgf-profile.json`, return to the main game for shared edits. If you find `game-profile.json`, skip initialization.

## 2. Initialize once

Choose **one** method. Both methods change the current copy.

### Unity Editor

Open **HCGF → Create Game**.

1. **Project** — Set display name `Orbit` and a permanent lower-case save ID such as `com.studio.orbit`. Replace the example with your own ID. Leave targets unchecked for now. Click **Next**.
2. **Features** — Keep JSON. Leave Remote Config unchecked for local tables alone. Expand **Included framework** to inspect built-ins. Select nothing extra for a basic game. For the later ad upgrade example, choose Advertising now. Check **Required by** under **Automatic dependencies** to see why each extra capability is included. Click **Preview**.
3. **Review** — Check the output path, inferred modules, kits and simulation warnings. Click **Initialize project**. Wait for reimport. If inputs changed, preview again.

### Command line

Close Unity. Run the first command from the **game copy root**. Check the plan before you run the second command. The second command calculates the plan again. For ads, append `--module ads` to both commands. For Android and WeChat copies, append `--platform Android --platform WeChat` to both commands.

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

### Check the result

Expect `game-profile.json` with `platform: Shared`, `game-platforms.json` and local backups under `.hcgf/`. Both settings presets receive the game ID and the same newly generated integrity salt. Retain the identity and salt across updates. If a target failed after creation, retry synchronization only.

Initialization trims kits required by Samples. Use the original uninitialized checkout for the reference game and full kit documentation. Pass the main game to the upgrade tool, never a platform copy.

## 3. Prove your game reads its own data

Open `Assets/Game/Scenes/Boot.unity` and press Play. With the default JSON settings, expect the product name and a translated ready message. Stop Play.

The translation exercise below requires JSON and localization. **Localization Only** reads `startup.ready` directly. **Tables Only** and **None** display `Framework ready`. For a JSON game with tables only, add **Localization** in **Manage Modules** before testing translations. See [local services](INTRODUCTION.md).

In JSON mode open `Sources/ConfigSource/JSON/Localization/loc_en.json` and `loc_zh.json`. Change the `value` of `startup.ready` in both files to a recognizable test string. Keep `settings.json` pointing to that key. Use **HCGF → Config → Export Configs**, then **Validate Configs**, or run the two commands below. Reopen Boot. The new text should appear after restart.

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

Run `StarterPlayTests.BootInteractAndReload` in the Unity Test Runner PlayMode tab. Check the visible text yourself as the default assertion checks the product name. Next build the [score screen](FEATURE_COOKBOOK.md).

## 4. Add a platform

Close target editors. In the game main project choose **HCGF → Sync to Target Platforms**, select a target and click **Sync All**. Use **Open** on the successful row. Alternatively run the following from the main game.

```sh
python3 Tools/sync_profiles.py --add Android
python3 Tools/sync_profiles.py
```

Inspect `IsolatedProjects/Profiles/Android` and `.hcgf/last-sync.json`. After a second sync with no changes, updated and removed counts should be zero. For SDKs see [platform delivery](PLATFORM_SDK_AND_RELEASE.md).

To add capabilities after initialization, open **HCGF → Manage Modules** in the main game. See [incremental installation](INTRODUCTION.md).

## 5. Optional ad game upgrade

Use the **uninitialized framework checkout of the same generator version** beside a closed game folder `Orbit` with ads and no account. The first command lists changes. The second writes a new sibling folder which must not exist. Omit `--cloud` on both for purchases without cloud progress.

```sh
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

Review custom wiring conflicts manually. The copy includes the standard Unity inputs, Sources, profiles, Tools and selected root files. Carry over custom top-level material separately. Rebuild platform copies and check old saves, ownership and recovery before enabling purchases. [Recovery guide](TROUBLESHOOTING_AND_QA.md).
