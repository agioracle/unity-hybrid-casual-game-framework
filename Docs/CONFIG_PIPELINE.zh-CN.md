# 配置表与本地化使用指南

[English](CONFIG_PIPELINE.md) · [快速上手](QUICKSTART.zh-CN.md) · [业务开发手册](FEATURE_COOKBOOK.zh-CN.md)

本指南从 **HCGF → Create Game** 创建的新游戏开始。第一次改表，按第 2 节修改启动文案即可。要新增道具表，按当前工程格式选读第 4 或第 5 节，再按第 6 节读取数据。两条路径都能得到售价 25 的药水。

## 1. 选择配置方式

在 Create Game 的 **Configuration** 中选择一种方式。业务表和本地化共用同一种源格式，一个工程只保留一套源数据。

| 选项 | 适用情况 | 导表环境 |
|---|---|---|
| JSON（默认） | 习惯编辑文本、审查版本差异 | Python 3.9+，只用标准库 |
| Excel | 策划用工作簿维护大量数据 | Python 3.9+、openpyxl 3.1.5、.NET 10 和随工程提供的 Luban |
| None | 游戏不需要本地配置表 | 无需导表，不生成 Config 菜单 |

选择 None 后可跳过本指南。某些模块依赖配置表，遇到依赖冲突时请改选 JSON 或 Excel，或取消依赖它的模块。第 10 节的格式转换只适用于已经启用配置表的工程。

## 2. 第一次改表：修改启动文案

在已初始化的主工程中退出 Play 模式，选择 **HCGF → Config → Open Config Source**。下文的源文件路径均相对于打开的目录。

1. 找到启动文案。JSON 的 `settings.json` 或 Excel 的 `Tables/A-ProjectSetting-settings.xlsx` 中，`id` 为 `startup` 的记录通过 `textKey` 指向 `startup.ready`。这次保留这两个键，只改翻译。
2. **JSON** 打开 `Localization/loc_en.json` 和 `Localization/loc_zh.json`，把 `startup.ready` 对应的 `value` 分别改为 `Ready to play` 和 `可以开始了`。**Excel** 打开 `Local/L-Localization-文本.xlsx`，在同一键所在行填写 `en` 和 `zh` 两列。保存文件并关闭工作簿。
3. 选择 **HCGF → Config → Export Configs**。如有脚本重编译，等待 Unity 完成重载，直到 Console 出现 `[HCGF/Config] Validated`。
4. 打开 `Assets/Game/Scenes/Boot.unity`，点击 Play。默认启动页应在游戏名下方显示当前语言的新文案。首次运行默认使用英文，之后沿用已保存的语言。

若已替换默认启动页，可直接检查 `languages.Get("startup.ready")` 的返回值。第 6 节说明如何取得服务。

## 3. 哪些文件可以编辑

| 相对于工程根目录的路径 | 内容 | 维护方式 |
|---|---|---|
| `Sources/ConfigSource/JSON/` | 表结构、数据及翻译 | JSON 模式下编辑 |
| `Sources/ConfigSource/Luban/Excels/` | 定义表、业务表和语言工作簿 | Excel 模式下编辑 |
| `Assets/Game/Core/Configs/Generated/` | C# 数据类型、解析和 Manifest 代码 | 导表生成 |
| `Assets/Game/Data/Configs/` | Unity 使用的表数据和语言文件 | 导表生成 |
| `Assets/Game/Data/ConfigManifest.asset` | 源表与 Unity 文本资源的绑定 | 导表生成 |
| `Sources/ConfigSource/Server/` | 可选的服务端数据 | 按表生成 |

只修改当前格式的源文件。不要把 Excel、备份文件或另一种格式的源表放进当前输入目录。Excel 文件应始终放在 `Assets/` 外。导出后将源文件、生成结果及对应的 Unity `.meta` 一起纳入版本控制。保留已有 GUID，避免手工修改生成代码或 Manifest。

## 4. JSON：新增道具表

以下操作均在 `Sources/ConfigSource/JSON/` 下完成。保留原有设置表和本地化定义。前两个代码块分别是要追加到现有数组中的**单个对象**，在它与前一个对象之间加逗号。

**第一步**　在 `schema.json` 的 `records` 数组末尾追加行类型。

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

**第二步**　在同一文件的 `tables` 数组末尾追加表定义。`name` 是运行时表类型，`row` 指向行类型，`key` 指定主键。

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

**第三步**　在 `schema.json` 旁新建 `ItemConfig.json`，填入以下完整内容。外层的 `rows` 必须与表定义的 `member` 一致。

```json
{
  "rows": [
    { "id": "potion", "nameKey": "item.potion", "price": 25 }
  ]
}
```

**第四步**　按第 7 节添加 `item.potion` 的翻译，执行 **Export Configs**。检查 `Assets/Game/Data/Configs/Tables/ItemConfig.json` 及生成的 `TbItemConfig` 类型。

