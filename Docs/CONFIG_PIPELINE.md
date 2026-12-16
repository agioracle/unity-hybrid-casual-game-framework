# Configuration Tables and Localization Guide

[简体中文](CONFIG_PIPELINE.zh-CN.md) · [Quickstart](QUICKSTART.md) · [Feature cookbook](FEATURE_COOKBOOK.md)

Start with a new game created through **HCGF → Create Game**. For a first edit, change the startup message in section 2. To add an item table, follow either section 4 or section 5 for your project's format, then read the data in section 6. Both paths produce a potion priced at 25.

## 1. Choose a configuration source

Select one option under **Configuration** in Create Game. Game tables and translations share one source format across the project.

| Option | Best suited to | Export requirements |
|---|---|---|
| JSON (default) | Editing text and reviewing diffs | Python 3.9+ standard library |
| Excel | Designers managing many rows in workbooks | Python 3.9+, openpyxl 3.1.5, .NET 10 and the bundled Luban tools |
| None | Games without local tables | No exporter needed. The Config menu is omitted. |

If you selected None, you can skip this guide. If a module requires local tables, select JSON or Excel or deselect that module. The conversion procedure in section 10 applies only to projects with tables already enabled.

## 2. Make your first edit

Exit Play mode in the initialized main project. Choose **HCGF → Config → Open Config Source**. Source paths in the following steps are relative to the folder it opens.

1. Find the row with ID `startup` in `settings.json` (JSON) or `Tables/A-ProjectSetting-settings.xlsx` (Excel). Its `textKey` points to `startup.ready`. Keep both keys unchanged for this exercise.
2. **JSON** — In `Localization/loc_en.json` and `Localization/loc_zh.json`, change the `value` for `startup.ready` to `Ready to play` and `可以开始了`, respectively. **Excel** — In `Local/L-Localization-文本.xlsx`, enter those values in the `en` and `zh` columns of the same row. Save your changes and close any workbooks.
3. Choose **HCGF → Config → Export Configs**. Allow any script reload to finish and wait for `[HCGF/Config] Validated` in the Console.
4. Open `Assets/Game/Scenes/Boot.unity` and press Play. The default startup screen displays the new message below the game name in the current language. The first run defaults to English. Subsequent runs use the saved language.

If you have replaced the startup screen, inspect the result of `languages.Get("startup.ready")` instead. Section 6 explains how to access the service.

## 3. Know which files to edit

| Path from project root | Contents | How to change it |
|---|---|---|
| `Sources/ConfigSource/JSON/` | Schema, data and translations | Edit in JSON mode |
| `Sources/ConfigSource/Luban/Excels/` | Definition, data and localization workbooks | Edit in Excel mode |
| `Assets/Game/Core/Configs/Generated/` | C# types, parsers and Manifest code | Run the exporter |
| `Assets/Game/Data/Configs/` | Unity table and language data | Run the exporter |
| `Assets/Game/Data/ConfigManifest.asset` | Bindings to Unity text assets | Run the exporter |
| `Sources/ConfigSource/Server/` | Optional server data | Enable per table and export |

Edit only the active source files. Keep backups and files from the other format outside the input tree. Keep all Excel files outside `Assets/`. Commit sources, generated outputs and their Unity `.meta` files together. Preserve existing GUIDs and avoid hand-editing generated code or the Manifest.

## 4. Add an item table in JSON

Work under `Sources/ConfigSource/JSON/`. Keep the settings table and localization definitions. Each of the first two snippets is **one object to append** to an existing array. Insert a comma after the preceding object.

**Step 1.** Append the row type to the `records` array in `schema.json`.

```json
{
  "name": "ItemConfig",
  "fields": [
    { "name": "id", "type": "string", "default": "" },
    { "name": "nameKey", "type": "string", "default": "" },
    { "name": "price", "type": "int", "default": 0 }
  ]
}
```

**Step 2.** Append the table definition to the `tables` array in the same file. The `name` identifies the runtime table type, `row` refers to the row type, and `key` selects the primary key.

```json
{
  "name": "TbItemConfig",
  "row": "ItemConfig",
  "member": "rows",
  "file": "ItemConfig.json",
  "constant": "ItemConfigLocation",
  "location": "Configs/Tables/ItemConfig",
  "manifestField": "ItemConfigJson",
  "key": "id"
}
```

**Step 3.** Create `ItemConfig.json` next to `schema.json` with the complete contents below. The outer `rows` property must match the table's `member`.

