# 可靠性方案实施状态

本记录对应 r5 修订方案的当前实现。**本地实现、模拟服务、CI 实跑与 API 契约 1.0 冻结已完成；生产/真机发布验收尚未完成**。用户已确认真实后端及支付渠道尚未选定，不能把参考协议、内部测试产物或开发者工具结果算作生产验收。

## 当前实现

| 阶段 | 已落地 | 剩余发布门槛 |
|---|---|---|
| P0 | API/SPI 1.0 冻结快照、依赖/GUID 基线、支持矩阵、S01–S70 证据索引、结构化隔离 runner | 最低设备与真实渠道范围确认 |
| P1-core | 最小 Bootstrap/完整 Preset 拆分；显式模块与实际提供者审计；会话、能力状态、关闭排空；广告与购买独立安装 | 实际生产适配器/设备验收 |
| P1-config | schema 源生成/check，GUID 保持；配置整批发布、失败保留旧代次、注册冻结；生成表返回副本 | 项目实际策划数据与设备预算 |
| P2 | 完整 A/B 快照、提交三态、同候选恢复、格式导入水位、受保护记录、schema/生命周期/序列化防呆 | 目标设备存储耐久性与容量验收 |
| P3-domain | 经济、签到、任务、升级、关卡、商店、侧边栏、广告/分享领取使用原子批次 | 游戏具体业务政策验收 |
| P3-life | 池代次租约/自定义租约 SPI；UI 关闭取消与参数保护；场景句柄/Single 取消；FSM 进入/退出 deadline；Gameplay 各获取点失败补偿和清理重试 | 目标设备资源和关闭性能 |
| P4 | 条件云同步与精确重试；账号登录/切换/退出；匿名迁移持久冻结、Applied/Aborted 互斥、活动指针；HTTP 参考适配器 | 生产认证/后端、平台用户切换、跨设备 |
| P5 | 购买意图/原主体/永久去重/原子发货/补确认；并发恢复共享原任务；权威消费与可查询业务结果；版本化全量权益镜像/撤销；历史交易核对门禁 | 生产验单、渠道归属/恢复/退款沙箱及历史核对 |
| P6 | 语义检查 HCGF001–007、固定外部消费方/适配器、双语 Cookbook 实际编译、资产/组合与协议回归；CI 实跑与契约冻结 | CI 与契约冻结已完成；生产集成/设备验收继续追踪 |
| P7 | 两个隔离 SDK 工程测试、High Stripping 导出、开发者工具交互与产物哈希 | 真机、最低设备性能、平台商业能力和正式发布验收 |

模块是显式可选组合：IAA 不注册购买/在线认证/云端；IAP-only 不注册广告；Hybrid 显式安装两者及账号/云集成。产品策略使用组合与 `AcceptNewPurchases`，不复用 `ReleaseMockPolicy`。停售仍保留历史恢复、权益与凭据。未决订单或未核对历史存在时不可移除拥有模块。

商业权益 schema 5 保留旧 SaveKey、数据及交易 ID，但 `SyncEligible=false`；普通云回放不能复活撤销权益。改变模型 reset/sync 策略必须显式升级 schema。旧交易历史未核对时，新购、历史重放和匿名绑定都返回明确的未就绪/恢复原因。

## 当前证据

以下路径均位于 `IsolatedProjects/VerificationLogs/`；JSON/XML 保存原始状态，缺失或失败不算通过。

| 检查 | 结果 | 证据 |
|---|---|---|
| Unity 全量 EditMode / PlayMode | 双端各 213/213 EditMode、4/4 PlayMode 通过 | run-1796666251691468000/report.json |
| 资产、构造保留、实际组合审计 | 双端各 0 错误、1 个示例默认盐警告 | run-1796666486383326000/report.json |
| 真实 UnityWebRequest→HTTP→SQLite | 双端各 27 项通过 | protocol-1796699309039023000/report.json |
| 模块物理裁剪 Core / IAA / IAP-only / LiveOps / Hybrid | 4 / 5 / 5 / 5 / 7 项通过 | combinations-1796666056690427000/report.json |
| API/SPI、语义与固定消费方/双语示例编译 | 27 个程序集/编译单元，0 诊断，0 豁免 | contracts-1796699464752456000/report.json; contracts-1796699469595206000/report.json |
| Python 工具 / 后端事务 / JS 存储桥 | 26 / 34 项通过；wx 与 tt 桥通过 | 本轮终端记录、对应测试源 |
| 配置与依赖 | 生成无漂移；22 packages、6 NuGet、4 GUID 通过 | Tools/verify_dependencies.py、Sources/ConfigSource/export_configs.py --check |
| 开发者工具已验证的双端 WASM 导出 | 双端通过；交互后复核产物哈希一致 | exports-1796666495168094000/report.json |
| 最新双端开发者工具交互 | 双端 Home→Gameplay→Result→Home 通过；微信另验攻击、暂停/恢复 | ide-final/report.json |
| GitHub 源码 / Unity CI | 均通过；Unity 第 2 次完整运行通过 | [冻结记录](API_CONTRACT_FREEZE.zh-CN.md) |
| 最终文档一致性 | 双语配对、Skill frontmatter、相对链接 1/1 通过 | run-1796701898798725000/report.json |

