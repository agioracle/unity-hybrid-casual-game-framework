# 游戏配置表

[English](CONFIG_PIPELINE.md)

每个游戏只维护一种源格式，业务表和本地化一起切换。导表器根据源文件识别模式，同时发现 JSON 和 Excel、缺表或逐表覆盖时会报错。内置编译工具、服务端输出和 Unity 运行时文件不参与模式判定。

## JSON 模式（默认）

```text
Sources/ConfigSource/JSON/
├── schema.json
├── levels.json
├── shop.json
├── previews.json
└── Localization/
    ├── loc_en.json
    └── loc_zh.json
```

仅需 Python 标准库、`export_configs.py` 和 JSON 源目录即可导表。只有使用 Excel 时才加载 `Luban/` 中的适配器。字段、枚举、引用、默认值和资源绑定由 `JSON/schema.json` 定义。只编辑这里的源文件，导表时检查各语言的键是否配对。

## Excel 模式

```text
Sources/ConfigSource/Luban/
├── luban.conf
├── Tools/
│   └── Luban.dll
└── Excels/
    ├── __tables__.xlsx
    ├── __beans__.xlsx
    ├── __enums__.xlsx
    ├── Tables/
    │   ├── A-LevelConfigEntry-关卡.xlsx
    │   ├── B-ShopOfferConfig-商店.xlsx
    │   └── C-RewardPreview-奖励预览.xlsx
    └── Local/
        └── L-Localization-文本.xlsx
```

Excel 模式不创建或读取 `schema.json`。使用框架内置 Luban 的 `gameframex` 导入器。业务表按 `字母-英文记录名-说明.xlsx` 命名，每个记录类型一个文件。新增普通字段只需编辑表头和数据。数据表与语言表前四行为 `##var` 字段名、`##type` 类型、`##group` 分组（`c`、`s`、`c,s` 或留空）和 `##` 说明。第 5 行起填写数据，A 列留空。公式需粘贴为值。语言表第一列数据为 key，后续列为语言代码。

结构体在 `__beans__.xlsx` 定义，枚举在 `__enums__.xlsx` 定义。三张高级定义表沿用 Luban 的专用表头。常规表由文件名自动发现。`__tables__.xlsx` 另有三个导入器跳过的工作表，供 HCGF 保持已有 Unity 绑定。

- `#HCGF` 对应已有表名、行类型、主键和资源绑定。新表默认使用 `Tb记录名` 和第一个字段作为主键。
- `#FieldOptions` 记录非默认初始值和跨表引用。重命名有关字段时同步更新。
- `#Languages` 关联语言代码、Manifest 字段及输出文件名。

当前适配范围是单主键业务表、单个本地化工作簿及下述类型。不要直接照搬其他项目的热更新组件或任意扩展类型。

## 切换与导表

默认工程包含工具和 `luban.conf`，仅在切到 Excel 后生成工作簿。切换需要 .NET 10 和 openpyxl，若 dotnet 不在 PATH，可设置 `HCGF_DOTNET`。先保存并关闭工作簿，用版本控制保留原件。以下两条切换命令按目标二选一。

```sh
python3 -m pip install openpyxl==3.1.5
python3 Sources/ConfigSource/prepare_excel.py --to excel
# 或切回 JSON
python3 Sources/ConfigSource/prepare_excel.py --to json
```

切换在临时目录比对数据、C#、Manifest 和 GUID，通过后替换旧源文件。切回 JSON 不保留工作簿格式与批注。旧版项目应先用旧工具统一为 JSON，将 schema 和业务源表移到 `JSON/`，并将语言 JSON 复制到 `JSON/Localization/`。

两种模式使用相同命令。不要手改 `Assets/Game/Data/Configs/` 下的产物。新增表须在 `GameConfigBootStep` 显式注册。

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

## 类型、校验与分组

- 标量支持 string、bool、int、long、float。枚举在 `enums` 定义，默认值与 Excel 使用名称，JSON 使用整数。长编号在 Excel 中使用文本，避免精度丢失。
- 引用 `records` 可声明嵌套对象，类型后加 `[]` 声明数组。Excel 单元格中对象按字段顺序用逗号分隔，列表用竖线分隔，例如 `coin,50|energy,1`。有分隔符冲突或复杂嵌套时保留 JSON。禁止递归结构。
- `key` 指定双端共用的字符串或整数主键。生成的 `FindByKey` 返回副本，找不到返回 null。`ref` 指向目标表名，类型须与其主键一致。导出检查所有引用。运行时 `IConfigReferenceValidator` 在整批解析后、发布前重新检查客户端引用。游戏约束写在 `ValidateParsed`。
- 字段 `group` 可选 `client`、`server` 或默认的 `both`。表设置 `"server": true` 后另生成 `Sources/ConfigSource/Server/<file>`。客户端 JSON 和 DTO 排除服务端专用字段。停用服务端输出时一并移走旧产物。该步骤不会部署服务端。

Luban 在临时目录导出数据。Unity 不依赖外部运行时。配置表的批量发布不包含独立的语言加载和远程参数获取。
