# JSON 与 Excel 配置表迁移

[English](CONFIG_PIPELINE.md)

## 方案与验收

1. B 阶段按表启用 Excel。先把关卡、商品和本地化转为工作簿，用固定版本的 Luban 导出，再对比所有字段、顺序和原有 GUID。默认工程仍用 JSON，无需 .NET。
2. C 阶段让两个输入共用 HCGF 的 Python 代码模板。以 `RewardPreviewTable` 验证枚举、对象数组、深复制和对关卡的引用。示例只做数据展示测试，不发奖，不更改商品、存档或交易 ID。
3. 每次改动运行导出、只读检查、Python 测试以及隔离工程 EditMode、PlayMode、资源和契约检查。跨表校验失败时，上一批表必须保持可用。

## 从 JSON 试迁一张表

在仓库根目录操作。JSON 直接运行下方导出命令。框架和生成的 levels 工程均自带 `Sources/ConfigSource/Tools/Luban`。Excel 需要 .NET 10 和 openpyxl，无需下载 DLL 或设置工具路径。导表前会校验 SHA-256 和 Luban 构建号。每个文件使用一张工作表，数值和布尔值使用对应的单元格类型。导出前请将公式粘贴为值。公式缓存可能缺失或过期，导表器会拒绝公式和错误单元格。

```sh
# dotnet 不在 PATH 时设置 HCGF_DOTNET 为可执行文件的绝对路径
python3 -m pip install openpyxl==3.1.5
python3 Sources/ConfigSource/prepare_excel.py LevelConfigTable
```

生成的 `Sources/ConfigSource/Luban/levels.xlsx` 不会自动接管数据，也不会覆盖已有工作簿。四张表均冻结前四行和 A 列。数据从第 5 行开始，A 列留空。旧版单行表头需要先补齐以下第 2～4 行，或从原始 JSON 重新生成。

| 行号 | A 列 | B 列起的内容 |
|---|---|---|
| 1 | `##var` | 字段名 |
| 2 | `##type` | Luban 类型，例如 `int`、`(list#sep=\|),PreviewItem` |
| 3 | `##group` | 客户端 `c`、服务端 `s`、两端共用 `c,s` |
| 4 | `##` | 非空字段说明，初始值取自 `description`，未配置时用字段名 |

字段名、类型和分组必须与 `schema.json` 一致。保留版本控制中的原始 JSON，在同一变更中移走源目录的 `levels.json` 并为该表添加 `"excel": "levels.xlsx"`。保留 `file`、`key`、地址与 Manifest 字段。其他表仍可使用 JSON。双来源、缺工具或导出失败都会阻止生成。

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
python3 -m unittest discover -s Tools/tests -v
```

对照 `Assets/Game/Data/Configs/Tables` 里的差异，先确认格式外的变化符合预期。回退时去掉 `excel`，将最新完整数据恢复为源 JSON，再导出。若有服务端字段，不能从已裁剪的客户端文件恢复。新增表须在 `GameConfigBootStep` 显式注册。查询继续使用 `IConfigService.Get<T>()`。

## 类型、校验与分组

- 标量支持 string、bool、int、long、float。枚举在 `enums` 定义，默认值与 Excel 使用名称，JSON 使用整数。长编号在 Excel 中使用文本，避免精度丢失。
- 引用 `records` 可声明嵌套对象，类型后加 `[]` 声明数组。Excel 单元格中对象按字段顺序用逗号分隔，列表用竖线分隔，例如 `coin,50|energy,1`。有分隔符冲突或复杂嵌套时保留 JSON。禁止递归结构。
- `key` 指定双端共用的字符串或整数主键。生成的 `FindByKey` 返回副本，找不到返回 null。`ref` 指向目标表名，类型须与其主键一致。导出检查所有引用。运行时 `IConfigReferenceValidator` 在整批解析后、发布前重新检查客户端引用。游戏约束写在 `ValidateParsed`。
- 字段 `group` 可选 `client`、`server` 或默认的 `both`。表设置 `"server": true` 后另生成 `Sources/ConfigSource/Server/<file>`。客户端 JSON 和 DTO 排除服务端专用字段。停用服务端输出时一并移走旧产物。该步骤不会部署服务端。
- 运行 `prepare_excel.py Localization`，再在 `localization` 增加 `"excel": "Localization.xlsx"`。列为 key 及各绑定的 language，单元格不可为空。此时原有语言文件成为生成产物。默认模式仍直接编辑两份语言 JSON。

Luban 只在临时目录生成 JSON。项目不引入 GameFrameX 运行时、额外 Unity 包或二进制格式。配置表的批量发布不包含独立的语言加载和远程参数获取。
