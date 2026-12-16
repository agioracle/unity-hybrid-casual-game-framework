# Choose a game configuration

[简体中文](INTRODUCTION.zh-CN.md)

A module selection describes installed capabilities. Screens, reward policies, level data and production integrations belong to the game. The [catalog](../Tools/creation/game_modules.json) and [resolver](../Tools/creation/game_plan.py) determine the actual plan. Preview before editing any code.

## Start with a player action

| Goal | Options to preview | Game work remaining |
|---|---|---|
| Play a single offline level | `--config none` | Rules, input, state and visuals. |
| Spend coins and claim quests | `--module economy --module quests` | Item IDs, quest definitions, atomic rewards and UI. |
| Offer ads offline-first | `--module ads` | Placement IDs, readiness and a production provider. |
| Sell permanent no-ads | `--module ads --module iap` | Account ownership, store verification, recovery and ad suppression policy. |
| Sync progress on one platform | `--module cloud` | Login, durable transport, conflict UI and migration policy. |

## What the resolver installs

- Every wizard project includes `core`, `platform`, `session`, `save`, `assets` and `ui`. These supply startup, local identity, persistence, resource access, pooling and safe-area UI. Required and internal IDs cannot be selected with `--module`.
- `json` (default) and `excel` enable `config → remote`. `none` omits local tables and localization. Ads can still request remote parameters without local tables.
- `economy` manages string-keyed balances and regeneration. `checkin` and `quests` track separate claim states. `feedback` supplies toast and flying-reward services. Supply presentation assets and reward plans.
- `ads → remote + entitlements`. `iap → account + entitlements`. `account → debug`. `cloud → account + network`. IAP alone does not select ads or progress sync. Check `simulations` before building.
- `network` provides HTTP, `audio` needs asset addresses, `debug` adds development tools. `utility-ai` and `rewind` are code libraries. Construct their scoring inputs and timeline frames in the game.

## Read the result

Compare `requestedModules` to `resolvedModules` and `dependencies` in `game-profile.json`. `kits` and `assemblies` explain file and compilation requirements. Sharing an assembly does not activate every installer in it. Trace `GameLifetimeScope.InstallFrameworkModules` and `SelectionInstaller.cs` to confirm registration.

Before initialization change selections in Preview. Afterwards extend the composition root deliberately and test dependencies. Editing the JSON alone cannot generate files or reconfigure DI. For the supported ad upgrade see [Quickstart](QUICKSTART.md). For smaller embedded configurations inspect `python3 Tools/verification/verify_combinations.py --list`.

## Module implementation guides

Open these links in the full framework checkout. A game copy keeps only the selected starter kits.

- **Lifecycle and infrastructure** [Core](../Packages/com.hcgf.framework/Runtime/Core/README.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.md)
- **Presentation and data** [Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.md)
- **Online and commerce** [Network](../Packages/com.hcgf.framework/Runtime/Network/README.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.md)
- **Device adapters** [Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.md)
- **Gameplay libraries** [UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.md)
- **Feature kits** Read the installed README under `Assets/Template/Modules/<kit>/` for Economy, LiveOps, Monetization, UI or Debug.
