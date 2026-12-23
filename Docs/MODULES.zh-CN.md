# 模块与项目配置

[English](MODULES.md)

在建项时选择所需的 HCGF 模块、使用 Manage Modules 后续增装模块，或将纯广告游戏升级为混合变现工程。本页内容依据 `Tools/creation/game_modules.json` 整理（框架 `0.2.0`，生成器 `2.3`）。

## 1. 内置模块与可选模块

每个新生成的游戏都会自动包含所有 **Required** 和 **Included** 模块。命令行会拒绝将内置模块 ID 传入 `--module` 或 `--add`。

- **内置（`Required` 与 `Included`）**：`core`、`platform`、`session`、`save`、`assets`、`ui`、`network`、`audio`、`utility-ai`、`rewind`。可直接注入 `IAudioService` 和 `IHttpService`；`utility-ai` 与 `rewind` 为纯算法库，不自动注册运行时服务。
- **内部（`Internal`）**：只要 `--config` 不为 `none`，`config` 会自动加入。
- **可选（Selectable）**：`Local data`、`Game features`、`UI feedback`、`Monetization`、`Online services`、`Developer tools`。

## 2. 完整模块目录

| ID | 名称 | 分组 | 安装 / 注册内容 | 依赖 | 模拟说明 |
|---|---|---|---|---|---|
| `core` | Core & Bootstrap | Required | `HCGF.Core`、`HCGF.Bootstrap`、`HCGF.Bootstrap.Preset` | — | — |
| `platform` | Platform | Required | `HCGF.Platform`（`PlatformInstaller`） | — | — |
| `session` | Local player session | Required | `HCGF.Session`（`SessionInstaller`） | — | — |
| `save` | Local save | Required | `HCGF.Save`（`SaveInstaller`） | — | — |
| `assets` | Assets & pools | Required | `HCGF.Assets`（`InstallAssets`） | — | — |
| `ui` | UI & safe area | Required | `HCGF.UI`（`UIInstaller`、`SafeAreaBootStep`） | — | — |
| `network` | HTTP networking | Included | `HCGF.Network`（`NetworkInstaller`） | — | — |
| `audio` | Audio | Included | `HCGF.Audio`（`AudioInstaller`） | — | — |
| `utility-ai` | Utility AI | Included | `HCGF.UtilityAI`（算法库） | — | — |
| `rewind` | Rewind | Included | `HCGF.Rewind`（算法库） | — | — |
| `config` | Local data bindings | Internal | `HCGF.Config`（`GameConfigBootStep`） | — | — |
| `tables` | Game tables | Local data | `HCGF.Config`（`TableInstaller`） | `json` 或 `excel` | — |
| `localization` | Localization | Local data | `HCGF.Config`（`LocalizationInstaller`） | `json` 或 `excel` | — |
| `economy` | Economy & inventory | Game features | `HCGF.Template.Economy`（`EconomyInstaller`） | — | — |
| `checkin` | Daily check-in | Game features | `HCGF.Template.LiveOps`（`CheckInInstaller`，仅复制 `CheckIn/`） | — | — |
| `quests` | Quests | Game features | `HCGF.Template.LiveOps`（`QuestInstaller`，仅复制 `Quests/`） | — | — |
| `toast` | Toast | UI feedback | `HCGF.Template.UI`（`ToastInstaller`） | — | — |
| `flying` | Flying rewards | UI feedback | `HCGF.Template.UI`（`FlyingRewardInstaller`） | — | — |
| `ads` | Advertising | Monetization | `HCGF.Template.Monetization`（`MonetizationInstaller`） | — | 发布前替换模拟广告提供方。 |
| `iap` | In-app purchases | Monetization | `HCGF.Purchases`（`DevelopmentStoreInstaller`） | `account` | 发布前替换模拟商店与校验逻辑。 |
| `entitlements` | Permanent entitlements | Monetization | `HCGF.Template.Entitlements`（`EntitlementInstaller`） | — | — |
| `account` | Account | Online services | `HCGF.Cloud`、`HCGF.Network`（`DevelopmentAccountInstaller`） | — | 发布前替换本地账号与游客迁移后端。 |
| `cloud` | Cloud save | Online services | `HCGF.Cloud`（经账号安装器挂载 `CloudSaveInstaller`） | `account` | 发布前替换本地云存传输实现。 |
| `remote` | Remote Config | Online services | `HCGF.Config`（`RemoteConfigInstaller`） | — | — |
| `debug` | Debug tools | Developer tools | `HCGF.Template.Debug`（`DebugToolsInstaller`） | — | — |

