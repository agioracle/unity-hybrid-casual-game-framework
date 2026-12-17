# 从单一数据源维护配表和多语言

[English](CONFIG_PIPELINE.md)

编辑配置表前，先选定工程。游戏主工程使用 `Sources/ConfigSource/`，示例工程使用 `Samples/Sources/ConfigSource/`。同一工程的配置表和翻译必须使用**同一种格式**。选择 `none` 时，游戏不会注册配置表。仅添加文件无法启用配表。

未初始化的宿主禁用配置菜单，命令行也会拒绝就地导出和格式转换。在宿主运行 `python3 -m unittest Tools.tests.test_host_skeleton -v`，通过临时工程验证默认配置。

## 区分本地表与远程参数

生成器 2.3 用 `TableInstaller` 和 `LocalizationInstaller` 独立注册。JSON 和 Excel 共用相同的选择规则。导出器仍验证完整来源并生成完整清单，启动时只绑定所选服务。增装另一项无需重写工作簿或 JSON。仅翻译模式直接读取 `startup.ready`。仅表格模式不注入必需的翻译服务。None 不生成来源，不能通过模块增装切换来源。

需要实验参数时，在 **Online services** 勾选 **Remote Config**。即使选择 None 也可以使用。该服务不会自动修改生成的表。由游戏决定参数的默认值、范围与应用时机。详见[安装与获取策略](../Packages/com.hcgf.framework/Runtime/Config/README.zh-CN.md)。

## 写入前先检查

在已启用配置的游戏主工程根目录运行[导出工具](../Sources/ConfigSource/export_configs.py)。处理示例工程时，给每条命令都追加 `--sample`。第一条命令使用 `--source-dir` 显示相对路径 `JSON` 或 `Luban/Excels`。第二条命令使用 `--check --bindings` 比对输出并列出预期的 Unity 绑定，不写入文件。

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

使用 Excel 时，在向导中选择 Excel。安装 `openpyxl==3.1.5` 和 .NET 10 运行时，使用仓库自带的 Luban 编译器。运行 `python3 -m pip show openpyxl` 和 `dotnet --list-runtimes` 检查已安装的版本。必要时，将 `HCGF_DOTNET` 设为 .NET 可执行文件的路径。Unity 和终端应使用同一个 Python 解释器。

1. 保留 `Luban/Excels/` 下的 `__tables__.xlsx`、`__beans__.xlsx`、`__enums__.xlsx`。同步维护原生定义和 `#HCGF` 绑定行。语言映射、默认值与引用检查 `#Languages` 和 `#FieldOptions`。
2. 在 `Tables/` 或 `Local/` 下复制相近工作簿。命名示例为 `1-StageRule-Example.xlsx`。单工作表按 `##var`、`##type`、`##group`、`##` 排列前四行，再填数据。分组为 `c`、`s` 或 `c,s`。每张 Excel 数据表都要有键。导出前保存并关闭工作簿。
3. 工程具备转换脚本与依赖时，先备份游戏，再运行 `python3 Sources/ConfigSource/prepare_excel.py --to excel` 或 `--to json`。工具在临时目录比对数据、翻译和生成契约后替换当前输入。另行核对 `configSource` 与后续升级条件。不要为试表转换干净框架。

## 核对完整链路

导出器写入 `Assets/Game/Core/Configs/Generated/{GameConfigTables,ConfigManifest}.cs`、`Assets/Game/Data/Configs/{Tables,Localization}/` 和 `Assets/Game/Data/ConfigManifest.asset`。保留原有 .meta GUID。自定义查询放在 Generated 外的 partial 类。不要手改生成的 C#、JSON 或 YAML。

核查 `GameConfigBootStep.Register` 和 Boot 的清单引用。启用表格时检查 `ResolveByLocation`，加载后调用 `IConfigService.Get<T>()`。启用多语言时重启并检查 `ILocalizationService.Get("startup.ready")`。只解析 `resolvedModules` 中已启用的服务。复杂表参考[示例源数据](../Samples/Sources/ConfigSource/JSON)。在干净框架运行 `python3 Tools/verification/verify_creation.py --case config-menu --case daily --case store --case modules`，检查菜单、单服务工程和增装。
