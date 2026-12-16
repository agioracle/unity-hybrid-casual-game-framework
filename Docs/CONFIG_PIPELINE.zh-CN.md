# 从单一数据源维护配表和多语言

[English](CONFIG_PIPELINE.md)

先确定目标工程。主游戏使用 `Sources/ConfigSource/`，示例使用 `Samples/Sources/ConfigSource/`。每个工程的配表和翻译只能采用**一种**格式。`none` 工程没有配表注册链路，仅增加文件不会启用配表。

## 写入前先检查

从包含[导出器](../Sources/ConfigSource/export_configs.py)的根目录运行下列命令。修改 Samples 时每条命令都加 `--sample`。`--source-dir` 打印相对目录 JSON 或 Luban/Excels。`--check --bindings` 只读比对输出并列出预期的 Unity 绑定。

```sh
python3 Sources/ConfigSource/export_configs.py --source-dir
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

已启用配置的游戏可使用 **HCGF → Config** 下的 **Open Config Source**、**Validate Configs** 和 **Export Configs**。校验会报告差异。导出会写文件，可能触发脚本重编译。等 Unity 完成后再打开 Boot。平台副本只开放校验，改表与导出请回到主工程。

## 新增一张 JSON 表

在 JSON 游戏副本中操作。在 `Sources/ConfigSource/JSON/schema.json` 的 `records` 数组末尾追加下列对象。保留 `version: 1` 和其他定义。

```json
{"name":"StageRule","fields":[
  {"name":"id","type":"string","default":""},
  {"name":"maxMoves","type":"int","default":0}
]}
```

向 `tables` 数组追加绑定。类型名、输出文件名、常量、地址和清单字段分别在各自范围内保持唯一。

```json
{"name":"StageRules","row":"StageRule","member":"stages",
 "file":"stages.json","key":"id","constant":"StagesLocation",
 "location":"Configs/Tables/stages","manifestField":"stagesJson"}
```

创建 `Sources/ConfigSource/JSON/stages.json`，根对象只含 `member` 指定的一个数组。

```json
{"stages":[{"id":"tutorial","maxMoves":12}]}
```

导出、校验并审查差异。输入不变时再次导出应无变化。

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check --bindings
```

在引用 `Game.Core` 与 `HCGF.Config` 的调用方中导入 `Game.Core.Configs`，注入 `HCGF.Config.IConfigService`，在启动完成后读取。测试有效行、缺失键和步数必须为正的业务规则。

```csharp
var rule = configs.Get<StageRules>().FindByKey("tutorial");
if (rule == null || rule.maxMoves <= 0)
    throw new System.InvalidOperationException("Invalid tutorial move limit");
```

### 模式约束

- 字段类型支持 `string`、`bool`、`int`、`long`、`float`、具名枚举、无环记录和 `int[]` 等受支持数组。`enums` 将枚举名映射到成员与整数值。键使用两端共享的字符串、int 或 long。`ref` 指向有键的表，类型须与目标键一致。
- `group` 默认为 `both`，可设为 `client` 或 `server`。在表定义启用 `"server": true` 后生成 `Sources/ConfigSource/Server/` 数据。服务端私有字段不得进入客户端资源。
- `JSON/Localization/` 下的文件由 `localization.bindings` 声明。各语言键集合必须一致，键唯一且非空，译文非空。修改 `startup.ready` 或界面键时同步所有语言，并实际检查 UI 能解析。不要把备份 JSON 或工作簿混在源目录。

## Excel 与 Luban

在向导选择 Excel，准备 `openpyxl==3.1.5`、.NET 10 运行时和随仓库提供的 Luban 编译器。运行 `python3 -m pip show openpyxl` 和 `dotnet --list-runtimes`。`HCGF_DOTNET` 指向可执行文件。确认编辑器与终端使用同一 Python。

1. 保留 `Luban/Excels/` 下的 `__tables__.xlsx`、`__beans__.xlsx`、`__enums__.xlsx`。同步维护原生定义和 `#HCGF` 绑定行。语言映射、默认值与引用检查 `#Languages` 和 `#FieldOptions`。
2. 在 `Tables/` 或 `Local/` 下复制相近工作簿。命名示例为 `1-StageRule-Example.xlsx`。单工作表按 `##var`、`##type`、`##group`、`##` 排列前四行，再填数据。分组为 `c`、`s` 或 `c,s`。每张 Excel 数据表都要有键。导出前保存并关闭工作簿。
3. 工程具备转换脚本与依赖时，先备份游戏，再运行 `python3 Sources/ConfigSource/prepare_excel.py --to excel` 或 `--to json`。工具在临时目录比对数据、翻译和生成契约后替换当前输入。另行核对 `configSource` 与后续升级条件。不要为试表转换干净框架。

## 核对完整链路

导出器写入 `Assets/Game/Core/Configs/Generated/{GameConfigTables,ConfigManifest}.cs`、`Assets/Game/Data/Configs/{Tables,Localization}/` 和 `Assets/Game/Data/ConfigManifest.asset`。保留原有 .meta GUID。自定义查询放在 Generated 外的 partial 类。不要手改生成的 C#、JSON 或 YAML。

依次核查 `GameConfigBootStep.Register`、Boot 上的清单引用、`ResolveByLocation` 和 `IConfigService.Get<T>()`。重启后验证译文。复杂表参考[示例源数据](../Samples/Sources/ConfigSource/JSON)。修改生成器后在干净框架运行 `python3 Tools/verification/verify_creation.py --case config-menu`。