以后若要新增 `maxStack` 字段，在 `ItemConfig.fields` 中追加 `{"name":"maxStack","type":"int","default":1}`，再给每条道具数据补上 `"maxStack": 1`。字段默认值不会替缺少字段的 JSON 行补值。

## 5. Excel：新增同一张道具表

在 `Sources/ConfigSource/Luban/Excels/Tables/` 新建 `B-ItemConfig-Items.xlsx`。保留一个工作表，从 A1 开始按下表填写。**A、B、C、D 是列号**，第 1 行的 A1 填 `##var`。第 5 行起 A 列留空，数值列填数字，公式粘贴为值。

| A | B | C | D |
|---|---|---|---|
| ##var | id | nameKey | price |
| ##type | string | string | int |
| ##group | c,s | c,s | c,s |
| ## | ID | Name key | Price |
| | potion | item.potion | 25 |

文件名由单个字母或数字、英文行类型名、说明三部分组成，用连字符分隔。每个行类型只用一个工作簿。没有自定义绑定时，工具从文件名识别 `ItemConfig`，生成 `TbItemConfig`，使用第一个数据字段 `id` 作为主键。无需编辑 `schema.json` 或手工登记这张表。

按第 7 节添加翻译，保存并关闭工作簿，执行 **Export Configs**。预期结果与第 4 节相同。若新增 `maxStack`，在 E1 到 E4 依次填 `maxStack`、`int`、`c,s`、`Max stack`，从 E5 起为每行填写数量，例如 1。要让生成代码的默认值也为 1，在 `__tables__.xlsx` 的 `#FieldOptions` 工作表追加一行，依次填 `ItemConfig`、`maxStack`、`1`，最后的 `ref` 列留空。

## 6. 在游戏中读取配置

将以下代码保存为 `Assets/Game/Features/Startup/Scripts/ItemLabel.cs`。先导出道具表，再编译引用它的代码。若放在自建程序集内，请引用 `Game.Core` 和 `HCGF.Config`。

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

在 Presenter 或业务服务中通过构造函数注入 `IConfigService` 和 `ILocalizationService`，保存为 `configs` 和 `languages`。等配置加载完成后，在打开页面等业务方法中调用 `ItemLabel.Read(configs, languages, "potion")`。英文返回 `Potion · 25`，中文返回 `药水 · 25`。示例只返回字符串，需由调用方显示。主键不存在时，`FindByKey` 返回 null，此处回退到传入的 ID。查到的行是副本，修改它不会更新原表。

新建模块化工程保留 `Sources/ConfigSource/registration.enabled`。导表器据此生成 `ConfigManifest.Register`，`GameConfigBootStep` 在 `BootOrder.Config - 1` 注册解析器和语言表。请等 `BootOrder.Config` 完成后再读取业务表，避免在构造函数中读取。没有该标记的旧版 Classic Levels 示例需要在 `GameConfigBootStep` 手工注册新表。

## 7. 管理翻译和语言

| key | en | zh |
|---|---|---|
| startup.ready | Ready to play | 可以开始了 |
| item.potion | Potion | 药水 |

- **JSON** 在 `Localization/loc_en.json` 的 `entries` 数组追加 `{"key":"item.potion","value":"Potion"}`，在 `loc_zh.json` 的同一数组追加 `{"key":"item.potion","value":"药水"}`。每种语言的键集合必须相同，键和值都不能为空，键不能重复。
- **Excel** 在 `Local/L-Localization-文本.xlsx` 的下一空行填写数据。A 列留空，B、C、D 列分别对应 `key`、`en`、`zh`。所有语言共用一个工作簿，每个键一行。

**新增法语**时，JSON 在 `schema.json` 的 `localization.bindings` 追加 `{"language":"fr","field":"locFrJson","file":"loc_fr.json"}`，再复制一份语言文件为 `Localization/loc_fr.json` 并翻译所有值。Excel 在语言工作簿追加一列，前四行依次填 `fr`、`string`、`c`、`French`。两种格式都可用 `Prêt` 和 `Potion` 作为上面两个键的法语值。

重新导出后，在运行时调用 `languages.SetLanguage("fr")`，再调用 `languages.Get("startup.ready")` 应得到 `Prêt`。切换语言后，已显示的字符串需要重新读取和赋值。查询找不到翻译时先回退到英文，再回退到键本身。`nameKey` 是普通字符串，导表成功不代表每个道具都填写了正确的翻译键。

## 8. 字段、引用与分组速查

