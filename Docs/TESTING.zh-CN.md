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
| 候选版本或发版前签收 | 完整的 Unity 候选验证工作流 (`.github/workflows/unity-candidate.yml`)（包含 `verify_creation.py --release-zip`）。 |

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
python3 Tools/verification/verify_creation.py --case config-menu --case modules --case remote-only --case tables-only --case localization-only
python3 Tools/verification/verify_creation.py --mac-player
```

- **默认用例**（省略 `--case` 时）：`host`（纯相机场景、建项向导与宿主资产）、`standard`（JSON 配表重载与清单绑定）、`full`（全模块组合；在 macOS 上同时验证开发适配器能否阻止正式构建）、`no-config`（无本地配表）、`xlsx`（Excel + 任务 + 广告 + 清单绑定）、`daily`（签到 + Toast + 仅表格模式）、`offline`（广告 + 飞行奖励、无本地配置）与 `store`（内购 + 仅多语言；注入商店探针验证拒绝 `remove_ads`、购买两笔 `test_credit` 及重启恢复）。
- **显式用例**（需通过 `--case` 指定）：`tables-only` 和 `localization-only`（各启用一个本地服务）、`remote-only`（仅安装 Remote Config、无本地表与多语言）、`modules`（通过 Manage Modules 增装任务、多语言等服务并重载 Boot）、`config-menu`（测试 `json`、`excel`、`none` 三种配置菜单）、`workflow`（原地初始化 + 多平台同步；若缺少 Android Build Support，则将 Android 记录为仅文件同步）、`generated`（全新小游戏工程与 SDK 激活；支持 `--target {wechat,douyin}` 与 `--export`）以及 `ios`（导出并编译未签名的 arm64 Release Xcode 工程）。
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

### 阶段 6 的源码 ZIP 演练

使用可信源码包，在干净宿主运行。前两项是候选检查。最后一项需要能读取历史提交的完整仓库。

```sh
python3 Tools/verification/verify_creation.py --release-zip /path/to/candidate.zip --case onboarding --case upgrade
python3 -m unittest Tools.tests.test_profile_workflow -k upgrade -v
git archive --format=zip --prefix=HCGF/ -o /tmp/hcgf-guest.zip aaecb25
python3 Tools/verification/verify_creation.py --release-zip /path/to/candidate.zip --case upgrade --guest-zip /tmp/hcgf-guest.zip
```

- **6C、6A** 先运行 Samples 的 `Cookbook_AllFiveOutcomes` 和契约检查。`onboarding` 在 JSON 和无配置游戏中移出 Samples，按[功能手册](FEATURE_COOKBOOK.zh-CN.md)接线。`reward-*-omitted.xml` 必须恰好有一个失败，堆栈来自 `GameEntry`，解析 `ScorePresenter` 时缺少 `ScoreReward`。修正注册后检查资产和 DI，`recovery` 运行手册中的完整 L3 测试，`open` 验证自动恢复后界面立即刷新。`first` 检查取消、拒写重试、连点和重开。增装 ads 后，`cold` 用新进程重读合成存档，`starter` 复跑原有启动测试。自动化耗时不能证明新手目标。
- **6B** `upgrade` 解压候选包的独立宿主，实际调用其中的 `upgrade_game.py`。比较直接创建、原地增装与 `--cloud` 副本的三份 `*-composition.json`。后两条路径还要保留身份、盐、业务、表源、GUID 和配置绑定，迁移同一游客档。模拟去广告履约后确认丢失，要求仅派发一次，第二次 Boot 完成前补确认一次，再手动恢复不得重复履约。副本须通过离线增装和文档 EditMode 测试。仅历史夹具会在拒绝后模拟维护者修复指向 Samples 和工作流的失效链接。`report.json` 逐项记录手改文件，`upgrade-plan.json` 记录差异和排除项。Python 回归另验合成抖音设置的恢复与缺少历史基准的拒绝路径。
- 查 `IsolatedProjects/VerificationLogs/creation-*/report.json`、对应日志和 XML。两个专项用例的 `fullMatrix` 为 false，仍需单独运行默认七组 ZIP 回归。Samples 报告的 `requestedCompilations` 应为受检程序集加固定消费者和双语手册。

### 物理裁剪组合回归

[verify_combinations.py](../Tools/verification/verify_combinations.py) 编译并测试 12 个物理裁剪的 Unity 工程（`utility-ai`、`rewind`、`simulation`、`core`、`iaa`、`local-config`、`custom-assets`、`merge`、`iap`、`liveops`、`online`、`hybrid`）：

```sh
python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_combinations.py --case local-config --case iaa --case hybrid
python3 Tools/verification/verify_combinations.py
```

参数：`--list`、`--case <name>`（可重复）、`--keep-project`。

### 阶段 0–3、4A–4C、5A–5C 和 6 架构回归

从干净宿主运行。先执行完整的 `verify_combinations.py` 和桌面 `verify_sample.py`，将本轮打印的两个证据目录分别赋给 `COMBINATIONS` 和 `SAMPLE`。只跑源码基准时可以省略两个目录参数，此时 Unity 证据标为 `NotRun`。

```sh
python3 Tools/verification/verify_architecture.py --combinations "$COMBINATIONS" --sample "$SAMPLE"
python3 Tools/verification/verify_creation.py --case standard --case no-config --case ads-only --case hybrid
python3 Tools/verification/verify_creation.py --case host --case modules --case full --case authors --case score
```

- `architecture-*/report.json` 记录输入散列、重复生成的四套 Shared 计划与启动脚本、纯 .NET 正反例和具名行为对照。对基准与候选分别运行，保留每轮 XML。输入指纹须匹配当前源码和桌面环境，XML 散列须匹配原报告。缺少指纹或混用旧报告时，在相应版本的副本重跑。比较计划和用例结果，单列预期脚本差异。桌面 Samples 另存 `core-inventory.json`。序列化候选字段仍需人工复核。
- 玩法对照覆盖合成棋盘 1024 格的撤销、重做和单次提交，跑酷到 137 后用 `run-1:revive:100` 仅复活一次，放置奖励 `ore:10000` 使余额从 10 到 20。IAA 验证 `reward-1` 且无购买服务，混合组合验证 `sku.noads` 与云服务。Samples 用内存中的 v3 存档拒绝重复领取，另验 50 到 150 金币、任务进度 1 和重启后的领取记录。
- `*-providers.json` 按类型全名比较契约和实现，含测试存储覆盖。四个基准的选项和依赖单独核对。就绪状态与生产销售资格另验。`--case authors` 在临时副本发布 `score` 和 `wallet`，比较两个窗口与 CLI 的元数据、选择和错误，再核对 `author-equivalence.json` 中的注册、程序集引用及 GUID 并运行两条启动路径。两者均为测试模块。

- 契约报告的 `baselineCount` 是当前编译程序集覆盖的冻结条目数，`apiCount` 是本次扫描的签名数。用相同检查器、目标与程序集比较 `apiSha256`。判断兼容性还需检查 `removed`、`newRequired` 和固定消费者编译结果。架构检查会核对 `core-inventory.json` 散列与分类数量。

#### 能力与生命周期检查

| 观察条件 | 预期结果 |
|---|---|
| 未安装广告 | 模块目录无声明，容器无服务，派发零次 |
| 广告位不支持、初始化中、忙 | 分别为 `Unavailable`、`Initializing`、`Busy`，不得重复展示 |
| 缺少可选探针 | 显示未知，保留已选服务。提供者的必需就绪检查仍然生效 |
| 订单待恢复、停售 | 新购分别返回 `RecoveryRequired`、`Disabled`。身份和渠道就绪时仍可恢复 |

- `AdsReliabilityTests` 用任务式和回调式适配器验证取消、重复与迟到回调、拒绝及重试。每组展示三次，主线程记录三次终态，音频通知六次。夹具不能证明真机 SDK 行为。 插屏另测派发前取消、派发后取消和关闭后的冷却。广告服务应初始化实际展示使用的同一实例。
- 对照生成工程 XML 的 `HCGF_BOOT` 与提供者报告的 `bootOrder`。核对平台先于依赖方，会话先于存档，混合变现工程读档后再登录并恢复订单，最后进入游戏。验证先停止再排空，首个等待者可在失败后立即重试。窗口重复开关 100 次，每轮打开时收到一次通知，关闭后零次。存档读取异常时写入零次，不确定写入恢复后重启仍为同一提交。
- 对比 `OfflineRegenClock_Boundaries` 的八组输入在原实现和当前实现上的全部四个输出字段。独立编译参数见 `compiler.json`，两处违规引用均应触发 `CS0246`。架构报告的 `replay` 保存冷却期间的 JSON 检查点和 12 个 0.25 秒固定步长的状态。每步比较两条路径的全部状态字段。Unity 使用相同食物量和步长验证真实角色。

### 存档与商业化替换验证

- 运行上面的完整组合和 Samples。用 `online`、`hybrid` 的 `AccountSaveSubstitutionSurvivesLostReceiptSwitchAndRestart` 核对自定义存档不注册具体类。仅实现基础接口、瞬态或分离实例应在构建容器时失败。
- 验证未知容量、预算不足、意图写入失败。后两种情况不派发。激励用相同操作 ID 覆盖拒写、结果不确定、窗口关闭和重启，核对一次播放与一次结算。未落盘的回调不能作为重启后的凭证。
- 运行 `python3 Tools/verification/verify_cloud_protocol.py --desktop`。该命令在临时 Samples 副本中通过 UnityWebRequest 连接本机 SQLite 参考服务。导入提交后断开 HTTP 连接，核对原游客冻结及原迁移 ID 的查询结果。还要在服务端履约后丢弃购买响应，恢复验单时从 A 切到 B。检查 B 无订单、无发放。停售后切回 A，核对重放后的原订单、本地余额与服务端版本。桌面结果仅覆盖本机协议。

### 关后插屏

用 `verify_sample.py` 运行以下检查。按提供者的展示调用次数判断派发。拒绝为 0，允许为 1。`Dismissed` 既可能是策略跳过，也可能是已展示后关闭。

| 入口 | 免广告、远程开关、游戏规则 | 冷却 | 就绪与拒绝 |
|---|---|---|---|
| 平台 `IAdsService.TryShowInterstitialAsync` | 不读取 | `Time.realtimeSinceStartupAsDouble` 与 `interstitialCooldownSeconds`，未到期返回 `Cooldown` | 先检查初始化、停机和忙状态。通过冷却后调用直接展示 |
| 平台 `IAdsService.ShowInterstitialAsync` | 不读取 | 跳过冷却检查。正常关闭仍更新平台时间 | 未初始化、停机或提供者未就绪返回 `NotReady`，展示中返回 `Failed` |
| 套件 `IMonetizationService.TryShowInterstitialAsync` | 依次检查停机、免广告、远程开关、`interstitialGate`，拒绝返回 `Dismissed` | `ITimeService` 的 UTC 秒与 `interstitialMinIntervalSeconds`，未到期返回 `Cooldown` | 只调用平台直接展示，沿用其就绪检查，不叠加平台冷却 |

- 平台收到 `Rewarded` 或插屏正常关闭时更新计时。套件从插屏正常关闭或默认开启的激励提交回调起计时。时钟回拨时套件把起点移到当前时间。两种间隔默认均为 45 秒。首次请求即使设置 86400 秒间隔也能展示。默认情况下，已观看激励但写入失败也触发套件冷却。
- 从游戏策略或就绪探测中重入，展示次数仍为 1。游戏策略期间停机、获得免广告或远程禁用时展示 0 次。音频中断回调期间取消或停机时展示 0 次并恢复音频。取消已派发的等待后，停机仍须等宿主回调结束。
- `MonetizationReliabilityTests` 检查缺少远程服务或键时沿用本地规则，远程开启不能绕过免广告或游戏限制。激励后将时钟从 1000 回拨到 900，944 秒仍拒绝，945 秒允许。派发前取消不展示，派发后取消只结束等待。
- `PostLevel_*` 与 `AdsReliabilityTests` 对照三个入口。第 1 关输赢、无结算、当前结算已领激励、会话或存档不可用时，示例跳过 `post_level`。第 2 关起连点只派发一次，等待宿主关闭再返回。提供者未就绪或抛异常时仍返回 Home，不补发其他广告。

### 计分功能的停用与重装

在干净宿主运行 `python3 Tools/verification/verify_creation.py --case score`。脚本在无配表游戏中离线增装计分套件。从已运行并停用计分的工程复制项目输入及测试存储，不复制 Library。把计分套件、三个游戏功能目录及元数据移出 Unity，按安装前的原始字节恢复模块清单、安装器和三个程序集定义。离线安装源保留在 Assets 外。每个状态运行两次 Boot，沿用 `StarterPlayTests.BootInteractAndReload` 的启动、首屏和异步关闭检查。测试存储连同访客身份与快照槽位一起传递。每次启动钱包增加一张票，最终应为 12 张。

| 状态 | 验收条件 |
|---|---|
| `enabled` | 合成两个 1 得 2 分，不同级拒绝。关窗重开仍显示 2。清零后放置 600 秒得 10 分 |
| `headless` | 移除计分界面、资源地址和窗口注册，最高分从 10 到 11 |
| `run-only` | 不注册进度模型，两个玩法继续计分。局内得到 20 分也不会改写历史最高分 11 |
| `disabled` | 保留源码，停用消费者和进度注册，钱包可写，原记录不变 |
| `trimmed` | 运行不含计分套件、消费者源码和计分 DLL 的副本，旧记录仍可随钱包写入保留 |
| `restored` | 用 `manage_modules.py` 预览并离线增装同版套件，恢复游戏文件与元数据。读回 11，更新到 14，下一次低分不覆盖最高分 |

每次关闭后用新 `SnapshotJournal` 读取测试存储。核对双槽、归属、重置代次及全部记录。测试键 `score.best` 使用独立模型标识、版本 2、重置策略和本地保存，防止误用默认元数据。另用 EditMode 测试覆盖模型缺席时写入确认丢失、恢复、进度重置、错误模块抢占同一键及重装。

检查 `score-lifecycle.json` 的存储摘要链、记录与文件差异。裁剪前后的两份基准分别取自安装前和启用后的工程。除临时测试驱动脚本及其元数据外，核对全部 Assets 和游戏清单。进度启用时拒写必须保留旧值，重试才可更新。另将 `Game.Features` 对计分套件的引用移除，要求两个消费者都出现 `CS0234`。重装后运行契约和资源检查。回退时撤下接线并保留原键、程序集名及元数据。这个演练只适用于隔离副本，不能据此移除尚有待处理订单的恢复服务。

### 功能边界与奖励用例

运行完整的架构回归，查看报告中的 `consumers`。四组结果分别列出命中的测试名，复用同一批 XML，不重复计数。

- 合成拒绝跨行的横向配对，验证不同级拒绝后仍能撤销上一次有效操作，并通过单次提交重载 1,024 格棋盘。
- 放置采矿跨三次启动。原有 7 矿石，600 秒产出 10，只额外奖励这 10。采矿夹具同批保存已结算时段和产出。回拨、追平和重登时余额保持 27，下一分钟到 28。普通体力恢复仍按原规则在回拨时重置时间锚。
- 跑酷在 137 处失败，未完成广告时保留现场。重试成功恢复到 100，重复请求和重启后复活次数仍为 1。新一局的相同检查点不能沿用上局回执。
- 战斗验证活动租用经内存清理仍有效，跨结算复用后旧句柄失效。缺少任务服务时在展示前失败。对 50 金币的胜局注入拒写和不确定写入，恢复前保持原值，恢复后同一代提交含 150 金币、领取标志、一次任务进度和一条历史。从写入确认前复制的快照重启，重放不写盘。读取策略时换局或重置必须零展示，无关恢复通知不能解锁正在领取的按钮。旧窗口关闭或被替换不取消已获得的奖励。

`ContractCheck.cs` 的自测编译可通过的正反例，核对诊断码、路径和行号。`HCGF008` 按 `Assets/Game/Features/<Name>/` 和已绑定的符号定位同一或不同受检 `Game.*` 程序集中的跨功能直接引用，包括别名、全限定名和扩展方法。公共接口、功能目录外的组合根与契约、测试及生成代码不参与同级检查。另检查 Game.Core 实际引用的程序集。

### 结算商业决策

用 `verify_sample.py` 运行 `Decision_*`，再用 `verify_combinations.py` 运行包含放置采矿的完整矩阵。最后将两个报告目录交给 `verify_architecture.py`。

| 机会 | 规则与结果 |
|---|---|
| 打开胜利结算页 | 仅提供主动激励入口。已领取或 `result.reward_enabled=false` 时跳过。免插屏不限制激励 |
| 打开非教程失败结算页 | 仅向已认证、未拥有权益、有 `remove_ads` 商品且新购明确就绪的玩家提供商店入口。`result.offer_enabled=false` 关闭此入口，商店的停售与恢复仍由购买服务控制 |
| 点击继续 | 未点击其他入口才评估 `post_level`。沿用上表的免广告、远程开关和冷却。不支持就绪查询时跳过 |
| 过期结果、切号或重置 | 对照结果 ID、输赢、基础金额、会话代次和存档 epoch。即使重用同一 ID 也要拒绝旧请求 |

三个开关默认开启。纯规则 `ResultDecision.Choose` 和 `WhenReady` 输出唯一的 `Action`、`Reason`、`PolicyVersion`（`result-v1`）。版本描述入口选择，跨重启的奖励金额承诺属于 5C。查询不授奖、不下单。对最终就绪回调和音频回调注入停用，提供者展示次数须为零。关闭界面后仍须保留已观测的奖励。旧门面在交接前复查，无法保证其内部回调行为。

回归时分别注入零奖励、乘法溢出、最终探测时钱包已满（也要测试同步下调倍率，按已确认金额检查余额上限）和重置后同一局的领取记录，确认展示次数为零。在上一笔结算通知中替换结果，在资格捕获中停机，确认新激励未派发。让渠道就绪和预算回调尝试下单，确认查询产生零笔订单、显式购买只产生一笔。目录回调内重置、重置后确认旧报价、再次购买已拥有的去广告权益都不得产生新订单。播放期间填满钱包、停用新激励并下调倍率，验证返回带原操作 ID 的 `PendingRecovery`。腾出空间后按原确认金额只入账一次，累计只展示一次。

`IdleTests` 按产出和原领取 ID 判断离线翻倍资格。零产出跳过，10 矿石可主动翻倍，重放仍为 20，激励历史增加一次。测试工程只复制实际纯规则源码，输入指纹包含该文件。

### 开局广告策略

在干净宿主执行下列命令。Excel 需要 .NET 10 和 openpyxl。

```sh
python3 -m unittest Tools.tests.test_config_generation -v
python3 Tools/verification/verify_creation.py --case standard --case xlsx --case tables-only --case localization-only --case no-config --case remote-only
python3 Tools/verification/verify_sample.py
```

建项用例只在临时工程加断言。有表时重复导出并检查绑定，Boot 两次读取所选服务，未选服务必须缺席。无表时不导出，独立 remote 不自动拉取。Excel 测试会修改示例工作簿的倍率并验证导出与回转。

`Policy_IssuedRunFreezesUntilNextAttempt` 离线以 3 倍开局，局中切到 5 倍。基础奖励均为 10，两局各含基础奖励共入账 30 和 50。第二局紧急停用时展示数不增加。验证清空、过期和回滚，另测切号、重置、提交失败重试及停售后订单恢复。

上一局补领时，首个编号对局的临时 ID 和策略必须仍可结算。注入提交结果未决，确认仅在恢复成功后发布原倍率。在最终广告就绪回调内停用，另测开关读取异常，两者都不能开始新展示。建项验证按完整测试名核对 Boot 和重载，并核对中英文绑定路径与实际译文。

### 5C 结算与恢复

运行上面的 `verify_sample.py` 和架构回归。检查 EditMode 的 `Promise_*`、`Policy_ReloadedPromiseIgnoresLiveQuoteAndNeverRepeatsClaim` 及 PlayMode 的 `Promise_PopupShowsTotalAndRequiresChangedOfferConfirmation`、`Policy_ReopenedClaimNeverUsesTodaysQuote`。

- 以 90 金币开局，倍率从 3 改为 5。结算基础奖励 10 后复制快照。重启并重放两次，报价总额仍为 30，冲突重放不能写档。成功组余额 120、任务加 1，拒绝组余额 100、任务不变。下一局基础奖励 10，额外奖励 40。4 倍领取后切到 9 倍再开窗，仍显示 40。
- 用 v3 至 v5 的真实字段构造旧记录。另用带显式证据的导入夹具验证零值、历史金额、倍率及来源版本。未知派发状态保持未决。只有确认未派发才能重报，变价须再点击。确认写入被拒或未决时展示次数为零。
- 将写入故障分别注入派发前和提供者返回成功后。后者只恢复原操作。中断、覆盖、重置和停用均不能让已派发记录触发第二次展示。用丢回调和提供者抛异常验证未决分支。模拟器没有可跨进程查询的广告回执。

- 旧档即使缺少外部 ID 列表，也要在结果被替换前保留最近 ID，防止重复基础结算。相同账号重新登录但存档尚未重新绑定时，不得读取上个会话的报价或派发。
- 分开测试明确拒绝和渠道故障。前者可以按原价重试。提供者返回 `Failed` 或抛出异常时，应检查关窗重开及重启后的展示次数仍为 1。仅有预约不能发奖。
- 已观测成功时，分别注入其他写入未决、奖励写入失败、换局及紧急停用。沿原 ID 调用 `IObservedRewardRecovery.RetryObservedReward`，验证只重试原结算。无观察记录、错误 ID 或归属变化均不得触发广告。

### 5B 诊断与桌面性能

Editor 与开发构建默认关闭计时。支持命令行的桌面环境可加 `-hcgfTimings` 从启动开始采集，也可在主线程设置 `HCGF.Core.Log.TimingsEnabled`。安装 Debug 后可用 System 下的 Toggle Timings 和 Print Timings。关闭即清空，再打开会生成新运行号。先前批次仍能恢复，其完成记录和缺失计数不会进入新一轮。正式包始终关闭。按需调用 `Log.TimingReport()` 获取最近 128 条，按运行号与请求序号关联。每行依次给出请求序号、阶段、结果和 ticks，除以头部的 hz 得秒。dropped 表示被覆盖的条数，missing 表示未能记录的条数。仅凭缺失记录无法判断写入结果。

Boot 包含 Entry，Entry 结束表示入口返回。Player 另测首页开始按钮可操作的时刻。存档按 Edit、Copy、Prepare、Copy、Encode、Write、可选 Recover、Notify 追踪。两次复制分别保护已提交快照和待写候选。Notify 计时覆盖提交后的业务回调。回调失败不撤销已确认写入，重试前应检查提交结果。各段可能嵌套，不可直接相加。用上方带两个目录的架构命令检查 `lostAckDiagnosis`。测试随机丢弃五次写入中的一次确认，解析器只读匿名记录，定位同一请求的 Write Indeterminate、Recover Committed 和一次通知，停止计时后核对注入位置。lookupUs 仅表示自动查找微秒数。

在空闲的 macOS 上指定可信的另一份修改前框架源码，保持 Unity、硬件、电源、温控、缓存与网络条件一致。

```sh
python3 Tools/verification/verify_performance.py --baseline /path/to/pre-change-framework
```

两边的 Samples 内容和设置必须一致。脚本只在临时副本中构建两个无图形 Development Player。同版本、基准与候选、候选关与开各默认测五组，交替顺序。可用 `--pairs 10` 增加复测轮次。每次启动使用空内存存档和独立临时文件，测 100 次缓存首页关闭重开、1,000 帧玩法和 64/256 KiB 内存及文件各 100 次提交。核对实际启动及写入记录与计时开关一致。每组存储测试结束后用新服务重新打开，核对最后一次提交 ID 和正文，重读不计入提交耗时。模拟步长为 1/120 秒，耗时用实时时钟。分配为整帧值，包含引擎、游戏和探针，不能直接归因于框架。首屏为新进程启动，不清系统缓存。包体为本地应用文件总字节。真实冷缓存、热恢复、GPU、目标设备与发布包另测。

在 `IsolatedProjects/VerificationLogs/performance-*/` 查看协议、逐次 JSON 和报告。主指标为 256 KiB 文件 Edit 到同步提交返回的 P95。按实施方案第 5 节判读，正数表示改善。主指标对照噪声超过 5%、主指标改善未达到 10% 或同向轮次不足 80%、其他指标中位退化超过 5%、分配不可用时返回 Review（退出码 2），逐项复测。零基准按绝对差。Measured 只描述当前桌面负载。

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
- [verify_contracts.py](../Tools/verification/verify_contracts.py)：使用 Roslyn 绑定 Unity 编译生成的 `.rsp`（不启动 Unity），检查 `HCGF001`–`HCGF008` 规则、编译固定消费方夹具与指南代码块，并与 `Tools/verification/contracts/api-baseline.json` 对比公开 API/SPI。常规验证中禁止传入 `--write-candidate`。
- [verify_cloud_protocol.py](../Tools/verification/verify_cloud_protocol.py)：以 `--allow-test-login --allow-test-faults` 在本地 SQLite 上启动 `Tools/reference_backend/server.py`，并在两个 SDK 隔离工程中执行真实 `UnityWebRequest` 协议验收。

## 契约诊断码（`HCGF001`–`HCGF008`）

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
| `HCGF008` | 游戏功能及 Game.Core | 使用同级功能的具体实现，或 Game.Core 依赖上层实现。 | 使用 `Game.Core` 的契约或已提交事件。检查报错的源文件和行号。 |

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
- 源码 CI (`.github/workflows/config-generation.yml`)（`push` / `pull_request`，`ubuntu-latest`）：安装 Python 3.12、.NET 10、`openpyxl==3.1.5` 与 Node 20，运行上述六条源码与协议测试命令。
- Unity 候选验证 (`.github/workflows/unity-candidate.yml`)（`workflow_dispatch`，自托管 macOS 节点 `hcgf-unity-2022`）：校验 `HCGF_VERIFICATION_ROOT` 处于指定 `GITHUB_SHA` 且工作区干净、`plan-sync` 无差异，依次运行源码检查、`minigames.py test`/`validate`、双端契约、云协议、物理裁剪组合、示例工程、架构对照、建项矩阵（`ads-only`、`hybrid`、`authors`、`config-menu`、`modules`、`remote-only`、`tables-only`、`localization-only`、`--mac-player`、`--release-zip`、`generated`、`workflow`）以及 `minigames.py export --fresh`，并上传本次尝试的报告、测试 XML、Core 清单、提供者映射、套件对比和生成的启动脚本。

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
