# HCGF 1.0 目标架构

[English](ARCHITECTURE_TARGET.md) · [现有架构](ARCHITECTURE.zh-CN.md) · **目标架构** · [实施方案](ARCHITECTURE_ROADMAP.zh-CN.md) · [设计规范](ARCHITECTURE_RULES.zh-CN.md) · [验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)

**设计提案 · 基准 `aaecb25`。** 1.0 是架构目标。当前包仍为 0.2.0，生成器为 2.3，冻结 API 基线为 v1。本文中的「必须」描述验收条件。新增模块、检查和消费者在提供验证记录前一律视为待实现。已初始化的游戏可能裁掉下文提到的宿主文件。

一个只做离线合成的团队应能只写棋盘规则、存取和界面。团队决定增加广告、免广告商品和云存档后，原棋盘、历史进度和已发布的 API 都要继续工作。用这条演进路径检验每一层是否承担了恰当的责任。

## 1. 从开发任务看依赖方向

以下是逻辑边界。箭头表示源码依赖。运行时通过接口回调，外部实现由组合根提供。图中每个框可以对应现有程序集中的一组类型。现有 `Game.Features` 与 `HCGF.Core` 同时包含多种职责，程序集图无法发现同一程序集内的越界调用。验收时同时核对符号实际声明位置、调用方和依赖方向。

```mermaid
flowchart TB
  Root["Game.Bootstrap"] --> Feature["Feature / Presenter"]
  Root --> Adapter["Unity / SDK / Backend adapters"]
  Root --> Runtime["Framework runtime"]
  Feature --> UseCase["Game use case"]
  UseCase --> Rules["Gameplay rules"]
  UseCase --> Kits["Optional kits"]
  UseCase --> Ports["Capability contracts"]
  Kits --> Ports
  Adapter --> Ports
  Runtime --> Ports
  Rules --> Pure["Pure types and algorithms"]
  Ports --> Pure
```

| 当前代码 | 1.0 边界与变化 |
|---|---|
| `Runtime/Core` 引用 UniTask、VContainer，允许引擎引用 | D01 内核。按职责与依赖清点全部公开类型。`OperationResult.cs` 和 `OfflineRegenClock.cs` 均可用 .NET 基础库独立编译。调度、状态机、事件分发和池留在运行时。`IPurchaseService` 归商业契约，保留原程序集与命名空间 |
| `game_modules.json`、`game_plan.py`、`ModuleCatalog` | D02 模块。建项决定安装内容，asmdef 表达编译依赖，安装器提供实现，目录记录声明。对照四者与实际解析结果，详见下节 |
| `CapabilityReadiness`、`IAdsReadiness`、`IPurchaseReadiness` | D03 能力。查询回答某次操作当前能否执行。只有执行结果能确认业务完成 |
| `Game.Features` 与 `Game.Core` | D04 功能。一个功能拥有自己的规则、用例、界面与测试。跨功能仅暴露契约或提交后的事件 |
| `UtilityReasoner<T>`、`RewindTimeline<TFrame>`、Samples 的 `Forager` 和 `ForagerNeeds` | D05 玩法。纯规则接收输入与时间，返回状态与结果。引擎适配负责采样和播放，商业账本不进入回放帧 |
| `BootPipeline`、`ShutdownCoordinator`、`Presenter` | D06 生命周期。根、会话、单局、窗口与交易分别有所有者。资源使用者负责归还，事务由领域服务完成 |
| `SaveService`、`SaveBatch`、`SnapshotJournal` | D07 事务。游戏用例决定原子边界，存档负责本地提交与恢复，远端协调器负责对账 |
| `Platform/DefaultPlatformServices.cs`、`MonetizationModule.cs`、`PurchaseService.cs` | D08 商业化。分离机会、资格、策略、派发、履约与恢复。Game 定义商品、位置、价格及奖励 |
| `RemoteConfig.cs`、`GameConfigBootStep` | D09 配置。区分表源、运行时覆盖、局内快照和即时停用。只安装所选服务 |
| `GMDebugOverlay`、`common/reports.py` | D10 诊断。开发期关联一次操作各阶段，关闭采集不改变业务结果 |
| `GameContracts.cs`、`ResultRewardService.cs`、`SelectionInstaller.cs.in` | D11 开发者 API。新手调用用例，游戏扩展能力，集成者实现适配器。入口见第 4 节 |
| `api-baseline.json`、`FixedConsumer.cs`、`upgrade_game.py` | D12 兼容性。以真实旧消费者、旧存档和定制工程检验升级，分别管理 API、行为、序列化、存档、模块及工具 |

