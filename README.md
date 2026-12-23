# HCGF · Unity Hybrid Casual Game Framework

[简体中文](README.zh-CN.md)

HCGF is a modular Unity **2022.3.62f3** framework for hybrid-casual games targeting **Android**, **iOS**, **WeChat Mini Games**, and **Douyin Mini Games**.
Start with an offline game and add tables, localization, economy, live ops, ads, in-app purchases, accounts, and cloud saves only when needed.

## Choose which project to open

This repository contains an **uninitialized framework host** at the root and a separate playable **reference game** in `Samples/`.
Before initialization, `Assets/Game/` contains only the camera scene `Assets/Game/Scenes/Boot.unity` (pressing Play shows no game UI yet).

| Goal | What to open in Unity | First step |
|---|---|---|
| **Play the reference game** | `Samples/README.md` | Open `Assets/Game/Scenes/Boot.unity` and press Play. Keep the parent checkout intact. |
| **Start a new game** | A **fresh copy** of this repository | Run `HCGF → Create Game` once (it initializes the current copy in place), wait for compile, reopen `Boot.unity`, and press Play. |
| **Develop or test HCGF** | This uninitialized root | Keep the root free of `game-profile.json` and mini-game SDKs. Run isolated checks below. |
| **Open a platform copy** | For example, `TargetPlatforms/Orbit_WeChat` | Sync from the main game via **HCGF → Sync to Target Platforms**, then click **Open**. The folder combines **Game Name** and the platform name. Reserve `IsolatedProjects/` for testing and verification. |

## Prerequisites

- **Unity:** `2022.3.62f3` (let Unity restore UPM packages from `Packages/packages-lock.json`).
- **Git LFS:** Required when cloning the repository.
- **Python 3.9+:** Required for game creation, module management, platform sync, and config export.
- **Optional (Excel/Luban workflow only):** `openpyxl==3.1.5` and the .NET 10 runtime; the default JSON workflow needs neither.

## Documentation

### Getting started & project layout

| Guide | Purpose |
|---|---|
| [Quickstart](Docs/QUICKSTART.md) | Run the sample, create a game (Editor wizard or CLI), edit a config value, add a target platform, and preview an ad-to-hybrid upgrade. |
| [Project Structure](Docs/PROJECT_STRUCTURE.md) | Identify workspace types, understand directory layout, one-way assembly dependencies, and where each file belongs. |
| [Modules & Upgrades](Docs/MODULES.md) | Full module catalog, automatic dependencies, `game-profile.json`, adding modules with `HCGF → Manage Modules`, and upgrading an ad game. |

### Building features

| Guide | Purpose |
|---|---|
| [Architecture](Docs/ARCHITECTURE.md) | Composition root, boot pipeline order, MVP UI lifecycle, atomic saves, commerce recovery, shutdown, and threading rules. |
| HCGF 1.0 design proposals | [Target](Docs/ARCHITECTURE_TARGET.md) · [Plan](Docs/ARCHITECTURE_ROADMAP.md) · [Rules](Docs/ARCHITECTURE_RULES.md) · [Acceptance](Docs/ARCHITECTURE_ACCEPTANCE.md) |
| [Feature Cookbook](Docs/FEATURE_COOKBOOK.md) | Build a score screen with a one-time gift, diagnose a missing registration and verify restart and save recovery. |
| [Config Pipeline](Docs/CONFIG_PIPELINE.md) | Authoring JSON or Excel/Luban tables and localization, exporting, validating bindings, and using Remote Config. |
| [Assets & YooAsset](Docs/ASSET_AND_YOOASSET_GUIDE.md) | Asset backends, `AssetLease<T>`, object pools, scenes, migrating to YooAsset 2.3.x, and mini-game asset budgets. |
| [Cheatsheet](Docs/CHEATSHEET.md) | One-page desk reference for Unity menus, CLI commands, DI registrations, and core service APIs. |

### Delivery, QA & troubleshooting

| Guide | Purpose |
|---|---|
| [Platform SDK & Release](Docs/PLATFORM_SDK_AND_RELEASE.md) | Target platform copies, per-target SDK setup, `FrameworkSettings` overrides, mini-game build settings, and release gates. |
| [Testing & QA](Docs/TESTING.md) | Verification commands by change type, isolated Unity runners, CI workflows, contract diagnostics, and acceptance scenarios `S01`–`S70`. |
| [Troubleshooting](Docs/TROUBLESHOOTING.md) | Symptom-to-fix lookup and recovery commands for interrupted creation, module installs, or platform syncs. |
| [AGENTS.md](AGENTS.md) | Engineering rules and workflow routing for AI agents and framework contributors. |

## Quick verification (clean checkout)

Run from the uninitialized repository root. `verify_sample.py` runs Unity 2022.3.62f3 against a temporary copy and saves evidence under `IsolatedProjects/VerificationLogs/`.

```sh
python3 Tools/verification/verify_dependencies.py
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

The sample uses local assets and simulated development services. Shipping a real game requires platform credentials, production service implementations, save/CDN configuration, and device verification (see [Platform SDK & Release](Docs/PLATFORM_SDK_AND_RELEASE.md)).
Licensed under [LICENSE](LICENSE).
