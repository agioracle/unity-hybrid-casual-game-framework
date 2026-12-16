# Change tables and translations from one source

[简体中文](CONFIG_PIPELINE.zh-CN.md)

Choose the game first. The main game owns `Sources/ConfigSource/`. The reference game owns `Samples/Sources/ConfigSource/`. Each uses **one** format including translations. A game created with `none` has no table registration path. Adding a file alone cannot enable it.

## Inspect before writing

From the root with the [exporter](../Sources/ConfigSource/export_configs.py) run the following. Add `--sample` to every command when working on Samples. `--source-dir` prints the relative folder JSON or Luban/Excels. `--check --bindings` compares outputs without writing and lists expected Unity bindings.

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

Use the wizard's Excel mode with `openpyxl==3.1.5`, .NET 10 runtime and the bundled Luban compiler. Check `python3 -m pip show openpyxl` and `dotnet --list-runtimes`. `HCGF_DOTNET` names the executable. Verify the editor uses the same Python as the shell.

1. In `Luban/Excels/` keep `__tables__.xlsx`, `__beans__.xlsx` and `__enums__.xlsx`. Maintain native definitions and the `#HCGF` binding row together. Check `#Languages` and `#FieldOptions` for language mapping, defaults and references.
2. Copy a similar workbook under `Tables/` or `Local/`. Names follow `1-StageRule-Example.xlsx`. Keep a single sheet with rows `##var`, `##type`, `##group`, `##`, then data. Group values are `c`, `s` or `c,s`. Use a key for each Excel data table. Save and close workbooks before export.
3. For format conversion in a backed-up game containing the converter and dependencies, run `python3 Sources/ConfigSource/prepare_excel.py --to excel` or `--to json`. This replaces active sources after a staged comparison of data, translations and generated contracts. Review `configSource` and future upgrade assumptions separately. Never convert the clean framework to try a workbook.

## Check the full chain

The exporter writes `Assets/Game/Core/Configs/Generated/{GameConfigTables,ConfigManifest}.cs`, `Assets/Game/Data/Configs/{Tables,Localization}/` and `Assets/Game/Data/ConfigManifest.asset`. Keep existing .meta GUIDs. Put custom query methods in partial classes outside Generated. Do not repair generated C#, JSON or YAML by hand.

Trace `GameConfigBootStep.Register`, the serialized manifest on Boot, `ResolveByLocation` and `IConfigService.Get<T>()`. Check changed translations after restart. For a larger schema see [sample inputs](../Samples/Sources/ConfigSource/JSON). For generator changes run `python3 Tools/verification/verify_creation.py --case config-menu` from the clean framework.
