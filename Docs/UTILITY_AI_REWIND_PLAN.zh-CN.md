# Utility AI 与时间回溯迁移方案

[English](UTILITY_AI_REWIND_PLAN.md)

下文保留迁移设计与后续扩展边界。源仓库 Unity-Modular-Game-Architecture 为 `c9d56b3`（Unity 6000.3.25f1），目标为 [HCGF db5c134](AI/UnityProjectContext.md)。源文件路径以下均相对 `Assets/_Project/Scripts/Features/`。源仓库根目录未见 LICENSE，建议按行为独立实现，不搬运代码、场景或资源。

**建议首版交付两个独立可裁剪的模块、一个局内组合示例和兼容性测试。** 默认玩法保持原样。Utility AI 只负责选动作，时间回溯只恢复明确登记的局内状态。现有 CommandHistory 继续负责离散操作。首版不承诺全世界物理倒放、跨关回溯或持久化重播。

## 当前版本接入

- 在使用方 asmdef 中按需引用 `HCGF.UtilityAI` 或 `HCGF.Rewind`。两者都无需注册 DI。使用 [UtilityActionBase](../Packages/com.hcgf.framework/Runtime/UtilityAI/UtilityReasoner.cs) 定义动作，每个代理持有自己的动作和 UtilityReasoner。传入轻量只读感知值，曲线可传 `AnimationCurve.Evaluate`，委托在初始化时缓存。实际 API 是 `TrySelect(in sense, out action, out score)`，返回动作对象。调用 `Decide(in sense)` 自动管理 Exit/Enter，每个模拟步调用 `Tick(dt)`，退出调用 Stop。无正分时停止旧动作。
- [RewindTimeline](../Packages/com.hcgf.framework/Runtime/Rewind/RewindTimeline.cs) 要求 unmanaged 帧。用 Reset(initial) 建起点，Record(frame) 采样，Begin 成功后用 Seek(stepsBack) 从最新帧按绝对偏移预览。Cancel 保留历史，Commit(out frame) 在正偏移处裁去未来。提交与重置会更新 Branch。
- [可选示例](../Assets/Game/Features/Gameplay/Scripts/Simulation/RewindExample.cs) 挂在玩法场景中带 3D Rigidbody 的对象上。Observer 可指定另一个独立 Transform。按下调用 BeginPreview，松开调用 FinishPreview(true)，取消调用 FinishPreview(false)。监听 PreviewChanged 显示反馈。外部控制器和碰撞业务用 CanAct 门控，有障碍的关卡需提供 CanOccupy。SetPaused 仅暂停示例逻辑，游戏另行暂停物理。结算前 Seal，回池时禁用组件。默认 Boot 与战斗 HUD 保持原样。
- [LocalHistory](../Assets/Game/Features/Gameplay/Scripts/Simulation/LocalHistory.cs) 的共享状态模式由测试夹具演示。当前示例仅回溯玩家，观察者冻结后重新感知。下文联合战斗、持久权益与完整世界恢复属于扩展设计。
- 裁剪验证运行 `python3 Tools/verify_combinations.py --case core --case utility-ai --case rewind --case simulation`。物理裁剪时一起移除示例与对应 PlayMode 下的 Simulation 目录，删除不用模块的 Runtime 和 Tests 子目录并处理对应 .meta。

## 1. 先确定撤销语义

[CommandHistory](../Packages/com.hcgf.framework/Runtime/Core/Commands/CommandHistory.cs) 的 Execute 立即执行、压栈、清空 redo 并发出 Changed。Undo 调用命令的 Undo，Redo 再次调用 Execute。没有定位到某一帧或仅裁掉部分历史的接口。源项目 `TimeRewind/Commands/TimeSnapshotCommand.cs` 在构造时拍照，Execute 为空，Undo 只写位置和旋转。把它直接放进现有栈会产生无效的重做，每次采样还会挤掉玩家操作并清空重做栈。

| 使用场景 | 谁拥有状态 | 回溯提交后的规则 |
| --- | --- | --- |
| 合成、拼图、当前攻击撤销 | 原有 IUndoableCommand 和 CommandHistory | 不启用时间轴，行为不变 |
| 玩家移动回溯，攻击可独立撤销 | 时间轴拥有位姿，命令拥有伤害 | 保留全部攻击 undo/redo。前提是攻击有效性与位置、碰撞和目标选择无关 |
| 要一起恢复血量、倒计时、技能、AI | 同一份关卡快照覆盖所有关联状态 | 形成新分支，清空受影响的整份关卡 History。旧操作不能再撤销或重做 |
| 要求撤销“回溯这次操作” | 后续可选的双端点命令 | 单独设计保存前后完整状态的命令，Execute 恢复终点，Undo 恢复起点。须同时解决后续模拟与历史失效，首版不开放 |

**首版采用第二行作为组合示例。** 判断独立性时也检查读取依赖。例如攻击依赖距离时，即使攻击只写血量，也必须选择联合恢复或禁止跨攻击回溯。无法证明独立时默认禁止跨越该操作。禁止用 UndoCount 标识时间点，栈满时计数不再增长，撤销后分支也可具有相同计数。

