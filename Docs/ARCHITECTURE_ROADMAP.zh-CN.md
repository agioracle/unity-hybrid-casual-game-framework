# HCGF 1.0 架构演进实施方案

[English](ARCHITECTURE_ROADMAP.md) · [现有架构](ARCHITECTURE.zh-CN.md) · [目标架构](ARCHITECTURE_TARGET.zh-CN.md) · **实施方案** · [设计规范](ARCHITECTURE_RULES.zh-CN.md) · [验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)

**阶段 0–3、4A–4C、5A–5C 和 6 工程任务已实现。** 基准为 `aaecb25`、Unity 2022.3.62f3、包 0.2.0、生成器 2.3、冻结 API v1。供框架维护者拆分 PR、游戏团队验证升级使用。路径均相对干净宿主，`Runtime/` 和 `Tests/` 在本文指 `Packages/com.hcgf.framework/` 下的目录。生成游戏中部分源文件已裁剪。

**复验入口。** 见[测试指南](TESTING.zh-CN.md)。阶段 0–3、4A–4C、5A–5C 和 6 的结论限于可重放的桌面基准、生成工程和装配测试。真实设备、外部作者独立接入和 1.0 完整验收仍须另行取证。

## 1.0 交付清单

以下 12 个方向共用 23 个工作包。D 编号贯穿四份文档，A 编号指向[验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)。工作包按阶段展开，可按风险拆成更小的 PR。阶段 5 的测量和阶段 6 的兼容检查从第一批开始。

| 方向 | PR 顺序 | 必须交付 | 验收 |
|---|---|---|---|
| D01 极简内核 | 0C → 4A | Core 全量分类、移除现有引擎依赖、独立编译与反例 | A01 |
| D02 统一模块 | 1A → 1B → 1C | 装配一致、独立作者发布和增装演练 | A02 |
| D03 能力接口 | 2A → 2C | 操作契约、两个不同提供者与缺失路径 | A03 |
| D04 独立功能 | 4B → 4C | 独立启停、无同级内部访问、重装保留进度 | A02、A04 |
| D05 纯玩法 | 4A → 4C | 真实规则独立重放，合成、放置、跑酷与 Samples 战斗四组必测 | A01、A04 |
| D06 生命周期 | 1A → 2B | 所有权表、清理、取消、异常排空 | A06 |
| D07 事务恢复 | 3A → 3B → 3C | 适配器替换和跨故障点对账 | A05、A06 |
| D08 混合变现 | 3D → 3E | 机会决策与履约分离、IAA 升级 | A05 |
| D09 数据策略 | 5A → 5C | 一局一份有效规则、来源追踪及回退 | A05、A09 |
| D10 性能与诊断 | 0A → 5B | 成本基准、脱敏关联记录、定位演练 | A10 |
| D11 开发者 API | 4B → 6C → 6A | 三层消费者、失败示例、从源码包自助完成任务。真人实验另报 | A07 |
| D12 兼容演进 | 0B → 6B | 版本对、冲突预览、恢复与回退证据 | A08 |

## 1. 先约定什么算更好

「100 倍」代表希望大幅降低重复工作。分别报告每项指标，不把速度、可靠性和包体合并成总分。下面的阈值是建议验收线，实施前固定测试样本与预算。

| 代表任务 | 固定输入与成功结果 | 目标与反例 |
|---|---|---|
| 新游戏与新功能 | 各版本使用独立源码 ZIP、相同建项参数和已缓存依赖。创建 JSON 游戏，操作首屏，增加可领取、拒绝重复点击、重启仍有效的奖励按钮 | 工程验收要求完整跑通并能自助排障。真人实验另测首次交互与首个功能的总耗时中位数，建议分别 ≤ 5、30 分钟 |
| 从 IAA 升级 | 同一离线存档，增装账号、IAP、永久权益，再选云存档。登录、迁移、模拟购买免广告、重启恢复 | 修改既有玩法文件 0 个。缺少生产适配器时正式销售必须被阻止 |
| 替换供应商 | 用两个行为不同的测试广告适配器运行相同结算测试，包含取消和延迟回调 | 仅改适配器、装配与配置。玩法、窗口和领域规则修改 0 个 |
| 扩展模块与玩法 | 新增一个无网络的可选计分模块，再接入合成和放置两个消费者 | 框架核心和生成器通用逻辑修改 0 个，无跨功能内部引用。允许新增目录项、模块实现和测试 |
| 正确性与成本 | 在同一环境重放相同输入、故障、存档和生命周期 | 未授权授予、重复履约、错号写入、历史数据丢失、破坏冻结契约均为 0。性能按第 5 节比较 |

**计数方法。** 从同一个业务起点分别生成基准和候选工作副本。预先登记既有玩法、业务、适配器、装配、框架及生成文件清单。按任务统计新增、修改、删除、重命名和手工步骤，生成差异单列，禁止把搬迁记为零改动。比较任务完成后的业务提交与各自起点，不把框架升级本身混入任务差异。基准已经为零时只记「保持」，不能计算倍数。

### 可复现的现状

运行时包有 18 个程序集定义，套件有 6 个，分别声明 35、16 条以 `HCGF.` 开头的引用。下表来自 `game_plan.project_plan` 的实际输出。

| Shared 工程 | 解析模块 | 直接程序集 | 递归依赖含自身 | 套件目录 |
|---|---:|---:|---:|---:|
| none | 10 | 12 | 16 | 0 |
| JSON 默认 | 13 | 13 | 16 | 0 |
| none + ads | 11 | 13 | 18 | 1 |
| JSON + ads + iap + cloud + entitlements | 18 | 17 | 20 | 1 |

`none` 仍可经 `HCGF.Bootstrap.Preset` 和 `HCGF.UI` 引用 `HCGF.Config`。`UIWidgets.cs` 中的本地化绑定是一个原因。这里统计静态引用，实际注册、裁剪后的代码和下载大小要分别测量。先在宿主根目录运行以下只读命令。

