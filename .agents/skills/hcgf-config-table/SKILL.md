---
name: hcgf-config-table
description: >-
  Adds or updates read-only game design config tables and localization dictionaries in HCGF projects.
  Use when the user asks to create or modify level configs, shop offers, item balances, Luban/JSON tables,
  or localization strings under Sources/ConfigSource/ and Assets/Game/Data/.
---

# HCGF Config & Localization Pipeline Skill

Follow this procedure when adding or updating static design configs or localization keys without violating HCGF's zero-`Resources/` rule.

## 1. Author & Export Config Data

1. Use exactly one source tree per game. JSON tables and schema belong in `Sources/ConfigSource/JSON/`. Excel mode uses `Sources/ConfigSource/Luban/Excels/` with native GameFrameX headers and __tables__, __beans__, __enums__ workbooks. Never mix them. See [the migration guide](../../../Docs/CONFIG_PIPELINE.md).
2. Run the export script from the repository root to validate the active source and publish tables into `Assets/Game/Data/Configs/Tables/`:
   - Script: [export_configs.py](../../../Sources/ConfigSource/export_configs.py)
   - Command: `python3 Sources/ConfigSource/export_configs.py`
3. Edit translations in `JSON/Localization/` or `Luban/Excels/Local/` under the active source. Files under `Assets/Game/Data/Configs/` are outputs only.

## 2. Generate Schema and Manifest; Register Boot Parsers

1. Define DTO fields/defaults, table files/locations and manifest bindings in `Sources/ConfigSource/JSON/schema.json` or in Excel headers and definition sheets. Excel never reads schema.json. Run `python3 Sources/ConfigSource/export_configs.py`; never hand-edit `Assets/Game/Core/Configs/Generated/` or `Assets/Game/Data/ConfigManifest.asset`.
2. The standard-library generator emits DTOs, Parse factories, manifest code, table data and GUID bindings. It preserves existing `.meta` GUIDs; new outputs receive stable GUIDs. Supported fields include string, bool, int, long, float, enums, nested records, arrays and keyed references. Unsupported types, duplicate declarations, missing/unknown table fields and invalid scalar values fail before writing.
3. Keep query helpers and game policies in partial classes outside `Generated/`, such as `GameConfigQueries.cs`. Do not insert business methods into generated output.
4. For a new table, explicitly register its parser in `GameConfigBootStep` at `BootOrder.Config - 1`. The generator does not silently register optional services.
5. Run `python3 Sources/ConfigSource/export_configs.py --check`; this detects missing/modified output without writing. CI and the isolated runner enforce this check. `Game -> Refresh Config Manifest` only reimports and validates generated bindings; it does not author them.

## 3. Runtime Access & Remote A/B Layering

- Always read tables via `IConfigService.Get<TTable>()` or `TryGet<TTable>(out var table)` **after** `BootOrder.Config (200)` completes (never inside service constructors).
- When a numeric balance parameter requires live A/B tuning, layer `IRemoteConfigService.GetFloat/GetInt/GetBool(key, fallbackFromTable)` on top of the table value.

## 4. Verification

1. Add or update assertions in `GameEditModeTests.ConfigManifest_LoadsTablesAndLocalizationViaFrameworkServices` ([GameEditModeTests.cs](../../../Assets/Game/Tests/Editor/GameEditModeTests.cs)).
2. Run generator tests (`python3 -m unittest discover -s Tools/tests -v`) and `--check`, then review/apply a sync plan via [sync_isolated_projects.sh](../../../Tools/sync_isolated_projects.sh). Run isolated EditMode/PlayMode tests to confirm generated DTOs and manifest bindings compile and boot with `0` failures. Do not hand-edit YAML GUID bindings.

## 5. Read ownership and validation

Generated table arrays and query rows are defensive copies. Read through query helpers; never assign generated table arrays or mutate them to change game balance. Edit schema/source data instead. Implement game validation in the generated `ValidateParsed` partial hook outside Generated; reject duplicate IDs, invalid references, negative prices and non-finite values. Zero-price shop offers require explicit `isFree=true`. Parsers for external table types must expose immutable objects or defensive copies.

Config registration rejects duplicate types and freezes at first load; use an explicit pre-load `ConfigService.Replace<T>` only for intended overrides. All tables publish together after successful parsing. A failed load retains the previous complete generation; do not bypass that boundary by publishing parser results through shared mutable globals.
