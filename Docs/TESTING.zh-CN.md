# 测试与验证

[English](TESTING.md)

本指南说明如何按改动类型选择验证项、运行 HCGF 自动化验证工具、解读契约诊断码以及核对 `S01`–`S70` 验收场景，适用于在已初始化游戏中开发的团队与执行完整回归的框架维护者。

## 按改动类型选择验证

| 改动内容 | 必须执行的检查 |
|---|---|
| 游戏玩法、界面、状态或奖励 | 在游戏副本中运行 EditMode 测试、针对 Boot/界面/场景的 PlayMode 测试，以及 **HCGF → Validate Mini-Game Assets**。 |
| 配置表、Schema 或多语言 | 运行导表脚本、`export_configs.py --check --bindings`，以及 Boot 后的 PlayMode 启动检查。参见 [CONFIG_PIPELINE.zh-CN.md](CONFIG_PIPELINE.zh-CN.md)。 |
| 资源、对象池或场景 | 在受影响平台副本中运行 PlayMode 生命周期测试与 **HCGF → Validate Mini-Game Assets**。参见 [ASSET_AND_YOOASSET_GUIDE.zh-CN.md](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)。 |
| 初始模板或宿主文件 | `Tools.tests.test_host_skeleton`、`Tools/tests` 单元测试集与 `verify_creation.py`。 |
| 包依赖或固定资产标识 | `verify_dependencies.py`、`verify_sample.py` 与 `verify_combinations.py`。 |
| 框架运行时 API 或契约 | `verify_dependencies.py`、`verify_sample.py`、`verify_combinations.py`，以及针对已编译隔离工程的 `verify_contracts.py`。 |
| 云同步、HTTP 或购买协议 | `Tools/reference_backend` 测试与 `verify_cloud_protocol.py`。 |
| 微信 / 抖音小游戏 SDK 或导出 | `platforms/minigames.py test`、`validate`、`export --fresh`、`verify_contracts.py`，以及 `verify_creation.py --case generated --case workflow`。参见 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。 |
| 候选版本或发版前签收 | 完整的 [Unity 候选验证工作流](../.github/workflows/unity-candidate.yml)（包含 `verify_creation.py --release-zip`）。 |

## 游戏级验证

在已初始化的主游戏或目标平台副本中，于 Unity 内执行以下检查：

1. 打开 **Window → General → Test Runner** 并运行 **EditMode** 测试。
2. 凡改动启动流程、界面、场景、配置加载或存档/购买链路，必须运行 **PlayMode** 测试。
3. 运行 **HCGF → Validate Mini-Game Assets**（`MiniGameAssetValidator`），它会检查 IL2CPP DI 构造函数标注（`[Inject]` / `[Preserve]`）、DI 边界泄漏（`IObjectResolver` / `IContainerBuilder`）、默认存档盐值、发布模式模拟策略、构建场景、残留 `Resources/` 目录、超大或开启 Read/Write 的纹理（>2048 px）以及未压缩的长音频。
4. 同步到受影响的目标平台副本后，在各目标副本内重复上述验证。
5. 回归验证 Create Game 时，在主工程修改启动文案，导出配置后同步。保持 High 裁剪，逐个导出受影响的目标工程。在相应开发者工具模拟器中核对游戏名称与新文案，分别记录控制台、截图和编辑器测试结果。

**硬性规则：**
- 禁止对当前已在 Editor 中打开的工程、干净的框架宿主根目录或受版本控制的 `Samples/` 执行 Unity `-batchmode`。
- 禁止强杀用户的 Unity 进程、手动删除 `Temp/UnityLockfile` 或清空全局 `PlayerPrefs`。

## 框架源码与协议测试

