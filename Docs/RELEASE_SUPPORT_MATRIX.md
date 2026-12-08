# Release candidate support matrix and contract baseline

This is an evidence boundary, not stable-release approval. No production backend or payment provider has been selected. Production identity, historical order reconciliation, store sandboxes, cross-device and minimum-device acceptance block their promised release scope; relabeling these commitments as experimental does not complete the plan.

## Versions and compositions

Pinned versions: Unity 2022.3.62f3, UniTask 2.5.10, VContainer 1.17.0, YooAsset 2.3.18, R3 NuGet 1.3.1; R3.Unity Git commit `a8d5fb3c2d0afd124223084e94c9e0ee73497510`. `Tools/verify_dependencies.py` checks manifest/lock agreement, full Git hashes, NuGet versions and key asset GUIDs. An upgrade must explain behavioral and serialization impact; updating a baseline alone is not validation.

| Scope | Local evidence | Still required before release |
|---|---|---|
| Core / minimal Bootstrap | Physically trimmed project compiles and boots without UI/Config/Network implementations | Target IL2CPP and device validation |
| IAA | No purchase/login/cloud initialization; trimmed project passes | Production ad configuration/provider and device behavior |
| IAP-only | No ad implementation; separate entitlements and purchases pass | Selected store ownership, recovery, confirmation and refund sandbox |
| LiveOps | No UI dependency; independent composition passes | Game rules and target-device acceptance |
| Hybrid | Local faults and real HTTP/SQLite cloud/migration/purchase/authority integration | Production authentication/backend, devices, historical asset admission and order reconciliation |
| WeChat / Douyin mini games | Separate SDK projects, tests, asset guards, High Stripping exports and IDE interaction | Real-device networking/lifecycle/minimum performance and commercial capabilities |
| Native iOS / Android | Shared kernels and SDK-free compositions; no native release/store acceptance | Toolchains, production SDKs, devices and store sandboxes |
| Subscription auto-renewal | Not an implemented commitment | Separate renewal, grace-period, revocation and platform protocol design |

Product profiles use explicit Installers and installed capabilities' release policies. IAA omits Purchases/Cloud/AccountSession; Hybrid supplies selected adapters; IAP-only omits Ads. `AcceptNewPurchases=false` stops new sales while retaining recovery, entitlements and permanent evidence. Do not remove an implementation with unresolved work or roll back to binaries that ignore scopes, freeze records or newer schemas.

## API, SPI and behavior governance

`Tools/contracts/api-baseline.json` is the **frozen contract 1.0.0 baseline** (see the [freeze record](API_CONTRACT_FREEZE.md)), retaining per-platform public/protected signatures, defaults, enum constants, constraints and inheritance. `Tools/verify_contracts.py --project ...` binds installed assemblies using Unity's actual Roslyn inputs; missing/unresolvable input never passes. It detects removed/changed signatures and new required members on existing SPIs, while allowing independent optional interfaces. Normal checks and CI never update it; `--write-candidate` refuses a frozen baseline.

Fixed consumers and model/ad/identity/cloud adapters live in `Tools/contracts/fixtures/`; a fixed serialized config lives in package `Tests/Fixtures/CompatibilitySettings.asset`. Fault tests cover immediate/delayed completion, cancellation, recovery and notification order; a textual baseline cannot establish behavioral compatibility. From this freeze onward, preserve signatures/defaults, SaveKeys, persisted fields and enum numbers within the same major version. Add optional contracts/installations instead of required third-party SPI members. Breaking changes require a major version, migration instructions and old-data recovery rehearsal.

Rules: HCGF001 threads/blocking; 002 game SDK bypass; 003 direct game PlayerPrefs; 004 discarded critical result; 005 directly identifiable lifecycle navigation; 006 legacy game IAP callbacks; 007 missing typed window arguments. Symbol binding handles aliases and qualified names. Only a same-line `// hcgf-allow HCGFxxx: reason of at least 20 characters` creates a recorded local exemption; no global bypass exists. Editor/tests and legitimate platform adapters have explicit scan scopes; ordinary `Forget` is not banned. Runtime deadlines, Faulted state and retained cleanup handle indirect self-waits; arbitrary call graphs are not statically proven.

## Capacity and performance acceptance budgets

These are candidate targets, not measured device performance. Minimum device models, OS and platform runtime versions are still unspecified, so device budgets cannot be frozen or approved.

| Metric | Candidate budget/rule | Measurement |
|---|---|---|
| Business snapshot | 64 KiB representative synthetic sample; target ≤256 KiB | Serialization/signing/real persistence/peak allocations; permanent order growth needs capacity alerts and backend archival policy |
| Individual stored record | Never exceed selected `SnapshotStoreCapabilities.MaxRecordBytes` | Reject before state installation/channel dispatch; count A/B/import/owner records against total platform quota |
| Synchronous/pause save | Minimum-device p95 ≤20 ms, p99 ≤40 ms | ≥100 actual platform writes; cached readback or Editor averages do not qualify |
| UI/state GC | No extra allocation in warmed routine Tick; macro-transition leases return to baseline | Ten full cycles; pools/scenes/UI/audio/assets and peak memory |
| Shutdown | Drain accepted work; retain ownership on fault | Default FSM exit deadline 10 s, entry 60 s, explicitly configurable; OS termination cannot guarantee async drainage |
| Package/startup | Project main-package target <4 MB; minimum-device cold first-screen target <3 s | Final platform subpackage/CDN output and device timing; raw WASM total size is not main-package size |

Reports must identify platform, source/dependency/tool versions, artifact hashes, device/network, sample count and percentiles. Blocked, NotRun, simulated or internal Mock outputs cannot approve production release.

The source CI runs dependency/config/tool/backend/JS checks on GitHub-hosted Linux. The manual `Unity candidate verification` workflow requires a licensed `hcgf-unity-2022` macOS runner and an SDK-provisioned disposable checkout at the requested clean SHA (`HCGF_VERIFICATION_ROOT`). It refuses pending sync changes; no user Editor is killed or overwritten. Both source and Unity CI have run successfully; see the [freeze record](API_CONTRACT_FREEZE.md). Local developer-tool reports remain separate evidence.

Product mode is represented by explicit composition plus `AcceptNewPurchases`, separately from `ReleaseMockPolicy`: IAA installs ads only; IAP-only installs purchases only; Hybrid installs both and its account/cloud integration. A new mode enum or dynamic plugin manager is unnecessary. Generated game tables now expose copies through their existing query/property names; direct assignment to the old arrays must move to schema sources before release. Explicit free offers set `isFree=true`.
