# Migrating JSON and Excel tables

[简体中文](CONFIG_PIPELINE.zh-CN.md)

## Plan and acceptance

1. In phase B, opt into Excel per table. Round-trip levels, shop and translations through pinned Luban and compare fields, order and existing GUIDs. The default JSON project needs no .NET installation.
2. In phase C, use shared HCGF Python code templates for either input. Exercise enums, nested arrays, deep copies and level references with `RewardPreviewTable`. This example never grants rewards or changes offer, save or transaction IDs.
3. Run generation, drift checks, Python tests, isolated EditMode and PlayMode suites, asset validation and contract checks. Failed references must leave the previous generation available.

## Try one table

Run from the repository root. JSON users can go straight to export. The framework and generated levels games include `Sources/ConfigSource/Tools/Luban`. Excel requires .NET 10 and openpyxl. The adapter verifies SHA-256 hashes and the Luban build ID before export. No extra checkout or DLL location is required. Use one sheet and typed numeric and boolean cells. Paste formulas as values before export. Formula and error cells are rejected because cached results can be stale or missing.

```sh
# Set HCGF_DOTNET to the absolute executable path if dotnet is outside PATH.
python3 -m pip install openpyxl==3.1.5
python3 Sources/ConfigSource/prepare_excel.py LevelConfigTable
```

This creates `Sources/ConfigSource/Luban/levels.xlsx` without taking ownership or overwriting workbooks. All four workbooks freeze the first four rows and column A. Start data on row 5 with column A empty. For older single-header sheets insert rows 2–4 or regenerate from the original JSON.

| Row | Column A | From column B onward |
|---|---|---|
| 1 | `##var` | Field names |
| 2 | `##type` | Luban types such as `int` and `(list#sep=\|),PreviewItem` |
| 3 | `##group` | Client `c`, server `s`, shared `c,s` |
| 4 | `##` | Nonempty descriptions, initialized from `description` or the field name |

Names, types and groups must agree with `schema.json`. Keep the original JSON in version history. Move the source `levels.json` out of the source directory and add `"excel": "levels.xlsx"` to its table in the same change. Keep the file, key, location and manifest field. Other tables can remain JSON. Conflicting sources, missing tools and failed exports block generation.

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
python3 -m unittest discover -s Tools/tests -v
```

Review semantic changes under `Assets/Game/Data/Configs/Tables`. To roll back, remove the excel property, restore current complete source JSON and regenerate. Client output omits server-only fields, so retain the original full data. Register new parsers explicitly in `GameConfigBootStep`. Keep reading through `IConfigService.Get<T>()`.

## Types, validation and groups

- Scalars include string, bool, int, long and float. Define enums in `enums`, use names for defaults and Excel, integers for JSON. Use text for long identifiers in Excel to preserve precision.
- Use a record name for a nested object and append `[]` for arrays. In Excel, separate record fields in declaration order with commas and list elements with pipes, e.g. `coin,50|energy,1`. Keep JSON for delimiter conflicts or complex nesting. Recursive records are rejected.
- A shared string or integer `key` generates `FindByKey`, returning a detached copy or null. A field's `ref` names a table with a matching key type. Export validates all references. At runtime `IConfigReferenceValidator` rechecks client references after parsing the entire batch, before publication. Put game rules in `ValidateParsed`.
- Set field `group` to `client`, `server` or the default `both`. Enable `"server": true` per table for separate JSON under `Sources/ConfigSource/Server/<file>`. Client data and DTOs exclude server fields. Remove obsolete artifacts when disabling server output. No deployment occurs.
- Run `prepare_excel.py Localization` and add `"excel": "Localization.xlsx"` to `localization`. Use key plus one column per binding language, with no empty translations. Existing language files become outputs. JSON mode keeps direct editing of both language files.

Luban emits temporary JSON only. No GameFrameX runtime, additional Unity package or binary format is needed. Atomic table publication excludes separate localization and remote parameter loading.
