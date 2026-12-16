# HCGF 常见故障排错字典与跨职能 QA 验收清单

[English](TROUBLESHOOTING_AND_QA.md) | 简体中文

本手册上半部分为面向**程序与 AI Agent 的高频故障排错字典**，下半部分为面向**无专职 TA 团队的美术、策划、QA 一页纸交付验收卡**。

---

## 1. 程序与 AI Agent 高频故障排错字典

| 故障现象 / 报错信息 | 根本原因 | 标准修复动作 |
|---|---|---|
| WebGL / IL2CPP 真机启动报 `VContainerException: No such constructor` 或 `MissingMethodException` | IL2CPP `High` 裁剪剥离了 DI 服务的有参构造函数（注意：在 `class` 上标 `[Preserve]` **只会保留无参构造**！）。 | 在**有参构造函数上直接标注** `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`，并执行 `HCGF -> Validate Mini-Game Assets` 复核。 |
| 读取 `SaveableModel` 属性永远是默认值（`0` / `false`） | 在构造函数或 `IInitializable.Initialize()` 中过早读取了模型，此时 `SaveBootStep（Order = 300）` 尚未执行 `LoadAll()`。 | 改为在 `IGameEntry.OnBootCompletedAsync`、`Presenter.OnOpenAsync` 中读取，或通过 `Observe()` 响应式订阅。 |
| 启动抛出 `Duplicate SaveKey '...' detected` | 两个 `SaveableModel<T>` 使用了相同的 `SaveKey`（常见于复制粘贴旧 Model 文件未改 Key）。 | 为新 Model 指定全局唯一 `SaveKey`（如 `"game.<feature>"`）；线上已发布的 `SaveKey` 严禁改名。 |
| 抛出 `InvalidOperationException: Already continuation registered, can not await twice` | 多个并发异步调用方同时 `await` 了尚未完成的 `UniTask<T>.Preserve()`（`MemoizeSource<T>` 仅支持单等待者）。 | 改用 `UniTaskCompletionSource<T>` 共享加载任务，并对每个调用方单独调用 `.Task.AttachExternalCancellation(ct)`（参考 `UIService` 与 `GameObjectPool`）。 |
| WebGL 取消 `UniTask` 或存档验签抛异常时直接触发 Emscripten `abort()` 崩溃 | `PlayerSettings.WebGL.exceptionSupport` 被设为了 `None`，导致 C# 受控异常触发底层 WASM 中断。 | 在 `HCGF → Sync to Target Platforms` 打开对应副本， 自动开启 `ExplicitlyThrownExceptionsOnly`。 |
| 微信 / 抖音 WebGL 真机中文显示为空白或 `□□□` 方块 | WebGL 无法读取手机系统默认字体，且内置 `LegacyRuntime.ttf` 不含中文字形。 | 使用子集化静态 `TMP_FontAsset`（可选配 `WX.GetWXFont` 回退），或在原型期给 `TemplateUISettings.customFont` 指定中文字体（详见 [ASSET_AND_YOOASSET_GUIDE.zh-CN.md](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)）。 |
| UI 界面已显示，但所有按钮点击无反应 | 1. 自定义 `ViewBase` 预制体根节点漏挂 `GraphicRaycaster` 或 `CanvasGroup`；<br>2. 上层装饰背景图未取消勾选 `Raycast Target`。 | 确保窗口预制体根节点包含 `Canvas + GraphicRaycaster + CanvasGroup`，非交互图片/文本一律关闭 `Raycast Target`。 |
| 弹出 `[HCGF] SDK Conflict Detected` 或导出小游戏脚本冲突 | 同一 Unity 工程中同时导入了微信（`WX-WASM-SDK-V2`）与抖音（`com.bytedance.starksdk`）SDK。 | 主干 `Assets/` 严禁提交小游戏 SDK；通过主工程的 HCGF → Sync to Target Platforms 同步到独立副本。 |
| 命令行跑测试报 `"another Unity instance is running with this project open"` | 桌面 Unity 编辑器已打开主干工程并持有单实例锁。 | 严禁对已打开的主工程跑 `-batchmode`；对 `IsolatedProjects/WeChatMiniGame` 或 `DouyinMiniGame` 执行命令行测试。 |

