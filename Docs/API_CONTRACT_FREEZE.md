# API contract 1.0 freeze record

Date: 2026-12-08 (Asia/Shanghai). Public API/SPI contract **1.0.0 is frozen**; the package remains 0.2.0. This records the compatibility commitment, not production approval, package publication or a branch merge.

- Validated implementation: `1c5f80b10ae0e6c65cd1c0af980e16ca01390414`, branch `codex/reliability-ci`.
- [Source CI](https://github.com/agioracle/unity-hybrid-casual-game-framework/actions/runs/47977644988) passed; [Unity CI](https://github.com/agioracle/unity-hybrid-casual-game-framework/actions/runs/47977645047) attempt 2 passed, including 213 EditMode, 4 PlayMode and 27 HTTP protocol checks per platform, asset/DI checks, both contract checks, five physical module compositions and High Stripping exports.
- 1907 API entries. SHA-256 of entries in recorded order, LF joined with a final LF and UTF-8 encoded: `3212d2ab2a8a6b08c396c59f34ad675710cc4a0b085014b29d7df38ee47e9622`. The freeze changes metadata and documentation only; no API entry changes.
- Attempt 1 failed because the disposable checkout lacked its root PackageCache. After provisioning pinned packages, the complete workflow passed. Failure evidence is retained, not counted as success. The ephemeral runner automatically unregistered; no persistent service was installed.

## Compatibility commitment and support window

Throughout contract 1.x, retain inventoried public/protected signatures, named parameters, defaults, enum values and extension obligations, plus fixed consumers, adapters, models and serialized fixtures. The support window covers the entire 1.x contract series: subsequent 1.x implementations must keep validating the fixed 1.0 fixtures. Pre-freeze development snapshots and independent binary-plugin ABI compatibility are not promised. See the [support matrix](RELEASE_SUPPORT_MATRIX.md) for Unity/dependency versions and platform evidence.

Add capabilities through separate optional interfaces or explicit Installers, without adding required members to existing third-party SPIs. Preserve success/failure/cancellation, owned-operation recovery, notification order, SaveKeys and persisted-data semantics. Field/schema changes require old-data migration tests; ordinary cloud state must not replace commercial entitlements.

Normal checks never rewrite the baseline; `--write-candidate` rejects frozen baselines. Do not rewrite the baseline or fixed fixtures to conceal regressions. A necessary breaking change requires a new major contract, migration/rollback boundaries and old-data recovery rehearsal, retaining the previous baseline and adapter regression fixtures. Textual API checks do not replace behavior tests.

## Acceptance boundary

The user's requested local simulated identity/cloud/payment services supply this integration scope. The 34 backend tests, including 10 independent-process HTTP scenarios, cover real disconnects, restart, ownership, refunds and idempotent recovery. This supports the framework contract freeze, not certification of a production service or store.

Production identity/verification, real channel sandboxes, historical-order admission, cross-device and minimum-device performance, and native release builds still require their own environments. Outstanding acceptance remains in the [implementation status](RELIABILITY_IMPLEMENTATION_STATUS.md) and [scenario matrix](RELIABILITY_ACCEPTANCE_MATRIX.md). No production release, complete device acceptance or main-branch merge is claimed.
