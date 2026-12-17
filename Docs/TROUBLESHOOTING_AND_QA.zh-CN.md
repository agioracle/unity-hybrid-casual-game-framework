# 故障定位与回归验收

[English](TROUBLESHOOTING_AND_QA.md)

先找出能复现故障的最少步骤。记录工作区、版本、实际输入和第一条错误。恢复前先备份数据。验证未完成时，不得将结果标为通过。

## 按症状定位

| 症状 | 先检查 | 恢复 |
|---|---|---|
| 找不到 Create Game | 工程标记、编译错误和 `Assets/Editor/Creation` | 新游戏使用全新根副本，保留已有清单。 |
| 预览失败 | Python 路径、Excel 依赖、输入或 ID | 修复报错项后重新预览，用匹配版本对比受管文件。 |
| 创建中断 | 存在 `.hcgf/initializing` | 关闭 Unity，备份未完成事务，从该副本运行 `python3 Tools/create_game.py --recover`，检查恢复结果。 |
| 添加模块中断 | 存在 `.hcgf/adding-modules` | 关闭 Unity，备份该目录，运行 `python3 Tools/manage_modules.py --recover`。若使用了 `--project`，请指定同一路径。检查清单和文件再预览。已提交的变更不会撤销。 |
| 单个平台失败 | `.hcgf/last-sync.json`、占用、同名本地文件、SDK | 关闭目标并处理冲突。仅在同步事务中断时运行 `python3 Tools/sync_profiles.py --recover WeChat`，替换为实际目标，再执行 Sync All。 |
| Ready 后无首屏 | 入口完成事件、后端、地址、View 类型与 Canvas | 找到首个失败的异步调用，核对参数类型及预制体绑定。 |
| 文本未更新或表缺失 | 先看 `resolvedModules` 的 `tables` 和 `localization`，再查 `--check --bindings` 和 Boot 清单。 | JSON 或 Excel 工程可通过 Manage Modules 补齐服务。修改数据源后导出并重启。None 没有本地数据源。 |
| 找不到模拟商品 | 检查新建游戏的 `iap`、`entitlements` 和 `debug`。 | 调试面板命令需要 Debug tools。选择内购即可测试 `test_credit`，增加 Permanent entitlements 后可测试 `remove_ads`。 |
| 重复或遗漏奖励 | 主体、领取 ID、未决提交和已确认交易 | 暂停重复请求，通过原服务核对，重启确认持久状态。 |
| 只在裁剪后失败 | 实际配置、有参构造函数、模拟服务和 SDK 宏 | 修复 DI 标注或接入，保持裁剪开启再构建。 |

## 按改动选择验证

游戏开发使用游戏副本内的 Unity Test Runner。执行 EditMode，涉及启动、界面或场景时执行 PlayMode，并运行 **HCGF → Validate Mini-Game Assets**。验证实际受影响平台。以下框架命令从**未初始化**的仓库根目录执行，Unity 任务使用 macOS Unity Hub 2022.3.62f3。禁止在已打开的工程上运行 batchmode。

### 源码与协议测试

完整覆盖需要[Excel 依赖](CONFIG_PIPELINE.zh-CN.md)，桥接测试需要 Node.js，本机后端测试需要回环访问。单独核查跳过项。

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
```

### Unity 回归

```sh
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_creation.py --case host --case standard
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only
python3 Tools/verification/verify_creation.py --mac-player
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py
```

- 示例检查包括游戏运行、资产和契约。中英文[功能指南](FEATURE_COOKBOOK.zh-CN.md)前三段 C# 会作为消费方编译。场景接线仍需单独在 PlayMode 检查。
- 创建验证默认覆盖 `host`、`standard`、`full`、`no-config`、`xlsx`、`daily`、`offline`、`store`。宿主验证相机场景、向导和资产。其余工程运行启动与重载测试，标准 JSON 和 Excel 工程另测清单绑定。`--case` 选择子集。`--mac-player` 增加游客存档、广告版升级、读档和重启。`remote-only` 验证仅安装远程参数服务时没有本地表与多语言服务。`remote-only`、`modules`、`config-menu`、`workflow`、`generated`、`ios` 需要显式选择。
- `daily` 选择签到、Toast 和仅表格模式。`offline` 选择广告和 Flying rewards，不使用本地配表。`store` 选择内购，本地服务只启用多语言。生成工程的商店探针验证拒绝 `remove_ads`、连续购买两次测试点数和重启恢复。ZIP 测试不注入该购买探针。
- `modules` 从签到和仅表格模式开始，通过 Manage Modules 增装任务、多语言等服务并重载 Boot。`full` 还会在 macOS 上检查开发适配器能否阻止正式构建。
- 使用 `python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid` 检查物理裁剪后的程序集。Create Game 保留框架包源码。去掉筛选条件可验证全部组合。调试时用 `--keep-project` 保留临时副本。

### Release 源码 ZIP 原地建项

在框架仓库中运行第一条命令，传入从 GitHub 下载的 **Source code (zip)**。工具会执行压缩包内的代码，仅使用可信来源。验证本地候选版本时，提交修改后执行后两条命令。Git 归档只包含指定提交的内容。

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip
git archive --format=zip --prefix=HCGF/ --output=/tmp/hcgf-candidate.zip HEAD
python3 Tools/verification/verify_creation.py --release-zip /tmp/hcgf-candidate.zip
```