## 2. 从模块作者到运行中的游戏

**选择权归属。** 模块作者提交代码、元数据和验证夹具。框架维护者审核并纳入分发包。游戏团队从已分发的模块中选择。当前 `Manage Modules` 依赖 `Tools/creation/offline/` 和受管文件散列，只支持增装。把任意目录放入现有游戏不会自动安装。

| 阶段 | 权威输入 | 输出与失败处理 |
|---|---|---|
| 发布模块 | `Tools/creation/game_modules.json` 的稳定 ID、分组、程序集、安装器、依赖，以及模块目录、asmdef、GUID 和测试 | 先支持显式登记的源码套件。重复 ID、同名程序集或 GUID 冲突时拒绝打包 |
| 选择与预览 | 工程请求、配置源、平台、依赖图 | 展示直接选择、隐含依赖、目标文件和冲突。硬依赖缺失或成环时不写入。可选依赖缺失时不得偷偷安装 |
| 生成与增装 | `project_plan`、`module_scripts`、审核过的来源 | 生成静态调用和引用。预览后输入变化则拒绝旧令牌。定制文件冲突时保留现场，恢复后再预览 |
| 运行 | `RegisterModule`、容器最终注册、启动步骤 | 构建前核对硬依赖，构建后用夹具解析实际提供者并启动。账号切换需要额外的存档能力，单有 `ISaveService` 不足以证明支持。就绪状态另查 |
| 停用与升级 | 模块状态、版本、存档策略、未决操作 | 先停新请求，继续恢复和读旧数据。物理移除先在隔离副本验证，保留未知记录。1.0 无须提供通用卸载按钮 |

**最小扩展示例。** 验证专用 `score` 套件，提供可重置的局内计分，与教程中的游戏自有 Score 界面分开。下列是候选目录项，仅供维护者在独立开发副本验证。隔离夹具已配套同名 asmdef、可无参构造的安装器、注册声明、测试和元数据。

```json
{
  "id": "score",
  "title": "Run score",
  "group": "Game features",
  "description": "Track the current run score without persistence or network access.",
  "assemblies": ["HCGF.Template.Score"],
  "installer": "HCGF.Template.Score.ScoreInstaller"
}
```

`core` 属于 `Required`，解析器自动加入。`description` 供 Create Game 和 Manage Modules 显示提示。首版以受审源码包、生成器版本与支持平台测试表共同限定模块版本。需要独立发版时才给同一目录增加版本范围与目标平台字段，并同时升级 CLI、编辑器和旧配置读取器。字段尚未受支持时，不允许靠忽略未知字段声明兼容。自定义模块不能要求在 `generator.py` 中按 ID 新增分支。

**现有工具的限制。** `resolve_modules` 校验依赖和冲突，不验证新模块的平台支持或独立版本范围。先用受审的支持表和构建测试限制分发。若同一发行包必须容纳部分平台不可用的套件，须先让建项、增装与新增目标平台三个入口对不支持的组合在写入前拒绝，再承诺平台限定。`generator.py` 的 `service_checks` 只覆盖列出的已知能力。新模块要有独立注册与行为测试，不能以生成了安装语句作为通过证据。

## 3. 一次结算如何穿过各层

**开局与旧档。** Samples 的 `GameplayState.EnterAsync` 通过 `BeginAttempt` 取得临时 ID。下一局不会改变上一局已提交的报价。v5 原生数据只有基础奖励和领取标记等信息，位置名 `result_x3` 不能证明历史倍率。缺少证据时，已领取的只显示领取状态，未领取的保留待核对。新外部结果可以在弹窗确认新报价。

**已实现（5C）。** 开局按玩家、epoch 和结果 ID 捕获规则。结算时把策略版本、倍率和算好的额外金币随结果及基础奖励同批提交。展示、派发和恢复共用该承诺，重放不重新定价。保留 `result:` 加结果 ID 作为操作 ID。新倍率从下一局生效，紧急停用即时拦截新派发。旧档缺值按[实施方案](ARCHITECTURE_ROADMAP.zh-CN.md)的 5C 处理。

