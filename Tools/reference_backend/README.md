# Test the backend protocol locally

[简体中文](README.zh-CN.md)

Use Python's standard library and SQLite. The server binds only to loopback. Never expose it through a tunnel. Use a test database and test identities only. Never supply real credentials or payment details.

```sh
python3 Tools/reference_backend/server.py --db /private/tmp/hcgf-reference.sqlite --port 8765 --allow-test-login
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

The first command starts the server and prints the bound address without tokens. Run the tests in another terminal. Restart with the same database to check sessions, receipts and import markers. SQLite commits cloud changes, source consumption and migration receipts together. The server does not expire or remove operation or source proofs.

## Protocol v1

Use JSON and POST for all changes. Except for test login, every request requires `Authorization: Bearer <token>`. Each token identifies one immutable game, platform and owner combination. The server rejects migration between platforms.

| POST route | Request | Result |
|---|---|---|
| `/v1/test/login` | `gameId`, `platformId`, `ownerId` and optional `guest` | Only `--allow-test-login` permits caller-supplied identities. Returns a test token and `scopeId`. |
| `/v1/session/refresh` | Current session | Rotate only this token. Keep the owner scope. |
| `/v1/session/logout` | Current session | Revoke only this session. |
| `/v1/cloud` | `operationId`, `baseVersion`, `contentId`, `content` | `Applied` with a version, `Conflict` with remote content, or `Rejected`. |
| `/v1/migration/import` | `migrationId`, `sourceToken`, `contentId`, `content` and optional `resolution: keep_remote` | An `Applied` receipt, `Conflict` or an existing `Aborted` marker. |
| `/v1/migration/abort` | Original migration ID, source proof and content ID | Durable `Aborted` marker or original `Applied` receipt. |
| `/v1/migration/query` | Original migration ID, source proof and content ID | Existing receipt or `NotFound`. A missing result cannot prove termination. |

GET `/v1/cloud` returns `exists`, `version`, `contentId` and `content` for the token owner. Cloud content uses `{epoch, entries}`. Each entry contains `moduleId`, `saveKey`, `schemaVersion`, `syncEligible` and `payload`. Sort fields as the framework does for SHA-256. Length prefixes count UTF-16 code units. Exclude local generations, format import proofs, host identity and recovery records from gameplay data.

## Replay and conflict rules

- Reuse the exact body with the same cloud operation ID. A retry returns the original version without increasing it. The server also remembers conflicts. Resolve a conflict with a new operation ID and an explicit remote base version. The server rejects older reset epochs.
- SQLite serializes Import and Abort. Abort first creates a permanent marker even without a previous Import. Import first fixes the final Applied receipt. Changing the source, target or hash for one ID fails. A second migration ID or target cannot reuse the source.
- The server preserves existing remote content by default. `keep_remote` discards guest data and consumes the source without merging balances. A production adapter must replace the test issuer and define how to admit old balances. A client HMAC cannot establish server authority.

## Test purchases and spending

The test store requires `--allow-test-login` and an authenticated test account. The catalog maps `coins` to `test.coins.v1` and `no_ads` to `test.noads.v1` with entitlement `remove_ads`. Synthetic receipts cannot prove production purchases.

1. POST `{intent}` to `/v1/test/purchases/dispatch` or `/v1/test/purchases/query`. Check `Observed` or `Rejected` and the observation. An attempt cannot change owner or catalog mapping. Querying a missing attempt records a rejection that blocks a later charge.
2. GET `/v1/purchases/pending` lists unconfirmed observations for this owner. POST `{observation}` to `/v1/purchases/verify` to get the original identity and product mapping.
3. POST `{observation}` to `/v1/purchases/fulfill`. One transaction checks ownership, prevents duplicate grants, delivers the item and saves an immutable receipt. Read `transactionKey`, `ownerScope`, `revision`, `receiptId` and `snapshot`.
4. After the server saves the grant, POST `{transactionId}` or `{observation}` to `/v1/purchases/confirm`.

POST `/v1/test/purchases/cancel` permanently cancels an unobserved intent. An observed charge remains recoverable. POST `{observation}` to `/v1/test/purchases/refund` for a fulfilled `no_ads` order. The server saves the refund receipt and updates the complete mirror. Another valid order keeps the entitlement. Replaying old grants or refunds cannot change current state. The endpoint rejects consumable refunds because no debt policy exists.

GET `/v1/authority` returns the complete mirror. POST `{operationId,baseRevision,action:"buy_life"}` to `/v1/authority/spend`. The server atomically deducts 10 coins and grants 1 life. The client cannot choose either quantity. Exact retries return the original result. Stale revisions return `Conflict`.

## Inject failures and check results

Use `--allow-test-login --allow-test-faults` only in tests. Supported authenticated POST routes cover cloud, migration, dispatch, fulfillment, confirmation, spending and refunds. Supply `X-HCGF-Test-Fault-Id` and one of these fault settings.

- `X-HCGF-Test-Fault: fail-before-commit` returns HTTP 503 before the business change.
- `X-HCGF-Test-Fault: drop-after-commit` closes the socket after the SQLite commit. The HTTP response never reaches the client.

Each owner, route, body and ID combination triggers the fault once. Markers survive restarts. Without the fault flag, these requests fail without changing business data.

Run `python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v` for all 34 checks. The 10 HTTP tests use separate processes and temporary databases. They restart the server as needed and check durable results through HTTP.

`python3 Tools/verification/verify_cloud_protocol.py` enables both flags on a temporary server. The Editor adapter exercises UnityWebRequest, HTTP and SQLite on both isolated SDK projects. Each project passed 27 checks with simulated providers. Coverage includes account switching, cloud sync, migration, later purchases, lost responses, restart recovery, confirmation and spending conflicts. `AuthoritativeOperations` also covers complete mirrors, refunds and revocations.

Production authentication, store acceptance, channel refund policies and device behavior require separate checks. See the [release guide](../../Docs/PLATFORM_SDK_AND_RELEASE.md) and [QA guide](../../Docs/TROUBLESHOOTING_AND_QA.md).