| 需求 | 规则 |
|---|---|
| 基础类型 | 支持 `string`、`bool`、`int`、`long`、`float`。Excel 中的长整数用文本存储，避免丢失精度。 |
| 主键和引用 | 使用单个双端可见的 `string`、`int` 或 `long` 主键。其他表的字段可加 `"ref":"TbItemConfig"`，类型须匹配目标主键。导出检查引用，运行时在整批解析后、发布前复查客户端引用。 |
| 枚举 | JSON 在 `enums` 定义名称与整数的映射，数据用整数，默认值用成员名。Excel 在 `__enums__.xlsx` 定义，数据用成员名。 |
| 对象和数组 | JSON 嵌套对象引用 `records` 中的类型，数组在类型后加 `[]`。Excel 在 `__beans__.xlsx` 定义结构体，数组类型如 `(list#sep=\|),int`。对象字段按顺序用逗号分隔，列表用竖线分隔，如 `coin,50\|energy,1`。不支持递归类型。 |
| 字段可见范围 | JSON 的 `group` 可为 `client`、`server`、`both`，默认双端。Excel 对应 `c`、`s`、`c,s` 或留空。客户端数据与 C# 类型排除服务端专用字段。 |
| 服务端输出 | JSON 表定义设 `"server":true`，Excel 在表绑定中配置 `server`。导出到 `Server/`，不会自动部署。停用后检查并移走不再使用的旧产物。 |

Excel 的 `__tables__.xlsx` 中，`#HCGF` 保存已有表名、行类型、主键和 Unity 绑定，`#FieldOptions` 保存自定义默认值和跨表引用，`#Languages` 保存语言与文件绑定。重命名字段时一并检查这些工作表。自定义业务校验可在 `Generated/` 外用表类型的 partial 类实现 `ValidateParsed`。

## 9. 导出、校验与平台同步

| 主工程菜单 | 用途 |
|---|---|
| **HCGF → Config → Open Config Source** | 打开当前源目录 |
| **HCGF → Config → Export Configs** | 导出，运行 `--check`，刷新 Unity，校验 Manifest 的字段、资源类型和路径 |
| **HCGF → Config → Validate Configs** | 检查生成结果和 Unity 绑定，不改写生成文件 |
| **HCGF → Sync to Target Platforms → Sync All** | 关闭目标工程后，将主工程的受管文件同步到全部已选平台 |

在主工程改表并验证，再同步。平台隔离工程的 Config 菜单只允许 **Validate Configs**。平台副本中的受管文件会在同步时被覆盖。

命令行可在工程根目录执行以下操作。只做漂移检查时，仅运行第二条，避免先导出覆盖差异。`--check` 比较文件，Unity 内实际导入的资源引用仍需在编辑器中验证。

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

## 10. 切换格式与排错

**转换前先检查工具**。使用完整框架原地初始化的工程通常保留 `Sources/ConfigSource/prepare_excel.py`、`Luban/luban_input.py`、`Luban/luban.conf` 和 `Luban/Tools/Luban.dll`。通过独立建项 CLI 生成的 JSON 工程默认不带这些转换工具。若缺失，先从匹配版本的框架补齐转换脚本和 Luban 工具，不要覆盖现有源表。

两种方向都需要 .NET 10 和 openpyxl。先保存并关闭工作簿，提交或备份源数据，确认当前导出和校验成功。安装依赖后，只运行目标格式对应的一条转换命令。

```sh
python3 -m pip install openpyxl==3.1.5
```

| 目标 | 从工程根目录执行 |
|---|---|
| Excel | `python3 Sources/ConfigSource/prepare_excel.py --to excel` |
| JSON | `python3 Sources/ConfigSource/prepare_excel.py --to json` |

转换工具先在临时目录核对表值、翻译、生成代码、Manifest 和 GUID，再替换源文件。切回 JSON 不保留单元格格式和批注。转换后执行 **Validate Configs** 并重新运行 Boot，确认结果再同步。

| 现象 | 先检查 |
|---|---|
| 找不到 Config 菜单 | 工程是否启用了配置表，Unity 是否已编译完成。 |
| Unity 找不到 Python 或 dotnet | 在启动 Unity Hub 前将 `HCGF_PYTHON` 和 `HCGF_DOTNET` 指向对应可执行文件。确保 openpyxl 装在 Unity 使用的 Python 环境中。 |
| 提示源格式混用或缺失 | 在工程根目录运行 `python3 Sources/ConfigSource/export_configs.py --source-dir`。输入应只有 JSON 或 Excel 一种，检查备份、缺失的定义表和未声明的 JSON 文件。 |
| 提示 Drift 或绑定错误 | 先核对源表和版本差异，再执行 **Export Configs**。等脚本重载后复查 Console 中报告的字段及资源路径。 |
| 游戏仍显示旧文案或原始键 | 检查当前语言、键名和导出结果。重新运行 Boot，若使用平台副本，再确认已从主工程同步。 |

更多验证步骤见[排错与 QA](TROUBLESHOOTING_AND_QA.zh-CN.md)。
