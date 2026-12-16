# Local reference backend

This is a runnable protocol/fault-test reference, not a production identity, cloud or payment provider. Python standard library and SQLite suffice. Test identities accept caller-supplied owner IDs only through the explicitly enabled test endpoint. The server always binds to loopback; do not expose it through a tunnel or use real account credentials.

```sh
python3 Tools/reference_backend/server.py --db /private/tmp/hcgf-reference.sqlite --port 8765 --allow-test-login
python3 -m unittest discover -s Tools/reference_backend -p 'test_*.py' -v
```

Only test database paths should be used. Startup prints the bound address, never tokens. Restart with the same database to verify durable sessions, receipts and import tombstones. SQLite commits cloud changes, source consumption and migration receipts in the same transaction. No retention/expiry cleanup is applied to operation or source proofs.

## Protocol v1

All mutations use POST with JSON. Except the opt-in test login, every route requires `Authorization: Bearer <token>`. Tokens belong to an immutable game/platform/owner tuple. Cross-platform migration is rejected. GET `/v1/cloud` returns `exists`, `version`, `contentId`, `content` for that token's owner.

| Endpoint | Request | Result |
|---|---|---|
| `/v1/test/login` | `gameId`, `platformId`, `ownerId`, optional `guest` | Test token and `scopeId`; unavailable unless explicitly enabled |
| `/v1/cloud` | `operationId`, `baseVersion`, `contentId`, `content` | Applied with version, Conflict with remote content, or Rejected |
| `/v1/migration/import` | `migrationId`, `sourceToken`, `contentId`, `content`, optional `resolution: keep_remote` | Applied receipt, Conflict, or an existing Aborted tombstone |
| `/v1/migration/abort` | Same migration ID, source proof and content ID | Durable Aborted, or the original Applied receipt |
| `/v1/migration/query` | Same migration ID, source proof and content ID | Existing receipt or NotFound; NotFound never proves termination |

Cloud content is `{epoch, entries}`. Entries use the framework snapshot fields (`moduleId`, `saveKey`, `schemaVersion`, `syncEligible`, `payload`). Hashing matches the framework's sorted, length-prefixed SHA-256 content identity; lengths are UTF-16 code units. Local commit generation, format-import proofs, host identity and local recovery records are not sent as cloud gameplay state.

The same cloud operation ID must repeat exactly the same body. A successful retry returns the original version without incrementing it. Conflict is also remembered; resolution uses a new operation ID and an explicit remote base version. A lower reset epoch is rejected.

Import and Abort are serialized database transactions. Abort arriving first creates a tombstone even without an earlier Import. Import arriving first permanently owns the terminal Applied receipt. A source can be consumed only once; different account targets or migration IDs cannot import it again. Changed source/target/hash under the same ID is rejected. Existing remote content is preserved by default. `keep_remote` is an explicit discard-of-guest-data decision and consumes that source without merging balances. A production adapter must replace the test issuer and decide whether/how to admit historical local balances; client HMAC is not server authority.

Client cloud, migration, account switching and purchase coordinators are implemented and exercised over real loopback HTTP. Production platform authentication and store acceptance remain pending.

## Reference purchases and authoritative business operations

The test store is local-only: `/v1/test/purchases/dispatch|query` also requires explicit `--allow-test-login` and an authenticated test account. The backend fixes the catalog: coins → test.coins.v1; no_ads → test.noads.v1 → remove_ads. These synthetic receipts are never production evidence.

- POST `/v1/test/purchases/dispatch|query`: `{intent}` returns Observed/Rejected and observation. Reusing an attempt cannot change owner or catalog mapping. Querying an absent attempt writes a rejection tombstone, preventing a later dispatch from charging it.
- GET `/v1/purchases/pending`: unconfirmed observations for the owner. POST `/v1/purchases/verify`: `{observation}` returns original identity and product mapping.
- POST `/v1/purchases/fulfill`: `{observation}` performs owner verification, unique transaction dedup, server grant and immutable receipt in one SQLite transaction. Returns transactionKey/ownerScope/revision/receiptId/snapshot.
- POST `/v1/purchases/confirm`: `{transactionId}` or `{observation}`; this reference channel requires a durable server grant.
- GET `/v1/authority`: complete authoritative mirror. POST `/v1/authority/spend`: `{operationId,baseRevision,action:"buy_life"}` atomically spends 10 coins and grants 1 life. Exact retries return the original result; stale revisions return Conflict. The client cannot choose grant/cost quantities.

`python3 Tools/verification/verify_cloud_protocol.py` runs real UnityWebRequest→HTTP→SQLite integration including post-migration purchases, lost responses after server fulfillment, restart mirror recovery, confirmation and spend conflicts. Its adapter exists only in the Editor test assembly. Reusable AuthoritativeOperations, complete-mirror refund/revocation reconciliation and lost-response recovery are covered by the reference protocol. Production verification and device acceptance remain pending.

See the [release guide](../../Docs/PLATFORM_SDK_AND_RELEASE.md) for support scope and open gates, and the [QA guide](../../Docs/TROUBLESHOOTING_AND_QA.md) for reproduction commands.

## Process-level simulation acceptance

Run `python3 -m unittest discover -s Tools/reference_backend -p 'test*.py' -v` for all 34 checks, including 10 black-box HTTP cases. Each black-box case starts a separate loopback server with a temporary SQLite database, kills/restarts the process where required, and asserts durable state through HTTP. No real accounts, money or store credentials are used.

Additional endpoints: POST `/v1/session/refresh` rotates only the current token while retaining owner scope; POST `/v1/session/logout` revokes only that session. POST `/v1/test/purchases/cancel` writes a terminal cancellation for an unobserved intent; an already observed charge stays recoverable. POST `/v1/test/purchases/refund` accepts `{observation}` for a fulfilled `no_ads` order, persists a refund receipt and updates the complete authority projection. Another unrefunded order keeps the entitlement; replaying an old grant/refund cannot change current server state. Consumable refund/debt policy is deliberately unspecified and rejected by this test endpoint.

For fault tests only, start with both `--allow-test-login --allow-test-faults`. Authenticated POSTs to the supported cloud/migration/dispatch/fulfill/confirm/spend/refund routes accept `X-HCGF-Test-Fault: fail-before-commit` (503 before business mutation) or `drop-after-commit` (close the socket after the SQLite commit), plus `X-HCGF-Test-Fault-Id`. Faults fire once per owner, route, body and ID; markers survive restart. Without the explicit fault flag, fault requests fail without changing business state. Fault injection is not a runtime game feature.

`verify_cloud_protocol.py` enables these flags on its ephemeral service. Unity's purchase/spend integration now experiences actual lost HTTP responses rather than an exception thrown after receiving a successful response. Both isolated projects pass 27 checks against this service. This validates the framework protocol under simulated providers, not production authentication, channel refund policy or real-device behavior.