以下命令在**未初始化**的框架根目录执行，无需启动 Unity。完整覆盖需要 Python 3、`openpyxl` 与 .NET SDK（参见 [CONFIG_PIPELINE.zh-CN.md](CONFIG_PIPELINE.zh-CN.md)）、运行 JS 桥接测试所需的 Node.js，以及参考后端所需的本机回环网络。须显式核查所有跳过项。

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
```

## Unity 回归执行器

以下 Unity 回归脚本均从**未初始化**的框架根目录运行，要求 macOS 已通过 Unity Hub 安装 `2022.3.62f3`。各脚本会在临时隔离目录中生成工程，保持开发工作区干净。

### 示例工程与契约回归

[verify_sample.py](../Tools/verification/verify_sample.py) 依次执行依赖检查、示例配置 `--check`、EditMode、PlayMode、资产校验与 [verify_contracts.py](../Tools/verification/verify_contracts.py)（同时将 [FEATURE_COOKBOOK.md](FEATURE_COOKBOOK.md) 与 [FEATURE_COOKBOOK.zh-CN.md](FEATURE_COOKBOOK.zh-CN.md) 的前三段 `csharp` 代码块作为消费方编译）。

```sh
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_sample.py --target wechat --export
python3 Tools/verification/verify_sample.py --target ios
```

参数：`--target {wechat,douyin,ios}`、`--sdk-root <dir>`（SDK 供体 `IsolatedProjects` 所在父目录）、`--export`（仅限 `wechat` 或 `douyin`）、`--keep-project`。

### 建项、模块管理与播放器升级

[verify_creation.py](../Tools/verification/verify_creation.py) 生成全新游戏工程并运行其 PlayMode、EditMode 与资产校验：

```sh
python3 Tools/verification/verify_creation.py --case host --case standard
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only
python3 Tools/verification/verify_creation.py --mac-player
```

- **默认用例**（省略 `--case` 时）：`host`（纯相机场景、建项向导与宿主资产）、`standard`（JSON 配表重载与清单绑定）、`full`（全模块组合；在 macOS 上同时验证开发适配器能否阻止正式构建）、`no-config`（无本地配表）、`xlsx`（Excel + 任务 + 广告 + 清单绑定）、`daily`（签到 + Toast + 仅表格模式）、`offline`（广告 + 飞行奖励、无本地配置）与 `store`（内购 + 仅多语言；注入商店探针验证拒绝 `remove_ads`、购买两笔 `test_credit` 及重启恢复）。
- **显式用例**（需通过 `--case` 指定）：`remote-only`（仅安装 Remote Config、无本地表与多语言）、`modules`（通过 Manage Modules 增装任务、多语言等服务并重载 Boot）、`config-menu`（测试 `json`、`excel`、`none` 三种配置菜单）、`workflow`（原地初始化 + 多平台同步；若缺少 Android Build Support，则将 Android 记录为仅文件同步）、`generated`（全新小游戏工程与 SDK 激活；支持 `--target {wechat,douyin}` 与 `--export`）以及 `ios`（导出并编译未签名的 arm64 Release Xcode 工程）。
- **`--mac-player`**：构建 IAA 游戏的 macOS 播放器，执行游客存档，升级为混合变现（`upgrade_game.py --cloud`），并验证读档与重启后的归属关系。
- **`--keep-project`**：保留临时工程以便排查问题。

### Create Game 四平台回归

在干净框架根目录运行。请使用包含共享 YooAsset 收集器和平台设置修复的可信源码 ZIP。Unity 2022.3.62f3 需要 Android、iOS 和 WebGL Build Support。若 Android 模块位于另一份同版本编辑器，可追加 `--android-unity <Unity可执行文件路径>`。

```sh
python3 Tools/verification/verify_four_platforms.py --release-zip /path/to/candidate.zip
```

脚本通过 Unity 菜单一次勾选四个平台，在主工程和四份副本中运行完整 PlayMode 测试与资源校验，再修改并导出启动文案，通过 **Sync All** 同步。重开前先检查磁盘上的平台设置、收集器 GUID 和本地文件，重开后验证启动文案，并要求再次同步时四个平台均为零更新、零删除。报告位于 `IsolatedProjects/VerificationLogs/four-platforms-*/`。此检查不需要小游戏 SDK，不能替代 SDK 导出或真机验证。

### 基于 Release 源码 ZIP 的原地建项

针对可信来源的 GitHub **Source code (zip)** 归档或本地已提交的 `git archive` 运行（脚本会执行归档内的代码）：

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/release.zip
git archive --format=zip --prefix=HCGF/ --output=/tmp/hcgf-candidate.zip HEAD
python3 Tools/verification/verify_creation.py --release-zip /tmp/hcgf-candidate.zip
```

每个用例单独解压工程、原地执行 **HCGF → Create Game** 向导、移除探针并运行全部 PlayMode、EditMode 与资产校验（后续用例仅复用首个用例还原的包缓存）。默认矩阵包含除 `host` 外的 7 组用例（`standard`、`full`、`no-config`、`xlsx`、`daily`、`offline`、`store`）；ZIP 模式下 `store` 不注入购买探针。可重复传入 `--case` 选择子集。未选任何套件时，工程中不存在 `Assets/Template/Modules`，文档与技能链接检查仍会运行。

### 物理裁剪组合回归

[verify_combinations.py](../Tools/verification/verify_combinations.py) 编译并测试 12 个物理裁剪的 Unity 工程（`utility-ai`、`rewind`、`simulation`、`core`、`iaa`、`local-config`、`custom-assets`、`merge`、`iap`、`liveops`、`online`、`hybrid`）：