---

## 2. 跨职能协作自检卡（面向无专职 TA 的敏捷小团队）

### 2.1 美术资产提交自检 5 条
1. **源工程不进 `Assets/`**：`.psd`、`.blend`、`.max`、`.aep` 与未压缩原始 `.wav` 一律放 `Sources/ArtSource/`，避免撑爆 Unity 导入耗时。
2. **子资产与入口 Prefab 分离**：贴图、材质、模型、音效放 `Assets/Game/Art/`；供程序加载的 UI/特效 Prefab 放 `Assets/Game/Shared/Prefabs/` 或 `Features/<Name>/Prefabs/`；**严禁新建任何 `Resources/` 文件夹**。
3. **贴图红线**：一律关闭 **Read/Write Enabled**；UI 图标散图 `<= 1024px`、图集 `<= 2048px`；裁掉四周大面积全透明像素降低移动端 Overdraw。
4. **音频红线**：短音效（`<= 2s`）设 `Decompress On Load` + **ADPCM**；长 BGM（`> 2s`）设 **Vorbis** 压缩（小游戏推荐勾选 `Force To Mono` 体积减半）。
5. **UI 窗口根节点规范**：所有界面 Prefab 根节点必挂 `Canvas` + `GraphicRaycaster` + `CanvasGroup`，顶部货币栏与右上角按钮必须放在 `SafeAreaFitter` 子节点内。

### 2.2 策划配表与关卡制作自检 4 条
1. **配表唯一入口**：在 `Sources/ConfigSource/` 修改源表，运行 `python3 Sources/ConfigSource/export_configs.py`，再运行 `--check`；schema 与 manifest 绑定来自 `schema.json`，严禁手改生成 C# 或 manifest YAML。
2. **零改代码扩充道具**：新增货币、门票、英雄碎片只需在配表中定义新的英文小写字符串 ID（如 `"skin_token"`），无需程序修改框架枚举。
3. **关卡场景红线**：关卡 Prefab 放 `Features/Gameplay/Levels/`，关卡 `.unity` 场景放 `Features/Gameplay/Scenes/`；**严禁将关卡场景拖入 `File -> Build Settings`**（否则会被强打进首包并触发构建报错）。
4. **云控兜底值**：所有接入 `IRemoteConfigService` 的实验参数必须在文档与代码中标明离线默认值，确保玩家无网启动体验正常。

---

## 3. QA 上线前真机与小游戏必测 8 项极端用例

每次提审或大版本发包前，必须在 **iOS / Android 真机（微信、抖音宿主客户端及原生安装包）** 逐项打勾验收：

