# 本地参考后端

这是可运行的协议及故障验证参考，不是生产身份、云服务或支付渠道。仅依赖 Python 标准库与 SQLite。测试身份入口允许指定 ownerId，必须显式开启；服务仅监听本机，禁止通过隧道公开或使用真实账号凭据。

```sh
python3 Tools/reference_backend/server.py --db /private/tmp/hcgf-reference.sqlite --port 8765 --allow-test-login
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

只使用测试数据库路径。使用同一数据库重启以验证会话、回执和终止记录持久化。SQLite 将目标数据、来源消费声明和迁移回执放在同一事务中，不自动过期删除幂等及归属证明。启动只打印监听地址，不打印 token。

## v1 协议

修改使用 POST JSON；除显式开启的测试登录外，每个端点都需要 Bearer token。Token 绑定不可变的 game/platform/owner，跨平台迁移拒绝。GET `/v1/cloud` 返回该主体的 `exists/version/contentId/content`。

| 端点 | 请求 | 结果 |
|---|---|---|
| `/v1/test/login` | gameId、platformId、ownerId、可选 guest | 测试 token 和 scopeId |
| `/v1/cloud` | operationId、baseVersion、contentId、content | Applied 版本、Conflict 远端数据或 Rejected |
| `/v1/migration/import` | migrationId、sourceToken、contentId、content；可选 resolution=keep_remote | Applied、Conflict 或已有 Aborted |
| `/v1/migration/abort` | 相同 ID、来源证明和内容 ID | 持久 Aborted，或原 Applied 回执 |
| `/v1/migration/query` | 相同 ID、来源证明和内容 ID | 现有回执或 NotFound；NotFound 不证明已终止 |

云内容为 `{epoch, entries}`，条目沿用框架 moduleId、saveKey、schemaVersion、syncEligible、payload。内容哈希按排序后的长度前缀 SHA-256 计算，字符串长度为 UTF-16 code unit，与 C# 一致。客户端提交代次、旧格式导入凭据、本地主体及恢复记录不作为玩法云档上传。

同一个云 operationId 必须使用相同请求；重试返回原版本，不重复增加版本。冲突结果也记忆，解决冲突须显式使用远端基线和新操作 ID。低于远端 reset epoch 的写入拒绝。

Import 和 Abort 通过数据库事务竞争终态：Abort 先到也创建终止记录；Import 先完成则永久返回 Applied。来源只能消费一次，同一 ID 不能更换来源、目标或内容 hash。默认保留已有云档，不合并余额。keep_remote 是显式放弃匿名数据的选择，消费来源但不改远端数据。生产接入必须替换测试身份签发器，并制定旧本地资产接纳规则；客户端 HMAC 不能替代后端权威。

Unity 云、迁移、普通账号切换和购买协调器已实现并通过回环 HTTP 集成。生产平台登录和商店适配验收仍待完成。

## 参考支付与权威业务协议

测试商店仅供本地验证，`/v1/test/purchases/dispatch|query` 同样要求显式 `--allow-test-login`，且只接受已认证测试账号。目录固定在后端：coins → test.coins.v1，no_ads → test.noads.v1 → remove_ads。不能用这些测试凭据接入生产。

- POST `/v1/test/purchases/dispatch|query`：`{intent}`，响应 Observed/Rejected 和 observation；同 attempt 不可换归属或目录映射。不存在的 Query 写入拒绝墓碑，禁止其后迟到 Dispatch 再扣款。
- GET `/v1/purchases/pending`：当前主体未确认 observation。POST `/v1/purchases/verify`：`{observation}` 返回原归属与商品映射。
- POST `/v1/purchases/fulfill`：`{observation}`，在同一 SQLite 事务中执行归属验证、唯一交易去重、服务端发货和不可变回执。返回 transactionKey/ownerScope/revision/receiptId/snapshot。
- POST `/v1/purchases/confirm`：`{transactionId}` 或 `{observation}`；参考渠道要求服务端已经持久发货。
- GET `/v1/authority`：完整权威镜像。POST `/v1/authority/spend`：`{operationId,baseRevision,action:"buy_life"}`，同事务扣 10 coins 并加 1 life；重复请求返回原结果，旧版本返回 Conflict，禁止客户端指定扣款或奖励数额。

`python3 Tools/verification/verify_cloud_protocol.py` 执行真实 UnityWebRequest→HTTP→SQLite 集成，包括迁移后的购买、服务端已发货但响应丢失、重启补发镜像、确认和消费冲突。测试适配器仅位于 Editor 测试程序集。通用 AuthoritativeOperations、完整镜像退款/撤销核对与丢回执恢复已纳入参考协议；生产验单和真机验收仍待完成。

客户端已接入云同步、匿名迁移、普通登录/退出、购买与 AuthoritativeOperations 的参考 HTTP 协议。后端仍是测试实现；真实 code 交换、商店验单、历史归属核对和跨设备验收未完成。支持范围和待验收项见[发布指南](../../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)，复现入口见[QA 指南](../../Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)。

## 独立进程模拟验收

运行 `python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v` 执行全部 34 项检查，其中 10 项为黑盒 HTTP 场景。每个场景启动独立 loopback 服务和临时 SQLite 数据库，按需终止/重启进程，并通过 HTTP 验证持久状态；不使用真实账号、资金或商店凭据。

新增端点：POST `/v1/session/refresh` 仅轮换当前令牌，保持主体不变；POST `/v1/session/logout` 仅撤销当前会话。POST `/v1/test/purchases/cancel` 为尚未观察到付款的意图记录终态取消；已经观察到的付款仍须恢复处理。POST `/v1/test/purchases/refund` 接受已发货 `no_ads` 订单的 `{observation}`，持久化退款回执并更新全量权威镜像。其他未退款订单仍保有权益；旧发货/退款回执重放不改变当前服务端状态。消耗品退款/负债政策未定义，该测试端点明确拒绝。

仅故障测试时启用 `--allow-test-login --allow-test-faults`。已认证的 cloud/migration/dispatch/fulfill/confirm/spend/refund 支持路由可携带 `X-HCGF-Test-Fault: fail-before-commit`（业务变更前返回 503）或 `drop-after-commit`（SQLite 提交后关闭连接），以及 `X-HCGF-Test-Fault-Id`。同主体、路由、请求体和 ID 仅注入一次，标记跨进程重启保留。未显式开启 fault 开关时请求失败且不修改业务状态。故障注入不属于游戏运行时功能。

`verify_cloud_protocol.py` 在临时服务中开启这些开关；Unity 的购买与消费集成现已经历真正的 HTTP 响应丢失，替代“收到成功响应后抛异常”。两个隔离工程各通过 27 项检查。这证明模拟提供者下的框架协议行为，不等同于生产认证、渠道退款政策或真机验收。