```sh
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid
python3 Tools/verification/verify_combinations.py
```

参数：`--list`、`--case <name>`（可重复）、`--keep-project`。

### 已配置 SDK、契约与云协议回归

请先完成 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](PLATFORM_SDK_AND_RELEASE.zh-CN.md) 中的 SDK 准备与同步评审，并在运行契约检查前编译隔离 SDK 工程。

```sh
python3 Tools/verification/platforms/minigames.py check
python3 Tools/verification/platforms/minigames.py test
python3 Tools/verification/platforms/minigames.py validate
python3 Tools/verification/platforms/minigames.py export --fresh
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --case generated --case workflow
```

- [platforms/minigames.py](../Tools/verification/platforms/minigames.py)：支持 `check`、`plan-sync`（`--plan`、`--keep-settings`）、`apply-sync`（`--plan`）、`test`（`--target {all,wechat,douyin}`、`--suite {all,EditMode,PlayMode}`、`--filter`、`--timeout-seconds`、`--unity`）、`validate` 与 `export`（`--fresh`）。
- [verify_contracts.py](../Tools/verification/verify_contracts.py)：使用 Roslyn 绑定 Unity 编译生成的 `.rsp`（不启动 Unity），检查 `HCGF001`–`HCGF007` 规则、编译固定消费方夹具与指南代码块，并与 `Tools/verification/contracts/api-baseline.json` 对比公开 API/SPI。常规验证中禁止传入 `--write-candidate`。
- [verify_cloud_protocol.py](../Tools/verification/verify_cloud_protocol.py)：以 `--allow-test-login --allow-test-faults` 在本地 SQLite 上启动 `Tools/reference_backend/server.py`，并在两个 SDK 隔离工程中执行真实 `UnityWebRequest` 协议验收。

## 契约诊断码（`HCGF001`–`HCGF007`）

以下规则以 [ContractCheck.cs](../Tools/verification/contracts/ContractCheck.cs) 为准。请优先修复违规代码；确需局部豁免时，须在对应行尾添加经过评审的注释 `// hcgf-allow HCGF00X: <不少于 20 个字符的理由>`。

| 诊断码 | 检查范围 | 拦截问题 | 修复方式 |
|---|---|---|---|
| `HCGF001` | 所有受检程序集 | `Thread` 构造函数/`Start`/`Sleep`、`Task.Run`/`Wait`/`WaitAll`/`WaitAny`/`Result` 或 `*Awaiter.GetResult`。 | 改用 PlayerLoop 上的 `UniTask`/`await`。 |
| `HCGF002` | `Game.*`、`HCGF.Template.*` | 直接引用 `YooAsset`、`WeChatWASM` 或 `TTSDK`。 | 通过 HCGF 契约接口（`IAssetService`、`IPlatformService` 等）访问。 |
| `HCGF003` | `Game.*`、`HCGF.Template.*` | 直接调用 `UnityEngine.PlayerPrefs`。 | 通过带归属范围的 `SaveableModel<TData>` 持久化状态。 |
| `HCGF004` | 所有受检程序集 | 丢弃 `OperationResult` 或 `SaveCommitResult`（裸表达式、`_ = ...`，或对对应泛型 `UniTask` 调用 `.Forget()`）。 | 显式检查返回结果（包括 `PendingRecovery`）后再继续。 |
| `HCGF005` | 所有受检程序集 | 在 `EnterAsync` 或 `ExitAsync` 内直接调用 `HCGF.Core.FSM` 的 `ChangeStateAsync`。 | 改用 `DeferStateChange`。 |
| `HCGF006` | `Game.*`、`HCGF.Template.*` | 直接调用 `HCGF.Platform.IIapService`。 | 改用 `IPurchaseService` 及其可恢复账本。 |
| `HCGF007` | 所有受检程序集 | 对实现 `IPresenter<TArgs>` 的窗口调用单泛型参数 `HCGF.UI` `OpenAsync<TPresenter>`。 | 改用 `OpenAsync<TPresenter, TArgs>(args)`。 |

## 证据目录、通过标准与 CI

所有回归脚本都会将日志、NUnit XML 与 `report.json` 输出到 `IsolatedProjects/VerificationLogs/`（设置 `HCGF_VERIFY_RUN=<run_id>-<attempt>` 时输出到 `IsolatedProjects/VerificationLogs/<HCGF_VERIFY_RUN>/`）。