- 例一，攻击 A、B 后撤销 B，移动回溯五秒。只恢复位置时，Redo B 仍能准确生效一次。随后执行新攻击 C，原有栈按旧规则清除 redo。
- 例二，100 HP 经 A、B 各扣 20 后为 60。联合回溯到 A 后应为 80。此时再 Undo B 会错误地变为 100。因此提交时调用关卡 History.Clear()，连 A 的撤销能力也一并放弃。取消预览时仍为 60，原栈完全保留。若产品必须保留 A，应另做带单调序号和分支版本的操作日志，不能从当前栈推断。
- 反向约束也成立。联合模式下普通 Undo/Redo 成功后直接重建时间轴起点，避免回溯复活已撤销的结果。新命令在完整执行后才允许采样。独立模式无需重建。
- 不修改 [ICommand.cs](../Packages/com.hcgf.framework/Runtime/Core/Commands/ICommand.cs)，不新增同名 ICommand。ICommandBus 仅供已有审计需求，AsyncCommandQueue 仅做表现排队。两者均不存快照、不重放副作用。

## 2. 模块与接入点

| 建议新增位置 | 职责与依赖 |
| --- | --- |
| `Packages/com.hcgf.framework/Runtime/UtilityAI/` | HCGF.UtilityAI，纯 C# 评分与选择，无 NPC、背包、动画依赖 |
| `Packages/com.hcgf.framework/Runtime/Rewind/` | HCGF.Rewind，纯 C# 定长时间轴、游标、分支及容量检查，无物理或命令依赖 |
| `Assets/Game/Features/Gameplay/Scripts/Core/` | 关卡协调器、局内状态、输入门控与动作执行。仅启用示例时引用所选模块 |
| `Assets/Game/Features/Gameplay/Scripts/Entities/` 和 `UI/` | 物理适配、NPC 运动、反馈与 HUD。复用 Gameplay 场景加载和安全区规则 |

两个包内程序集分别设置 asmdef，彼此无引用，不让 Core 或 Bootstrap.Preset 强依赖它们。示例可放在 Gameplay 下独立子程序集，由可选示例组合入口引用，避免默认 Game.Gameplay 编译依赖。禁用时一起移除示例引用与注册。普通实例由关卡创建、释放，依赖注入仅用于宏观服务，参数构造函数直接标 Preserve。配置走 IConfigService 和现有 schema 导出流程。无需引入源项目输入、导航、库存或 UI 包。

## 3. Utility AI

参照 `AI/Domain/{UtilityReasoner,UtilityActionBase,FixedConsideration,CurveConsideration}.cs` 和 `AI/Components/NpcController.cs`。

1. 输入为一次读取的只读感知数据，建议接口为 `TrySelect(in context, out actionId, out score)`。候选列表和因子在初始化时构建。固定分直接返回，曲线先归一化并限制输入范围，再由游戏侧 AnimationCurve 适配器或预采样表求值。拒绝空因子配置、无效区间与缺失曲线，非有限结果判该候选无效，每项输出限制到 [0,1]。
2. 保留乘积评分、零分短路、严格大于才替换、同分按配置顺序优先。无正分返回 false，退出旧动作，进入安全待机。源控制器在无新选择时会继续执行旧动作，此处主动修正。
3. 示例保留待机 0.2、追逐按距离评分、进食按饥饿与食物可用性相乘。使用局内食物计数和简单转向移动。决策初值建议 5 Hz，移动每个模拟步更新，多个 NPC 错开评估。动作切换执行 Exit/Enter，持续行为执行 Tick。进食只在 Enter 校验并消费一次，失败重新决策，避免源 EatAction 每帧扣库存。动画由表现层响应切换。
4. 回溯期间停止决策和行为。仅回溯玩家时冻结 NPC，恢复后重新感知、更新目标，不重复触发一次性动作。联合回溯要记录动作 ID、执行阶段、已消费标记、局内数值、决策时钟及使用中的随机状态。恢复走无副作用的 Restore，禁止重调 Enter。

## 4. 时间轴与物理

源 `TimeRewind/Components/TimeManager.cs` 用渲染帧号筛选固定步，静止不记录，每个回放步弹出一条记录。这样五秒容量不代表最近五秒，且松开后无移动时可能一直保持运动学状态。保留 `Domain/CircularBuffer.cs` 的固定容量和覆盖最旧记录策略，改为可预览的非破坏式读取。