```sh
python3 -B - <<'PY'
import json
from pathlib import Path
from Tools.creation.game_plan import project_plan
runtime = Path('Packages/com.hcgf.framework/Runtime')
for root in (runtime, Path('Assets/Template/Modules')):
    specs = [json.loads(p.read_text()) for p in root.rglob('*.asmdef')]
    print(root, len(specs), sum(r.startswith('HCGF.') for s in specs for r in s.get('references', [])))
for config, ids in [('none', []), ('json', []), ('none', ['ads']),
                    ('json', ['ads', 'iap', 'cloud', 'entitlements'])]:
    p = project_plan('com.test.arch', ids, platform='Shared', config=config)
    print(config, ids, *(len(p[k]) for k in ('resolvedModules', 'directAssemblies', 'assemblies', 'kits')))
PY
```

## 2. 目标边界与交付顺序

保留模块化单体、单个 Boot 场景、VContainer、UniTask 和被动 MVP。业务入口按以下方向调用。实现由组合根注入，只有提交成功后的观察者可以依赖事件。

`View → Presenter → 游戏用例 → 领域规则 / 能力接口 ← 框架服务与平台适配器`

| 归属 | 维护内容 | 边界 |
|---|---|---|
| Game | 规则、奖励数值、广告位置、关卡、UI、权威资产准入 | 用例决定一次业务动作涉及哪些模型，玩法不访问 SDK |
| Template | 可选经济、活动、变现等通用机制 | 可组合。缺失可选能力时明确降级 |
| Framework | 会话、提交、恢复、资源、平台契约及实现 | 不依赖 Game 或套件。业务状态只由相应领域服务修改 |
| Bootstrap 与 Tools | 选择、安装、验证和发布检查 | 运行时注册保留静态 C#，编辑器检查不得实例化 SDK |

先完成阶段 0 和 1。阶段 2 与阶段 4 可分别推进，阶段 3 依赖阶段 2 的所有权约束。5B 使用阶段 0 的测量，5C 依赖 3B 的恢复语义、4B 的用例入口和 5A 的策略校验。阶段 6 汇总实际交付范围。每个 PR 只改变一种行为，先提交能暴露差异的测试，再改实现。阶段编号不代表必须一次上线。

| 交付批次 | 优先级与依赖 | 继续投入的依据 |
|---|---|---|
| 第一批 | 0A、0B、0C → 1A → 1B → 1C | 单独复现并修复低内存接线。1B 先暴露账号依赖错配，再修正声明。1C 独立验证模块扩展 |
| 第二批 | 2 → 3，另行开展 4 | 验证供应商替换、IAA 升级和 A04 四组核心消费者。每次只迁移一个调用方 |
| 第三批 | 5A → 5C，5B 贯穿测量。4B → 6C → 6A | 配置一致性、可诊断性和开发者任务必须验证。只有新服务、性能优化和向导需要依据实测成本另行立项 |
| 每次发布 | 6B 与第 4 节 | 兼容性检查从第一批开始。跨版本写入能力须另行证明 |

### 阶段 0 · 固定基准与对照组

**交付 0A，验证工具维护者。** 用相同的 Unity、依赖锁、设备和 SDK 为基准与候选各建独立副本。保存上表四种工程计划、生成脚本、Boot 注册、测试 XML 和 SHA。现有 `test_every_capability_combination` 已枚举 14 个可选项与三种配置源，共 49,152 种输入，含预期拒绝。保留这项静态检查，实际编译复用 `verify_combinations.py` 的 12 组物理组合。

**交付 0B，游戏维护者。** 从现有 `Tools/tests/compositions/` 的 Merge、Idle、Runner、IAA、Hybrid 和独立 Samples 选定第 1 节任务。冻结输入与预期，包括余额、任务计数、交易 ID、玩家归属、重启后的可见状态。准备脱敏的旧版存档和定制过的游戏副本。保留一份只读原件。

**0C，运行时维护者。** 清点 `Runtime/Core` 全部公开类型，包括嵌套类型。逐项记录职责、依赖、调用方、序列化引用、处理理由和测试。按依赖分成「已纯净」「需剥离引擎依赖」「明确保留在运行时」三类，核对总数，不移动公开类型。

独立 .NET 测试工程关闭默认文件通配，首轮只链接原始 `OperationResult.cs`、`UtilityReasoner.cs`、`RewindTimeline.cs`。测试结果判定、决策与回放边界。分别引入 `UnityEngine.Time` 和 `VContainer.IContainerBuilder`，断言编译在相应引用失败。禁用 Unity DLL、容器与引擎替身。基准阶段加入 `Runtime/Core/Time/OfflineRegenClock.cs` 时，`Mathf.Clamp` 导致编译失败。4A 将其转为必须编译通过的正例。

**验收与止步。** 同一基准运行两次，排除时间戳、随机盐和临时路径后，计划与行为结果一致。不同环境的结果分组。缺少历史版本或设备时标为未验证。先复用 `common/reports.py`，不建指标平台。若对照组失败，保留失败样本，单独修复或记录已知差异。

**当前实现。** `verify_architecture.py` 用 Unity 随附的 Roslyn 和 .NET 基础库按文件白名单编译并运行 `KernelProbe.cs`。`verify_contracts.py` 复用语义分析，在桌面 Samples 中核对 75 个公开类型，4A 将时钟与嵌套结果从待剥离转入纯逻辑，现有 39 个纯逻辑、0 个待剥离、36 个保留在运行时。白名单中的五份源文件已独立编译。调用方和潜在序列化字段限于本次编译输入。

### 阶段 1 · 修复装配差异，再统一校验