[逐项场景与边界](RELIABILITY_ACCEPTANCE_MATRIX.zh-CN.md)；[支持范围、API 治理与候选预算](RELEASE_SUPPORT_MATRIX.zh-CN.md)。这些证据结合 CI 建立契约 1.0 的回归基线，不是穷尽所有实际设备/渠道故障窗口的证明。

## 微信工具交互

官方 CLI 已获授权，截图可用。`automation_game_action` 的 Unity canvas 定位返回 `canvas not found`，没有修补 SDK 或伪造画布。原生窗口的 1 像素拖动可触发 Unity 按钮；按截图重新定位后执行，并核对画面和窗口控制台。该替代路径解决测试操作阻塞，不表示官方 CLI 定位器已修复。最终证据以 ide-final/report.json 为准。

首轮微信工具出现“模拟器长时间未响应”提示，随后调试器空白；仅重开该测试项目后恢复，复验完整状态流，窗口显示 0 errors / 17 warnings（前后不增）。抖音控制台从 200 条增至 227 条，新增 27 条 info、无新增 warning/error；已有 10 条启动/图形兼容警告保留。抖音暂停点击发生在超时之后，未将该次尝试计为暂停通过。上述警告及真机图形兼容仍需正式设备验收。

## 剩余任务与进入条件

1. **生产集成**：选定认证/云/支付渠道后，实现明确的生产适配器，接入受控测试环境；验证真实 code 换取稳定玩家身份、凭据刷新、验单归属、恢复/完单、退款/撤销及历史交易映射。参考后端仅允许本地测试身份，不能部署后冒充生产服务。
2. **跨设备与平台**：使用受支持账号/设备完成 S30–S40、S62、S69–S70 的真实环境部分；按商店能力限制商品类别，不宣称已支持自动续期订阅。
3. **性能与正式包**：确定最低设备后测主包/冷启动、GC、真实保存 p95/p99、容量、迁移与关闭；替换项目默认盐、广告 ID、实际生产配置。内部测试 exporter 使用隔离测试配置，不是正式发布包。
4. **CI/冻结已完成**：源码 CI 与隔离 Unity CI 通过，API/SPI 契约 1.0.0 冻结，分支已推送；参见[冻结记录](API_CONTRACT_FREEZE.zh-CN.md)。完整计划的生产/真机发布门槛仍由前三项跟踪。

没有凭据/环境时，以上保留 Blocked/NotRun；不扩大 Mock 的含义、不删除原承诺、不用“实验”标签关闭计划。

## 复现与历史证据

使用 `Tools/verify_minigames.py plan-sync` 审阅哈希差异后 `apply-sync`，再执行 `test`、`validate`、`export`；只在隔离工程运行 Unity。`verify_cloud_protocol.py`、`verify_combinations.py`、`verify_contracts.py` 独立记录范围与报告。SDK 和测试用户数据不得混入主干或全局清除。

旧状态文档已留存 `docs-before-final/`；历史 run/exports/protocol 目录保留。特别保留本轮失败证据：`run-1796665867035136000` 为新增测试夹具构造参数错误；`run-1796665941624469000` 揭示商店查询仍泄露可变对象，修正为副本后回归通过。早期 `exports-1796650613471809000` 的空 gameId 启动失败不能作为运行通过证据；后续版本已修正。

## 本地模拟服务与 CI 推进

按用户要求补齐独立进程模拟服务验收：会话轮换/登出、终态取消、按订单退款/重购、提交后真实断连、跨服务进程重启恢复。后端 34 项（含 10 项黑盒 HTTP）和工具 26 项通过；双端 Unity 各 27 项协议检查通过。API 签名基线未变化；已增加禁止候选命令覆盖冻结基线的保护。

GitHub 托管源码 CI 与本机一次性 Unity runner 已实际执行通过；第 1 次 Unity CI 的包缓存准备缺失已补齐，第 2 次完整重跑成功。runner 完成后自动注销，无常驻服务。CI 证据位于 `IsolatedProjects/CI/checkout/IsolatedProjects/VerificationLogs/`，远端附有报告/XML artifact；版本与兼容政策见[冻结记录](API_CONTRACT_FREEZE.zh-CN.md)，准备流程见[CI 验证](CI_VERIFICATION.zh-CN.md)。
