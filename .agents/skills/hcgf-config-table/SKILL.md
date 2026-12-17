---
name: hcgf-config-table
description: Author or diagnose HCGF game configuration, JSON schema, Excel and Luban workbooks, localization, generated DTOs and manifest bindings. Use for 配表、导表、翻译、配置校验 or changing table sources.
---

# Change a configuration safely

Use [the pipeline guide](../../../Docs/CONFIG_PIPELINE.md) and [exporter](../../../Sources/ConfigSource/export_configs.py). Identify the intended game before writing.

## Locate the source

1. For a game, work in the initialized main project. For Samples, run the root exporter with `--sample` on every invocation. For framework defaults change the neutral source only when specifically requested. Run `python3 -m unittest Tools.tests.test_host_skeleton -v` to check defaults in isolation. Never export into the uninitialized host. An isolated target receives generated data from the main game.
2. Inspect `game-profile.json` when present and `Sources/ConfigSource` under the chosen root. For `none` stop table generation and determine whether the request includes adding a config pipeline. Do not create a second source tree to make a check pass.
3. Run `python3 Sources/ConfigSource/export_configs.py --source-dir` and `python3 Sources/ConfigSource/export_configs.py --check --bindings` with the chosen target. Record pre-existing drift. Preserve unrelated changes.

Generator 2.3 keeps Game.Core with every source. For JSON or Excel, check tables and localization independently in resolvedModules. Both use one authoring source. Manage Modules can activate the missing service without exporting again. Remote Config is an independent opt-in (`remote`) even with `none`. Check actual registration before injecting IRemoteConfigService. The built-in provider stores overrides in memory without fetching on boot. For changes to composition, run `python3 Tools/verification/verify_creation.py --case standard --case remote-only --case modules --case offline --case xlsx --case daily --case store`.

## Edit the authoritative inputs

- JSON uses `JSON/schema.json`, declared table files and `JSON/Localization`. For a new table add its record, table binding and a single member array. Keep key type, references, constant, address, manifest field and filename consistent. Test missing keys, duplicate IDs, invalid references and out-of-range business values.
- Excel uses `Luban/Excels`. Check openpyxl 3.1.5, .NET 10 and the bundled compiler. Inspect `__tables__.xlsx`, `__beans__.xlsx`, `__enums__.xlsx`, `#HCGF`, `#Languages` and `#FieldOptions` before adding columns. Mirror a matching workbook in Tables or Local, retaining native metadata rows and group visibility.
- Keep the same nonempty localization keys across languages. Inspect actual values and UI font coverage. Keep server-only values out of client output. Never edit generated C#, runtime tables, YAML bindings or GUIDs to mask drift.
- Convert source formats only when requested, with restorable inputs. Use prepare_excel.py in the selected game when available. Review the profile and upgrade implications separately.

## Generate and check the output

Run `python3 Sources/ConfigSource/export_configs.py`, then `python3 Sources/ConfigSource/export_configs.py --check --bindings`. Append `--sample` for the reference game. Repeat the export and check that the output stays the same. Review changed paths and .meta GUIDs. Before you delete obsolete files, check which consumers still use them.

Check the complete exported ConfigManifest even when only one service is active. After script reload, test IConfigService.Get for tables and ILocalizationService.Get for translations only when each service is installed. Cover invalid input and verify that missing services stay unregistered. Keep custom partial classes outside Generated. For exporter changes run `python3 -m unittest discover -s Tools/tests -v` and `python3 Tools/verification/verify_creation.py --case config-menu` from a clean framework. For sample changes run `python3 Tools/verification/verify_sample.py`. Report source mode, affected tables, binding changes, drift and runtime checks.