**通过标准：**
- 进程退出码为 `0`，且 `report.json`（及嵌套运行的报告）均为 `"status": "Passed"`。
- 每份 NUnit XML 存在且非空，满足 `result="Passed"`、`total > 0`、`passed == total`、`failed == 0`、`skipped == 0`。
- 未加过滤器的 SDK EditMode 套件必须包含对应目标的 `WeChatSdkEditModeTests` 或 `DouyinSdkEditModeTests`。
- 资产校验完整输出且 `0 error(s)`。
- ZIP 验证须核对 `archiveSha256` 与 `fullMatrix`。`snapshotTimings` 仅在负载、存储与硬件条件一致时对比。
- 严禁公开 SQLite 数据库、凭证或原始进程参数。须将 `Blocked`、`NotRun` 与部分运行结果单独标明。

**CI 工作流：**
- [源码 CI](../.github/workflows/config-generation.yml)（`push` / `pull_request`，`ubuntu-latest`）：安装 Python 3.12、.NET 10、`openpyxl==3.1.5` 与 Node 20，运行上述六条源码与协议测试命令。
- [Unity 候选验证](../.github/workflows/unity-candidate.yml)（`workflow_dispatch`，自托管 macOS 节点 `hcgf-unity-2022`）：校验 `HCGF_VERIFICATION_ROOT` 处于指定 `GITHUB_SHA` 且工作区干净、`plan-sync` 无差异，依次运行源码检查、`minigames.py test`/`validate`、双端契约、云协议、物理裁剪组合、示例工程、建项矩阵（`config-menu`、`modules`、`remote-only`、`--mac-player`、`--release-zip`、`generated`、`workflow`）以及 `minigames.py export --fresh`，并仅上传本次尝试生成的 `report.json` 与 `*.xml`。

## 验收场景（`S01`–`S70`）

以下编号定义框架必须满足的行为契约，与具体执行状态独立。请在写入前失败与持久提交后响应丢失两种时机分别注入故障，重启后比对主体归属、余额、账本、通知与服务调用次数。

### 本地快照与奖励

- **S01** 损坏主记录；从有效备份恢复且不覆盖好备份。
- **S02** 逐个中断写入与刷盘；重启后只得到完整的一代数据。
- **S03** 丢失写入结果；仅凭缓存读回不能证明履约成功。
- **S04** 保存过程中修改版本或自动保存失败；新改动保持脏状态。
- **S05** 迁移中断或加载未知/未来版本数据；保留未知记录且不重复发放初始奖励。
- **S06** 重置中断后收到旧云端响应；新代次与墓碑保持有效。
- **S07** 在领奖前或领奖后立即终止进程；领取记录与奖励要么同时落盘，要么均不生效。
- **S08** 双击、准备失败或通知抛错；拒绝过期草稿且最多发放一次。

### 订单与权益

- **S09** 拒绝确认未知商品、缺少履约处理器、交易号为空或不同商品共用同一交易号的订单。
- **S10** 购买流程与并发恢复竞态；只发生一次履约。
- **S11** 履约后关闭界面且确认失败；恢复时仅重试确认步骤。
- **S12** 再处理 100 笔订单后重放旧订单，并测试自定义去广告商品；持久权益凭据保持有效。

### 资源与生命周期

- **S13** 预热期间销毁或裁剪对象池；迟到对象不得重新入池。
- **S14** 取消一个共享等待者；其余等待者仍能正常完成。
- **S15** 取消场景加载或叠加场景卸载失败；保持资源所有权并防止重复加载。
- **S16** Presenter 创建或绑定失败；清理半成品窗口，关闭过程中忽略迟到任务。
- **S17** 状态进入、退出或清理失败；如实上报故障与超时且不丢失所有权。

### 云进度

- **S18** 上传失败、断网并重启；未发送进度保持可重试状态。
- **S19** 上传期间本地继续修改；较早的确认回执不得将较新改动标为干净。
- **S20** 本地存在修改时制造 CAS 版本冲突；保留双方候选版本，不以设备时间决胜。
- **S21** 切换归属范围或使用空同步实现；拒绝过期回调并禁止返回虚假成功。

### 契约与裁剪

- **S22** 固定游戏消费方代码无需修改即可编译。
- **S23** 固定适配器与模型子类无需修改即可编译。
- **S24** 既有场景、预制体、配置资产与枚举值的反序列化结果不发生漂移。
- **S25** 移除模块、保存后再重新安装；模块缺失期间保留其数据并保护更高版本的数据结构。
- **S26** 物理裁掉可选实现；最小工程与完整预设工程分别独立启动。
- **S27** 在无登录、商店与云依赖的情况下运行原生匿名广告模式。
- **S28** 在无广告模块时构建内购；在不依赖 UI 的情况下构建并运行 LiveOps。
- **S29** 注入缺失、重复或未选中的提供方；初始化失败后如实反映可用状态。

