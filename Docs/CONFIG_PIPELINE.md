# Game configuration tables

[简体中文](CONFIG_PIPELINE.zh-CN.md)

Each game uses one source format for all tables and translations. The exporter detects the active files and rejects mixed formats, missing inputs and per-table overrides. Compiler metadata, server outputs and Unity assets do not select the format.

## JSON mode (default)

Only the Python standard library, `export_configs.py` and the JSON source tree are needed to export. The Excel adapter under `Luban/` is loaded only for Excel. Use `Sources/ConfigSource/JSON/schema.json` for definitions and bindings. Edit `levels.json`, `shop.json` and `previews.json` beside it. Keep translations in `JSON/Localization/loc_en.json` and `loc_zh.json` with matching keys.

## Excel mode

Excel mode has no `schema.json`. The bundled `Luban/Tools/Luban.dll` reads `Luban/luban.conf` with the `gameframex` importer. Under `Sources/ConfigSource/Luban/Excels/`, place one workbook per row type in `Tables/`, e.g. `A-LevelConfigEntry-关卡.xlsx`, `B-ShopOfferConfig-商店.xlsx`, `C-RewardPreview-奖励预览.xlsx`. Use `Local/L-Localization-文本.xlsx` for key and language columns.

Define fields directly in the four workbook headers. Use `##var` for names, `##type` for types, `##group` for c, s, c,s or blank and `##` for descriptions. Start data on row 5 with column A empty. Paste formulas as values.

The three definition workbooks use native Luban headers. Define structs in `__beans__.xlsx` and enums in `__enums__.xlsx`. The importer discovers tables by filename. Three additional sheets in `__tables__.xlsx` preserve Unity bindings and are ignored by the native importer.

- `#HCGF` maps existing table names, row types, keys and asset bindings. New tables default to Tb followed by the row name and use the first field as key.
- `#FieldOptions` stores nonstandard defaults and references. Update affected entries when renaming fields.
- `#Languages` maps language codes to manifest fields and filenames.

The adapter targets single-key data tables, one localization workbook and the types below. Arbitrary extensions and hotfix code from other projects are outside this scope.

## Switching and exporting

The default project ships the tools and compiler settings. Workbooks are created when switching to Excel. Switching requires .NET 10 and openpyxl. Set `HCGF_DOTNET` if dotnet is outside PATH. Save and close workbooks and keep originals in version control. Choose one target.

```sh
python3 -m pip install openpyxl==3.1.5
python3 Sources/ConfigSource/prepare_excel.py --to excel
# Or return to JSON
python3 Sources/ConfigSource/prepare_excel.py --to json
```

Conversion compares data, C#, Manifest and GUIDs in staging before replacing old sources. Returning to JSON discards workbook styles and comments. For older projects, consolidate to JSON with the previous tools first. Move the schema and table sources to `JSON/` and copy translations into `JSON/Localization/`.

Both modes use the following commands. Treat `Assets/Game/Data/Configs/` as output only. Register new parsers explicitly in `GameConfigBootStep`.

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

## Types, validation and groups

- Scalars include string, bool, int, long and float. Define enums in `enums`, use names for defaults and Excel, integers for JSON. Use text for long identifiers in Excel to preserve precision.
- Use a record name for a nested object and append `[]` for arrays. In Excel, separate record fields in declaration order with commas and list elements with pipes, e.g. `coin,50|energy,1`. Keep JSON for delimiter conflicts or complex nesting. Recursive records are rejected.
- A shared string or integer `key` generates `FindByKey`, returning a detached copy or null. A field's `ref` names a table with a matching key type. Export validates all references. At runtime `IConfigReferenceValidator` rechecks client references after parsing the entire batch, before publication. Put game rules in `ValidateParsed`.
- Set field `group` to `client`, `server` or the default `both`. Enable `"server": true` per table for separate JSON under `Sources/ConfigSource/Server/<file>`. Client data and DTOs exclude server fields. Remove obsolete artifacts when disabling server output. No deployment occurs.

Luban emits temporary JSON only. No GameFrameX runtime, additional Unity package or binary format is needed. Atomic table publication excludes separate localization and remote parameter loading.
