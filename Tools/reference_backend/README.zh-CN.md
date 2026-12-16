# 在本机测试后端协议

[English](README.md)

本机服务使用 Python 标准库和 SQLite，只监听回环地址。禁止通过隧道对外开放。仅使用测试数据库和测试身份。不要提供真实凭证或支付信息。

```sh
python3 Tools/reference_backend/server.py --db /private/tmp/hcgf-reference.sqlite --port 8765 --allow-test-login
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

第一条命令启动服务，只打印监听地址，不打印令牌。在另一终端执行测试。重启时使用同一数据库，检查会话、回执和导入标记。SQLite 在同一事务中提交云端变更、来源消耗和迁移回执。服务不会自动过期或清理操作凭据和来源凭据。

## 协议 v1

所有写请求均使用 POST 和 JSON。除测试登录外，每个请求都必须携带 `Authorization: Bearer <token>`。每个令牌绑定固定的游戏、平台和主体组合。服务拒绝跨平台迁移。

| POST 路径 | 请求 | 结果 |
|---|---|---|
| `/v1/test/login` | `gameId`、`platformId`、`ownerId`，可选 `guest` | 仅启用 `--allow-test-login` 时接受调用方指定的身份。返回测试令牌和 `scopeId`。 |
| `/v1/session/refresh` | 当前会话 | 只轮换当前令牌，保留主体作用域。 |
| `/v1/session/logout` | 当前会话 | 只撤销当前会话。 |
| `/v1/cloud` | `operationId`、`baseVersion`、`contentId`、`content` | `Applied` 返回版本，`Conflict` 返回远端内容，或返回 `Rejected`。 |
| `/v1/migration/import` | `migrationId`、`sourceToken`、`contentId`、`content`，可选 `resolution: keep_remote` | `Applied` 回执、`Conflict` 或已有的 `Aborted` 标记。 |
| `/v1/migration/abort` | 原迁移 ID、来源凭据和内容 ID | 持久的 `Aborted` 标记或原 `Applied` 回执。 |
| `/v1/migration/query` | 原迁移 ID、来源凭据和内容 ID | 现有回执或 `NotFound`。未找到不能证明操作已终止。 |

GET `/v1/cloud` 返回令牌所属主体的 `exists`、`version`、`contentId` 和 `content`。云端内容使用 `{epoch, entries}`。每条记录包含 `moduleId`、`saveKey`、`schemaVersion`、`syncEligible` 和 `payload`。按框架的排序规则计算 SHA-256，长度前缀使用 UTF-16 码元数。不得将本地提交代次、格式导入凭据、宿主身份和恢复记录作为游戏进度上传。

## 重放与冲突规则

- 同一云操作 ID 必须使用完全相同的请求体。重试返回原版本，不递增版本。服务也会记录冲突。解决冲突时使用新的操作 ID 并明确指定远端基准版本。服务拒绝更早的重置代次。
- SQLite 串行处理导入和中止。中止先到时，即使没有导入记录也会写入永久标记。导入先成功时，最终结果固定为 Applied 回执。同一 ID 不能更换来源、目标或哈希。更换迁移 ID 或目标也不能再次使用该来源。
- 服务默认保留已有远端数据。`keep_remote` 表示放弃游客数据并消耗来源，不合并余额。生产适配器必须替换测试身份签发方，并明确是否及如何接纳历史余额。客户端 HMAC 不能代替服务器核验。

## 测试购买与扣费

测试商店要求启用 `--allow-test-login` 并使用已认证的测试账号。目录将 `coins` 映射到 `test.coins.v1`，将 `no_ads` 映射到 `test.noads.v1`，后者对应权益 `remove_ads`。模拟回执不能证明生产环境中的购买。

1. 向 `/v1/test/purchases/dispatch` 或 `/v1/test/purchases/query` 提交 POST 请求 `{intent}`。检查 `Observed` 或 `Rejected` 及观察记录。同一次尝试不能更换主体或商品映射。查询不存在的尝试会记录拒绝结果，阻止迟到的扣款。
2. GET `/v1/purchases/pending` 列出当前主体未确认的观察记录。向 `/v1/purchases/verify` 提交 POST 请求 `{observation}`，获取原始身份和商品映射。
3. 向 `/v1/purchases/fulfill` 提交 POST 请求 `{observation}`。服务在同一事务中核对归属、防止重复发货、交付商品并保存不可变回执。读取 `transactionKey`、`ownerScope`、`revision`、`receiptId` 和 `snapshot`。
4. 服务器持久保存发货记录后，向 `/v1/purchases/confirm` 提交 POST 请求 `{transactionId}` 或 `{observation}`。

POST `/v1/test/purchases/cancel` 对未观察到扣款的意图写入最终取消结果。已观察到的扣款仍可恢复。对已履约的 `no_ads` 订单，向 `/v1/test/purchases/refund` 提交 POST 请求 `{observation}`。服务保存退款回执并更新完整镜像。若还有其他未退款的有效订单，则保留权益。重放旧发货或退款不能改变当前状态。消耗品退款与欠款策略尚未定义，此接口拒绝此类请求。

GET `/v1/authority` 返回完整权威镜像。向 `/v1/authority/spend` 提交 POST 请求 `{operationId,baseRevision,action:"buy_life"}`。服务器在同一事务内扣除 10 枚金币并增加 1 条生命。客户端不能指定数量。原样重试返回首次结果，版本过期返回 `Conflict`。

## 注入故障并检查结果

仅在测试时使用 `--allow-test-login --allow-test-faults`。受支持的已认证 POST 路径包括云存档、迁移、购买派发、履约、确认、扣费和退款。传入 `X-HCGF-Test-Fault-Id` 与下面一种故障设置。

- `X-HCGF-Test-Fault: fail-before-commit` 在业务变更前返回 HTTP 503。
- `X-HCGF-Test-Fault: drop-after-commit` 在 SQLite 提交后关闭连接，客户端收不到 HTTP 响应。

每组主体、路径、请求体和 ID 只触发一次故障。重启后标记仍然有效。未启用故障开关时，此类请求失败且不改变业务数据。

运行 `python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v` 执行全部 34 项检查。其中 10 项 HTTP 测试使用独立进程和临时数据库，按需重启服务并通过 HTTP 检查持久化结果。

`python3 Tools/verification/verify_cloud_protocol.py` 在临时服务中启用两个测试开关。编辑器测试适配器在两个隔离 SDK 工程中通过 UnityWebRequest、HTTP 和 SQLite 验证协议。两个工程使用模拟服务各通过 27 项检查。覆盖切号、云同步、迁移、迁移后购买、响应丢失、重启恢复、确认与扣费冲突。`AuthoritativeOperations` 还覆盖完整镜像、退款与撤销。

生产认证、商店验收、渠道退款策略与真机行为需单独验证。参阅[发布指南](../../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)和[验证指南](../../Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)。