- **采样**。关卡开始记录第 0 帧。按统一逻辑步在同一模拟阶段记录，静止也保留时间。建议 `RewindTimeline<TFrame>` 使用预分配数组和值类型快照，禁止存活对象引用、每帧 new 命令或装箱。以 50 Hz、5 秒为例，含起点共 251 帧。若每帧 64 字节，每对象约 15.7 KiB，100 个约 1.53 MiB，未计数组与其他状态。实际按结构尺寸和设备预算限制对象数。改变步长时重建历史。
- **开始**。Recording → Preview 需要至少两帧，保存准确的实时起点和物理控制权，禁用写入、碰撞业务回调、输入和局内推进。按住按累计时间向过去移动，第一步读前一帧，抵达最旧帧后停住，等待松开。禁止重复开始。只在状态改变时通知 HUD。
- **提交**。松开后先验证关卡代次、对象实例代次和所有目标，再恢复选中帧、丢弃游标之后的记录、应用对应历史规则，最后恢复控制。未移动视为取消。新记录从选定模拟时刻继续，分支代次递增，迟到的旧异步结果失效。
- **取消与退出**。预览只改显示代理或受控位姿，保留时间轴和业务原值。取消、失焦、后台、窗口关闭均回到起点并释放控制。卸载、重开、对象回池清理时间轴与订阅。恢复失败时保留起点、阻止继续模拟，无法还原则重建关卡。原 History.Clear() 会同步通知 Changed，通知异常时不能假定栈仍可恢复，应保持操作锁并安全重建。
- **物理适配**。在固定步边界用 Rigidbody 记录位置、旋转、velocity、angularVelocity，接管时保存原 isKinematic、插值和控制器开关。统一退出路径恢复原设置，仅对动态刚体在恢复动态后写入目标速度。取消用起点速度。提交前检查落点重叠，非法落点取消。多对象使用同一 tick，首版限制固定对象集合，生成、销毁或回池即重新建起点。不倒放全局 Time.timeScale、物理求解器或其他场景。

## 5. HCGF 业务边界

[CombatSession](../Assets/Game/Features/Gameplay/Scripts/Core/CombatSession.cs) 的历史容量为 32，StrikeBossUndoableCommand 仅恢复实际扣除的 HP。[HUD](../Assets/Game/Features/Gameplay/Scripts/UI/GameplayHudPresenter.cs) 在命令之外启动技能冷却，并用 0.1 秒定时器更新。[GameplayState.Tick](../Assets/Game/Features/Gameplay/Scripts/Core/GameplayState.cs) 独立扣时间和判胜负。因此即使反复 Undo 也无法还原整个战斗。

- 示例协调器统一检查暂停、预览、结算和退出状态。预览时独立阻止攻击、技能、Undo、Redo、倒计时、冷却和 Finish。保持原暂停标记，避免松开时误解除暂停。恢复后刷新 HUD 按钮。若启用联合模式，将冷却与倒计时移到同一局内时钟，捕获冷却的剩余步数，完整恢复后统一刷新，避免逐字段触发结算。
- 结算开始前封闭时间轴，禁止穿越 Finish 或重建 outcomeId。广告、支付、奖励、持久库存、任务、云存档、真实时间和 [MergeBoard](../Assets/Game/Features/Samples/Scripts/MergeBoard.cs) 的持久棋盘均排除。涉及这些状态的关联操作在开始前中断预览并封闭旧历史，结果确定后重建起点。不能用快照撤销 SaveBatch 或重放发奖。
- 首版免费回溯。以后如接广告或道具，权益发放应独立于 UI 生命周期，稳定业务 ID 去重，检查 OperationResult 和 SaveCommitResult。PendingRecovery 期间禁止重复扣费或发奖，先完成恢复。回溯失败时保留未使用的权益。

## 6. 实施顺序与验收

| 批次 | 交付内容 | 放行条件 |
| --- | --- | --- |
| 1 | 固定现有行为，新增测试，记录基准 | 原 CommandHistory 精确还原、满栈、新操作清 redo、技能撤销只回 HP、MergeBoard 均通过 |
| 2 | 独立 AI 程序集和三动作示例 | 乘积、短路、同分、全零、非法曲线、缺目标、持续进食只扣一次；单独移除 Rewind 可编译 |
| 3 | 时间轴和单刚体示例 | 空栈、单帧、环绕覆盖、静止五秒、不同渲染帧率、取消、分支、松开无移动、原运动学状态、回池均通过；单独移除 AI 可编译 |
| 4 | 组合示例和关卡协调 | 重现第 1 节两个例子，联合模式用测试夹具验证。暂停、后台、重开、结算竞争、AI 恢复不重复消费，默认玩法不变 |
| 5 | 性能、裁剪、文档与发布检查 | 验证均关闭、各自开启、一起开启四种组合。预热后评分和采样核心目标为每步 0 B GC Alloc。记录 1/10/100 实体的 CPU P95、内存峰值及包体增量，按目标设备实测决定上限 |

每批新增测试放入包 Tests/Editor 或游戏 EditMode、PlayMode。隔离项目使用锁定 Unity 版本，分别验证微信与抖音，执行 MiniGameAssetValidator。完成隔离编译后依次运行 `python3 Tools/verify_dependencies.py` 和 `python3 Tools/verify_contracts.py`，不重写候选基线。同步中英文 API、架构、示例和 QA 文档。合并前要求测试零失败。真机与渠道验收另按 [发布指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md) 和 [QA 清单](TROUBLESHOOTING_AND_QA.zh-CN.md) 执行。

出现回归时先关闭组合示例、释放控制并清理关卡时间轴，再撤下对应程序集引用。原有命令接口、存档格式和默认启动链保持不变，无需迁移玩家数据。
