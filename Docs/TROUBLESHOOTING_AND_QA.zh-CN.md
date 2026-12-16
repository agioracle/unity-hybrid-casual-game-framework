# 故障定位与回归验收

[English](TROUBLESHOOTING_AND_QA.md)

从最小失败动作入手，记录工作区、版本、确切输入和第一条错误。恢复前保留数据。未完成的验证不得标为通过。

## 按症状定位

| 症状 | 先检查 | 恢复 |
|---|---|---|
| 找不到 Create Game | 工程标记、编译错误和 `Assets/Editor/Creation` | 新游戏使用全新根副本，保留已有清单。 |
| 预览失败 | Python 路径、Excel 依赖、输入或 ID | 修复报错项后重新预览，用匹配版本对比受管文件。 |
| 创建中断 | 存在 `.hcgf/initializing` | 关闭 Unity，备份未完成事务，从该副本运行 `python3 Tools/create_game.py --recover`，检查恢复结果。 |
| 单个平台失败 | `.hcgf/last-sync.json`、占用、同名本地文件、SDK | 关闭目标并处理冲突。仅在同步事务中断时运行 `python3 Tools/sync_profiles.py --recover WeChat`，替换为实际目标，再执行 Sync All。 |
| Ready 后无首屏 | 入口完成事件、后端、地址、View 类型与 Canvas | 找到首个失败的异步调用，核对参数类型及预制体绑定。 |
| 文本未更新或表缺失 | `--source-dir`、`--check --bindings`、语言键、Boot 清单 | 修复源数据、导出、等待导入后重启。示例才加 `--sample`。 |
| 重复或遗漏奖励 | 主体、领取 ID、未决提交和已确认交易 | 暂停重复请求，通过原服务核对，重启确认持久状态。 |
| 只在裁剪后失败 | 实际配置、有参构造函数、模拟服务和 SDK 宏 | 修复 DI 标注或接入，保持裁剪开启再构建。 |

## 按改动选择验证

游戏开发使用游戏副本内的 Unity Test Runner。执行 EditMode，涉及启动、界面或场景时执行 PlayMode，并运行 **HCGF → Validate Mini-Game Assets**。验证实际受影响平台。以下框架命令从**未初始化**的仓库根目录执行，Unity 任务使用 macOS Unity Hub 2022.3.62f3。禁止在已打开的工程上运行 batchmode。

### 源码与协议测试

完整覆盖需要[Excel 依赖](CONFIG_PIPELINE.zh-CN.md)，桥接测试需要 Node.js，本机后端测试需要回环访问。单独核查跳过项。

```sh
python3 Sources/ConfigSource/export_configs.py --check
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
python3 Tools/verification/verify_creation.py --case config-menu
python3 Tools/verification/verify_creation.py --mac-player
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py
```

- 示例检查包括游戏运行、资产和契约。中英文[功能指南](FEATURE_COOKBOOK.zh-CN.md)前三段 C# 会作为消费方编译。场景接线仍需单独在 PlayMode 检查。
- 创建验证默认覆盖 `host`、`standard`、`full`、`no-config`、`xlsx`、`daily`、`offline`、`store`。`--case` 选择子集。`--mac-player` 增加游客存档、广告版升级、读档和重启。`config-menu`、`workflow`、`generated`、`ios` 需要显式选择。
- 组合验证实际移除依赖。可用 `--case iaa --case hybrid` 快速对比，完整验证去掉筛选。成功或失败均清理临时副本。调试可用 `--keep-project`，事后只清理本次保留的副本。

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
- **S07** 领奖前后终止，领取记录与奖励同时生效或同时不生效。
- **S08** 双击、准备失败或通知抛错时拒绝过期草稿，最多发一次。

### 订单与权益

- **S09** 未知商品、缺处理器、空交易号或同号不同商品均不确认。
- **S10** 购买与多路恢复并发，只履约一次。
- **S11** 履约后关闭窗口且确认失败，只补确认。
- **S12** 百笔后重放旧订单并测试自定义去广告商品，权益证据长期保留。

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
- **S25** 移除模块、保存再装回，保留缺席项，保护未来版本数据。
- **S26** 实际裁掉可选实现，最小工程与完整预设分别启动。
- **S27** 原生匿名广告模式无登录、商店和云依赖即可工作。
- **S28** 无广告实现可构建内购，无界面依赖可运行活动。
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

- **S41** 空 ID、非法数量、溢出和混合非法扣费不得部分扣款，重复项需合并校验。
- **S42** 拒绝非法价格、重复 ID、坏引用和非有限数，单测显式免费项。
- **S43** 商品类型与履约由目录决定，不允许自行确认未知订单。
- **S44** 关窗和重启前后重放广告回调，已观察的奖励意图只记录一次。
- **S45** 并发初始化、带脏数据重载和释放时拒绝过早或迟到写入。
- **S46** 测试旧键冲突和过期重置，区分本地重置与云端删除。
- **S47** 嵌套 DTO 做往返校验，不支持的字段需使用匹配序列化器。
- **S48** 不手动标脏或抓取中修改时，重载仍保留正确版本。
- **S49** 缺失 Boot 配置或生产类存在却选用模拟服务时，检查实际生效配置。
- **S50** 拒绝重复注册与冻结后替换，验证允许的存档晚注册和配置整体加载。

### 界面、资源与调用边界

- **S51** 缺少窗口参数或 View 类型不匹配时失败且不残留窗口。
- **S52** 重复归还、跨池归还或过期凭据均不得影响当前使用者。
- **S53** 活跃对象清池、回收回调抛错时保持归属，禁止访问已释放租约。
- **S54** 旧任务返回前重开窗口，拒绝过期令牌，将 SDK 回调转回主线程。
- **S55** 生命周期中交错外部切换，避免自等待，保留有效请求。
- **S56** 测试带认证的跨域地址与重定向，不泄露凭证，保留合法请求。
- **S57** 重试间改变账号、头或载荷，不盲重放非幂等请求。
- **S58** 别名与全限定名都要触发相应语义检查，保留合法适配器与测试。
- **S59** 改模式、连续导出和手改产物，检测差异与文档命令失效。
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
- **S70** 导入与中止竞争且已有成功回执时，源冻结到完成一次切换。
