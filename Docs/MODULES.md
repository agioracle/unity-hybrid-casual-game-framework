# Modules and Project Configuration

[简体中文](MODULES.zh-CN.md)

Choose which HCGF modules to include at creation, add modules later with Manage Modules, or upgrade an ad-only game to hybrid monetization. Derived from `Tools/creation/game_modules.json` (framework `0.2.0`, generator `2.3`).

## 1. Built-in vs selectable modules

Every generated game includes all **Required** and **Included** modules automatically. The CLI rejects built-in IDs if passed to `--module` or `--add`.

- **Built-in (`Required` & `Included`)**: `core`, `platform`, `session`, `save`, `assets`, `ui`, `network`, `audio`, `utility-ai`, `rewind`. Inject `IAudioService` and `IHttpService` directly; `utility-ai` and `rewind` are pure libraries with no automatic runtime service.
- **Internal**: `config` is added automatically whenever `--config` is `json` or `excel`.
- **Selectable**: `Local data`, `Game features`, `UI feedback`, `Monetization`, `Online services`, and `Developer tools`.

## 2. Full module catalog

| ID | Title | Group | Installs / registers | Requires | Simulation note |
|---|---|---|---|---|---|
| `core` | Core & Bootstrap | Required | `HCGF.Core`, `HCGF.Bootstrap`, `HCGF.Bootstrap.Preset` | — | — |
| `platform` | Platform | Required | `HCGF.Platform` (`PlatformInstaller`) | — | — |
| `session` | Local player session | Required | `HCGF.Session` (`SessionInstaller`) | — | — |
| `save` | Local save | Required | `HCGF.Save` (`SaveInstaller`) | — | — |
| `assets` | Assets & pools | Required | `HCGF.Assets` (`InstallAssets`) | — | — |
| `ui` | UI & safe area | Required | `HCGF.UI` (`UIInstaller`, `SafeAreaBootStep`) | — | — |
| `network` | HTTP networking | Included | `HCGF.Network` (`NetworkInstaller`) | — | — |
| `audio` | Audio | Included | `HCGF.Audio` (`AudioInstaller`) | — | — |
| `utility-ai` | Utility AI | Included | `HCGF.UtilityAI` (library) | — | — |
| `rewind` | Rewind | Included | `HCGF.Rewind` (library) | — | — |
| `config` | Local data bindings | Internal | `HCGF.Config` (`GameConfigBootStep`) | — | — |
| `tables` | Game tables | Local data | `HCGF.Config` (`TableInstaller`) | `json` or `excel` | — |
| `localization` | Localization | Local data | `HCGF.Config` (`LocalizationInstaller`) | `json` or `excel` | — |
| `economy` | Economy & inventory | Game features | `HCGF.Template.Economy` (`EconomyInstaller`) | — | — |
| `checkin` | Daily check-in | Game features | `HCGF.Template.LiveOps` (`CheckInInstaller`, copies `CheckIn/`) | — | — |
| `quests` | Quests | Game features | `HCGF.Template.LiveOps` (`QuestInstaller`, copies `Quests/`) | — | — |
| `toast` | Toast | UI feedback | `HCGF.Template.UI` (`ToastInstaller`) | — | — |
| `flying` | Flying rewards | UI feedback | `HCGF.Template.UI` (`FlyingRewardInstaller`) | — | — |
| `ads` | Advertising | Monetization | `HCGF.Template.Monetization` (`MonetizationInstaller`) | — | Replace mock ad provider before release. |
| `iap` | In-app purchases | Monetization | `HCGF.Purchases` (`DevelopmentStoreInstaller`) | `account` | Replace simulated store and verification before release. |
| `entitlements` | Permanent entitlements | Monetization | `HCGF.Template.Entitlements` (`EntitlementInstaller`) | — | — |
| `account` | Account | Online services | `HCGF.Cloud`, `HCGF.Network` (`DevelopmentAccountInstaller`) | — | Replace local account and guest migration backend. |
| `cloud` | Cloud save | Online services | `HCGF.Cloud` (`CloudSaveInstaller` via account installer) | `account` | Replace local cloud transport before release. |
| `remote` | Remote Config | Online services | `HCGF.Config` (`RemoteConfigInstaller`) | — | — |
| `debug` | Debug tools | Developer tools | `HCGF.Template.Debug` (`DebugToolsInstaller`) | — | — |

