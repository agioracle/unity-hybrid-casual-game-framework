# Local Reference Backend (`Tools/reference_backend/`)

[简体中文](README.zh-CN.md)

Loopback-only HTTP + SQLite protocol reference server ([server.py](server.py)) for testing HCGF cloud save sync, guest-to-account migration, authoritative purchases, spending, refunds, and fault-injected crash recovery locally. Uses only the Python standard library and SQLite.

## Run locally

```sh
# Start the reference server on loopback (127.0.0.1)
python3 Tools/reference_backend/server.py \
  --db /private/tmp/hcgf-reference.sqlite \
  --port 8765 \
  --allow-test-login

# Run all 34 Python unit & HTTP integration tests in another terminal
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

### CLI flags

| Flag | Default | Purpose |
|---|---|---|
| `--db <path>` | Required | SQLite database file (WAL mode, `synchronous=FULL`). Restart with the same file to test durability across restarts. |
| `--port <int>` | `8765` | Loopback TCP port (`0` picks an ephemeral port). Prints `{"address":["127.0.0.1",<port>],"referenceOnly":true}` on startup. |
| `--allow-test-login` | Off | Enables `/v1/test/*` routes (caller-supplied test login, test purchase dispatch/query/cancel/refund, and test entitlement revocation). |
| `--allow-test-faults` | Off | Enables `X-HCGF-Test-Fault` failure injection on supported authenticated POST routes. |

## Protocol v1 routes

All mutations use `POST` with JSON bodies (max 1 MiB; cloud/migration `content` max 700 KiB). Every route except `/v1/test/login` requires `Authorization: Bearer <token>`, which binds an immutable `(gameId, platformId, ownerId)` scope.

### Session, cloud save, and migration

| Method & Route | Request / Notes | Response |
|---|---|---|
| `POST /v1/test/login` | `{gameId, platformId, ownerId, guest?}` (requires `--allow-test-login`) | `{token, scopeId, guest}` |
| `POST /v1/session/refresh` | Rotates the caller's token while preserving scope | `{token, scopeId, guest}` |
| `POST /v1/session/logout` | Revokes only the caller's token | `{status: "LoggedOut"}` |
| `GET /v1/cloud` | Reads current cloud document for the token scope | `{scopeId, exists, version, contentId?, content?}` |
| `POST /v1/cloud` | `{operationId, baseVersion, contentId, content}` | `Applied` (`version`), `Conflict` (`current`), or `Rejected` (`stale_reset_epoch`) |
| `POST /v1/migration/import` | `{migrationId, sourceToken, contentId, content, resolution?}` (`resolution: "keep_remote"` optional; same game & platform, guest → account only) | `Applied` receipt, `Conflict` (`remote`), or existing `Aborted` marker |
| `POST /v1/migration/abort` | `{migrationId, sourceToken, contentId}` | Durable `Aborted` marker or original `Applied` receipt |
| `POST /v1/migration/query` | `{migrationId, sourceToken, contentId}` | Existing receipt or `NotFound` (never proof of abort) |

Cloud `content` is `{epoch, entries}`, where each entry has `moduleId`, `saveKey`, `schemaVersion` (`>= 1`), `syncEligible` (`true`), `resetPolicy` (`0` or `1`), and `payload`. `contentId` is the UTF-16 length-prefixed SHA-256 sorted by `saveKey` (matching the framework).

- Exact retries of the same `operationId` return the original response (including stored conflicts); changing the body returns `409 operation_id_reused`.
- SQLite serializes `import` and `abort`: whichever commits first fixes the terminal state. Existing remote content is never overwritten or merged; `keep_remote` discards guest data and consumes the guest source once.

### Purchases and authoritative mirror

Requires an authenticated non-guest account (`guest: false`). The fixed test catalog (`catalogVersion: 1`, `storeId: "reference"`, `environment: "test"`) maps `coins` → `test.coins.v1` (+100 coins) and `no_ads` → `test.noads.v1` (entitlement `remove_ads`).

| Method & Route | Purpose |
|---|---|
| `POST /v1/test/purchases/dispatch` | Records `{intent}` as `Observed` with a synthetic observation (`--allow-test-login`). |
| `POST /v1/test/purchases/query` | Returns existing attempt state, or records a terminal `Rejected` marker for an absent intent so a late dispatch cannot charge it (`--allow-test-login`). |
| `POST /v1/test/purchases/cancel` | Permanently cancels an unobserved intent; cannot erase an already `Observed` charge (`--allow-test-login`). |
| `GET /v1/purchases/pending` | Lists unconfirmed `Observed` observations for the caller. |
| `POST /v1/purchases/verify` | Verifies `{observation}` against the owner's observed attempt. |
| `POST /v1/purchases/fulfill` | Atomically checks ownership, deduplicates by transaction key, updates the authoritative mirror, and persists a receipt. |
| `POST /v1/purchases/confirm` | Marks an observed attempt confirmed by `{observation}` or `{transactionId}`; requires an existing grant (`409 grant_required_before_confirm`). |
| `POST /v1/test/purchases/refund` | Refunds a fulfilled `no_ads` order and updates the mirror (retains `remove_ads` if another unrefunded paid order exists; rejects consumables; `--allow-test-login`). |
| `GET /v1/authority` | Reads `{ownerScope, revision, snapshot}` (`{coins, lives, entitlements}`). |
| `POST /v1/authority/spend` | `{operationId, baseRevision, action: "buy_life"}` — atomically deducts 10 coins and adds 1 life; exact retries return the original receipt, stale revisions return `Conflict`. |
| `POST /v1/test/authority/revoke` | `{entitlementId: "remove_ads"}` — revokes `remove_ads` directly for mirror-sync tests (`--allow-test-login`). |

## Fault injection

Start with `--allow-test-login --allow-test-faults` and send `X-HCGF-Test-Fault-Id: <unique-id>` plus `X-HCGF-Test-Fault` on `/v1/cloud`, `/v1/migration/import`, `/v1/migration/abort`, `/v1/test/purchases/dispatch`, `/v1/purchases/fulfill`, `/v1/purchases/confirm`, `/v1/authority/spend`, or `/v1/test/purchases/refund`:

- `fail-before-commit`: returns HTTP `503` before any database write.
- `drop-after-commit`: commits the SQLite transaction, then closes the socket without sending an HTTP response.

Each `(scope, method, path, body, fault-id)` tuple triggers once and persists in SQLite across restarts.

## Tests and Unity protocol verification

- **Python suite (34 tests):** [test_protocol.py](test_protocol.py) (15 tests), [test_purchases.py](test_purchases.py) (9 tests), and [test_http_service.py](test_http_service.py) (10 subprocess HTTP + restart tests).
- **Unity end-to-end runner:** `python3 Tools/verification/verify_cloud_protocol.py` ([verify_cloud_protocol.py](../verification/verify_cloud_protocol.py)) launches a temporary server with both test flags and runs `HCGF.Tests.ReferenceProtocolValidation.Run` over real `UnityWebRequest` on both isolated mini-game SDK projects. Use `python3 Tools/verification/verify_cloud_protocol.py --desktop` without SDKs to test connection loss and recovery after import, fulfillment and authoritative spend commits in an isolated Samples copy.

## Rules

- Never expose `server.py` outside loopback (`127.0.0.1`) or through a tunnel; `--allow-test-login` trusts caller-supplied identities.
- Never supply real user credentials, tokens, or production payment receipts.
- Passing local reference backend checks proves protocol behavior only, not production authentication, store verification, or channel compliance. See [PLATFORM_SDK_AND_RELEASE.md](../../Docs/PLATFORM_SDK_AND_RELEASE.md) and [TESTING.md](../../Docs/TESTING.md).
