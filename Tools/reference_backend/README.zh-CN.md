# 本地参考后端（`Tools/reference_backend/`）

[English](README.md)

仅监听本机回环地址的 HTTP + SQLite 协议参考服务（[server.py](server.py)），用于在本地验证 HCGF 云存档同步、游客转账号迁移、权威内购履约、扣费、退款及故障注入下的崩溃恢复。仅依赖 Python 标准库与 SQLite。

## 本地运行

```sh
# 在本机回环地址（127.0.0.1）启动参考服务
python3 Tools/reference_backend/server.py \
  --db /private/tmp/hcgf-reference.sqlite \
  --port 8765 \
  --allow-test-login

# 在另一终端运行全部 34 项 Python 单元与 HTTP 集成测试
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

### 命令行参数

| 参数 | 默认值 | 用途 |
|---|---|---|
| `--db <path>` | 必填 | SQLite 数据库文件路径（WAL 模式，`synchronous=FULL`）。使用同一文件重启可验证跨重启持久化。 |
| `--port <int>` | `8765` | 回环 TCP 端口（`0` 表示自动分配临时端口）。启动时输出 `{"address":["127.0.0.1",<port>],"referenceOnly":true}`。 |
| `--allow-test-login` | 关闭 | 启用 `/v1/test/*` 测试路由（测试登录、测试下单/查询/取消/退款及测试权益吊销）。 |
| `--allow-test-faults` | 关闭 | 在支持的鉴权 POST 路由上启用 `X-HCGF-Test-Fault` 故障注入。 |

## Protocol v1 路由

所有变更均使用 JSON `POST`（请求体上限 1 MiB；云存档与迁移 `content` 上限 700 KiB）。除 `/v1/test/login` 外，所有路由均需携带 `Authorization: Bearer <token>`，每个令牌绑定不可变的 `(gameId, platformId, ownerId)` 作用域。

### 会话、云存档与迁移

| 方法与路由 | 请求 / 说明 | 响应 |
|---|---|---|
| `POST /v1/test/login` | `{gameId, platformId, ownerId, guest?}`（需 `--allow-test-login`） | `{token, scopeId, guest}` |
| `POST /v1/session/refresh` | 轮换当前令牌并保持作用域不变 | `{token, scopeId, guest}` |
| `POST /v1/session/logout` | 仅吊销当前会话令牌 | `{status: "LoggedOut"}` |
| `GET /v1/cloud` | 读取当前令牌作用域的云端文档 | `{scopeId, exists, version, contentId?, content?}` |
| `POST /v1/cloud` | `{operationId, baseVersion, contentId, content}` | `Applied`（`version`）、`Conflict`（`current`）或 `Rejected`（`stale_reset_epoch`） |
| `POST /v1/migration/import` | `{migrationId, sourceToken, contentId, content, resolution?}`（可选 `resolution: "keep_remote"`；仅限同游戏同平台的游客 → 正式账号） | `Applied` 回执、`Conflict`（`remote`）或既有 `Aborted` 标记 |
| `POST /v1/migration/abort` | `{migrationId, sourceToken, contentId}` | 持久化 `Aborted` 标记或既有 `Applied` 回执 |
| `POST /v1/migration/query` | `{migrationId, sourceToken, contentId}` | 既有回执或 `NotFound`（`NotFound` 不能证明迁移已中止） |

云端 `content` 结构为 `{epoch, entries}`，每条记录包含 `moduleId`、`saveKey`、`schemaVersion`（`>= 1`）、`syncEligible`（`true`）、`resetPolicy`（`0` 或 `1`）和 `payload`。`contentId` 按 `saveKey` 排序并使用 UTF-16 长度前缀计算 SHA-256（与框架一致）。

- 相同 `operationId` 的原样重试会返回原始响应（包括已记录的冲突）；修改请求体会返回 `409 operation_id_reused`。
- SQLite 串行化 `import` 与 `abort`：先提交的一方锁定终态。默认不覆盖或合并已有云端数据；`keep_remote` 会丢弃游客数据并一次性消费源游客账号。

### 内购与权威镜像

要求已登录的非游客账号（`guest: false`）。固定测试目录（`catalogVersion: 1`、`storeId: "reference"`、`environment: "test"`）将 `coins` 映射至 `test.coins.v1`（+100 金币），将 `no_ads` 映射至 `test.noads.v1`（权益 `remove_ads`）。

| 方法与路由 | 用途 |
|---|---|
| `POST /v1/test/purchases/dispatch` | 将 `{intent}` 记录为 `Observed` 并生成测试观测凭证（需 `--allow-test-login`）。 |
| `POST /v1/test/purchases/query` | 返回既有尝试状态；若尝试不存在则写入终态 `Rejected`，防止后续延迟扣款（需 `--allow-test-login`）。 |
| `POST /v1/test/purchases/cancel` | 永久取消未观测的意图；无法擦除已 `Observed` 的订单（需 `--allow-test-login`）。 |
| `GET /v1/purchases/pending` | 列出当前账号尚未确认的 `Observed` 观测记录。 |
| `POST /v1/purchases/verify` | 校验 `{observation}` 是否匹配当前账号的已观测尝试。 |
| `POST /v1/purchases/fulfill` | 在单事务中校验归属、按交易键去重、更新权威镜像并持久化履约回执。 |
| `POST /v1/purchases/confirm` | 通过 `{observation}` 或 `{transactionId}` 确认订单；必须先完成履约（否则返回 `409 grant_required_before_confirm`）。 |
| `POST /v1/test/purchases/refund` | 对已履约的 `no_ads` 订单退款并更新镜像（若存在另一笔未退款有效订单则保留 `remove_ads`；拒绝消耗品退款；需 `--allow-test-login`）。 |
| `GET /v1/authority` | 读取 `{ownerScope, revision, snapshot}`（`{coins, lives, entitlements}`）。 |
| `POST /v1/authority/spend` | `{operationId, baseRevision, action: "buy_life"}` — 原子扣除 10 金币并增加 1 条生命；原样重试返回原回执，版本过期返回 `Conflict`。 |
| `POST /v1/test/authority/revoke` | `{entitlementId: "remove_ads"}` — 直接吊销 `remove_ads` 以测试镜像同步（需 `--allow-test-login`）。 |

## 故障注入

使用 `--allow-test-login --allow-test-faults` 启动，并在 `/v1/cloud`、`/v1/migration/import`、`/v1/migration/abort`、`/v1/test/purchases/dispatch`、`/v1/purchases/fulfill`、`/v1/purchases/confirm`、`/v1/authority/spend` 或 `/v1/test/purchases/refund` 请求中携带 `X-HCGF-Test-Fault-Id: <unique-id>` 与 `X-HCGF-Test-Fault`：

- `fail-before-commit`：在写入数据库前返回 HTTP `503`。
- `drop-after-commit`：先提交 SQLite 事务，再直接断开连接而不返回 HTTP 响应。

每组 `(scope, method, path, body, fault-id)` 仅触发一次，且标记跨重启保留。

## 测试与 Unity 协议验证

- **Python 测试套件（34 项）**：[test_protocol.py](test_protocol.py)（15 项）、[test_purchases.py](test_purchases.py)（9 项）与 [test_http_service.py](test_http_service.py)（10 项独立进程 HTTP 与重启测试）。
- **Unity 端到端验证**：`python3 Tools/verification/verify_cloud_protocol.py`（[verify_cloud_protocol.py](../verification/verify_cloud_protocol.py)）会启动开启两项测试标志的临时服务，并在两个隔离的小游戏 SDK 工程中通过真实 `UnityWebRequest` 执行 `HCGF.Tests.ReferenceProtocolValidation.Run`。 无 SDK 时可运行 `python3 Tools/verification/verify_cloud_protocol.py --desktop`，在隔离 Samples 中验证导入、支付和权威扣费提交后断连及恢复。

## 规则

- 切勿将 `server.py` 暴露到回环地址（`127.0.0.1`）之外或通过内网穿透公开，`--allow-test-login` 信任调用方传入的身份。
- 切勿向测试服务提供真实用户凭据、令牌或生产支付凭证。
- 本地参考后端测试仅证明协议状态机正确，不能替代生产鉴权、商店核验或渠道合规检查。详见 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](../../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md) 与 [TESTING.zh-CN.md](../../Docs/TESTING.zh-CN.md)。
