---
name: hcgf-config-table
description: Author or diagnose HCGF game configuration, JSON schema, Excel and Luban workbooks, localization, generated DTOs and manifest bindings. Use for 配表、导表、翻译、配置校验 or changing table sources.
---

# Author or diagnose HCGF configuration

Read [CONFIG_PIPELINE.md](../../../Docs/CONFIG_PIPELINE.md) first; see [MODULES.md](../../../Docs/MODULES.md) for `tables`, `localization` and `remote` module rules.

## When to use

Use this procedure when adding or editing game tables, changing localization strings, switching between JSON and Excel/Luban sources, or diagnosing config/manifest drift.

## Steps

### 1. Identify the workspace and baseline drift

1. Determine which project owns the change:
   - **Initialized main game**: work in the main game root (`game-profile.json` present). Target copies receive generated assets via sync—never author configs in a target copy.
   - **Reference sample (`Samples/`)**: run the root exporter with `--sample` on every invocation.
   - **Clean framework host**: never export into the uninitialized host. Only edit framework starter defaults when explicitly asked, then verify with `python3 -m unittest Tools.tests.test_host_skeleton -v`.
2. Inspect `game-profile.json` (`configSource` and `resolvedModules`) and `Sources/ConfigSource` under the active root:
   - If `configSource` is `none`, stop table generation and clarify whether the user wants to add a config pipeline. Do not create a second source tree.
   - `tables` (`TableInstaller`) and `localization` (`LocalizationInstaller`) are independent modules sharing one authoring source; **HCGF → Manage Modules** can enable a missing service without re-exporting.
   - `remote` (`RemoteConfigInstaller`) is an independent opt-in even when `configSource` is `none`; the built-in provider stores overrides in memory and does not fetch on boot.
3. Check the active source directory and pre-existing drift before editing:
   ```sh
   python3 Sources/ConfigSource/export_configs.py --source-dir
   python3 Sources/ConfigSource/export_configs.py --check --bindings
   ```
   Append `--sample` when working on `Samples/`. Record any pre-existing drift and preserve unrelated changes.

### 2. Edit the authoritative source

- **JSON (`Sources/ConfigSource/JSON/`)**: edit `schema.json`, table JSON files and `Localization/*.json`. For a new table, add its record, table binding and single member array, keeping key type, references, constant, address, manifest field and filename consistent.
- **Excel/Luban (`Sources/ConfigSource/Luban/Excels/`)**: verify prerequisites first (`openpyxl==3.1.5`, .NET 10 via `dotnet` or `HCGF_DOTNET`, and `Sources/ConfigSource/Luban/Tools/Luban.dll`). Inspect `__tables__.xlsx`, `__beans__.xlsx`, `__enums__.xlsx`, `#HCGF`, `#Languages` and `#FieldOptions` before adding tables or columns. Mirror an existing workbook's metadata rows and group visibility.
- **Localization**: keep the same non-empty keys across all languages, check UI font coverage and keep server-only values out of client tables.
- **Never hand-edit** generated C# under `Core/Configs/Generated`, runtime JSON, `ConfigManifest` YAML or `.meta` GUIDs. Put custom partial extensions outside `Generated`.
- Convert between JSON and Excel only when requested, using `Sources/ConfigSource/prepare_excel.py` in the target game with restorable inputs.

### 3. Export, verify idempotency and test

1. Export and check bindings (append `--sample` for `Samples/`):
   ```sh
   python3 Sources/ConfigSource/export_configs.py
   python3 Sources/ConfigSource/export_configs.py --check --bindings
   ```
   Run the export a second time and confirm no additional diff appears. Review changed paths and `.meta` GUIDs; check consumers before deleting obsolete files.
2. Verify runtime behavior after Unity script reload:
   - Inspect the exported `ConfigManifest` even when only one of `tables` / `localization` is active.
   - Test `IConfigService.Get<T>()` and `ILocalizationService.Get(...)` only for installed services, cover invalid inputs and confirm unselected services remain unregistered.
3. Run framework regression suites when applicable (see [TESTING.md](../../../Docs/TESTING.md)):
   - Exporter or schema pipeline changes:
     ```sh
     python3 -m unittest discover -s Tools/tests -v
     python3 Tools/verification/verify_creation.py --case config-menu
     ```
   - Composition or module changes:
     ```sh
     python3 Tools/verification/verify_creation.py --case standard --case remote-only --case modules --case offline --case xlsx --case daily --case store
     ```
   - Sample changes:
     ```sh
     python3 Tools/verification/verify_sample.py
     ```

## Evidence to report

Report: workspace and `configSource` mode, tables/languages modified, binding or `.meta` changes, `--check --bindings` result (including any pre-existing drift), and EditMode/PlayMode or CLI test results.
