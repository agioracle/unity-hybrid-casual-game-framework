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

1. Edit or add source files in `Sources/ConfigSource/` (never place `.xlsx` or raw authoring files inside `Assets/`).
2. Run the export script from the repository root to validate JSON syntax and publish tables into `Assets/Game/Data/Configs/Tables/`:
   - Script: [export_configs.py](../../../Sources/ConfigSource/export_configs.py)
   - Command: `python3 Sources/ConfigSource/export_configs.py`
3. For localization strings, update both `Assets/Game/Data/Configs/Localization/loc_en.json` and `loc_zh.json` so keys remain paired across languages.

## 2. Update Schema, Manifest & Boot Registration

1. Define or update `[Serializable]` C# schema classes under `Assets/Game/Core/Configs/Generated/` (`Game.Core.asmdef`), providing a `static TTable Parse(TextAsset asset)` factory method.
2. If adding a new table file:
   - Add a `public TextAsset <tableName>Json;` field and location constant in [ConfigManifest.cs](../../../Assets/Game/Core/Configs/Generated/ConfigManifest.cs) (and map it in `ResolveByLocation`).
   - Add the asset path binding in [ConfigManifestRefreshTool.cs](../../../Assets/Game/Editor/ConfigManifestRefreshTool.cs).
   - Register `_configs.Register(ConfigManifest.<Table>Location, <Table>.Parse);` inside [GameConfigBootStep.cs](../../../Assets/Game/Bootstrap/GameConfigBootStep.cs) (runs at `BootOrder.Config - 1 = 199`, right before `ConfigBootStep` at `200`).

## 3. Runtime Access & Remote A/B Layering

- Always read tables via `IConfigService.Get<TTable>()` or `TryGet<TTable>(out var table)` **after** `BootOrder.Config (200)` completes (never inside service constructors).
- When a numeric balance parameter requires live A/B tuning, layer `IRemoteConfigService.GetFloat/GetInt/GetBool(key, fallbackFromTable)` on top of the table value.

## 4. Verification

1. Add or update assertions in `GameEditModeTests.ConfigManifest_LoadsTablesAndLocalizationViaFrameworkServices` ([GameEditModeTests.cs](../../../Assets/Game/Tests/Editor/GameEditModeTests.cs)).
2. If a new `TextAsset` field was added to `ConfigManifest.asset`, invoke `Game.Editor.ConfigManifestRefreshTool.RefreshConfigManifest` in an isolated Unity workspace (or bind its GUID in `ConfigManifest.asset`), sync via [sync_isolated_projects.sh](../../../Tools/sync_isolated_projects.sh), and run EditMode tests to confirm `0` failures.
