# Reliability implementation status

Current implementation of the revised r5 plan. **Local implementation, simulated services, actual CI and API contract 1.0 freeze are complete; production/device release acceptance remains open.** The user has confirmed that production backend and payment channels are not selected. Reference protocols, internal builds and developer-tool results are not production acceptance.

## Implementation

| Phase | Implemented | Remaining release gate |
|---|---|---|
| P0 | Frozen API/SPI 1.0, dependency/GUID baselines, support matrix, S01–S70 evidence index, fail-closed runner | Minimum devices/channel scope |
| P1-core | Minimal Bootstrap/full Preset split, explicit modules and selected-provider audit, sessions/readiness/owned shutdown, independent ads/purchases | Production adapters/devices |
| P1-config | Schema generation/check and GUID preservation; atomic publication, old generation on failure, registration freeze, defensive table copies | Actual game data/device budget |
| P2 | A/B snapshots, three commit outcomes, exact candidate recovery, import watermarks, protected records, schema/lifecycle/serialization guards | Device durability/capacity |
| P3-domain | Atomic economy, check-in, quests, upgrade, level, shop, sidebar, ad/share claims | Game-specific policy acceptance |
| P3-life | Generation rentals/custom owner SPI, UI cancellation/argument guard, tracked scenes/Single semantics, FSM deadlines, gameplay compensation/retry | Device resource/shutdown performance |
| P4 | Conditional cloud sync, exact retry, login/switch/logout, frozen guest migration, mutually exclusive terminal receipts and active pointer; reference HTTP adapters | Production auth/backend, platform user switching/cross-device |
| P5 | Durable purchase intent, original owner, permanent dedup, atomic grant/confirmation, shared concurrent recovery; authoritative operations/receipts, full versioned entitlement revocation, legacy-history guards | Verified production channels, recovery/refund sandboxes and historical reconciliation |
| P6 | HCGF001–007 semantic rules, fixed consumers/adapters, actual bilingual cookbook compilation, combinations/protocols/assets, actual CI and contract freeze | CI and contract freeze complete; production/device acceptance remains tracked |
| P7 | Isolated SDK tests, High Stripping exports and developer-tool interaction with hashes | Real devices, minimum-device performance, platform commerce and release acceptance |

Modes use explicit composition plus `AcceptNewPurchases`, independently of `ReleaseMockPolicy`. IAA has no purchase/auth/cloud registration; IAP-only omits ads; Hybrid installs both and account/cloud integration. Disabling intake retains recovery, entitlement reads and receipts. Do not remove modules owning unresolved operations or unreconciled history.

Entitlement schema 5 preserves SaveKey, data and transaction IDs while setting `SyncEligible=false`; ordinary cloud replay cannot restore revoked entitlements. Reset/sync policy changes require a schema upgrade. Unreconciled legacy purchases block intake, replay and guest binding with an explicit readiness/recovery reason.

## Evidence

Paths below are relative to `IsolatedProjects/VerificationLogs/`. JSON/XML preserve original outcomes; missing/failed evidence cannot pass.

| Check | Result | Evidence |
|---|---|---|
| Full Unity EditMode / PlayMode | 213/213 EditMode and 4/4 PlayMode passed per platform | run-1796666251691468000/report.json |
| Assets, constructor preservation, selected composition | 0 errors, 1 starter default-salt warning per platform | run-1796666486383326000/report.json |
| Real UnityWebRequest→HTTP→SQLite | 27 checks per platform passed | protocol-1796699309039023000/report.json |
| Physically trimmed Core / IAA / IAP-only / LiveOps / Hybrid | 4 / 5 / 5 / 5 / 7 passed | combinations-1796666056690427000/report.json |
| API/SPI, semantics, fixed consumer/bilingual examples | 27 compilation units, 0 diagnostics/exemptions | contracts-1796699464752456000/report.json; contracts-1796699469595206000/report.json |
| Python tools / backend transactions / JS bridge | 26 / 34 passed; wx and tt bridge passed | Terminal evidence and corresponding test sources |
| Config/dependencies | No generation drift; 22 packages, 6 NuGet, 4 GUIDs | verify_dependencies.py; export_configs.py --check |
| WASM exports verified in developer tools | Both passed; artifact hashes rechecked after interaction | exports-1796666495168094000/report.json |
| Latest developer-tool interactions | Both Home→Gameplay→Result→Home passed; WeChat attack/pause/resume also verified | ide-final/report.json |
| GitHub source / Unity CI | Both passed; complete Unity attempt 2 passed | [Freeze record](API_CONTRACT_FREEZE.md) |
| Final documentation consistency | Bilingual pairs, skill frontmatter and relative links: 1/1 passed | run-1796701898798725000/report.json |