**1A，低内存接线。** 在 `aaecb25`，`Tools/creation/templates/Game/Bootstrap/GameLifetimeScope.cs` 重写 `InstallFrameworkModules` 时遗漏了[预设组合根](../Packages/com.hcgf.framework/Runtime/Bootstrap/Preset/FrameworkLifetimeScope.cs)的回调。生成工程探针复现了卸载后平台 GC 调用为零。两个路径现各调用一次 `RegisterMemoryResponders(builder)`。

1. 扩展 `Tests/Editor/ModuleCompositionTests.cs` 和生成游戏的隔离 PlayMode 探针。给预设与生成路径提供相同的计数替身。先证明移除一处接线时测试会失败。注册检查无法证明构建回调已经执行，必须构建容器并触发 `TrimMemoryAsync(1)`。
2. 在预设内抽出一个受保护的非虚注册方法，由两个路径各调用一次。保留 `TryResolve` 和原执行顺序。避免直接调用整个基类安装方法，否则可能重复注册或启用未选模块。保留 `EnableAds`、`LocalAssets`、配置选择和安全区启动步骤。`MinimalFrameworkLifetimeScope.Configure` 依次执行 `InstallFrameworkModules`、`ConfigureGame`、`ValidateModules`。模板在 `ConfigureGame` 的 `InstallSelection` 中才注册音频与网络，因此必须保留 `RegisterBuildCallback` 的延迟解析。最小组合根继续由调用方自行装配，不增加资源、音频或平台依赖。
3. 用默认、无配置和完整的生成工程验证实际装配。`audio` 为内置项，缺音频的路径仅在手工组合夹具中验证。旧项目先检查自定义注册，仅提供局部补丁，不重跑建项。

**1A 的测试边界。** `generator.py` 的 `write_game` 将 `directAssemblies` 加入生成后的 `Game.Tests.PlayMode.asmdef`，其中已有 `HCGF.Assets`、`HCGF.Audio` 和 `HCGF.Platform`。由 `verify_creation.py` 在一次性副本中把探针放入该测试程序集，无需新增程序集或修改业务依赖。先断言生成结果中存在这些引用。

**区分装配和资源行为。** 模板 `LocalAssets` 只加载启动界面和表，`UnloadUnusedAsync` 立即完成。先用生成工程与预设的计数替身检查接线。另用能返回 `AudioClip` 和池对象、能暂停卸载的测试资源后端运行真实服务。顺序清理两次时每个响应者执行两次，卸载期间重入只执行一轮。断言活动租用继续有效，闲置对象释放，音效缓存租约只释放一次且再次播放会重载。模拟异常时验证其他响应者继续执行。卸载未完成时销毁服务，完成后不得调用旧平台 GC。重复初始化只订阅一次，销毁后的事件和直接调用都不能再次卸载。

**1B，单独 PR。** `Tools/creation/game_plan.py` 负责选项闭包，asmdef 负责编译引用，`generator.py` 的 `install` 与 `module_scripts` 负责生成，`ModuleCatalog` 验证运行时声明。为四种基准工程输出「选项 → 预期能力 → 实际提供者」差异。保留一对多映射，例如 `ads` 同时使用平台和套件能力，`cloud` 通过账号安装器接入。允许显式平台覆盖。区分注册、就绪、允许销售。

**1B 的账号反例。** 1B 曾临时要求具体 `SaveService`。3C 改为在构建容器时验证选定存档的 `IAccountSaveService` 能力和单例一致性。`ValidateModules` 仅读取声明。预建绑定仅可省去登录对 `ISaveSnapshotStore` 与 `SaveSettings` 的依赖。迁移仍需两者。

**1C，工具维护者。** 在一次性宿主副本按[目标架构](ARCHITECTURE_TARGET.zh-CN.md)登记 `score`，核对目录选择、种子散列、预览和安装。`Assets/Editor/Creation/CreateGameWindow.cs` 与 `Assets/Editor/ManageModulesWindow.cs` 各自用 `JsonUtility` 读取 `id`、`title`、`group`、`description`。核对两处提示，分别对照 CLI 的选择、隐含依赖、预览和拒绝原因。未来的平台或冲突字段要同时验证两个窗口和命令行，先复用同一份目录和预览结果。

比较 `none` 新建与旧游戏离线增装的注册、GUID 和业务差异。覆盖预览后输入变化、重复能力、缺文件、未知生成器版本和写入中断。平台限定按目标架构第 2 节验证。若确需扩展通用机制，单独提交并冻结，再对计分模块及另一作者未参与设计的套件复测，两个模块都不能修改通用代码。回退时丢弃副本。

**现有演练。** `--case authors` 把现有经济套件以陌生 ID `wallet` 和 `score` 一同发布到临时分发包，验证两个编辑器窗口与 CLI 的预览、未知模块拒绝、安装结果和实际行为。另用 CLI 分别单独建项和增装两个套件，核对三个游戏程序集的引用。两个实现均来自本仓库。尚无外部开发者独立接入的结论。

**验收与止步。** Create Game 与增装后的等价选择提供相同能力。删一项注册、重复提供、依赖成环、覆盖顺序错误时，对照测试须指出所属模块。`none` 不应自动装本地配表。用计分模块证明扩展路径，先解决实际出现的硬编码分支。能用测试保持一致就不引入第二份模块清单、DSL 或运行时扫描。若 1B 误报，撤回新增检查，保留 1A。

### 阶段 2 · 明确能力与生命周期的归属

**2A，运行时维护者。** 保留 `CapabilityReadiness`、`IAdsReadiness`、`IPurchaseReadiness` 的现有语义。先用一张表测试「未安装、平台不支持、初始化中、忙、停售、待恢复」。安装信息来自工程与模块目录，可用性取自服务。缺少探针时显示未知，不伪造就绪。停售允许恢复，不能通过一次通用的 `IsReady` 判定覆盖两个操作。

