# Configuration Pipeline

[简体中文](CONFIG_PIPELINE.zh-CN.md)

This guide explains how to author, validate, export, and read static game tables and localization strings in HCGF. It covers both JSON and Excel/Luban workflows, generated Unity bindings, and how local tables relate to Remote Config.

## Overview

Each project uses **one** source format for all tables and translations: either JSON (`Sources/ConfigSource/JSON/`) or Excel/Luban (`Sources/ConfigSource/Luban/Excels/`). Mixing `.json` and `.xlsx` files in the same source tree is rejected.

- **Main game:** author under `Sources/ConfigSource/`.
- **Samples:** author under `Samples/Sources/ConfigSource/` and pass `--sample` to CLI commands.
- **Uninitialized framework host:** **HCGF → Config** menu items are disabled and in-place export/conversion is rejected. Run `python3 -m unittest Tools.tests.test_host_skeleton -v` to test default config generation in a disposable game.

Generator 2.3 installs `TableInstaller` (`IConfigService`) and `LocalizationInstaller` (`ILocalizationService`) independently:

| Selection | Services registered at Boot | Authoring source |
|---|---|---|
| `tables` + `localization` | `IConfigService`, `ILocalizationService` | Complete JSON or Excel source |
| `tables` only | `IConfigService` | Complete source (localization unused at runtime) |
| `localization` only | `ILocalizationService` | Complete source (`startup.ready` read directly) |
| `none` | Neither | No `Sources/ConfigSource/` created |

Adding source files alone does not enable tables or localization. Use **HCGF → Manage Modules** to add an unselected service; Manage Modules cannot switch between JSON and Excel formats (see [MODULES.md](MODULES.md)).

### Local tables vs. Remote Config

Use local tables for static design data (levels, items, shop catalog) and **Remote Config** (`RemoteConfigInstaller`, module ID `remote-config`) for live A/B or tuning overrides. Remote Config works even when `configSource` is `none`, and its overrides never mutate generated tables. See [HCGF.Config README](../Packages/com.hcgf.framework/Runtime/Config/README.md) for fetch policy and typed getters (`GetInt`, `GetFloat`, `GetBool`, `GetString`).

## Unity menu and CLI commands

In an initialized main game, **HCGF → Config** provides three actions (defined in `Assets/Editor/Config/ConfigManifestRefreshTool.cs`):

- **HCGF → Config → Export Configs** — runs `Sources/ConfigSource/export_configs.py`, then verifies bindings with `--check --bindings` and refreshes Unity assets.
- **HCGF → Config → Validate Configs** — checks for drift and validates every `TextAsset` reference on `Assets/Game/Data/ConfigManifest.asset` without writing files.
- **HCGF → Config → Open Config Source** — opens the active `JSON` or `Luban/Excels` directory.

In a platform target copy (`.hcgf-profile.json` present), only **Validate Configs** is enabled. Author and export in the main game, then sync.

From the shell (add `--sample` when targeting `Samples/`):

