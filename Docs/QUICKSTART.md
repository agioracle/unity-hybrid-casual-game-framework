# From a clean checkout to the first playable change

[简体中文](QUICKSTART.zh-CN.md)

**To play the reference game**, open [Samples](../Samples/README.md) directly. **To make your own game**, follow this page in a separate working copy. Creation removes unselected kits and replaces managed starter files in place.

## 1. Prepare the working copy

1. Use a fresh checkout with Git LFS content available. Keep hidden files, `LICENSE`, Unity metadata, Packages, Sources and Tools. Leave Library, Temp, logs and existing isolated projects behind. Save a clean revision before initialization.
2. Install Unity **2022.3.62f3** and the build modules for your targets. Start with JSON and Python 3.9+ for the shortest setup. If Unity cannot find Python, set `HCGF_PYTHON` to its executable in the environment that launches the editor. [Excel prerequisites](CONFIG_PIPELINE.md) apply only to Excel.
3. Open the folder containing `Assets`, `Packages` and `ProjectSettings`. Wait for compilation to finish. An existing `game-profile.json` means initialization has already happened. A `.hcgf-profile.json` marks a target copy. Return to its main game to edit shared code.

## 2. Initialize once

Open **HCGF → Create Game**. Choose one method, editor or CLI.

1. **Project** — Set display name `Orbit` and a permanent lower-case save ID such as `com.studio.orbit`. Replace the example with your own ID. Leave targets unchecked for now. Click **Next**.
2. **Modules** — Keep JSON. Select nothing extra for a basic game. For the later ad upgrade example, choose Advertising now. Click **Preview**.
3. **Review** — Check the output path, inferred modules, kits and simulation warnings. Click **Initialize project**. Wait for reimport. If inputs changed, preview again.

For the CLI close Unity first. From the **game copy** run the preview, read it and only then run the second command. The CLI recalculates the plan. Append the same `--module ads` or repeated `--platform Android --platform WeChat` flags to both commands if needed.

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

Expect `game-profile.json` with `platform: Shared`, `game-platforms.json` and local backups under `.hcgf/`. Both settings presets receive the game ID and the same newly generated integrity salt. Retain the identity and salt across updates. If a target failed after creation, retry synchronization only.

Initialization trims kits required by Samples. Use the original uninitialized checkout for the reference game and full kit documentation. Pass the main game to the upgrade tool, never a platform copy.

## 3. Prove your game reads its own data

Open `Assets/Game/Scenes/Boot.unity` and press Play. Expect the product name and a localized ready message. The minimal launch screen is the starting point. Stop Play.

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

## 5. Optional ad game upgrade

Use the **uninitialized framework checkout of the same generator version** beside a closed game folder `Orbit` with ads and no account. The first command lists changes. The second writes a new sibling folder which must not exist. Omit `--cloud` on both for purchases without cloud progress.

```sh
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

Review custom wiring conflicts manually. The copy includes the standard Unity inputs, Sources, profiles, Tools and selected root files. Carry over custom top-level material separately. Rebuild platform copies and verify old saves, ownership and recovery before enabling purchases. [Recovery guide](TROUBLESHOOTING_AND_QA.md).