物理与逻辑分离说明：
- `checkin` 与 `quests` 共用 `HCGF.Template.LiveOps` 程序集，但只会复制被选中的子目录（`CheckIn/` 或 `Quests/`）。
- `ads` 只读取去广告状态并记录激励历史，不会注册商店、账号或永久权益写入器；需要 `remove_ads` 等永久权益时请同时选择 `entitlements`。
- `remote` 兼容任意配置源（`json`、`excel`、`none`）且不依赖账号；内置提供方仅在内存中保存覆盖值，不发起网络请求。

## 3. 配置源与本地数据服务

| 选项 | 行为 |
|---|---|
| `--config json`（默认） | 默认同时启用 `tables` 和 `localization`；传入 `--module tables` 为仅配表（Tables Only），传入 `--module localization` 为仅本地化（Localization Only）。 |
| `--config excel` | 本地数据服务规则与 `json` 相同，额外包含 Luban/Excel 脚本（`prepare_excel.py`、`Luban/`）。详见 [CONFIG_PIPELINE.zh-CN.md](CONFIG_PIPELINE.zh-CN.md)。 |
| `--config none` | 禁用 `tables`、`localization`、`Data/` 和 `Core/Configs/`，但保留 `Game.Core`。传入 `--module tables` 或 `--module localization` 会被拒绝。 |

## 4. 常见 Create Game 命令行示例

先关闭 Unity，务必先加 `--preview` 预览，确认无误后再去掉 `--preview` 执行。

| 目标场景 | 命令参数 |
|---|---|
| 极简纯离线玩法 | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config none` |
| 经济 + 任务（JSON） | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module economy --module quests` |
| 离线优先广告（IAA） | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module ads` |
| 测试可重复内购 + 调试面板 | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module iap --module debug` |
| 混合变现：广告 + 永久去广告 | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module ads --module iap --module entitlements` |
| 云存档（自动添加 `account`） | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --module cloud` |
| 仅 Remote Config（无本地表） | `python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config none --module remote` |

### 在生成工程中测试模拟内购

使用 `--module iap --module debug`（按需附加 `--module entitlements`、`--module cloud`）建项。在 Play Mode 打开 **GM** 面板的 **Simulation** 分组：
- **Test Credit** — 每笔确认订单增加 1 点本地 `test_credit`。
- **Test Remove Ads**（安装 `entitlements` 时显示） — 发放 `remove_ads` 永久权益。
- **Toggle test sales** — 切换 `PurchaseService.AcceptNewPurchases`（停售新订单，但保持补单可用）。
- **Restore test orders** — 调用 `PurchaseService.RecoverAsync`，不得重复发奖。
- **Sync test progress**（安装 `cloud` 时显示） — 调用 `ICloudSaveCoordinator.SyncAsync`。

开发模拟适配器仅在 `UNITY_EDITOR || DEVELOPMENT_BUILD` 下编译。

## 5. `game-profile.json` 字段说明

游戏主工程根目录的 `game-profile.json` 记录了完整的解析结果：