```sh
# Print the active source directory ("JSON" or "Luban/Excels")
python3 Sources/ConfigSource/export_configs.py --source-dir

# Export generated C#, runtime JSON, and ConfigManifest.asset
python3 Sources/ConfigSource/export_configs.py

# Verify zero drift and print expected Unity bindings without writing
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

| Flag | Behavior |
|---|---|
| *(none)* | Validates inputs and writes generated files; exits `0` on success, `2` on error. |
| `--check` | Validates and checks for drift without writing; exits `0` if clean, `1` if drifted, `2` on error. |
| `--source-dir` | Prints `JSON` or `Luban/Excels` without generating outputs. Mutually exclusive with `--check`. |
| `--bindings` | Includes expected `ConfigManifest` field names and asset paths in the JSON report. |
| `--sample` | Targets `Samples/Sources/ConfigSource/` and `Samples/Assets/Game/` (available when `Samples/Sources/ConfigSource` exists). |

Unity invokes `HCGF_PYTHON` if set, otherwise `/opt/homebrew/bin/python3` (if present) or `python3`.

## Authoring with JSON

JSON sources live under `Sources/ConfigSource/JSON/` with `schema.json`, one `.json` file per table, and `Localization/*.json` files.

### Add a JSON table

1. Append a record definition to `records` in `Sources/ConfigSource/JSON/schema.json` (keep `"version": 1`):

```json
{
  "name": "StageRule",
  "fields": [
    { "name": "id", "type": "string", "default": "" },
    { "name": "maxMoves", "type": "int", "default": 0 }
  ]
}
```

2. Append a table binding to `tables` in `schema.json`. Each `name`, `file`, `constant`, `location`, and `manifestField` must be unique:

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

3. Create `Sources/ConfigSource/JSON/stages.json` containing one root object with a single array matching `member`:

```json
{
  "stages": [
    { "id": "tutorial", "maxMoves": 12 }
  ]
}
```

4. Export and verify zero drift:

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

### Schema rules

- **Field types:** `string`, `bool`, `int`, `long`, `float`, named `enums` (maps of member name to unique `int`), acyclic nested `records`, and arrays (`<type>[]`, whose default must be empty `[]`). Nested record fields generate `new <Record>()` automatically and must not specify `default`.
- **Keys and references:** `key` must be a shared (`group: "both"`) `string`, `int`, or `long` field with unique, nonblank values. A field's `ref` names a keyed table whose key has the exact same type; generated tables implement `IConfigReferenceValidator` to validate references during `ConfigService.LoadAllAsync`.
- **Client/server split:** `group` defaults to `"both"` and accepts `"client"` or `"server"`. Set `"server": true` on a table to emit server-projected JSON to `Sources/ConfigSource/Server/<file>`. Client assets never contain `server`-only fields.
- **Localization:** declare language files in `localization.bindings` and store them under `JSON/Localization/`. Every language file must contain the exact same set of unique, nonblank keys and nonblank values. No stray `.json` files are allowed in the source tree.

## Authoring with Excel and Luban

Select Excel in **HCGF → Create Game** to initialize `Sources/ConfigSource/Luban/Excels/`.

### Prerequisites

- Python package `openpyxl==3.1.5` installed in the same Python interpreter used by Unity and the shell (`python3 -m pip show openpyxl`).
- .NET 10 runtime (`net10.0`, `Microsoft.NETCore.App 10.0.0`) for the bundled Luban compiler (`Sources/ConfigSource/Luban/Tools/Luban.dll`, verified by `sha256.json`). Check with `dotnet --list-runtimes` and set `HCGF_DOTNET` if `dotnet` is not on `PATH`.

### Workbook layout

1. Keep the three definition workbooks in `Luban/Excels/`: `__tables__.xlsx`, `__beans__.xlsx`, and `__enums__.xlsx`. Maintain native Luban sheets alongside the `#HCGF` binding sheet, `#Languages`, and `#FieldOptions` (for non-default field values and `ref` targets).
2. Place data workbooks in `Luban/Excels/Tables/` and localization workbooks in `Luban/Excels/Local/`. Filenames must match `<Prefix>-<RowName>-<Description>.xlsx` (for example `1-StageRule-Example.xlsx`).
3. Each data workbook has one sheet with four header rows in column A: `##var`, `##type`, `##group` (`c`, `s`, `c,s`, or blank), and `##` (nonblank description), followed by data rows with an empty column A. Every Excel data table requires a `key`. Store literal values only (no formulas or error cells; store `long` values with `|v| >= 10^15` as text). Save and close workbooks before exporting.

### Convert between JSON and Excel

In a backed-up initialized game, run:

```sh
python3 Sources/ConfigSource/prepare_excel.py --to excel
# or
python3 Sources/ConfigSource/prepare_excel.py --to json
```

The converter stages a full round-trip build and verifies that table values, translations, and generated `.cs`/`.asset`/`.meta` contracts match before replacing the active source directory. Never run format conversion on the uninitialized framework host.

## Generated outputs and runtime usage

The exporter writes:

| Output path | Contents |
|---|---|
| `Assets/Game/Core/Configs/Generated/GameConfigTables.cs` | Generated enums, record DTOs (with `Copy()`), and table classes (`Parse(TextAsset)`, `FindByKey`, `IConfigReferenceValidator`, `static partial void ValidateParsed`). |
| `Assets/Game/Core/Configs/Generated/ConfigManifest.cs` | Location constants, `TextAsset` fields, `ResolveByLocation(string)`, and (when `Sources/ConfigSource/registration.enabled` exists) `Register(IConfigService, ILocalizationService)`. |
| `Assets/Game/Data/Configs/Tables/*.json` | Client-projected runtime table JSON. |
| `Assets/Game/Data/Configs/Localization/*.json` | Runtime localization JSON per language. |
| `Assets/Game/Data/ConfigManifest.asset` | Serialized `ConfigManifest` linking every generated `TextAsset` while preserving existing `.meta` GUIDs. |

At Boot, `GameConfigBootStep` (order `BootOrder.Config - 1`) calls `ConfigManifest.Register(_configs, _loc)`, then `LocalConfigBootStep` (order `BootOrder.Config`) calls `IConfigService.LoadAllAsync` to load, parse, validate cross-table references, and publish all tables atomically.

Read tables after Boot by injecting `HCGF.Config.IConfigService` (in an assembly referencing `Game.Core` and `HCGF.Config`):

```csharp
using Game.Core.Configs;
using HCGF.Config;

var rule = _configs.Get<StageRules>().FindByKey("tutorial");
if (rule == null || rule.maxMoves <= 0)
    throw new System.InvalidOperationException("Invalid tutorial move limit");
```

Read translations via `ILocalizationService`:

```csharp
string label = _localization.Get("startup.ready");
```

`LocalizationService` looks up `CurrentLanguage`, falls back to `"en"`, and finally returns the raw key. Calling `SetLanguage(code)` persists the choice and publishes `LanguageChangedEvent`.

## Rules

- **Never hand-edit generated files** (`Assets/Game/Core/Configs/Generated/*`, `Assets/Game/Data/Configs/*`, `Assets/Game/Data/ConfigManifest.asset`) because the next export overwrites them or fails `--check`. Put custom query helpers or `ValidateParsed` hooks in partial classes outside `Generated/`.
- **Always preserve `.meta` GUIDs** for generated scripts and assets so `Boot.unity` and `ConfigManifest.asset` references do not break.
- **Run `--check --bindings` after every export** and wait for Unity to finish recompiling before entering Play Mode on `Boot.unity`.
- **Keep extra or backup files out of `Sources/ConfigSource/JSON/` and `Luban/Excels/`** because the exporter fails on unexpected `.json` or `.xlsx` files.
- **Verify end-to-end changes** from the clean framework with `python3 Tools/verification/verify_creation.py --case config-menu --case daily --case store --case modules` (see [TESTING.md](TESTING.md)).