```json
{
  "rows": [
    { "id": "potion", "nameKey": "item.potion", "price": 25 }
  ]
}
```

**Step 4.** Add translations for `item.potion` as described in section 7. Run **Export Configs**. Look for `Assets/Game/Data/Configs/Tables/ItemConfig.json` and the generated `TbItemConfig` type.

To add a field later, append `{"name":"maxStack","type":"int","default":1}` to the fields of the `ItemConfig` record and add `"maxStack": 1` to every item. A field default does not fill missing properties in JSON rows.

## 5. Add the same table in Excel

Create `B-ItemConfig-Items.xlsx` in `Sources/ConfigSource/Luban/Excels/Tables/`. Use one worksheet. **A through D are column labels.** Enter `##var` in A1. Leave column A empty from row 5 onward. Use numbers in numeric cells and paste formula results as values.

| A | B | C | D |
|---|---|---|---|
| ##var | id | nameKey | price |
| ##type | string | string | int |
| ##group | c,s | c,s | c,s |
| ## | ID | Name key | Price |
| | potion | item.potion | 25 |

The filename consists of a single letter or digit, the row type identifier and a description, separated by hyphens. Use one workbook per row type. Without a custom binding, the importer reads `ItemConfig` from the filename, generates `TbItemConfig` and uses the first data field, `id`, as the key. No JSON schema or manual table registration is required.

Add translations using section 7, save and close the workbooks, then run **Export Configs**. Expect the same results as in section 4. To add a `maxStack` field, enter `maxStack`, `int`, `c,s` and `Max stack` in E1 through E4, then enter a quantity such as 1 for each row starting at E5. To also set the generated default to 1, append a row to `#FieldOptions` in `__tables__.xlsx` with `ItemConfig`, `maxStack` and `1` in the first three columns. Leave `ref` empty.

## 6. Read configuration in game code

Export the item table before compiling code that references it. Save this example as `Assets/Game/Features/Startup/Scripts/ItemLabel.cs`. If you place it in a custom assembly, reference `Game.Core` and `HCGF.Config`.

```csharp
using Game.Core.Configs;
using HCGF.Config;

public static class ItemLabel
{
    public static string Read(IConfigService configs, ILocalizationService languages, string id)
    {
        var item = configs.Get<TbItemConfig>().FindByKey(id);
        if (item == null) return id;
        return $"{languages.Get(item.nameKey)} · {item.price}";
    }
}
```

Inject `IConfigService` and `ILocalizationService` through your presenter or service constructor and keep them as `configs` and `languages`. After configuration loads, call `ItemLabel.Read(configs, languages, "potion")` when opening a window. The result is `Potion · 25` in English and `药水 · 25` in Chinese. The caller displays the returned string. When a key is missing, `FindByKey` returns null and this example falls back to the supplied ID. A successful lookup returns a copy, so changes to it do not update the table.

New modular projects keep `Sources/ConfigSource/registration.enabled`. This marker makes the exporter generate `ConfigManifest.Register`. At `BootOrder.Config - 1`, `GameConfigBootStep` registers parsers and loads translations. Wait for `BootOrder.Config` to finish before reading game tables. Avoid reads in constructors. Older Classic Levels projects without the marker require manual parser registration in `GameConfigBootStep`.

## 7. Manage translations and languages

| key | en | zh |
|---|---|---|
| startup.ready | Ready to play | 可以开始了 |
| item.potion | Potion | 药水 |

- **JSON** — Append `{"key":"item.potion","value":"Potion"}` to `entries` in `Localization/loc_en.json` and `{"key":"item.potion","value":"药水"}` to the same array in `loc_zh.json`. All languages must use the same keys. Keys and values must be nonempty and keys must be unique.
- **Excel** — Append a row in `Local/L-Localization-文本.xlsx`. Leave A empty and use B, C and D for `key`, `en` and `zh`. Keep all languages in this single workbook, one row per key.

**To add French**, append `{"language":"fr","field":"locFrJson","file":"loc_fr.json"}` to `localization.bindings` in `schema.json` for JSON projects. Copy an existing language file to `Localization/loc_fr.json` and translate every value. In Excel, append a language column with `fr`, `string`, `c` and `French` in the first four rows. In either format, use `Prêt` and `Potion` for the two keys above.

Export again. At runtime, call `languages.SetLanguage("fr")` and check that `languages.Get("startup.ready")` returns `Prêt`. Refresh existing labels by reading and assigning their strings again. Missing translations fall back to English, then to the raw key. Because `nameKey` is an ordinary string, a successful export cannot confirm that every item points to the intended translation.