Notes on physical and logical separation:
- `checkin` and `quests` share `HCGF.Template.LiveOps`, but only selected subfolders (`CheckIn/` or `Quests/`) are copied.
- `ads` reads suppression state and tracks reward history without registering a store, account, or permanent entitlement writer. Add `entitlements` for durable ownership such as `remove_ads`.
- `remote` works with any config source (`json`, `excel`, or `none`) and needs no account. Its built-in provider stores overrides in memory and makes no network requests.

## 3. Config source and local services

| Option | Behavior |
|---|---|
| `--config json` (default) | Includes `tables` and `localization` unless you pass `--module tables` (Tables Only) or `--module localization` (Localization Only). |
| `--config excel` | Same local service rules as `json`, plus Luban/Excel scripts (`prepare_excel.py`, `Luban/`). See [CONFIG_PIPELINE.md](CONFIG_PIPELINE.md). |
| `--config none` | Disables `tables`, `localization`, `Data/`, and `Core/Configs/`, while keeping `Game.Core`. Rejects `--module tables` and `--module localization`. |

## 4. Common Create Game CLI examples

Always preview with `--preview` first, then run without `--preview` (with Unity closed).

| Goal | Command flags |
|---|---|
| Minimal offline game | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config none` |
| Economy + quests (JSON) | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module economy --module quests` |
| Offline-first ads (IAA) | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module ads` |
| Test repeat purchases + debug UI | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module iap --module debug` |
| Hybrid: ads + remove-ads IAP | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module ads --module iap --module entitlements` |
| Cloud save (auto-adds `account`) | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module cloud` |
| Remote Config only (no tables) | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config none --module remote` |

### Testing simulated purchases in a generated game

Create a game with `--module iap --module debug` (and optionally `--module entitlements` and `--module cloud`). In Play Mode, open the **GM** overlay under **Simulation**:
- **Test Credit** — grants one local `test_credit` per confirmed order.
- **Test Remove Ads** (when `entitlements` is installed) — grants `remove_ads`.
- **Toggle test sales** — toggles `PurchaseService.AcceptNewPurchases` (stops new orders while keeping restore active).
- **Restore test orders** — runs `PurchaseService.RecoverAsync` without duplicating grants.
- **Sync test progress** (when `cloud` is installed) — runs `ICloudSaveCoordinator.SyncAsync`.

Development adapters compile only under `UNITY_EDITOR || DEVELOPMENT_BUILD`.

## 5. `game-profile.json` fields

`game-profile.json` at the main game root records the exact resolved configuration:

| Field | Meaning |
|---|---|
| `schemaVersion`, `generatorVersion`, `unity` | Profile schema (`2`), generator (`"2.3"`), and Unity version (`"2022.3.62f3"`). |
| `gameId`, `displayName` | Permanent lowercase save ID and Game Name. |
| `platform`, `platformNote` | `"Shared"` in a main game (or target name for single-target generation) and any platform note. |
| `configSource` | `"json"`, `"excel"`, or `"none"`. |
| `requestedModules` | Modules explicitly requested by the user. |
| `resolvedModules` | Full closure of installed module IDs (built-ins + requested + automatic dependencies + default local services). |
| `dependencies` | Human-readable automatic dependencies (`"<Title> ← <parent>"`). |
| `kits` | Installed kit folders under `Assets/Template/Modules/`. |
| `directAssemblies`, `assemblies` | Direct and transitively resolved HCGF/kit assemblies. |
| `simulations` | Active development simulation warnings that must be replaced before release. |

Trace `Assets/Game/Bootstrap/GameLifetimeScope.cs` (`InstallFrameworkModules`) and `SelectionInstaller.cs` (`InstallSelection`) to see the exact runtime registrations.

## 6. Add modules after initialization (Manage Modules)

Manage Modules adds uninstalled modules to a generator `2.3` main game. It cannot remove modules or change `configSource`.

### Unity Editor

1. Exit Play Mode in the main game and open **HCGF → Manage Modules** (installed modules appear locked as `(installed)`).
2. Check the modules to add and click **Preview Changes**. Review **Automatic dependencies**, simulation warnings, **Update**, and **Create** file lists (use **Back** to adjust).
3. Click **Apply** and wait for recompilation. Verify Boot and `StarterPlayTests`, then close target Editors and run **HCGF → Sync to Target Platforms**.

### Command line

The preview token covers the module catalog. Preview again after any change to `Tools/creation/game_modules.json`, even a description edit, or after upgrading to this version of the installer.

Close the main Editor and run from the main game root. Pass the `token` returned by the preview command to `--apply` with the exact same `--add` list:

```sh
python3 Tools/manage_modules.py --add quests --add economy
python3 Tools/manage_modules.py --add quests --add economy --apply <PREVIEW_TOKEN>
```

When running from an uninitialized framework checkout of the same generator version, append `--project ../Orbit` to both commands.

Manage Modules reads verified kit sources from `Tools/creation/offline/`, adds missing kit files, updates `SelectionInstaller.cs`, `StarterPlayTests.cs`, assembly references, and `game-profile.json`, and stores backups under `.hcgf/modules-<timestamp>/`. It leaves scenes, tables, `GameEntry.cs`, `gameId`, `integritySalt`, and platform settings untouched. If interrupted, close Unity and run `python3 Tools/manage_modules.py --recover`.

## 7. Upgrade an ad-only game to hybrid (`upgrade_game.py`)

To create a separate hybrid copy from a closed generator `2.3` main game that has `ads` and no `account`, run `Tools/upgrade_game.py` from an **uninitialized framework checkout of the same generator version**:

```sh
python3 Tools/upgrade_game.py ../Orbit --compatibility --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

