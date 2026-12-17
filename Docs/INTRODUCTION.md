# Choose a game configuration

[简体中文](INTRODUCTION.zh-CN.md)

Preview the module selection before you write game code. The [catalog](../Tools/creation/game_modules.json) and [resolver](../Tools/creation/game_plan.py) determine which modules to install. Implement screens, reward rules, level data and production integrations in the game.

## Start with a player action

| Goal | Options to preview | Game work remaining |
|---|---|---|
| Play a single offline level | `--config none` | Rules, input, state and visuals. |
| Spend coins and claim quests | `--module economy --module quests` | Item IDs, quest definitions, atomic rewards and UI. |
| Offer ads offline-first | `--module ads` | Placement IDs, readiness and a production provider. |
| Sell permanent no-ads | `--module ads --module iap` | Account ownership, store verification, recovery and ad suppression policy. |
| Sync progress on one platform | `--module cloud` | Login, durable transport, conflict UI and migration policy. |

## What the resolver installs

- Open **Features → Included framework** to see startup, platform, local session, save, assets and pools, safe-area UI, Audio, HTTP, Utility AI and Rewind. Every new game includes them.
- Inject `IAudioService` and `IHttpService` directly. Register audio addresses with the asset loader before playback. HTTP waits for the game to issue a request. Use Utility AI and Rewind from `Game.Features` with your own scoring inputs and timeline frames.
- `json` (default) and `excel` enable local tables and localization only. Choose `none` to omit both.
- **Online services → Remote Config** is off by default for all three sources. Select it at creation with `--module remote` or add it later in **Manage Modules** (CLI preview with `--add remote`). No account is required. The built-in provider stores overrides in memory and makes no requests.
- `economy` manages string-keyed balances and regeneration. `checkin` and `quests` track separate claim states. `feedback` supplies toast and flying-reward services. Supply presentation assets and reward plans.
- `ads → entitlements`. `iap → account + entitlements`. `cloud → account`. IAP alone does not select ads or progress sync. Check `simulations` before building.
- **Developer tools → Debug tools** is optional. Select `debug` for manual test purchase, restore and cloud sync commands. Development login and order recovery still run without the debug panel when their services are enabled.

## Read the result

**Your selection** lists the features you checked. **Automatic dependencies** shows only the extra capabilities needed for this operation. It excludes built-ins, explicit choices and previously installed modules. The wizard hides this section when there are no new dependencies.

| Action | What appears under Automatic dependencies |
|---|---|
| Choose only JSON or Excel | No automatic dependencies. |
| Choose None and Remote Config | No automatic dependencies. No local tables or localization. |
| Choose Advertising | Only Purchase entitlements. Add Remote Config for the optional interstitial switch. |
| Choose None, Cloud save and In-app purchases | Account appears once with both features under Required by. In-app purchases also adds Purchase entitlements. |
| Add In-app purchases to an Advertising game in Manage Modules | Only Account appears. The game already has Purchase entitlements. |

Wizard and CLI previews use module display names. The saved `game-profile.json` keeps the full dependency record and internal IDs for compatibility.

Compare `requestedModules` to `resolvedModules` and `dependencies` in `game-profile.json`. `kits` and `assemblies` explain file and compilation requirements. Sharing an assembly does not activate every installer in it. Trace `GameLifetimeScope.InstallFrameworkModules` and `SelectionInstaller.cs` to check which services the game registers.

## Add modules after initialization

1. Exit Play in the main game with `game-profile.json` and open **HCGF → Manage Modules**. Installed entries are locked. This version only adds modules. It cannot uninstall modules or change the configuration source.
2. For example, in a game with daily check-in, select **Quests** and click **Preview Changes**. Review dependencies, simulations and the lists of new and updated files. Both features share LiveOps, so the existing kit stays intact. Use **Back** to edit your selection.
3. Click **Apply** and wait for compilation. Inspect `SelectionInstaller.cs`, run Boot and run `StarterPlayTests` in PlayMode. Inject `IQuestService` and supply quest definitions, screens and rewards in your game.
4. Close target Editors and run **HCGF → Sync to Target Platforms** from the main game. For purchases or cloud save, test ownership, migration and order recovery. Simulations are for development only. To create a separate hybrid copy see the [ad upgrade](QUICKSTART.md).

### CLI and existing games

New games use generator 2.2. Additions and upgrades in 2.0 and 2.1 retain their original table and ad dependencies. Remote Config remains internal for those versions.

Since 2.1 the generator accepts older creation flags for `audio`, `network`, `utility-ai` and `rewind` and records these built-ins only in the resolved set. Additions and upgrades for 2.0 projects retain the original rules, including the account dependency on Debug. Missing framework capabilities remain available as additions. Keep the original `generatorVersion`.

Close the main Editor and run these commands from the game root. The first command only previews. Replace `TOKEN` with the returned `token`, keeping both selections identical.

```sh
python3 Tools/manage_modules.py --add quests --add economy
python3 Tools/manage_modules.py --add quests --add economy --apply TOKEN
```

For an older Create Game main project without the menu, run both commands from an uninitialized framework with this tool and the matching generator version. Append `--project ../Orbit` to both commands, replacing the path with your game. The tool checks the original profile. It adds the requested modules only. Keep using the external CLI for this older game. Keep the profile intact and never rerun initialization.

### Files and conflicts

Commit `Tools/creation/offline/` with new games. It stores verified kit sources and metadata outside Unity compilation and platform sync. Installation adds missing kits, extends assembly references and updates the profile, static registration, required development adapters and Boot assertions. It leaves tables, scenes, game entry, identity, save salt and platform settings untouched.

Both preview and apply validate changes. Preserve and manually merge customizations if a managed script to be updated has changed or a path or GUID conflicts. Then preview again. Keep custom registrations in `GameLifetimeScope.ConfigureGame` with the `InstallSelection(builder)` call intact. Put custom tests in separate files. Backups are under `.hcgf/modules-*/files/before/`. Write failures trigger rollback. For interruptions see [recovery](TROUBLESHOOTING_AND_QA.md).

For smaller embedded configurations inspect `python3 Tools/verification/verify_combinations.py --list`.

## Module implementation guides

Open these links in the full framework checkout. A game copy keeps only the selected starter kits.

- **Lifecycle and infrastructure** [Core](../Packages/com.hcgf.framework/Runtime/Core/README.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.md)
- **Presentation and data** [Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.md)
- **Online and commerce** [Network](../Packages/com.hcgf.framework/Runtime/Network/README.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.md)
- **Device adapters** [Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.md)
- **Gameplay libraries** [UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.md)
- **Feature kits** Read the installed README under `Assets/Template/Modules/<kit>/` for Economy, LiveOps, Monetization, UI or Debug.