## 8. Field types, references and groups

| Need | Rules |
|---|---|
| Scalars | Use `string`, `bool`, `int`, `long` or `float`. Store long integers as text in Excel to preserve precision. |
| Keys and references | Use a single `string`, `int` or `long` key visible to both client and server. A field in another table can declare `"ref":"TbItemConfig"` and must match the target key type. Export checks references. Runtime validation checks client references after parsing the batch and before publishing it. |
| Enums | Map names to integers in JSON `enums`. Use integers in JSON data and names for defaults. Define Excel enums in `__enums__.xlsx` and use names in data cells. |
| Objects and arrays | JSON fields can reference types from `records`. Append `[]` for arrays. Define Excel structs in `__beans__.xlsx` and use array types such as `(list#sep=\|),int`. Separate ordered object fields with commas and list elements with pipes, as in `coin,50\|energy,1`. Recursive types are unsupported. |
| Field visibility | JSON `group` accepts `client`, `server` or `both` (default). Excel uses `c`, `s`, `c,s` or blank. Client data and C# types exclude server-only fields. |
| Server output | Set `"server":true` on a JSON table or set `server` in the Excel table binding. The exporter writes files under `Server/` without deploying them. Review and remove obsolete files when disabling this output. |

In Excel, `__tables__.xlsx` contains three HCGF sheets. `#HCGF` stores existing table names, row types, keys and Unity bindings. `#FieldOptions` stores custom defaults and references. `#Languages` maps languages to files. Review these sheets when renaming fields. For game-specific checks, implement `ValidateParsed` in a partial table class outside `Generated/`.

## 9. Export, validate and sync

| Main project menu | Purpose |
|---|---|
| **HCGF → Config → Open Config Source** | Open the active source folder. |
| **HCGF → Config → Export Configs** | Export, run `--check`, refresh Unity and verify Manifest fields, asset types and paths. |
| **HCGF → Config → Validate Configs** | Check generated files and Unity bindings without rewriting outputs. |
| **HCGF → Sync to Target Platforms → Sync All** | After closing the target Editors, sync managed files to all selected projects. |

Edit, export and verify in the main project before syncing. In isolated projects, the only enabled Config command is **Validate Configs**. Sync overwrites managed files in those copies.

For CLI use, run the following from the project root. For a drift check only, run just the second command so the first cannot overwrite differences. The CLI compares files. Use Unity to verify imported asset references.

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

## 10. Convert formats and troubleshoot

**Check your tools first.** Projects initialized in place from a full framework checkout normally retain `Sources/ConfigSource/prepare_excel.py`, `Luban/luban_input.py`, `Luban/luban.conf` and `Luban/Tools/Luban.dll` under the source directory. Standalone JSON projects generated by the CLI omit the conversion tools. If missing, bring in the conversion script and Luban tools from the matching framework version without replacing your tables.

Both directions require .NET 10 and openpyxl. Save and close workbooks, commit or back up the sources and verify that the current export passes validation. After installing the dependency, run only the command for the desired destination.

```sh
python3 -m pip install openpyxl==3.1.5
```

| Destination | Run from the project root |
|---|---|
| Excel | `python3 Sources/ConfigSource/prepare_excel.py --to excel` |
| JSON | `python3 Sources/ConfigSource/prepare_excel.py --to json` |

Conversion compares table values, translations, generated code, the Manifest and GUIDs in staging before replacing source files. Returning to JSON loses workbook styles and comments. Run **Validate Configs** and replay Boot before syncing.

| Symptom | First checks |
|---|---|
| Config menu missing | Confirm the project uses tables and Unity has finished compiling. |
| Unity cannot find Python or dotnet | Before launching Unity Hub, set `HCGF_PYTHON` and `HCGF_DOTNET` to the corresponding executables. Install openpyxl in the Python environment Unity uses. |
| Mixed or missing inputs | Run `python3 Sources/ConfigSource/export_configs.py --source-dir` from the project root. Keep a single format. Check for backups, missing definition workbooks and undeclared JSON files. |
| Drift or invalid binding | Review sources and version control changes before running **Export Configs**. After the reload, check the field and asset path reported in the Console. |
| Old text or raw keys in game | Check the current language, key spelling and exported data. Replay Boot. For a platform copy, verify the latest sync from the main project. |

See [Troubleshooting and QA](TROUBLESHOOTING_AND_QA.md) for further checks.