**2B，生命周期维护者。** 用 `BootContractTests`、`SessionAndShutdownTests` 固定平台先于依赖它的步骤、存档先于读取、必要步骤完成后才进入游戏等偏序。验证 `BootPipeline` 升序、关停降序，先停止全部生产者再排空，排空失败时下游仍可重试。为违规顺序加入反例，优先保留数字排序。仅当两个独立模块无法稳定表达约束时再评估显式依赖图。

| 所有者 | 开始与结束 | 故障测试 |
|---|---|---|
| 根与平台 | 容器创建至等待 `ShutdownAsync` 完成 | 启动中取消、重复关停、排空首次失败 |
| 玩家会话 | 捕获身份、作用域和 epoch，切换前停止旧写入 | A 的回调在 B 登录后返回，禁止写入 B |
| 单局 | 进入关卡至退出，释放租约、归还对象、取消计时器 | 取消加载后重入，过期句柄不影响新对象 |
| 窗口 | `Bindings` 到销毁，`OpenBindings` 和 `OpenToken` 到关闭 | 反复开关 100 次，订阅回到基线，旧回调不改新界面 |
| 已派发的交易 | 服务持有至终态或交给持久恢复 | 关窗只终止等待，已观测奖励继续结算，不重复调用 SDK |

**2C · 能力替换。** 平台维护者分别验证两类契约。`IAdProvider` 用延迟、取消、重复与迟到回调测试。缺少可选就绪探针时，保留已选提供者并显示未知，不得切换到默认或模拟实现。`ISaveSnapshotStore` 是同步接口，使用内存替身验证读写失败和恢复，不在主线程模拟阻塞。只改适配器、安装器与配置。

**验收与止步。** 每行至少一个正例、一个故障例和一次恢复。只在发现重复释放或泄漏后提取局部工具。沿用现有 Presenter、会话和租约，不为五种所有者各建一个容器。新检查不影响旧调用方，未证明有效的抽象单独撤销。

**当前实现。** `AdsInstaller` 保留预先选定的提供者，启动与展示共用同一实例。激励和插屏展示位在宿主返回终态后释放。商店对无探针的旧服务显示状态未知，变现服务在派发前复查停售开关。`BootPipeline` 忽略已结束尝试的进度并在 Ready 通知后重查取消，`ShutdownCoordinator` 在唤醒等待者之前释放失败的尝试。生成工程通过 `HCGF_BOOT` 记录实际注册顺序值。操作状态表见[测试指南](TESTING.zh-CN.md)。

### 阶段 3 · 逐条收窄存档与商业化边界

按以下顺序独立提交。保留 `ISaveService`、全部已有构造函数与序列化身份。新增能力先通过内部适配或可选接口提供，用显式工厂防止 VContainer 选错构造函数。旧实现和新实现跑相同的行为测试。

| PR | 代码落点与实施 | 必须证明 |
|---|---|---|
| 3A 容量 | `PurchaseService` 通过可选的 `ISaveCapacity.RemainingBytes` 预判默认预算，保留 `IPurchaseStorageBudget` 商品预算 | 覆盖默认与自定义预算、未知容量和真正写满。购买意图与预留空间提交成功后才能调用商店。容量预判不能代替提交 |
| 3B 激励 | `MonetizationModule.cs` 用可选的 `IDeferredLocalCommit` 捕获结算。旧实现经 `CommitCustom` 复用相同计划 | 一次播放，原身份与 epoch，稳定操作 ID。存储拒绝只重试结算，结果不确定时先恢复。重复回调、关窗和切号均不能重复发放 |
| 3C 账号 | 沿 1B 的两个安装器检查 `AccountSessionCoordinator`、`AccountMigrationCoordinator`、`ActiveAccountBinding` 与 `AccountBindingBootStep`。在 Save 内适配目标预检、迁移暂存、提交、重新绑定和恢复。先迁登录与启动恢复，再迁游客导入 | 目标校验失败保留源数据，切换或迁移回执丢失时按原身份对账，CAS 冲突保留双方。独立检查 `SaveBatch.cs` 的友元访问，最后一个调用方迁完再缩小权限 |
| 3D 策略 | 沿用 `MonetizationSettings.interstitialGate`。对比平台 `TryShowInterstitialAsync`、直接展示与套件入口，列出免广告、远程开关、冷却、就绪和拒绝原因。先在 Game 中实现一个可测试的关后策略 | 覆盖教程、免广告、刚看过激励、时间回拨、缺失远程配置。每个允许请求至多派发一次，拒绝时零派发。保留已有直接调用语义 |

**3C 的替换条件。** 保留 `ISaveService` 与旧构造函数。先以内部适配器和显式工厂隔离实现，按替换测试需要提供独立的账号切换能力。同步替换 1B 的临时具体类型要求。默认实现与提供完整能力的自定义实现均须通过，后者不注册 `SaveService`。仅实现基础接口时仍在装配期明确拒绝账号路径。验证两套安装器共用一个绑定启动步骤，顺序为会话初始化、绑定恢复、加载存档。保留 `IPurchaseHistoryGuard` 与未决交易保护。`SaveBatch` 构造函数为内部可见，替换夹具可通过组合委托已有批次实现。用非友元消费者验证，不开放批次内部状态。

**3A 至 3C 当前实现。** `OnlineTests.cs` 在无友元权限的裁剪工程里通过 `IAccountSaveService` 运行默认和自定义存档，验证丢回执、重启与 A → B → A。保留 `SaveBatch.cs` 原有友元范围。云同步仍调用内部 `OwnedSaveWriter`，购买还需要追加受保护记录。账号切换与游客导入不再访问批次内部状态。回环验证见[测试指南](TESTING.zh-CN.md)。

