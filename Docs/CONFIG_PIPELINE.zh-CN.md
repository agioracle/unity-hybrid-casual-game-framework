# 配置表与本地化管线

[English](CONFIG_PIPELINE.md)

本文档介绍如何在 HCGF 中编写、校验、导出和读取静态游戏配置表与本地化文本，涵盖 JSON 与 Excel/Luban 两种工作流、生成的 Unity 绑定资产，以及本地配置表与 Remote Config 的边界。

## 概览

每个项目的所有配置表和本地化文本必须使用**唯一一种**源格式：JSON（`Sources/ConfigSource/JSON/`）或 Excel/Luban（`Sources/ConfigSource/Luban/Excels/`）。同一源目录下混用 `.json` 和 `.xlsx` 会直接报错。

- **主游戏工程（main game）：** 在 `Sources/ConfigSource/` 下编写。
- **示例工程（Samples）：** 在 `Samples/Sources/ConfigSource/` 下编写，并在 CLI 命令中追加 `--sample`。
- **未初始化的框架宿主：** **HCGF → Config** 菜单被禁用，原地导出与格式转换会被拒绝。在宿主中可运行 `python3 -m unittest Tools.tests.test_host_skeleton -v`，在临时游戏副本中验证默认配置生成。

Generator 2.3 支持独立安装 `TableInstaller`（`IConfigService`）与 `LocalizationInstaller`（`ILocalizationService`）：

| 模块组合 | Boot 注册的服务 | 源目录状态 |
|---|---|---|
| `tables` + `localization` | `IConfigService`、`ILocalizationService` | 完整的 JSON 或 Excel 源 |
| 仅 `tables` | `IConfigService` | 完整的源（运行时不加载本地化） |
| 仅 `localization` | `ILocalizationService` | 完整的源（直接读取 `startup.ready`） |
| `none` | 均不注册 | 不创建 `Sources/ConfigSource/` |

仅手动添加源文件无法启用配置表或本地化。如需在创建后补装未选中的服务，请使用 **HCGF → Manage Modules**；Manage Modules 不支持在 JSON 与 Excel 格式之间切换（详见 [MODULES.zh-CN.md](MODULES.zh-CN.md)）。

### 本地配置表与 Remote Config 的区别

静态策划数据（关卡、道具、商店目录）放在本地配置表中；线上 A/B 实验或热调参数使用 **Remote Config**（`RemoteConfigInstaller`，模块 ID 为 `remote-config`）。即使 `configSource` 为 `none`，也可单独启用 Remote Config，且远程覆盖值不会修改已生成的本地表。拉取策略与类型化读取接口（`GetInt`、`GetFloat`、`GetBool`、`GetString`）见 [HCGF.Config 说明](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)。

## Unity 菜单与 CLI 命令

在已初始化的主游戏工程中，**HCGF → Config** 提供三个菜单项（位于 `Assets/Editor/Config/ConfigManifestRefreshTool.cs`）：

- **HCGF → Config → Export Configs** — 运行 `Sources/ConfigSource/export_configs.py`，随后执行 `--check --bindings` 校验并刷新 Unity 资产。
- **HCGF → Config → Validate Configs** — 只读检查漂移，并校验 `Assets/Game/Data/ConfigManifest.asset` 上的每个 `TextAsset` 引用。
- **HCGF → Config → Open Config Source** — 打开当前生效的 `JSON` 或 `Luban/Excels` 目录。

在平台目标副本（存在 `.hcgf-profile.json`）中，仅 **Validate Configs** 可用。请在主游戏工程中修改并导出，再同步到目标副本。

在命令行中运行（针对 `Samples/` 时追加 `--sample`）：

