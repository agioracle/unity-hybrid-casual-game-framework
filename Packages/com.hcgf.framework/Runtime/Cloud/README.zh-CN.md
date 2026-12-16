# 可选云存档与匿名绑定

在 Save、Session 之后显式安装 `CloudSaveInstaller(ICloudSaveTransport)`。仅 App 匿名绑定账号时安装 `AccountMigrationInstaller(IAccountMigrationTransport)`。两者各自注册关闭步骤；纯本地 IAA 均不需要。传输适配器由装配根选择，不做运行时 SDK 发现。HTTP 适配器使用同源 HTTPS 的 `IHttpService`，仅本机回环测试允许 HTTP。每次传入从已认证主体捕获的 `CloudRequestContext`，令牌不进入存档或 URL。

`SyncAsync` 在上传前持久化固定 operation/body。响应丢失后重放同一请求；`Synchronized` 表示已确认内容等于当前已提交业务数据，`PendingUpload` 表示上传期间又产生本地变化。仅确认元数据不会改变内容 ID。`Conflict` 必须显式调用 `ResolveConflictAsync(KeepLocal|KeepRemote)`，不自动合并余额。远端应用保留缺席模块和本地恢复记录，拒绝改变所属模块、重置策略或越过较新的重置 epoch。本地提交结果不明时先恢复存档再继续上传。这是副本同步，不是付费消耗品的权威账本。

取得源匿名主体和目标账号的认证证明后调用 `BeginAsync(sourceProof, targetContext)`。协调器先持久化源冻结，再发送固定迁移 ID、源内容和目标账号的请求。重启后以相同主体的新凭据调用 `ContinueAsync`。查询、撤销和取消等待都不能代替持久化 `Aborted` 回执解除冻结；若撤销返回 `Applied`，继续完成账号切换。冲突保留双方数据；显式 `keepRemote: true` 导入只消费匿名来源一次，不把余额加到已有账号。源证明由身份提供者获取，生产环境不能使用测试身份签发。

成功顺序为：持久化源终态回执 → 提交目标快照及回执 → 持久化活动账号绑定 → 更新会话代次 → 安装全部目标 DTO → 发布投影。绑定启动步骤位于本地身份之后、Save 之前。成功导入后源记录永久冻结，即使误移除迁移模块也不能恢复源资产写入。禁止回滚到忽略这些记录的旧二进制。本流程不用于微信/抖音普通平台登录或任意账号切换；这些集成需要各自的认证会话流程。

结果携带 migrationId。`PendingRecovery` 保留证据，刷新凭据后继续恢复；模型安装或 schema 失败后需要修复并重启。写入不明、网络丢失、取消、回执不匹配和查询缺失均不会开放源写入。迁移元数据复用快照容量预算，超限时在发送前拒绝或保留既有冻结。客户端不将本地文件或 HMAC 当作匿名余额可信证明。

`Tools/reference_backend/server.py` 是可运行的本机回环 SQLite 协议示例，身份签发仅供测试。`python3 Tools/verification/verify_cloud_protocol.py` 在两个隔离 SDK 工程中执行真实 UnityWebRequest 协议验证并保存证据，独立于确定性的 Unity 故障测试。生产认证、提供者令牌、云部署、商店验单和真机网络验收仍是集成工作；参考后端不是生产服务。


## 普通登录、切换与退出

平台/后端认证与普通账号切换使用 `AccountSessionInstaller(IAccountAuthenticator)`。适配器将短期平台 code 换为后端认证，返回含稳定 `account:` 主体 ID 和访问令牌的 `AuthenticatedAccount`。登录 code 不能作为存档命名空间。共享活动绑定在 Save 加载前恢复离线数据归属，但不会恢复认证状态或令牌；在线操作前须 `LoginAsync` 取得新证明，再调用 `CaptureRequest`。

切换先验证并准备目标快照（不导入游客资产）、保存当前作用域、使旧回调失效、提交活动主体指针，再重绑定模型。`RecoverSwitch` 重试同一个未决指针，不生成另一个身份。退出持久化新的空 `guest:` 作用域，避免已导入游客余额重新可花费。普通登录不隐式合并游客资产；需要导入时走显式迁移协调器与冲突选择。两个 Installer 共用一个绑定启动步骤。`guest:` / `account:` 为保留主体前缀。

正式构建检查实际选中的认证、云与迁移适配器是否声明当前目标的 `ProductionAdapter`。此声明是接入方承诺，不等于服务端认证或设备验收通过。回环参考适配器刻意不声明生产能力。

商业权益使用 schema 6，`SyncEligible = false`。升级保留 schema 4 数据和历史交易 ID，但普通云存档不能复活已撤销权益；改变数据策略必须显式升级 schema。未核对的旧购买历史通过 `IPurchaseHistoryGuard` 阻止新购、重放和匿名绑定；权威核对完成前保留拥有这些历史数据的模块。

上传意图或回执的本地写入结果不确定时，保留原有效上下文，在同一协调器重试 `SyncAsync`。协调器先核对玩家代次，只重试自己提交的数据。回执写入成功后无需重复上传。冲突裁决的本地写入不确定时，重试同步会继续原裁决。其他写入仍由各自的协调器恢复。