| 序号 | 验收场景 | 通过标准 |
|---:|---|---|
| 1 | **首屏冷启动与弱网重试** | 常规网络 `< 3 秒` 进入大厅；启动期切飞行模式能正常自动重试，恢复网络后顺利进入游戏不卡死。 |
| 2 | **切后台直接上滑杀进程防回档** | 领取签到或升级属性后，1 秒内切回手机桌面并直接划掉微信/抖音进程；重进游戏验证数值 100% 保留无回档。 |
| 3 | **激励视频中途退出 vs 完整看完** | 播放广告未满时长提前点关闭：**不发奖**且背景音乐正常恢复（不静音卡死）；完整看完：精准发放一次奖励。 |
| 4 | **激励后插屏保护与免广告权益** | 看完激励广告后不会立刻连弹插屏广告；购买免广告权益后立即隐藏 Banner、不再弹插屏，杀进程重进依然生效。 |
| 5 | **灵动岛 / 刘海屏 / 右上角胶囊避让** | 在 iPhone 灵动岛机型及微信/抖音竖屏下，右上角原生胶囊绝不遮挡金币栏、关闭键与红点；切后台再切回（`OnShow`）布局不偏移。 |
| 6 | **小游戏挂后台跨零点唤醒刷新** | 小游戏保留在微信/抖音后台跨过每日重置时间（或调测试服时间后切前后台），无需重启即可自动亮起新一天的签到与任务红点。 |
| 7 | **iOS 低内存抗压测试** | 在开发包连续进出战斗并连点 5 次 `GM -> [System] Trigger LowMemory Trim`：无贴图丢失粉块、无音效丢失、iOS 小游戏内存稳定在安全水位。 |
| 8 | **平台专属过审项与正式包纯净度** | 抖音端验证“去侧边栏 -> 从侧边栏复访领奖”全链路及 `< 3 秒` 短对局录屏提示；正式 Release 包确认左上角 GM 浮窗彻底消失，且 `Validate Mini-Game Assets` 0 Error / 0 Warning。 |

## 快照存档迁移