- Check `supported` in the read-only report first. Stop on `missing_historical_baseline`. Never edit the version to bypass the check. Omit `--output` for preview. Review `threeWay` for the same-version reconstruction, detected differences and proposed changes. Inspect `excluded` and `existingBrokenLinks` separately. Offline kit links may resolve only after installation.
- Upgrades preserve existing READMEs, `Docs/`, `AGENTS.md` and `.agents/skills/`. Newly broken document links block publication. For links into omitted `Samples/` or `.github/workflows/`, review both languages and replace affected links with inline paths or valid destinations before previewing again. The tool preserves customizations and intentional deletions. If the development build guard was changed or removed, review provider changes and resolve the conflict to keep simulated purchases out of release builds.
- Recover interrupted creation, addition or sync first. Keep the old project and local SDK inputs. Copies omit `TargetPlatforms/`, `.hcgf/` and other agent settings. Rebuild separate targets, restore required SDK inputs and verify game logic, old saves and pending orders. After fulfillment reconcile before fixing forward. Block downgrade until old clients can read new saves.
- Omit `--cloud` to add only `iap` + `entitlements` (plus automatic `account`) without cloud save.
- `--output` must point to a new directory outside the source game.
- The tool preserves `gameId`, `integritySalt`, `Assets/Settings/`, `ProjectSettings/`, `Sources/`, custom game files, and existing `.meta` GUIDs. If a managed script (such as `SelectionInstaller.cs`) was customized, it aborts and asks for a manual merge. After upgrading, rebuild target platform copies and test save migration and purchase recovery.

## 8. Module implementation guides

### Framework package READMEs

- **Lifecycle and state**: [Core](../Packages/com.hcgf.framework/Runtime/Core/README.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.md)
- **Presentation and data**: [Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.md)
- **Online and commerce**: [Network](../Packages/com.hcgf.framework/Runtime/Network/README.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.md)
- **Platform adapters**: [Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.md)
- **Gameplay libraries and editor tools**: [UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.md) · [Editor](../Packages/com.hcgf.framework/Editor/README.md)

### Starter kit READMEs

Read the README inside each installed kit folder in your project (or in the uninitialized framework checkout):
- `Assets/Template/Modules/Economy/README.md`
- `Assets/Template/Modules/LiveOps/README.md`
- `Assets/Template/Modules/Monetization/README.md`
- `Assets/Template/Modules/UI/README.md`
- `Assets/Template/Modules/Debug/README.md`

## Rules

- Keep `InstallSelection(builder);` intact in `Assets/Game/Bootstrap/GameLifetimeScope.cs` and place custom registrations in `ConfigureGame`; Manage Modules requires it.
- Keep `generatorVersion` and `game-profile.json` intact; never edit `game-profile.json` by hand.
- Commit `Tools/creation/offline/` unmodified; Manage Modules verifies every cached kit file against `Tools/creation/host-seed.json`.
- Replace every simulated adapter listed in `simulations` (`ads`, `iap`, `account`, `cloud`) before shipping; `DevelopmentAdapterGuard.cs` blocks release builds that still rely on development adapters.
- For trimmed embedded combinations, inspect `python3 Tools/verification/verify_combinations.py --list` (see [TESTING.md](TESTING.md)).