| 字段 | 含义 |
|---|---|
| `schemaVersion`、`generatorVersion`、`unity` | 配置结构版本（`2`）、生成器版本（`"2.3"`）与 Unity 版本（`"2022.3.62f3"`）。 |
| `gameId`、`displayName` | 永久小写存档 ID 与游戏名称（Game Name）。 |
| `platform`、`platformNote` | 主工程中为 `"Shared"`（单平台生成时为目标平台名）及平台提示信息。 |
| `configSource` | `"json"`、`"excel"` 或 `"none"`。 |
| `requestedModules` | 用户显式请求的模块 ID 列表。 |
| `resolvedModules` | 最终安装的完整模块闭集（内置 + 显式选择 + 自动依赖 + 默认本地数据服务）。 |
| `dependencies` | 面向阅读的自动依赖说明（`"<Title> ← <parent>"`）。 |
| `kits` | 已安装到 `Assets/Template/Modules/` 下的套件目录。 |
| `directAssemblies`、`assemblies` | 直接引用和传递解析出的框架/套件程序集列表。 |
| `simulations` | 当前处于激活状态、发布前必须替换的模拟适配器警告。 |

如需核对实际运行时注册，请查看 `Assets/Game/Bootstrap/GameLifetimeScope.cs`（`InstallFrameworkModules`）和 `SelectionInstaller.cs`（`InstallSelection`）。

## 6. 初始化后增装模块（Manage Modules）

Manage Modules 支持向生成器 `2.3` 的游戏主工程增量添加未安装模块，不支持卸载模块或切换 `configSource`。

### Unity Editor

1. 在游戏主工程退出 Play Mode，打开 **HCGF → Manage Modules**（已安装模块锁定并标注 `(installed)`）。
2. 勾选需要新增的模块，点击 **Preview Changes**。核对 **Automatic dependencies**、模拟警告以及 **Update** / **Create** 文件清单（可点击 **Back** 修改）。
3. 点击 **Apply** 并等待重新编译。验证 `Boot` 场景与 `StarterPlayTests` 通过后，关闭所有目标平台编辑器并执行 **HCGF → Sync to Target Platforms**。

### 命令行

预览令牌绑定当前模块目录。预览后若 `Tools/creation/game_modules.json` 有任何变动，包括只改说明，或升级了本次增装工具，请重新预览后再应用。

关闭主工程 Unity 编辑器，在游戏主工程根目录执行。将预览命令返回的 `token` 原样传给 `--apply`，并保持 `--add` 列表一致：

```sh
python3 Tools/manage_modules.py --add quests --add economy
python3 Tools/manage_modules.py --add quests --add economy --apply <PREVIEW_TOKEN>
```

若从同版本的未初始化框架根目录执行，请给两条命令都附加 `--project ../Orbit`。

Manage Modules 会从 `Tools/creation/offline/` 读取已校验的套件源码，补齐缺失套件文件，更新 `SelectionInstaller.cs`、`StarterPlayTests.cs`、程序集引用和 `game-profile.json`，并将备份写入 `.hcgf/modules-<timestamp>/`。它不会改动场景、配置表、`GameEntry.cs`、`gameId`、`integritySalt` 或平台设置。若执行中断，请关闭 Unity 后运行 `python3 Tools/manage_modules.py --recover`。

## 7. 将纯广告游戏升级为混合变现（`upgrade_game.py`）

针对已关闭、使用生成器 `2.3` 创建且包含 `ads` 但不含 `account` 的游戏主工程，可在**同版本的未初始化框架根目录**运行 `Tools/upgrade_game.py` 生成新的混合变现副本：

