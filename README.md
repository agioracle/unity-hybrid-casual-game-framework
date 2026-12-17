# HCGF · Unity Hybrid Casual Game Framework

[简体中文](README.zh-CN.md)

Use HCGF to build games for Android, iOS, WeChat Mini Games and Douyin Mini Games with Unity **2022.3.62f3**. Start with offline play. Add economy, live events, ads, purchases and cloud saves as needed. The repository contains an uninitialized Unity project and a separate playable example.

See the [2.3 module plan](Docs/MODULES_23.md) for feature selection, incremental installation and tests.

Before initialization, `Assets/Game` contains only the camera scene `Scenes/Boot.unity` and Unity metadata. Play shows no game UI yet. After creation and compilation, reopen Boot and press Play.

## Choose the project before opening Unity

| Goal | Open | First action |
|---|---|---|
| Explore the game | [Samples](Samples/README.md) | Load `Assets/Game/Scenes/Boot.unity` and press Play. Keep the parent checkout. |
| Start a game | A fresh copy of the repository root | Choose **HCGF → Create Game** once. The wizard edits the current project. |
| Improve HCGF | The uninitialized checkout | Run isolated checks. Keep the root free of game profiles and SDKs. |

Use Git LFS to check out the repository. Let Unity restore the package versions from the lock file. Install Python 3.9 or later to create a game or export tables. The default JSON workflow needs no Excel tools.

## Start here

- [Quickstart](Docs/QUICKSTART.md) walks through creation, a visible text change, platform copies and upgrade previews. [Module selection](Docs/INTRODUCTION.md) explains what each selection actually installs.
- In **Create Game → Features**, choose optional features. New games include Audio, HTTP, Utility AI and Rewind. Add remote configuration, accounts, cloud saves, purchases and debug tools as needed.
- To add capabilities after initialization, open **HCGF → Manage Modules** in the main game. See [incremental installation](Docs/INTRODUCTION.md).
- [Feature walkthrough](Docs/FEATURE_COOKBOOK.md) builds a score screen. Use [project layout](Docs/PROJECT_STRUCTURE.md), [configuration](Docs/CONFIG_PIPELINE.md) and [assets](Docs/ASSET_AND_YOOASSET_GUIDE.md) alongside it.
- [Architecture](Docs/ARCHITECTURE.md) covers boot, state, persistence and commerce. Keep the [API quick reference](Docs/CHEATSHEET.md) handy.
- [QA and recovery](Docs/TROUBLESHOOTING_AND_QA.md) defines regression evidence. [Platform delivery](Docs/PLATFORM_SDK_AND_RELEASE.md) lists the work required before distribution. Contributors and agents start with [AGENTS.md](AGENTS.md).

## Check the framework without creating a game

Run from the uninitialized root. The last command uses the macOS Unity Hub installation and a temporary copy. It retains logs under `IsolatedProjects/VerificationLogs/`.

```sh
python3 Tools/verification/verify_dependencies.py
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

The sample uses local assets and simulated services. A public build requires its own platform credentials, provider implementations, save settings, resource delivery and device evidence. See [LICENSE](LICENSE) for repository terms.