**3D 当前实现。** Samples 的 `GameFeatureInstaller` 把 `ResultRewardService.AllowsInterstitial` 接到已有闸门。结算窗口在广告等待期间合并重复点击。移除该绑定即可恢复原套件规则，无需修改存档、渠道或生成模板。三个入口的行为和拒绝原因见[关后插屏](TESTING.zh-CN.md#关后插屏)。

**3E · 一次完整商业决策。** 游戏维护者在关卡结束用例中收集只读输入，返回动作、原因与策略版本。按游戏承诺排除免广告权益覆盖的强制广告，并应用各动作的停用条件，再过滤资格、检查频控与就绪，最后由游戏规则选择跳过、插屏、可选激励入口或礼包入口。展示前再次检查身份与停用。把资格计算与 SDK 调用拆开测试。主动激励与购买经玩家确认后沿原链路执行，拒绝时不可改派其他收费动作。以另一种玩法复测后决定是否提取套件。撤回策略时保留原交易服务和历史回执。

**3E 当前实现。** `IResultDecisions.ForResult` 为每次开窗捕获当前主体、epoch 和结算，`ResultDecision` 只处理规则。窗口只在玩家操作后调用已有服务。放置采矿复用同一纯规则文件，使用矿石产出和领取历史，未引入关卡 UI。两种玩法的入口、承诺和发放规则仍不同，保留在游戏层。回退时同时撤销 3E 的 Presenter 接线、服务注册和 `captureAdGuard` 绑定，保留 3D 闸门和交易恢复。见[结算商业决策](TESTING.zh-CN.md#结算商业决策)。

**异常边界。** `_observed` 是进程内记录。已提交账本可跨重启去重。SDK 返回成功到首次可靠写入之间若进程被杀，不能仅凭内存恢复。故障注入要分别覆盖回调前、回调后未落盘、提交后丢响应、重启后重放。需要跨崩溃保证的渠道必须提供可核验回执或可查询的服务端记录。无凭证时保留未决状态或报告不可确认，禁止凭猜测发奖。

**验收与止步。** 对照 `PurchaseReliabilityTests`、`AdsReliabilityTests`、`AccountSessionTests`、`AccountMigrationTests`、`CloudSaveTests`、`SnapshotJournalTests` 和 Samples 的 `ResultRewardTests`。复用本地参考后端做提交后断连。旧路径仍可用，生产禁止模拟销售，商业镜像保持 `SyncEligible = false`。不改存档格式，不引入统一交易总线。每次只切换一个适配器，失败时恢复原绑定并保留待恢复操作。

### 阶段 4 · 让玩法和业务用例可独立验证

**4A，玩法与运行时维护者。** 先用原实现固定 `OfflineRegenClock.Evaluate` 的满额、未初始化、时间回拨、恰好一周期和跨多周期结果。将整数限幅改用基础类库，逐项对比数量、时间锚、倒计时和变更标志。用 0C 工程重新编译同一份源码，保留旧入口。

再从 Samples 的 `Forager.cs` 抽出进食对食物数量、饥饿值与冷却的更新。由实际游戏调用同一实现，`Transform` 采样、移动和表现留在 Unity。固定输入、时钟、步长及适用的随机种子，在 .NET 中对比连续运行与中途保存恢复。断言无食物时不扣减，冷却期间不重复进食。仅对声明确定性的部分比较精确结果。

**4A 当前实现。** `ForagerNeeds.cs` 保存本地状态。游戏和独立测试均调用 `Tick` 与 `TryEat`。测试以 0.25 秒为步长，在第 3 步结束的冷却期保存，逐字段对比至第 12 步。确定性范围不含 AI 调度、移动和物理。

**4B，游戏维护者。** 以 `Samples/Assets/Game/Features/Progression/Scripts/ResultRewardService.cs` 的 `ClaimAdAsync` 为范例，保留现有用例入口。Presenter 只发起请求、处理状态和刷新。领取标志、金币与任务同批提交。接入第二种玩法时只替换规则与数据。首先用负例检测跨功能访问，再按需在 `ContractCheck.cs` 做语义检查，排除组合根、生成代码、测试与公开契约。

**4B 当前实现。** `ResultRewardService` 与 `ResultDecisions` 共用领取 ID。窗口被新结果取代后不再响应旧回调。放置采矿与跑酷只替换操作 ID、条件和草稿修改，沿用同一激励履约服务。契约检查新增 `HCGF008`，四组验证见[测试指南](TESTING.zh-CN.md#功能边界与奖励用例)。回退时保留原操作 ID、存档和履约服务。

**4C，游戏维护者。** 将计分消费者放进独立功能，计分套件只管局内分数。用游戏侧可选进度模型测试存档。移除 UI、停用功能、在隔离副本中裁掉再装回同版本，检查其他功能继续运行、原键可读。按 A04 共用启动与重载工具。仅将证实复用的规则放入套件。回退时删除新增引用，保留存档记录和程序集名。

**4C 当前实现。** 在干净宿主运行 `python3 Tools/verification/verify_creation.py --case score`。隔离工程中的合成和放置各自依赖 `RunScore`。游戏的 `Score` 功能持有窗口和可选的 `score.best` 进度。演练沿用启动测试，跨进程传递同一份测试存储，核对离线重装后的文件、GUID、装配和历史记录。见[六种状态的预期结果](TESTING.zh-CN.md#计分功能的停用与重装)。测试套件只在临时目录发布，正式模块管理仍只支持增装。

**验收与止步。** 合成、放置、跑酷与 Samples 战斗分别验证成功、拒绝、重放和退出重入。涉及窗口的路径加测关窗。Unity 物理与表现另跑 PlayMode。只保留一个完整 Samples。其他品类按 A04 的触发条件增加轻量夹具。只有实测编译成本或边界违规值得隔离时才拆 asmdef，独立测试可行时无需新增 `HCGF.Kernel`。

### 阶段 5 · 用实测决定配置、诊断与性能改动

**5A，运营配置。** `Runtime/Config/RemoteConfig.cs` 的默认实现只保存内存覆盖值。先在 Game 中给一项广告策略做类型、范围与版本校验。默认值来自当前项目选定的 JSON 或 Excel，`none` 用代码默认值。按默认、平台、有效远程覆盖的顺序解析，开局捕获不可变快照。无效或过期的输入使用最近有效值或默认值。安全停服和禁止新销售立即生效，已派发的订单继续恢复。覆盖离线启动、局中更新、下局切换和回滚。第二个业务确实需要后才抽出共用解析器，暂不建设实验平台。

**5A 当前实现。** Samples 的 `ResultAdPolicy` 在 `BeginAttempt` 解析结算激励倍率，提交成功时关联到本局结果。展示、资格检查和奖励使用同一份内存值。清空 `result_ad_multiplier` 即可在下一局回到本地规则。紧急开关和订单恢复继续走原有路径。见[配置复验](TESTING.zh-CN.md#开局广告策略)。

**5B，诊断与性能。** 复用 `BootPipeline`、`GMDebugOverlay`、`SaveServiceSnapshotTests` 和 `Tools/verification/common/reports.py`。先在开发构建添加可关闭的分段计时，覆盖首屏、批次准备、快照复制、编码、写入、恢复与结果通知。用每次运行独立的关联 ID 串起请求，禁止记录原始账号、凭证、交易收据或存档正文。做一次盲测，注入丢响应并记录定位到模块、阶段和恢复状态的耗时。关闭采集后再测常规路径开销。

**5B 实施范围。** 见[测试指南](TESTING.zh-CN.md)。仅对默认 JsonUtility、无保存投影、无序列化回调且只含整数、枚举、布尔值或字符串的扁平可序列化 DTO 省去一次 JSON 往返。自定义序列化、继承的保存钩子、浮点字段和嵌套数据沿用原路径。写入前计算容量与预留空间，收到确认后安装快照无需再查询存储适配器。无持久格式变更。复测若无稳定收益，只撤回这项优化。

本地历史文件 `IsolatedProjects/VerificationLogs/sample-1797929156195011000/EditMode.xml` 中，每组 100 次，文件后端 64 / 256 KiB 的 P95 分别为 7.760 / 25.054 ms，256 KiB 内存后端为 24.124 ms，分配量不可用。该记录只用于选取调查点。新对照须重跑。先比较公共路径，再考虑减少重复快照读取。保持对外副本隔离、A/B 两代、未知记录、校验与原子性。禁止用异步延后确认来缩短测得的提交时间。

**5C，配置与存档维护者，Samples 已实现。** 进度存档从 v5 升至 v6。开局仍只在内存捕获，结算后只读已提交的条款。先在原实现复现重启丢价和旧档重播，再按下面的边界迁移。见[复验步骤](TESTING.zh-CN.md#5c-结算与恢复)。

1. 开局按玩家、epoch 与 `outcomeId` 捕获倍率、版本和来源，记录回退原因。结算时由 `ProgressionFeature.cs` 的 `CompleteLevel` 在 `PrepareLevelResult` 所用的同一 `SaveBatch` 中写入结果、基础奖励、版本、倍率和最终额外金币 `checked(baseCoins * (multiplier - 1L))`。同时检查展示总额的溢出。无有效快照的外部结果不得猜测倍率。金额非法或溢出时保留合法基础结算，禁用该额外奖励并记录原因。
2. 提交成功后，界面与领域服务按原 ID 读同一承诺。重放同一结果不改价，冲突载荷仍拒绝。广告成功才按 3B 发额外金币。派发时捕获金额与归属，即使当前结果已替换也不从新结果取值。紧急停用只阻止新派发。已派发操作沿原 ID 恢复。当前模型只保留最近一次结果。若承诺跨崩溃恢复，在新结果覆盖之前，必须能按原操作 ID 从持久记录或权威服务查回已派发条款及履约凭证。仅有内存记录的渠道按阶段 3 的异常边界报告。
3. 用当前 v5 和更早的 `ProgressionSaveDto` 做迁移测试，再提升 schema。显式区分缺字段与合法零值，已领取状态优先去重。未领取时先取可信的已存额外金额，其次用历史基础额和倍率校验计算，最后尝试可追溯的原策略版本。禁止因缺值默认 3 倍或套用最新配置。v5 本身仅有基础额和领取标志等结果信息，不能据此还原倍率或证明未派发。
4. 条款未知且能证明从未派发时，重新展示条款，玩家确认且绑定持久化成功后才可派发。已派发、已观测或无法判定时按原回执或权威记录对账。证据不足保持未决，禁止重播、改价或猜测发奖。回退时停用新覆盖，保留可读新档和处理既有承诺的代码。

**验收与止步。** 用第 5 节方法检查下一帧、内存、提交延迟和诊断开销。一次只优化一个已测瓶颈。若无稳定收益，撤销优化，保留基准。只有裁剪对真实交付预算有帮助时才试拆本地化绑定，同时检查预设的配置引用、Prefab GUID、公开类型及无配置组合。

### 阶段 6 · 验证开发体验与升级路径

**工程任务已实现。** 见[测试指南](TESTING.zh-CN.md)的源码 ZIP 演练。维护者用隔离测试重放手工接线，未增加游戏生成命令。历史对照使用 `aaecb25` 的 2.3 工程和游客档。只读报告遇到缺失基准会明确拒绝迁移。真人实验、跨生成器写入和降级读取仍需另验。

**6C · 分层入口。** API 维护者先给 `IResultRewardService` 补齐五种结果的调用示例。再在不含 Samples 的生成工程用本地领取用例调用 L2，接入测试用 L3 存储替身。把新示例作为独立消费者编译，不插入现有教程前三个 C# 代码块。对比失败信息能否指导恢复。若工具增加步骤或静默改写，撤销工具并保留手工路径和测试。

**6A，工具维护者。** 从全新源码 ZIP 和[功能手册](FEATURE_COOKBOOK.zh-CN.md)的计分界面开始，按 6C 补上可持久领取的奖励按钮。随包步骤要写清模型注册、稳定领取 ID、同批发放、提交结果处理及重启复核。故意漏掉一项注册，按报错和文档自助修复。先改报错和示例。只有两个任务重复相同手工接线且有实测收益，才增加可预览的生成操作。文件归游戏维护，重跑遇已有文件报冲突。模板不拷贝 Samples 业务。复测取消、重试、定制后增装与无配置工程。

**6B，发布维护者。** `Tools/upgrade_game.py` 要求当前生成器版本，面向离线广告游戏升级副本。普通模块扩展仍走 Manage Modules。跨生成器升级先做只读兼容报告，记录旧模板、用户修改和新模板的三方差异。只在明确支持的版本对上生成新副本，保留原件。含冲突的业务文件、设置、GUID 或缺失基准必须暂停自动合并。没有历史夹具就维持明确拒绝。

**验收与止步。** 分开验证同版本的功能增装和跨版本迁移。前者从同一游客起点分三支，比较直接创建目标组合、`manage_modules.py` 增装和 `upgrade_game.py --cloud` 升级副本的模块、实际注册和启动结果。直接新建只对照结构，不移植玩家数据。后两支单独核对源工程的业务、表源、`gameId`、盐、GUID、旧档和未完订单。敏感值只报告是否相等。

**6B 的基准故障。** 在 `aaecb25` 上，使用含本文档的临时宿主，以 `--config none --module ads` 原地初始化，再用 `upgrade_game.py` 的 `--cloud --output` 创建新副本。源工程保留文档，副本保留 README，却缺少 `Docs/`、`AGENTS.md` 和 `.agents/skills/`，导致相对链接断开。仅比较模块和安装脚本会漏报。

**同版本回归约束。** 先给 `Tools/tests/test_profile_workflow.py` 的临时工程显式加入三类文件。`SHARED` 不含这些路径。只扩展 `upgrade_game.py` 中的 `roots`、升级预检与复制逻辑，按源项目实际存在的内容原样保留两种语言的 README、`Docs/`、`AGENTS.md` 和 `.agents/skills/`。逐级检查路径，拒绝符号链接和越界复制。保持平台同步范围不变，不复制整个 `.agents/`。

预览时按计划复制清单、交付前按实际副本，分别对照源项目检查各 README、Docs、AGENTS 和项目技能的仓库内相对链接。原有断链报告给维护者，在 `publish` 前阻止含新增断链的副本交付，报告来源与缺失目标。覆盖默认文档、定制文档、已删除框架文档且自有 README 无相关链接、原有断链及新增断链。团队主动删去的文档不补回，原工程保持不变。

**跨版本边界。** 当前脚本用同一生成器重建前后模板，不能替代旧版本基准。`TargetPlatforms/` 和 `.hcgf/` 不在复制清单。预览须另列未复制内容，先恢复未完成的操作。保留旧副本和本地 SDK，仅在独立目标中验证重新同步和 SDK 输入恢复。未证明旧客户端能读取新档时禁止降级。先对账再决定前向修复，不能恢复旧档来撤销履约。

## 3. 控制设计规模

| 拟增加的复杂度 | 先尝试 | 允许继续的条件 |
|---|---|---|
| 新公共接口或基础程序集 | 内部函数、已有服务或显式适配 | 有第二个独立实现、真实替换需求或明确的裁剪收益。提供旧消费者编译证明 |
| 新运行时调度器 | 偏序测试和现有 Order | 有可复现的排序冲突，且迁移后旧装配仍能运行 |
| 通用奖励 API 或策略引擎 | 一个游戏用例和简单条件 | 两个品类复用相同规则，不需要把具体商品、价格或关卡放进框架 |
| 新编辑器向导或自动修复 | 可操作的诊断与预览 | 对照任务的耗时或错误数稳定下降，无静默改写 |
| 删除兼容路径 | 测量新旧路径并发布迁移说明 | 已覆盖全部承诺版本，完成弃用流程和独立迁移评审 |

按[设计规范](ARCHITECTURE_RULES.zh-CN.md)第 4 节标记变更类别，列出具体失败、最小改动、舍弃的复杂方案、验证及撤销方式。对同一任务记录前后公开符号数、程序集依赖边数、新手必懂概念、必填选项、手改业务文件、手工接线步骤和每新增模块需修改的通用文件。列出新增项与原因，结合耗时及错误数判断趋势，无需综合评分或统一上限。保留第 1 节明确的零改动约束。若收益只有目录整齐或接口增加，停止扩展。动态加载模块、全面 ECS、全局服务定位器和全量事件溯源不进入本轮。

## 4. 验证顺序与命令

下面是实施后的验证入口，新增探针和故障例需随对应 PR 实现。只在干净宿主执行。Unity 只运行隔离脚本或已关闭的专用 SDK 工程，禁止对宿主或仓库中的 Samples 直接执行批处理。先按 [测试指南](TESTING.zh-CN.md) 和 [平台发布指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md) 准备依赖和相互隔离的 SDK。

```sh
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Sources/ConfigSource/export_configs.py --sample --check --bindings
python3 Tools/verification/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js

python3 Tools/verification/verify_combinations.py --list
python3 Tools/verification/verify_creation.py --case host --case standard --case no-config --case full
python3 Tools/verification/verify_creation.py --case ads-only --case hybrid --case authors --case score
python3 Tools/verification/verify_creation.py --case modules --case remote-only --case workflow
python3 Tools/verification/verify_creation.py --case xlsx --case config-menu
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_combinations.py
python3 Tools/verification/verify_architecture.py --combinations "${COMBINATIONS:?Set the full matrix evidence path}" --sample "${SAMPLE:?Set the desktop sample evidence path}"
python3 Tools/verification/verify_cloud_protocol.py
python3 Tools/verification/verify_creation.py --release-zip "${SOURCE_ZIP:?Set the trusted source ZIP path}"
python3 Tools/verification/verify_four_platforms.py --release-zip "${SOURCE_ZIP:?Set the trusted source ZIP path}"
```

**契约复查。** 默认桌面 `verify_sample.py` 已运行契约检查，临时工程随后清理。若需单独重跑，改用 `python3 Tools/verification/verify_sample.py --keep-project`。仅在成功后，将输出 `Retained workspace:` 后的目录加上 `/Samples` 设为 `COMPILED_PROJECT`。确认它是本轮候选的隔离副本，且 `Library/Bee/artifacts/*/HCGF.Tests.rsp` 存在，教程编译另需 `Game.Tests.rsp` 或已编译的 `Game.Features`。输入缺失时先修复编译，不能把组合测试副本当作完整工程。

```sh
python3 Tools/verification/verify_contracts.py --project "${COMPILED_PROJECT:?Set the retained Samples project path}"
```

冻结基线按实际编译程序集过滤。将预期集合与 `request.json` 的编译项核对，保留原基线和固定消费者。两个小游戏 SDK 分开核验。`SOURCE_ZIP` 使用可信源码包并记录 SHA-256，发布前测候选包，发布后重新下载复验。

| 执行时机 | 最少证据 |
|---|---|
| 每次修改 | 现有源码 CI、对应故障反例和修复后正例。模板或装配改动用 `verify_creation.py --case` 分别选 `host`、`standard`、`no-config`、`full`、`modules`。配置改动追加 `xlsx`、`config-menu` 及导出绑定检查 |
| 涉及框架、套件或装配 | 契约、消费者、受影响的物理组合、建项和 Samples。阶段 2 检查关停和场景取消。`verify_combinations.py --case` 在阶段 3 选 `iaa`、`iap`、`online`、`hybrid`，另跑回环协议。阶段 4 选 `merge`、`hybrid`（放置）、`iaa`（跑酷）、`simulation`，另跑 Samples 与独立纯逻辑。`--list` 仅列出组合 |
| 阶段结束 | 全部 12 组物理组合和相关建项矩阵。对照基准逐项报告通过、失败、跳过、未运行、警告与证据路径。禁止把部分通过当成整体验收 |
| 发布候选 | 运行 `.github/workflows/unity-candidate.yml` 的手动流程，另验四端同步与真实 ZIP。检查关闭状态下的目标设置。分别验证 Android、iOS 构建，微信、抖音全新导出、IDE 首屏、真机跨进程恢复与低内存。商店沙盒与渠道验收分开记录 |

源码 CI 无法证明 Unity 运行结果。四端同步不能证明四端可发布。检查 IL2CPP 高裁剪后的构造函数、首屏可交互和重启后存档。未完成的设备、SDK 或真实渠道验证只限制对应结论。

## 5. 如何判定改进成立

1. **行为。** 同一输入至少保留一个会失败的对照，例如删掉低内存回调、重复派发、伪造过期身份。若负例仍通过，先修测试。比较可见结果、持久数据、副作用次数和恢复后的状态。任何安全或兼容性回退均阻止合并。
2. **性能。** 每个平台固定最低目标机型、系统、构建模式、帧率、温度范围、网络及缓存条件。冷启动与热启动分列。基准与候选交替测至少 5 轮，每轮按相同大小和后端各测 100 次提交、至少 1,000 帧稳定玩法和 100 次窗口切换。冷启动独立重复至少 10 次，报告中位数与范围。记录首个可操作画面、主线程帧耗时、GC 分配、峰值及释放后内存、首包字节、提交 P50/P95/P99。分配量缺失记未知。
3. **决策。** 每个设备、构建模式和负载单独配对。先用相同版本配对测量，以每对差值绝对值除以前一轮值，取中位数估计噪声。超过 5% 时先改善环境。延迟、分配和字节等越低越好的指标用 `(baseline - candidate) / baseline`，逐对计算再取中位数。性能专项预先指定一个主指标，目标改善至少 10%，同向轮次至少占 80%。非目标指标退化超过 5% 或超预算时暂停并复测。基准为零时用绝对差，框架稳定热路径目标为 0 B/帧。分配数据缺失时不得认定达标。
4. **开发体验。** A07 必须通过三层编译、完整任务和自助恢复。建议另请至少 6 名仅有基础 Unity 经验的开发者分组交换版本和等难任务顺序。按[验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)拆分操作与等待，记录求助、失败和手改。无真人实测时新手可用性未验证。
5. **收尾。** 在 `IsolatedProjects/VerificationLogs/` 下为每轮保留独立报告。附上基准与候选 SHA、包散列、环境、输入、原始结果、差异、已知限制和回退记录。禁止跨提交拼接成功证据。只有同一任务、相同口径、基准非零且结果可复现时，才报告实际倍数。

### 每个 PR 的验收记录

| 验收项 | 基准 | 候选 | 差异与证据 |
|---|---|---|---|
| 任务、版本与环境 | 待填 | 待填 | 源码、构建和设备标识 |
| 正例、故障与恢复 | 待填 | 待填 | 通过 / 失败 / 跳过 / 未运行 |
| 变更类别与复杂度 | 待填 | 待填 | 第 3 节各项增减及原因、文件清单与计时 |
| 帧耗时、内存、存档与包体 | 待填 | 待填 | 原始样本和波动 |
| 兼容性与回退演练 | 待填 | 待填 | 旧消费者、旧存档和未决交易 |
| 结论 | — | 待评审 | 分列架构工程、新手可用性、平台交付、商业渠道。注明缺失证据及合并、缩小范围或撤回决定 |