1. **机会与资格。** 结算用例读取结果、当前玩家、教程状态和既有领取记录。用户主动选择激励。禁用策略、未就绪或无可用提供者时保留基础奖励，不自动改为其他付费动作。
2. **决策。** Game 按决策时有效的硬限制与局内规则选择一个操作或跳过，并给出原因。免广告权益按游戏承诺抑制强制广告。区分主动激励和插屏。礼包展示不自动下单。
3. **派发。** 服务检查玩家、epoch、重复操作和忙状态，再调用一次提供者。派发前允许取消。派发后关闭界面仅停止等待。回调切回主线程并重新核对归属。
4. **提交。** 获得有效激励后，同批写入去重记录、额外金币和任务。仅当当前结算仍匹配时更新其可见领取标志。新结果不能吞掉旧结果已获得的奖励，也不能被误标为已领。提交完成才通知表现层。
5. **恢复。** 明确未写入时，只有仍满足原主体、epoch 和领取资格的操作才可重试结算。业务规则拒绝时不可自动重试。写入结果不确定时先恢复原提交，不能再次调用广告提供者。进程终止前未可靠记录的结果需要可验证的外部凭证才能跨重启确认。诊断和分析订阅失败不得改变结算。

购买走独立流程。持久化意图与容量预留后才能联系商店。原主体校验、权威履约、持久凭证、确认订单依次完成。停售禁止新购，保留历史目录、拒绝记录、退款和恢复。同一笔订单的确认可因丢响应而重试，资产发放必须去重。开发模板的本地模拟履约只能用于测试。

| 演进步骤 | 新增能力 | 应保持的行为 |
|---|---|---|
| 离线 → IAA | `ads` 和游戏位置策略 | 原生游客可离线玩，广告不可用也能结束关卡 |
| IAA → 混合变现 | `iap` 自动要求 `account`，永久商品另选 `entitlements` | 平台内登录，游客迁移单独确认冲突。已核验免广告权益跨重启有效 |
| 纯 IAP | `iap` 和必要权益 | 不自动启用广告、云端进度或远程配置 |
| 混合变现 → 云同步与运营 | 按需选 `cloud` 和独立的 `remote` | App、微信、抖音独立。商业镜像不参与普通进度同步。实验分组可选 |

## 4. 给开发者的三个入口

| 层次 | 直接使用的现有入口 | 开发者承担的责任 |
|---|---|---|
| L1 游戏用例 | Samples 的 `IResultRewardService.ClaimAdAsync(outcomeId, ct)` | 传业务 ID，按结果刷新或展示待恢复状态。无需知道存储和广告实现 |
| L2 组合能力 | `IMonetizationService.ShowRewardedAsync`、`ISaveService.BeginBatch`、`Commit` | 选择奖励、验证资格、为相关修改定义一次提交。广告回调仅准备批次，不能内嵌第二次提交 |
| L3 实现与装配 | `IAdProvider`、`ISaveSnapshotStore`、`IBootStep`、`IInstaller` | 遵守回调、恢复、释放和裁剪契约。在组合根替换实现，供应商类型不进入业务签名 |

L1 属于具体游戏。按[功能手册](FEATURE_COOKBOOK.zh-CN.md)先实现会话计分，再用 L2 同批提交领取标记和余额，用 L3 存储替身注入写入确认丢失。后两项可在不含 Samples 的 JSON 和无配置工程中独立运行。

## 5. 完成条件

D01–D12 的每项目标都要满足[设计规范](ARCHITECTURE_RULES.zh-CN.md)的必要约束，并取得[验收矩阵](ARCHITECTURE_ACCEPTANCE.zh-CN.md)对应证据。允许保留现有程序集、数字顺序和轻量编辑器。核心纯逻辑独立运行、替换实现不动玩法、升级不损害资产等结果不可豁免。跨品类验证先覆盖合成、放置、跑酷和现有 Samples 战斗。其他品类按承诺与受影响能力追加。架构工程、新手可用性、平台交付和商业渠道分别给出结论。