```sh
# 输出当前生效的源目录（"JSON" 或 "Luban/Excels"）
python3 Sources/ConfigSource/export_configs.py --source-dir

# 导出生成的 C#、运行时 JSON 与 ConfigManifest.asset
python3 Sources/ConfigSource/export_configs.py

# 只读校验无漂移，并输出预期的 Unity 绑定清单
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

| 参数 | 行为 |
|---|---|
| *（无参数）* | 校验输入并写入生成文件；成功返回 `0`，错误返回 `2`。 |
| `--check` | 仅校验并检测漂移，不写入文件；无漂移返回 `0`，存在漂移返回 `1`，错误返回 `2`。 |
| `--source-dir` | 输出 `JSON` 或 `Luban/Excels`，不生成文件。与 `--check` 互斥。 |
| `--bindings` | 在输出的 JSON 报告中包含预期的 `ConfigManifest` 字段名与资产路径。 |
| `--sample` | 指向 `Samples/Sources/ConfigSource/` 与 `Samples/Assets/Game/`（当 `Samples/Sources/ConfigSource` 存在时可用）。 |

Unity 优先调用环境变量 `HCGF_PYTHON`，未设置时依次使用 `/opt/homebrew/bin/python3`（若存在）或 `python3`。

## 使用 JSON 编写配置

JSON 源文件位于 `Sources/ConfigSource/JSON/`，包含 `schema.json`、每张表对应的 `.json` 文件，以及 `Localization/*.json` 本地化文件。

### 新增一张 JSON 表

1. 在 `Sources/ConfigSource/JSON/schema.json` 的 `records` 数组中追加行结构定义（保留 `"version": 1`）：

```json
{
  "name": "StageRule",
  "fields": [
    { "name": "id", "type": "string", "default": "" },
    { "name": "maxMoves", "type": "int", "default": 0 }
  ]
}
```

2. 在 `schema.json` 的 `tables` 数组中追加表绑定。`name`、`file`、`constant`、`location` 和 `manifestField` 在各自命名空间内必须唯一：

```json
{
  "name": "StageRules",
  "row": "StageRule",
  "member": "stages",
  "file": "stages.json",
  "key": "id",
  "constant": "StagesLocation",
  "location": "Configs/Tables/stages",
  "manifestField": "stagesJson"
}
```

3. 创建 `Sources/ConfigSource/JSON/stages.json`，根对象中只包含一个与 `member` 同名的数组：

```json
{
  "stages": [
    { "id": "tutorial", "maxMoves": 12 }
  ]
}
```

4. 导出并验证无漂移：

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

### Schema 规则

- **字段类型：** 支持 `string`、`bool`、`int`、`long`、`float`、命名 `enums`（成员名到唯一 `int` 的映射）、无环嵌套 `records` 以及数组（`<type>[]`，默认值必须为空数组 `[]`）。嵌套 record 字段会自动生成 `new <Record>()`，不得指定 `default`。
- **主键与外键引用：** `key` 必须是双端共享（`group: "both"`）的 `string`、`int` 或 `long` 字段，值必须唯一且非空。字段的 `ref` 指向另一张带主键的表，且类型必须完全一致；生成的表会实现 `IConfigReferenceValidator`，在 `ConfigService.LoadAllAsync` 期间校验跨表引用。
- **客户端/服务端分离：** `group` 默认为 `"both"`，可选 `"client"` 或 `"server"`。在表定义上设置 `"server": true` 会向 `Sources/ConfigSource/Server/<file>` 导出服务端投影 JSON。客户端资产永远不会包含仅服务端字段。
- **本地化：** 在 `localization.bindings` 中声明语言文件并存放于 `JSON/Localization/`。所有语言文件必须包含完全一致的唯一非空键集合及非空译文。源目录中不得存在多余的 `.json` 文件。

## 使用 Excel 与 Luban 编写配置

在 **HCGF → Create Game** 中选择 Excel，即可初始化 `Sources/ConfigSource/Luban/Excels/`。

### 环境要求

- 在 Unity 和命令行共用的同一个 Python 解释器中安装 `openpyxl==3.1.5`（用 `python3 -m pip show openpyxl` 检查）。
- 安装 .NET 10 运行时（`net10.0`、`Microsoft.NETCore.App 10.0.0`）以运行内置的 Luban 编译器（`Sources/ConfigSource/Luban/Tools/Luban.dll`，受 `sha256.json` 校验）。可用 `dotnet --list-runtimes` 检查；若 `dotnet` 不在 `PATH` 中，请设置环境变量 `HCGF_DOTNET`。

### 工作簿结构

1. 在 `Luban/Excels/` 中保留三张定义表：`__tables__.xlsx`、`__beans__.xlsx` 和 `__enums__.xlsx`。同时维护原生 Luban 表页与 `#HCGF` 绑定表页、`#Languages` 以及 `#FieldOptions`（用于非默认值与 `ref` 引用声明）。
2. 数据表放在 `Luban/Excels/Tables/`，本地化表放在 `Luban/Excels/Local/`。文件名必须符合 `<前缀>-<RowName>-<说明>.xlsx`（例如 `1-StageRule-Example.xlsx`）。
3. 每张数据工作簿仅包含一个工作表，前四行 A 列依次为 `##var`、`##type`、`##group`（`c`、`s`、`c,s` 或留空）和 `##`（非空字段说明），随后为数据行（A 列必须留空）。每张 Excel 数据表必须声明 `key`。单元格只能存字面量，禁止公式或错误单元格；绝对值 `>= 10^15` 的 `long` 值需按文本格式存储。导出前务必保存并关闭工作簿。

### 在 JSON 与 Excel 之间转换

在已备份的已初始化游戏工程中执行：

```sh
python3 Sources/ConfigSource/prepare_excel.py --to excel
# 或
python3 Sources/ConfigSource/prepare_excel.py --to json
```

转换脚本会在临时目录执行完整的往返构建，确认表数据、译文以及生成的 `.cs`/`.asset`/`.meta` 契约完全一致后，才替换当前源目录。切勿在未初始化的框架宿主上执行格式转换。

## 生成产物与运行时读取

导出工具生成以下文件：

| 输出路径 | 内容 |
|---|---|
| `Assets/Game/Core/Configs/Generated/GameConfigTables.cs` | 生成的枚举、记录 DTO（含 `Copy()`）以及表类（`Parse(TextAsset)`、`FindByKey`、`IConfigReferenceValidator`、`static partial void ValidateParsed`）。 |
| `Assets/Game/Core/Configs/Generated/ConfigManifest.cs` | 地址常量、`TextAsset` 字段、`ResolveByLocation(string)`，以及（当 `Sources/ConfigSource/registration.enabled` 存在时）`Register(IConfigService, ILocalizationService)`。 |
| `Assets/Game/Data/Configs/Tables/*.json` | 客户端投影后的运行时表 JSON。 |
| `Assets/Game/Data/Configs/Localization/*.json` | 各语言的运行时本地化 JSON。 |
| `Assets/Game/Data/ConfigManifest.asset` | 序列化的 `ConfigManifest` 资产，绑定所有生成的 `TextAsset` 并保留原有 `.meta` GUID。 |

启动阶段，`GameConfigBootStep`（顺序 `BootOrder.Config - 1`）调用 `ConfigManifest.Register(_configs, _loc)`，随后 `LocalConfigBootStep`（顺序 `BootOrder.Config`）调用 `IConfigService.LoadAllAsync` 顺序加载、解析、校验跨表引用并原子发布全部配置表。

Boot 完成后，在引用了 `Game.Core` 与 `HCGF.Config` 的程序集中注入 `HCGF.Config.IConfigService` 读取表数据：

```csharp
using Game.Core.Configs;
using HCGF.Config;

var rule = _configs.Get<StageRules>().FindByKey("tutorial");
if (rule == null || rule.maxMoves <= 0)
    throw new System.InvalidOperationException("Invalid tutorial move limit");
```

通过 `ILocalizationService` 读取本地化文本：

```csharp
string label = _localization.Get("startup.ready");
```

`LocalizationService` 优先查找 `CurrentLanguage`，未命中时回退至 `"en"`，最终返回原始 key。调用 `SetLanguage(code)` 会持久化语言选择并发布 `LanguageChangedEvent`。

## 规则

- **切勿手改生成文件**（`Assets/Game/Core/Configs/Generated/*`、`Assets/Game/Data/Configs/*`、`Assets/Game/Data/ConfigManifest.asset`），因为下次导出会覆盖改动或导致 `--check` 失败。自定义查询方法或 `ValidateParsed` 校验请写在 `Generated/` 目录之外的 `partial` 类中。
- **始终保留生成脚本与资产的 `.meta` GUID**，避免破坏 `Boot.unity` 与 `ConfigManifest.asset` 的序列化引用。
- **每次导出后运行 `--check --bindings`**，并等待 Unity 完成脚本重编译后再运行 `Boot.unity`。
- **禁止在 `Sources/ConfigSource/JSON/` 或 `Luban/Excels/` 中放置备份或多余文件**，导出器遇到未声明的 `.json` 或 `.xlsx` 文件会直接失败。
- **从干净的框架宿主验证端到端流程**：运行 `python3 Tools/verification/verify_creation.py --case config-menu --case daily --case store --case modules`（详见 [TESTING.zh-CN.md](TESTING.zh-CN.md)）。
