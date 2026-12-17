# HCGF.Cloud

[English](README.md)

本地纯广告游戏无需安装云存档或迁移模块。显式选择传输实现。每个安装器都会注册自己的关闭步骤。

在 Create Game 中，Account 启用模拟登录和同平台游客迁移。内购自动添加 Account。只有 Cloud save 会加入同步传输与协调器。手动执行 **Sync test progress** 还需勾选 Debug tools。游客迁移使用按玩家隔离的快照，不依赖 `SaveSettings.importUnscopedGuestSaves`。

## 验证存档主体

1. 平台登录与切换账号使用 `AccountSessionInstaller(IAccountAuthenticator)`。适配器向后端提交短期平台登录码，取得 `AuthenticatedAccount`，其中包含稳定的 `account:` 主体 ID 和访问令牌。禁止用登录码作为存储命名空间。
2. 共享绑定步骤在本地身份初始化后、Save 加载前运行，只恢复离线数据归属，不恢复令牌或认证状态。调用 `CaptureRequest` 或执行其他在线操作前，先用新凭据调用 `LoginAsync`。
3. 通过 `IHttpService` 访问同源 HTTPS 服务。仅本机回环测试允许 HTTP。每次请求都从已认证主体获取 `CloudRequestContext`。禁止将令牌写入存档或 URL。

切换账号时，协调器先准备目标快照，不导入游客数据。随后保存当前作用域，阻止旧回调。提交当前主体指针后再重新绑定模型。若写入结果未知，`RecoverSwitch` 重试原指针。退出登录会新建空的 `guest:` 作用域，防止再次使用已导入的游客余额。`guest:` 和 `account:` 均为保留前缀。

## 同步普通进度

在 Save 和 Session 之后安装 `CloudSaveInstaller(ICloudSaveTransport)`。`SyncAsync` 在上传前记录确切操作与请求体。响应丢失后仍能按原请求重放。元数据确认不改变内容标识。

- `Synchronized` 表示已确认的内容与当前已提交的数据一致。
- `PendingUpload` 表示上传期间本地内容发生了变化。
- `Conflict` 需要调用 `ResolveConflictAsync(KeepLocal|KeepRemote)` 明确选择。服务不会自动合并余额。

应用远端数据时保留缺席模块和本地恢复记录。拒绝变更归属、变更重置策略或使用更早重置代次的数据。

再次上传前先处理结果未知的本地提交。上传意图、确认或冲突决策写入结果未知时，使用原协调器与仍有效的原上下文重试 `SyncAsync`。协调器先重试当前代次中自己持有的候选数据。确认成功后不再重复上传。其他待处理写入仍由各自的协调器负责。

## 一次性导入原生应用的游客数据

`AccountMigrationInstaller(IAccountMigrationTransport)` 只用于显式绑定原生应用的游客。微信、抖音常规登录和其他账号切换使用各自的认证流程。两种账号安装器共用一个绑定步骤。

1. 从身份提供方取得双方凭据。生产环境禁止签发测试身份。调用 `BeginAsync(sourceProof, targetContext)`。协调器在联系服务器前持久保存源数据冻结状态。
2. 重试时保持迁移 ID、源内容与目标不变。重启后为原来的双方更新凭据，调用 `ContinueAsync`。结果包含迁移 ID。
3. `Conflict` 保留双方数据。显式选择 `keepRemote: true` 会消耗一次游客来源，不把游客余额加到账号中。
4. 未取得持久的 `Aborted` 回执前，`Query`、`Abort` 和取消操作都不能解除冻结。若中止返回 `Applied`，须完成切换。

导入成功后，协调器按以下顺序处理。

1. 保存来源的最终回执。
2. 准备目标快照和回执。
3. 保存当前绑定。
4. 切换会话代次。
5. 应用全部目标模型的 DTO。
6. 发布模型投影。

导入成功后，即使移除迁移模块，来源仍保持冻结。不得回退到忽略这些记录的版本。断网、取消、写入结果未知、查询无结果或回执不匹配时，来源也保持冻结。`PendingRecovery` 保留恢复证据。

继续前刷新凭据。数据版本或模型应用失败后需重启。迁移元数据计入快照容量，超限时禁止派发或维持已有冻结。

## 限制商业数据访问

本地文件与 HMAC 无法向服务器证明游客余额。普通进度同步无法保证付费余额一致。权益数据版本 6 使用 `SyncEligible = false`，保留版本 4 的数据和历史交易 ID。进度快照不能恢复已撤销的权益。策略变化须显式迁移。

服务器核对历史交易前，`IPurchaseHistoryGuard` 阻止购买、重放和游客绑定。在此之前保留原模块。生产构建检查当前认证、云存档和迁移适配器针对目标平台的 `ProductionAdapter` 声明。该声明不能证明服务端认证或设备验收已通过。

`Tools/reference_backend/server.py` 提供带测试身份的本机 SQLite 服务。其适配器不声明生产能力。运行 `python3 Tools/verification/verify_cloud_protocol.py`，在两个隔离平台执行 UnityWebRequest 测试，补充确定性故障测试。生产令牌、托管、商店验单和设备网络测试仍需单独接入和验证。