See [case evidence and boundaries](RELIABILITY_ACCEPTANCE_MATRIX.md) and [support/governance/budgets](RELEASE_SUPPORT_MATRIX.md). Together with CI, this establishes the contract 1.0 regression baseline, not exhaustive proof for every device/channel fault window.

## WeChat interaction

Official CLI authorization and screenshots work. `automation_game_action` cannot locate this Unity canvas (`canvas not found`); no SDK/canvas patch is retained. Native window input using a 1-pixel drag triggers Unity buttons, with fresh screenshot coordinates and visual/window-console verification. This unblocks testing, but does not fix the official CLI locator. Final evidence: ide-final/report.json.

The first WeChat session showed an unresponsive-simulator dialog followed by a blank debugger. Reopening only this test project restored live logs; the repeated full flow showed 0 errors / 17 warnings, unchanged. Douyin console grew from 200 to 227 entries: 27 new info entries, no new warning/error; 10 existing startup/graphics compatibility warnings remain. The Douyin pause attempt occurred after timeout and is not counted as a successful pause. These warnings and actual device graphics compatibility still require device acceptance.

## Remaining tasks and prerequisites

1. Select production auth/cloud/payment channels and implement production adapters against controlled test environments. Verify stable identity from login codes, refreshed credentials, order ownership, recovery/confirmation, refunds/revocation and historical mapping. The reference server permits loopback test identities only and is not a production service.
2. Complete real-environment parts of S30–S40, S62 and S69–S70 with supported accounts/devices. Restrict products to actual channel capabilities; auto-renewing subscriptions are not claimed.
3. Select minimum devices and measure main package/cold start, GC, actual storage p95/p99/capacity, migration and shutdown. Replace starter salts, ad IDs and production configuration. Isolated exporter settings are for internal testing.
4. CI/freeze is complete: source and isolated Unity CI passed, API/SPI contract 1.0.0 is frozen and the branch is pushed; see the [freeze record](API_CONTRACT_FREEZE.md). The first three items continue to track the full plan's production/device release gates.

Missing prerequisites remain Blocked/NotRun; neither mocks nor relabeling promised capabilities as experimental closes the plan.

## Reproduction and history

Review `verify_minigames.py plan-sync` hashes before `apply-sync`, then run `test`, `validate`, `export` only in isolated projects. Protocol, composition and contract runners preserve separate scope/evidence. Never mix SDKs into trunk or clear global player data.

Previous status documents are retained in `docs-before-final/`; historical run/export/protocol directories remain. `run-1796665867035136000` records an incorrect constructor argument in a new test fixture. `run-1796665941624469000` caught a mutable shop-query leak, fixed by returning copies. Earlier `exports-1796650613471809000` failed runtime startup due to empty gameId and is not successful runtime evidence; later versions fix it.

## Local simulated services and CI progress

Per the user's scope, process-level acceptance now covers token rotation/logout, terminal cancellation, order refunds/repurchase, real post-commit disconnects and server-process restart recovery. Backend: 34 checks including 10 black-box HTTP cases; tools: 26 checks; Unity protocol: 27 per platform. API signatures are unchanged; candidate writing now rejects frozen baselines.

GitHub-hosted source CI and the local ephemeral Unity runner have completed successfully. Unity attempt 1 exposed missing root package-cache provisioning; attempt 2 passed the complete workflow after provisioning. The runner automatically unregistered with no persistent service. CI evidence is under `IsolatedProjects/CI/checkout/IsolatedProjects/VerificationLogs/` and in the remote report/XML artifact. See the [freeze record](API_CONTRACT_FREEZE.md) for version/governance and [CI verification](CI_VERIFICATION.md) for preparation.