```sh
python3 Tools/upgrade_game.py ../Orbit --compatibility --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

- 先看只读报告的 `supported`。没有历史基准会返回 `missing_historical_baseline`，禁止手改版本号绕过。省略 `--output` 只预览。对照 `threeWay` 中同版本重建模板、检测到的差异和目标变更，另查 `excluded` 与 `existingBrokenLinks`。离线套件的相对路径可能只在安装后有效。
- 升级保留源中实际存在的 README、`Docs/`、`AGENTS.md` 和 `.agents/skills/`，新增文档断链会阻止交付。若旧版链接指向未复制的 `Samples/` 或 `.github/workflows/`，请按报告核对中英文文档，改为行内路径或有效地址后重新预览。工具不会代改或补回已删除的文档。若开发版发行保护脚本被改写或删除，先核对商业适配器并处理冲突，避免模拟支付进入发行构建。
- 先恢复未完成的建项、增装或同步。保留旧工程和本地 SDK。副本不带 `TargetPlatforms/`、`.hcgf/` 和其他代理设置。在独立目录重建目标并恢复所需 SDK 输入，核对业务、旧档和未完订单。发生履约后先对账并前向修复，未证明可读新档前禁止降级。
- 省略 `--cloud` 只添加 `iap` + `entitlements`（及自动依赖 `account`），不添加云存档。
- `--output` 必须是源工程之外的新目录。
- 工具会保留 `gameId`、`integritySalt`、`Assets/Settings/`、`ProjectSettings/`、`Sources/`、自定义游戏文件及既有 `.meta` GUID。若受管脚本（如 `SelectionInstaller.cs`）已被修改，工具会中止并提示手工合并。升级后需重建平台副本，并重点验证旧存档迁移与订单恢复。

## 8. 模块实现文档

### 框架核心包 README

- **生命周期与状态**：[Core](../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md) · [Bootstrap](../Packages/com.hcgf.framework/Runtime/Bootstrap/README.zh-CN.md) · [Session](../Packages/com.hcgf.framework/Runtime/Session/README.zh-CN.md) · [Save](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)
- **表现层与数据**：[Assets](../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md) · [UI](../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md) · [Audio](../Packages/com.hcgf.framework/Runtime/Audio/README.zh-CN.md) · [Config](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)
- **联机与商业化**：[Network](../Packages/com.hcgf.framework/Runtime/Network/README.zh-CN.md) · [Cloud](../Packages/com.hcgf.framework/Runtime/Cloud/README.zh-CN.md) · [Purchases](../Packages/com.hcgf.framework/Runtime/Purchases/README.zh-CN.md)
- **平台适配**：[Platform](../Packages/com.hcgf.framework/Runtime/Platform/README.zh-CN.md) · [Platform.WeChat](../Packages/com.hcgf.framework/Runtime/Platform.WeChat/README.zh-CN.md) · [Platform.Douyin](../Packages/com.hcgf.framework/Runtime/Platform.Douyin/README.zh-CN.md)
- **玩法库与编辑器工具**：[UtilityAI](../Packages/com.hcgf.framework/Runtime/UtilityAI/README.zh-CN.md) · [Rewind](../Packages/com.hcgf.framework/Runtime/Rewind/README.zh-CN.md) · [Editor](../Packages/com.hcgf.framework/Editor/README.zh-CN.md)

### 可选套件 README

请在项目已安装的套件目录（或未初始化的框架根工程）中直接阅读：
- `Assets/Template/Modules/Economy/README.zh-CN.md`
- `Assets/Template/Modules/LiveOps/README.zh-CN.md`
- `Assets/Template/Modules/Monetization/README.zh-CN.md`
- `Assets/Template/Modules/UI/README.zh-CN.md`
- `Assets/Template/Modules/Debug/README.zh-CN.md`

## 规则

- 保持 `Assets/Game/Bootstrap/GameLifetimeScope.cs` 中的 `InstallSelection(builder);` 调用不变，将自定义注册写在 `ConfigureGame` 中，否则 Manage Modules 无法更新注册代码。
- 保持 `generatorVersion` 与 `game-profile.json` 完整，切勿手工编辑 `game-profile.json`。
- 原样提交 `Tools/creation/offline/`；Manage Modules 会对照 `Tools/creation/host-seed.json` 校验每个缓存的套件文件。
- 正式发布前必须替换 `simulations` 中列出的所有模拟适配器（`ads`、`iap`、`account`、`cloud`）；`DevelopmentAdapterGuard.cs` 会阻止包含开发模拟器的正式构建。
- 如需查看更精简的裁剪组合，可运行 `python3 Tools/verification/verify_combinations.py --list`（详见 [TESTING.zh-CN.md](TESTING.zh-CN.md)）。