存档服务现需已就绪玩家会话与确认持久化的快照存储。关联领取/奖励须使用脱离实时模型的 SaveBatch 并检查提交三态；旧的原始 KV 云适配器会被拒绝。进度重置保留商业及恢复记录。恢复、导入水位和测试存储隔离见 [Save 模块](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。关联业务必须通过当前领域入口提交，不使用分离的领奖/发奖回调。


## CI 与验证入口

源码工作流 [config-generation.yml](../.github/workflows/config-generation.yml) 在 push/PR 时由 GitHub Ubuntu 执行配置、依赖、Python 工具/后端和 JS 桥检查（任务 `check`）。[unity-candidate.yml](../.github/workflows/unity-candidate.yml) 手动执行 Unity 验证（任务 `candidate`），不自动在本机 runner 上执行 PR 代码；两者仅申请仓库读取权限。运行通过不等于已配置分支保护；没有可用 runner 时不要将 Unity 任务设为每个 PR 必需检查。

准备匹配请求 SHA 的干净可丢弃检出、Unity 2022.3.62f3 有效授权、Python 和独立微信/抖音 SDK 工程。设置 `HCGF_VERIFICATION_ROOT`，先审阅/应用隔离同步计划，再确认计划零差异。除各隔离缓存外，根目录 `Library/PackageCache` 也须包含固定版本 UniTask、VContainer、test-framework、NUnit、R3.Unity、YooAsset；缺失会导致组合验证失败。不得对开发者已打开的项目运行 batchmode，不删锁、不杀用户 Editor。

使用标签 `self-hosted,macOS,hcgf-unity-2022` 的仓库范围 ephemeral runner，单任务后注销，不安装常驻服务。凭据仅留在忽略目录，不能进入 Git/报告。任务以本机用户权限运行；隔离检出不是安全沙箱。手动 dispatch 要求工作流存在于默认分支，合并前可重跑已有运行记录。

```sh
python3 Sources/ConfigSource/export_configs.py --check
python3 Tools/verify_dependencies.py
python3 -m unittest discover -s Tools/tests -v
python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v
node Tools/tests/test_minigame_storage_bridge.js
# 在准备并同步隔离工程后执行：
python3 Tools/verify_minigames.py test
python3 Tools/verify_minigames.py validate
python3 Tools/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
python3 Tools/verify_contracts.py --project IsolatedProjects/DouyinMiniGame
python3 Tools/verify_cloud_protocol.py
python3 Tools/verify_combinations.py
python3 Tools/verify_starters.py --mac-player
python3 Tools/verify_profile_workflow.py
python3 Tools/verify_minigames.py export
```

本地模拟服务的启动、测试开关与协议见[参考后端](../Tools/reference_backend/README.zh-CN.md)。测试自行启动/停止 loopback 服务，使用独立临时存储，不清除全局 PlayerPrefs。Unity 工作流即使失败也上传结构化报告/XML，不上传数据库/token。`IsolatedProjects/VerificationLogs/` 是本机证据；共享验收应使用关联提交的 CI artifact 或正式归档，不能只提供他人无法读取的本机路径。排队、缺失/空 XML、跳过、部分矩阵或未执行均不算通过；NotApplicable 须有明确配置依据。

### 语义防呆与开发者工具

HCGF001 禁止线程/阻塞；002 禁止游戏越层访问 SDK；003 禁止游戏直接 PlayerPrefs；004 检查丢弃关键结果；005 检查可直接识别的生命周期导航；006 禁止旧 IAP 回调业务入口；007 检查缺少窗口参数。别名/完全限定名按符号解析，Editor/测试与合法适配器有明确范围；普通 Forget 不一律禁止。仅同一行 `// hcgf-allow HCGFxxx: 至少 20 字符原因` 可局部豁免并留证，无全局关闭。间接自等待由 deadline/Faulted/迟到清理处理，不声称静态证明任意调用链。

微信 CLI 的 `automation_game_action` 对 Unity canvas 返回 `canvas not found` 时，保留 CLI 截图/日志，按最新截图用原生窗口输入（已验证 1 像素拖动可触发按钮），不要修改 SDK/canvas 伪造成功。逐步检查 Home、Gameplay、Result、返回及 FSM 日志。若模拟器卡死/调试器空白，仅重开对应测试项目并重建截图/控制台基线；导出或刷新后重新取证。暂停必须观察生命周期事件及恢复结果，超时后的点击不能计为通过。

## 可靠性回归验收要求

以下 S01–S70 保留场景与预期结果，属于验收要求，不是逐项通过声明，也不重复维护测试名称索引。实现/证据查阅框架、模板及游戏 Tests、`Tools/tests`、`Tools/reference_backend`、`Tools/composition_fixtures` 和契约夹具。S09–S12、S18–S21、S27、S30–S39、S43、S61–S63、S67–S70 当前包含模拟/参考协议证据，真实渠道/后端/跨设备部分仍需验收；S22–S24 有契约兼容证据；S40 缺少最低设备与真实渠道验收；S54 有窗口/代次保护但生产 SDK 错误线程回调未验收。具体发布边界统一见[发布指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

| ID | 场景 | 必须观察到的结果 |
|---|---|---|
| S01 | 主键缺失/空/损坏，备份有效 | 正确恢复；有效备份不被坏主数据覆盖 |
| S02 | 每个写入/flush 边界抛错、截断或模拟进程中断 | 重启得到完整旧快照或完整新快照，没有混合模型代次 |
| S03 | 写入完成但返回异常；缓存读回成功 | 不重复执行业务，不能仅凭缓存读回确认支付 |
| S04 | 保存期间模型 revision 改变，自动保存失败 | 新变化仍 dirty；下一次保存仍会执行 |
| S05 | 旧存档迁移中断、新格式损坏、未来格式、未知模型条目、空库存 | 可重试迁移；不复活旧数据、不吞未知数据、不重复初始奖励 |
| S06 | DeleteAll 中断、旧云请求迟到、重启 | 重置 epoch/墓碑正确；旧数据不重新出现 |
| S07 | 领奖前后各提交边界杀进程 | 领取与奖励同时存在或同时不存在 |
| S08 | 重复点击、准备失败、过期草稿、事件订阅者抛错 | 无重复奖励；已提交状态不会因通知失败被撤销 |
| S09 | 未知 SKU、缺处理器、空交易 ID、同 ID 不同 SKU | 留待处理，不发货、不确认 |
| S10 | 同订单新购与两次恢复并发 | 奖励只执行一次，调用者得到一致发货状态 |
| S11 | 提交后确认失败/重启/UI 关闭 | 补确认不补发；UI 生命周期不抹掉成功交易 |
| S12 | 超过 100 笔订单后重放旧订单、自定义 NoAds SKU | 不因 FIFO 淘汰重复发货；逻辑权益与订单同时提交 |
| S13 | 池加载未完成即 Dispose，Clear/Trim 与预热交错 | lease 回到基线，无迟到实例，无已销毁 Root 重建 |
| S14 | 单个共享等待者取消，其他等待者继续 | 其他等待者成功；最终资源被正确释放 |
| S15 | Additive 取消/卸载失败/重复加载，Single 发起后取消 | 场景句柄始终可追踪，明确实际完成结果，可重试清理 |
| S16 | Presenter 工厂/OnBind 失败，关闭动画中后台任务完成 | 无残留实例；OpenToken 在关闭开始失效 |
| S17 | Enter/Exit 各阶段失败，清理再失败或超时 | 无半初始化 Tick；所有清理均尝试；安全恢复或明确 Faulted |
| S18 | Push false/异常、断网、重启 | 待同步状态保留，重试上传相同或更新的完整快照 |
| S19 | 上传 B 期间产生 C，B 回执到达 | C 仍待同步，旧回执不能覆盖较新确认 |
| S20 | 远端 CAS 冲突，本地也有未同步变化 | 保留双方，默认不覆盖，不按设备时钟自动决胜 |
| S21 | 旧 scope/epoch 回调、NullCloudSaveSync | 旧回调不污染当前存档；Null 无网络与重试任务 |
| S22 | 固定游戏消费方升级框架，不修改源码 | 支持窗口内可编译且成功/失败/取消、默认值、事件顺序一致；立即完成和延迟完成均正确 |
| S23 | 固定自定义适配器、模型子类升级 | 无新增必实现成员导致破坏；声明支持的 SPI 行为兼容，能力版本可诊断 |
| S24 | 旧 Prefab/Scene/FrameworkSettings、枚举和字段 | 资产引用/GUID 保留，字段迁移正确，无静默默认值改变；依赖版本可重现 |
| S25 | 移除模块、保存、重新安装；未来 schema、空数据 | 未知数据保留；重装按 schema 迁移，不重发初始资产；不支持版本不被默认值覆盖 |
| S26 | 最小组合物理移除 UI/Config/Network 等未选实现；完整预设 | 分别通过编译和启动；缺少声明的必需依赖明确失败，无反向/循环程序集引用 |
| S27 | Native IAA 无支付 SDK、无在线登录/云适配器 | 能加载匿名存档并开始玩法；支付/在线认证/云同步零初始化和零请求，广告独立可用 |
| S28 | IAP-only 无广告 SDK；LiveOps 无 UI；其他模块按依赖组合 | 适用组合编译/启动/关闭成功；不存在无关 boot/tick/build callback 或配置阻塞 |
| S29 | 生产类型存在但未选中、重复提供者、缺依赖、可选 SDK 初始化失败 | 验证实际组合并给出原因；配置错误提前失败，可选临时故障只限制相关功能 |
| S30 | 原生匿名 IAA 升级，绑定无云档账号 | 原进度与允许导入的资产保留，一次导入；新购仅在归属/迁移就绪后开放 |
| S31 | 匿名档绑定已有云档账号 | 双方保留并暴露冲突；未经显式策略不得求和、覆盖或重复发初始奖励 |
| S32 | 迁移各持久化/远端/跨 scope 切换边界终止，远端回执丢失 | 重取同一 migrationId 结果并完成切换；结果不明时不解冻源资产，不重复导入 |
| S33 | 账号切换/退出期间旧广告、订单、云或业务回调迟到 | scope/session/epoch 校验生效；奖励和订单仍归原主体，不污染新账号；订阅正确重绑 |
| S34 | 同一匿名来源改 migrationId 或尝试绑定多个账号 | 服务端来源归属校验阻止重复资产导入，不仅依赖请求 ID；保留可查询拒绝/完成记录 |
| S35 | 微信/抖音登录 code 更新、用户切换、首次启用云档 | 稳定玩家 ID 不变；命名空间正确隔离；首次创建幂等，不执行多余匿名绑定 |
| S36 | 后端权威发货/消费成功但响应丢失、重复请求或旧回执迟到 | 奖励/扣款与业务结果仅提交一次；可查询回执；本地不重复增量、不回退权威版本 |
| S37 | 关闭/再开启新购、尝试移除支付、兼容构建回退 | 未决订单继续恢复，权益仍可读；不删除去重/迁移凭据；旧格式二进制被排除 |
| S38 | 恢复购买、退款/撤销、权益重复/乱序结果及离线 | 权益按权威版本收敛；离线政策明确，不重复发消耗品；支持商品类别内完成真实沙箱核对 |
| S39 | IAA 历史经济切换权威模式；普通云档回放 | 按显式策略接纳历史资产；导入一次；普通存档不能覆写权威账本或复活撤销权益 |
| S40 | 首版承诺的目标平台/模块组合、实际适配器与最低设备 | 版本/构建/测试证据可追溯；包体、启动、GC、保存、迁移和关闭符合[发布指南](PLATFORM_SDK_AND_RELEASE.zh-CN.md)中的预算 |
| S41 | 零余额扣 `[coin:0, coin:10]`、重复 ID、金额溢出、空白 ID、混合合法/非法批次 | 全量验证后提交；失败无余额/dirty/事件/存储变化；合法重复项按总额处理，无静默截断 |
| S42 | 负价格、显式免费项、重复配置 ID、坏引用、NaN/Infinity、远程配置部分失败 | 非法配置导出/加载失败，免费策略可用；旧完整配置保留；读者不能修改已发布配置 |
| S43 | 新购缺发货处理器/未知商品、调用者试图指定商品类型/自行确认；历史未知订单 | 新购在商店调用前拒绝；不安全业务入口编译/规则检查失败；历史订单不丢失且不确认 |
| S44 | 广告回调重复、奖励准备失败、UI 关闭、提交后表现抛错、重启 | 声明作用域内不重复奖励；准备失败无部分变更；已提交奖励不被表现失败撤销；无可重查凭据时不虚称重启补发 |
| S45 | 重复/并发初始化、dirty 时重载、未就绪写入、Dispose 后调用 | 初始化合并不丢未保存进度；显式重载按协议处理；拒绝错误时序且不写盘，晚注册只加载对应模型 |
| S46 | 旧键 `player`/`player.bak` 冲突；使用旧 scope/epoch 重置；本地重置后查询云端删除状态 | 导入保留歧义原件并要求映射；错误归属重置无副作用；本地重置不被报告为云端删除完成 |
| S47 | 默认 DTO 使用不支持字段/遗漏序列化声明；自定义序列化器支持 Dictionary | 意图持久化但无法表达的 schema 在注册/构建失败；自定义能力通过非默认值往返测试，不误报合法非持久字段 |
| S48 | 受控模型修改后未手动 MarkDirty；捕获中再次修改；恢复安装和默认初始化 | 实际业务修改自动递增 revision 并保存；不清除新 dirty；恢复/初始化不伪造业务变更或通知 |
| S49 | Boot 未绑定配置、生产类存在但实际使用 Mock、未选测试配置错误、平台不符 | 正式构建验证实际组合并拒绝不完整配置；合法 IAA/最小组合不被无关资产阻塞；内部测试产物不可冒充正式发布 |
| S50 | UI/状态/配置重复注册、显式 Replace、冻结后注册、配置并发解析失败 | 默认诊断两个来源；合法替换仅在冻结前；配置不部分发布；受支持的存档晚注册通过专用路径成功 |
| S51 | 必需 TArgs 窗口用无参入口；动态错误调用；Prefab/View 不匹配 | 可确定错误编译/构建失败，动态调用在副作用前拒绝；合法参数及已声明远端资产路径仍可用 |
| S52 | 普通池重复归还、同地址跨池归还、对象已重租后旧凭据归还 | 不重复入栈、不改错池计数、不销毁外来对象；旧租约不能释放当前租约 |
| S53 | 活跃对象时 Clear、回收回调抛错、访问已释放 lease | 活跃依赖不提前释放；所有权/清理仍可追踪；开发诊断明确，Release 仍保留必要保护 |
| S54 | 窗口关闭后读取 token、重开后旧任务到达、SDK 从错误线程回调 | 关闭状态为已取消；旧任务不采用新代次；适配器回主线程、开发断言定位误用；支付恢复不依赖窗口存活 |
| S55 | Enter/Exit 自等待与合法外部切换交错 | 可判定自等待被诊断/拒绝，间接异常有故障恢复；延后导航及外部排队仍成功，不全局拒绝并发请求 |
| S56 | 带默认认证头访问绝对外域/跨域重定向；合法同源及无认证公共请求 | 未授权 origin 得不到敏感头；不能保证重定向安全时拒绝；合法请求保持可用 |
| S57 | 请求重试间切换账号/修改头或载荷；无幂等协议却开启重试；响应丢失 | 旧操作不切到新身份，快照载荷/操作 ID 不变；不安全写入不自动重试；未知结果按原主体查询恢复 |
| S58 | 禁用 API、别名/完全限定越层引用、错误注册、丢弃关键结果；合法适配器/测试/Forget/局部豁免 | 对应编译/注册/语义检查命中反例且不误拒合法范围；每条诊断可定位和修复；全局禁用/无说明豁免无法冒充通过 |
| S59 | 修改 schema 源后生成、重复生成、手改生成结果、旧技能/示例继续使用废弃入口 | 生成确定且 GUID 保留；check 模式无写入并检测漂移；生成结果/技能/双语示例与编译契约一致 |
| S60 | 必需隔离目录不存在、Editor 锁、错误 SDK/Unity 版本、结果文件缺失、测试清理及同步非预期修改 | 阻塞/未执行不记通过；工具不杀 Editor、不清锁、不破坏主项目数据；仅清理测试命名空间，覆盖风险先拒绝并展示差异 |
| S61 | 单次购买意图/Dispatching 提交失败或结果未知；已持久化但调 SDK 前退出 | 默认成功路径调 SDK 前只有一次意图提交；未确认持久化时 SDK 调用为 0；未知结果保持恢复状态，不自动重购；UI 取消不删除意图；外部预下单扩展另验恢复断点 |
| S62 | A 付款回调前退出，B 登录或另一设备查询 pending；本地绑定/发货或后端事务各断点 | 可验证订单仅归属 A；未知归属不发货不确认，不绑定 B；本地绑定不是发货证明；后端归属/去重/发货/回执同事务且无需客户端预留写入；各模式同一交易只绑定一个主体、在声明范围内不重复发货 |
| S63 | Fulfilled 待确认订单经历进度重置与重放；未发货/未决订单时重置 | 保留去重、付费权益及归属；已发货仅补确认；未决订单阻止重置且无重置副作用；玩法 epoch 不改变交易唯一键 |
| S64 | 格式导入、匿名迁移完成后重置；相关模块缺席后重新安装 | 保留 Committed 水位、已消费来源、终态回执及未知受保护记录；旧来源不能再次导入，不重复初始化奖励 |
| S65 | 有效 Prepared 后首次候选截断；来源改变；候选成功但 Committed 记录前退出 | 相同来源恢复同一 importId/候选；有效候选只补完成记录；来源不匹配或记录不明则 RecoveryRequired，不能重发初始奖励 |
| S66 | 已有 Committed 导入水位而新格式双槽损坏；旧键仍有效；清理旧键失败 | 不重导入过时旧键，不创建默认档；进入恢复/核对；清理失败不撤销已完成导入 |
| S67 | 下载应用在业务数据与同步基线提交各边界退出；下载后本地 schema 迁移 | 始终恢复匹配的数据/基线，不出现纯下载回传；改变同步内容的迁移保留远端基线并产生明确待上传内容 |
| S68 | 只保存上传确认、确认失败/结果未知；上传 B 时产生 C；旧回执迟到 | 确认不生成新 syncContentId 或无限上传；只确认 B，C 保持待同步；不回退更新的基线；相同载荷重试后端只写一次 |
| S69 | Abort 先于 Import，包含服务器尚无 ID；丢失 Abort 响应；旧 Import 迟到 | 服务端持久化 Aborted 后迟到 Import 零资产写入；NotFound/超时不解冻；客户端持久化终止回执才解冻；新迁移捕获新来源并使用新 ID |
| S70 | Import 先于 Abort；两者竞争；Applied 回执本地持久化/切换断点 | 只有一个不可逆终态；Abort 返回原 Applied 回执；源保持冻结直至完成切换，目标只导入一次；本地取消不撤销远端结果 |

故障注入必须分别覆盖“未生效”和“已生效但响应丢失”，通过重启后的持久状态、资产/主体、SDK 调用数、事件和终态验证，而不只断言抛异常/返回枚举。S41–S60 同时验证误用被拒绝与合法扩展仍可用；S61–S70 验证原主体、重置保留、首次导入、同步基线与 Import/Abort 竞争。固定消费方/模型/适配器/序列化夹具不随实现修改。检查文本 API、编译或 Mock 通过不能代替行为、真机耐久性及渠道沙箱验收。

## 可重复的存档性能测量

运行 `python3 Tools/verify_minigames.py test --suite EditMode`，在 `report.json` 各平台检查项的 `snapshotTimings` 中读取结果。在同一主机上，按 SDK、Unity 版本、存储后端和负载大小分别比较。每组在两份 64 或 256 KiB 的 ASCII 数据间交替，预热 4 次，记录 100 次创建草稿到签名提交的完整耗时。文件组包含临时 A/B 文件同步刷盘。分位数按最近秩计算。分配量为 null 表示运行时没有返回有效计数。性能记录与正确性判定分开。发布前还要在最低支持机型测量真实存档、宿主配额、GC 和卡帧。

在 macOS 上用 `python3 Tools/verify_starters.py --mac-player` 验证中性工具宿主、七组新工程（包含 Excel）、六种旧示例、真实转盘 Prefab 跨编辑器进程重开，以及广告版玩家包升级后读档、模拟购买、停售、恢复与再次启动。只跑一个模板可加 `--case merge` 并省略 `--mac-player`。开发包结果不能替代移动设备或渠道验收。

新副本可能默认编译桌面平台。小游戏测试、资产检查、协议检查和导出均显式选择 WebGL。契约检查还会核对独立工程内的 SDK 适配器程序集和编译符号，缺失时需先按 WebGL 重新编译。


### 初始化和平台同步排查

- 原地初始化遇到模板冲突时，检查错误中列出的文件和 `Tools/host-seed.json`，不要通过重写摘要覆盖业务代码。调整框架模板时需同时评审对应 SHA-256 变更并在干净检出重测。
- `game-profile.json` 是身份和模块记录，`game-platforms.json` 是需要创建的目标列表。两者应随项目提交。平台副本和 `.hcgf` 本地恢复记录不提交。
- 框架维护者可运行 `python3 Tools/verify_config_menu.py`，在独立工程中验证 JSON、Excel、Classic Levels 和无表模式。检查内容包括只读校验、导出修复和脚本重载。批处理模式仅核对源目录路径，不打开文件管理器。
- `Tools/verify_profile_workflow.py` 在临时副本中驱动实际向导，验证选中平台、重载和增删文件同步。SDK 回归需要已有隔离 SDK。Android Build Support 缺失时仅验证该平台的文件同步。
