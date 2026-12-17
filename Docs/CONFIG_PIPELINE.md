# Change tables and translations from one source

[简体中文](CONFIG_PIPELINE.zh-CN.md)

Select the project before you edit a table. Use `Sources/ConfigSource/` for the main game and `Samples/Sources/ConfigSource/` for the example. Use **one format** for all tables and translations in each project. With `none`, the game skips table registration. Adding files alone cannot enable tables.

The uninitialized host disables configuration menus and rejects in-place export and conversion. Run `python3 -m unittest Tools.tests.test_host_skeleton -v` there to validate default configuration in a disposable game.

## Separate local tables from remote parameters

Generator 2.3 selects `TableInstaller` and `LocalizationInstaller` independently. Both JSON and Excel keep a complete validated source and generated manifest. Boot binds only selected services, so adding the other service leaves authoring data unchanged. Localization alone reads `startup.ready` directly. Tables alone need no translator. None creates no source. Manage Modules cannot change source formats.

Choose **Online services → Remote Config** for experiment parameters, even with None. Overrides leave generated tables intact. The game defines defaults, allowed ranges and when to apply them. See [registration and fetch policy](../Packages/com.hcgf.framework/Runtime/Config/README.md).

## Inspect before writing

Run the [exporter](../Sources/ConfigSource/export_configs.py) from the initialized game root with configuration enabled. For Samples, append `--sample` to each command. The first command uses `--source-dir` to print the relative path to `JSON` or `Luban/Excels`. The second uses `--check --bindings` to compare outputs and list expected Unity bindings without writing files.

```sh
python3 Sources/ConfigSource/export_configs.py --source-dir
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

In a configured game, **HCGF → Config** offers **Open Config Source**, **Validate Configs** and **Export Configs**. Validation reports drift. Export writes files and can trigger script recompilation. Wait for Unity to finish before opening Boot. In a target copy only validation is available. Make edits and export in the main project.

## Add a JSON table

Work in a JSON game copy. Append this object to `records` in `Sources/ConfigSource/JSON/schema.json`. Keep `version: 1` and the other definitions.

```json
{"name":"StageRule","fields":[
  {"name":"id","type":"string","default":""},
  {"name":"maxMoves","type":"int","default":0}
]}
```

Append the binding to `tables`. The type, output filename, constant, address and manifest field each need a distinct name in their corresponding namespace.

```json
{"name":"StageRules","row":"StageRule","member":"stages",
 "file":"stages.json","key":"id","constant":"StagesLocation",
 "location":"Configs/Tables/stages","manifestField":"stagesJson"}
```

Create `Sources/ConfigSource/JSON/stages.json` with exactly one array named by `member`.

```json
{"stages":[{"id":"tutorial","maxMoves":12}]}
```

Export, check and review the diff. A second export with unchanged inputs should report no changes.

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

After boot, inject `HCGF.Config.IConfigService`. Import `Game.Core.Configs` in a consumer referencing `Game.Core` and `HCGF.Config`. Test the valid row, a missing key and the game rule that a move limit must be positive.

```csharp
var rule = configs.Get<StageRules>().FindByKey("tutorial");
if (rule == null || rule.maxMoves <= 0)
    throw new System.InvalidOperationException("Invalid tutorial move limit");
```

### Schema rules

- Field types include `string`, `bool`, `int`, `long`, `float`, named enums, acyclic records and supported arrays such as `int[]`. Define `enums` as name to member/integer maps. Use a shared string, int or long key. A `ref` names a keyed table whose key has the same type.
- `group` defaults to `both` and accepts `client` or `server`. Enable `"server": true` on the table for `Sources/ConfigSource/Server/` output. Never ship private server values inside client assets.
- Under `JSON/Localization/` use the files declared in `localization.bindings`. Each language needs the same unique, nonblank keys and nonblank values. Update all languages when changing `startup.ready` or a label. Check that UI keys actually resolve. No extra backup JSON or workbooks in the source tree.

## Excel and Luban

For Excel, select Excel in the wizard. Install `openpyxl==3.1.5` and the .NET 10 runtime. Use the bundled Luban compiler. Run `python3 -m pip show openpyxl` and `dotnet --list-runtimes` to inspect the installed versions. Set `HCGF_DOTNET` to the path of the .NET executable if necessary. Use the same Python interpreter in Unity and the shell.

1. In `Luban/Excels/` keep `__tables__.xlsx`, `__beans__.xlsx` and `__enums__.xlsx`. Maintain native definitions and the `#HCGF` binding row together. Check `#Languages` and `#FieldOptions` for language mapping, defaults and references.
2. Copy a similar workbook under `Tables/` or `Local/`. Names follow `1-StageRule-Example.xlsx`. Keep a single sheet with rows `##var`, `##type`, `##group`, `##`, then data. Group values are `c`, `s` or `c,s`. Use a key for each Excel data table. Save and close workbooks before export.
3. For format conversion in a backed-up game containing the converter and dependencies, run `python3 Sources/ConfigSource/prepare_excel.py --to excel` or `--to json`. This replaces active sources after a staged comparison of data, translations and generated contracts. Review `configSource` and future upgrade assumptions separately. Never convert the clean framework to try a workbook.

## Check the full chain

The exporter writes `Assets/Game/Core/Configs/Generated/{GameConfigTables,ConfigManifest}.cs`, `Assets/Game/Data/Configs/{Tables,Localization}/` and `Assets/Game/Data/ConfigManifest.asset`. Keep existing .meta GUIDs. Put custom query methods in partial classes outside Generated. Do not repair generated C#, JSON or YAML by hand.

Check `GameConfigBootStep.Register` and the Boot manifest. For tables, trace `ResolveByLocation` and query `IConfigService.Get<T>()` after load. For localization, check `ILocalizationService.Get("startup.ready")` after restart. Only resolve services selected in `resolvedModules`. See [sample inputs](../Samples/Sources/ConfigSource/JSON). From the clean framework, run `python3 Tools/verification/verify_creation.py --case config-menu --case daily --case store --case modules` to check menus, single-service games and incremental installation.