### 迁移与商业接入

- **S30** 将游客进度一次性绑定到空账号；仅在迁移完成后允许购买。
- **S31** 绑定到已有账号；要求显式解决冲突，禁止静默覆盖。
- **S32** 在回执写入与范围切换前后中断迁移；恢复原迁移操作。
- **S33** 登出后收到广告、商店或云端结果；不得记入下一位玩家。
- **S34** 更换迁移 ID 或目标账号；拒绝同一游客来源的重复导入。
- **S35** 轮换平台登录码、切换用户并开启云同步；严格隔离各平台身份。
- **S36** 履约或扣费响应丢失；按原回执幂等核对。
- **S37** 停售与复售商品；在尝试移除支付或回退时保留恢复能力。
- **S38** 乱序收到恢复、撤销与退款；正确处理重复与离线观测结果。
- **S39** 离线余额转为权威余额须显式准入；拒绝通过普通云存档重放付费资产。
- **S40** 在最低目标设备上按交付预算实测每一项承诺组合。

### 数据校验与注册

- **S41** 检查余额前先合并相同物品 ID 的数量；拒绝空 ID、非法数量、溢出或无效组合且不发生部分扣款。
- **S42** 拒绝非法价格、重复 ID、无效引用与非有限数值；单独验证显式免费项。
- **S43** 购买类型与履约处理器必须由商品目录决定；禁止手动确认未知订单。
- **S44** 在关窗与重启前后重放广告回调；已观测的奖励意图只持久记录一次。
- **S45** 并发竞争初始化、脏数据重载与销毁；拒绝过早或迟到的写入。
- **S46** 验证新游客默认忽略未划分归属范围的键及备份；在显式启用导入时测试键冲突；拒绝过期重置请求，并区分本地重置与云端删除。
- **S47** 对嵌套 DTO 执行往返序列化校验；不支持的字段须使用匹配的自定义序列化器。
- **S48** 在不手动标脏及抓取快照期间执行修改；重载后仍保持预期版本号。
- **S49** 破坏 Boot 设置或在存在生产代码时选用模拟服务；检查实际生效配置。
- **S50** 拒绝重复注册以及注册表冻结后的替换；测试延迟注册存档模型与配置原子加载。

### 界面、资源归属与 API 边界

- **S51** 缺少必需参数或 View 类型不匹配时打开窗口；失败且不残留窗口实例。
- **S52** 重复归还、跨池归还或归还过期凭据；保护当前持有者不受影响。
- **S53** 清空使用中的对象池并在回收时抛出异常；保持所有权完整，禁止访问已释放租约。
- **S54** 旧异步任务返回前重新打开窗口；拒绝过期令牌并将 SDK 回调切回主线程。
- **S55** 在生命周期回调中排队外部状态切换；避免自等待并保留合法请求。
- **S56** 测试携带认证头的跨域 URL 与重定向；不向跨源泄露凭证，同时放行安全请求。
- **S57** 在重试间隔内改变账号、请求头或请求体；禁止盲目重放非幂等请求。
- **S58** 通过类型别名与全限定名触发语义诊断；保留合法的适配器与测试用例。
- **S59** 修改 Schema、连续导出两次并手改输出文件；检出产物漂移与文档中过时的命令。
- **S60** 移除 SDK 输入、锁定编辑器或缺失 XML；安全阻塞，不杀进程、不清空用户数据。

### 断点恢复与回执竞争

- **S61** 购买意图或 `Dispatching` 持久化失败并在调用 SDK 前退出；重试前先核对。
- **S62** 支付回调到达前切换账号；跨设备恢复仍严格限定原主体。
- **S63** 存在未决或已发货订单时执行进度重置；保留待确认状态并防止重复发放。
- **S64** 迁移后重置进度并重新安装缺失模块；不重复执行历史导入。
- **S65** 截断首个准备好的候选数据或改动其来源；完成导入前重新校验。
- **S66** 已提交导入后损坏双槽；清理旧键失败时也不得复活旧存档。
- **S67** 中断下载安装或 Schema 迁移；保持已应用数据与同步基线一致。
- **S68** 上传确认回执落盘失败；恢复回执时保留更新后的本地数据。
- **S69** 导入前中止、丢失响应后收到迟到的导入结果；中止状态保持最终有效。
- **S70** 并发执行导入与中止；收到 `Applied` 回执后只切换到目标账号一次，且切换后源存档保持冻结。