每组单独解压，通过 Unity 的 Create Game 向导原地初始化，移除探针后重开工程，运行全部 PlayMode、EditMode 测试和资产检查。后续组合只复用首组还原的包缓存。默认覆盖 JSON 基础工程（`standard`）、无配表（`no-config`）、签到（`daily`）、无配表广告（`offline`）、内购（`store`）、Excel 加任务和广告（`xlsx`）及综合模块（`full`）。可重复传入 `--case` 选择子集。Excel 需要[配套工具](CONFIG_PIPELINE.zh-CN.md)。

未选择套件时，工程中没有 `Assets/Template/Modules`，文档和技能链接检查仍应执行。在 `IsolatedProjects/VerificationLogs/creation-*/` 核对 `archiveSha256`、`fullMatrix`、各组结果和 XML。已发布的 ZIP 仍包含原版测试，Unity 候选验证工作流检查由候选提交生成的 ZIP。

### 已配置 SDK 的回归

先完成 [SDK 准备与同步评审](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。检查依赖并编译隔离工程后再验契约。协议验证会启动支持故障注入的本机 HTTP/SQLite 服务。

```sh
python3 Tools/verification/platforms/minigames.py test
python3 Tools/verification/platforms/minigames.py validate
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --case generated --case workflow
```

缺 Android Build Support 时，workflow 对 Android 只验证文件同步，结果中要标明。契约诊断 HCGF001–007 依次检查阻塞、绕过适配器、未区分归属的持久化、丢弃结果、状态切换自等待、旧购买路径和窗口参数缺失。修复违规，保留固定夹具。

## 证据与 CI

查阅 `IsolatedProjects/VerificationLogs/` 本次运行目录。确认 XML 非空、全部通过、无跳过、退出成功且校验报告完整。检查每个平台的 `report.json` 和嵌套运行。`snapshotTimings` 仅在负载、存储和硬件相同时对比。不要公开数据库、凭证和原始进程参数。

[源码 CI](../.github/workflows/config-generation.yml) 随推送和 PR 执行。[Unity 候选验证](../.github/workflows/unity-candidate.yml) 需手动触发，在预置 SDK 的自托管 macOS 节点执行。`HCGF_VERIFICATION_ROOT` 要对应指定提交，工作区干净，同步计划无差异。记录实际用例、提交、产物哈希、日志和待验项。单独标记阻塞、未运行和部分运行。

候选 CI 按运行 ID 和尝试次数隔离验证报告，只上传本次运行生成的报告和 XML。双端完整 EditMode 验证必须包含对应 SDK 专项测试。

## 验收场景

下列编号描述预期行为，执行状态另行记录。分别注入写入前失败和提交成功后响应丢失。重启后比对主体、余额、账本、通知和服务调用次数。

### 本地快照与奖励

- **S01** 主记录损坏时从有效备份恢复，不覆盖好备份。
- **S02** 逐个中断写入与刷盘，重启只能得到完整一代。
- **S03** 丢失写入结果后，仅凭缓存读回不能确认履约。
- **S04** 保存中修改版本或自动保存失败，新改动仍标脏。
- **S05** 迁移中断或出现未知及未来版本数据时保留未知项，不重复发初始奖励。
- **S06** 重置中断后返回旧云响应，新代次与墓碑仍有效。
- **S07** 在领奖前或领奖后立即终止进程，领取记录与奖励同时生效或同时不生效。
- **S08** 双击、准备失败或通知抛错时拒绝过期草稿，最多发一次。

### 订单与权益

- **S09** 商品未知、缺少履约处理器、交易号为空或不同商品共用交易号时，不得确认交易。
- **S10** 购买与多路恢复并发，只履约一次。
- **S11** 履约后关闭窗口且确认失败，只补确认。
- **S12** 再处理 100 笔订单后，重放原订单，并测试自定义去广告商品。检查权益凭据是否长期保留。

### 资源和生命周期

- **S13** 预热期间释放或裁剪池，迟到对象不能重新入池。
- **S14** 取消一个共享等待者，其余等待者仍可完成。
- **S15** 取消加载或叠加场景卸载失败时保留所有权，防止重复加载。
- **S16** 创建或绑定失败时清理半成品窗口，关闭时忽略迟到任务。
- **S17** 状态进入、退出或清理失败时报告故障与超时，保留资源归属。

### 云进度

- **S18** 上传失败、断网再重启，未同步进度可重试。
- **S19** 上传中修改进度，旧确认不得清除新变化。
- **S20** 本地有改动时制造版本冲突，保留双方，不按设备时间决胜。
- **S21** 切换归属或使用空同步实现时，旧回调失效，不报虚假成功。

### 契约与裁剪

- **S22** 固定游戏调用方无需修改即可编译。
- **S23** 固定适配器与模型子类无需修改即可编译。
- **S24** 旧场景、预制体、设置和枚举反序列化结果不漂移。
- **S25** 移除模块，保存后重新安装。模块缺失期间保留其记录，保护更高版本的数据。
- **S26** 实际裁掉可选实现，最小工程与完整预设分别启动。
- **S27** 原生匿名广告模式无登录、商店和云依赖即可工作。
- **S28** 在没有广告模块时构建内购功能。在不依赖 UI 的情况下构建并运行 LiveOps。
- **S29** 缺失、重复或未选中的提供方及初始化失败应反映真实可用性。

### 迁移与商业接入

- **S30** 游客进度只导入空账号一次，迁移完成才允许购买。
- **S31** 绑定已有账号须显式解决冲突，禁止静默覆盖。
- **S32** 回执和切换主体前后中断迁移，恢复原操作。
- **S33** 退出后送达广告、订单或云结果，不得记给下一玩家。
- **S34** 换迁移 ID 或目标账号，同一游客来源不能重复导入。
- **S35** 轮换登录码、切号和首次开云时隔离平台身份。
- **S36** 履约或扣费响应丢失，按原回执幂等核对。
- **S37** 停售、复售、尝试移除支付或回退时保留恢复能力。
- **S38** 乱序恢复、撤销、退款时处理重复和离线结果。
- **S39** 离线余额转权威须显式准入，拒绝通过普通云档重放付费资产。
- **S40** 每个承诺组合在最低设备按交付预算实测。

### 数据校验与注册

- **S41** 检查余额前，先合计相同物品 ID 的数量。遇到空 ID、非法数量、溢出或无效组合时，拒绝整笔扣款。
- **S42** 拒绝非法价格、重复 ID、坏引用和非有限数，单测显式免费项。
- **S43** 商品类型与履约由目录决定，不允许自行确认未知订单。
- **S44** 关窗和重启前后重放广告回调，已观察的奖励意图只记录一次。
- **S45** 并发初始化、带脏数据重载和释放时拒绝过早或迟到写入。
- **S46** 验证新游客默认忽略未划分玩家范围的键及备份。显式启用导入后测试键冲突。拒绝过期重置请求，区分本地重置与云端删除。
- **S47** 嵌套 DTO 做往返校验，不支持的字段需使用匹配序列化器。
- **S48** 不手动标脏或抓取中修改时，重载仍保留正确版本。
- **S49** 缺失 Boot 配置或生产类存在却选用模拟服务时，检查实际生效配置。
- **S50** 拒绝重复注册和注册表冻结后的替换。验证存档模型的延迟注册和配置的原子加载。

### 界面、资源与调用边界

- **S51** 缺少窗口参数或 View 类型不匹配时失败且不残留窗口。
- **S52** 重复归还、跨池归还或过期凭据均不得影响当前使用者。
- **S53** 清空使用中的对象池，并在回收时触发异常。保持对象归属，禁止访问已释放的租约。
- **S54** 旧任务返回前重开窗口，拒绝过期令牌，将 SDK 回调转回主线程。
- **S55** 生命周期中交错外部切换，避免自等待，保留有效请求。
- **S56** 测试带认证的跨域地址与重定向，不泄露凭证，保留合法请求。
- **S57** 重试间改变账号、头或载荷，不盲重放非幂等请求。
- **S58** 别名与全限定名都要触发相应语义检查，保留合法适配器与测试。
- **S59** 修改配置结构，连续导出两次，再手动修改生成文件。检查工具能否发现产物差异和文档中过时的命令。
- **S60** 缺 SDK、编辑器占用或无 XML 时安全阻止，不杀进程、不清用户数据。

### 断点恢复与回执竞争

- **S61** 购买意图或派发记录写入失败、调用 SDK 前退出，重试前核对。
- **S62** 付款回调前切号，跨设备恢复仍限定原主体。
- **S63** 未决或已发货订单遇进度重置，保留待确认且不重发。
- **S64** 迁移后重置再装回缺席模块，不重复历史导入。
- **S65** 首次候选截断或来源变动时，完成导入前重新验证。
- **S66** 导入完成后双槽损坏，旧键清理失败也不复活旧档。
- **S67** 中断下载安装或版本迁移，应用数据与同步基线保持一致。
- **S68** 上传确认落盘失败，恢复回执时保留更新的数据。
- **S69** 先中止再丢失响应，迟到导入不能推翻中止结果。
- **S70** 并发执行导入和中止。收到 `Applied` 回执后，只切换到目标账号一次。切换后，源存档仍须保持冻结。
