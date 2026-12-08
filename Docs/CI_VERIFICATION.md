# CI verification and API freeze

[简体中文](CI_VERIFICATION.zh-CN.md)

Source checks run on GitHub-hosted Ubuntu for pushes and pull requests. Unity candidate checks run on a provisioned macOS runner for trusted `main` / `codex/**` pushes or manual dispatch; pull-request code never automatically executes on this runner. Both workflows request read-only repository permissions. A queued job is not a successful run.

## Unity runner preparation

Use a disposable checkout with the exact workflow SHA, Unity 2022.3.62f3 and its existing valid license, Python, and separately installed WeChat/Douyin SDK projects. Export `HCGF_VERIFICATION_ROOT` to the disposable checkout before starting the runner. Do not point it at the developer's active Unity project. Review/apply `verify_minigames.py plan-sync` and confirm a second plan has zero changes. The workflow verifies clean tracked/untracked inputs and the matching SHA before invoking Unity.

For the first run, prefer a repository-scoped **ephemeral** runner with labels `self-hosted,macOS,hcgf-unity-2022`. It accepts one job and unregisters; do not install a persistent system service. Registration credentials stay in the ignored isolated runner directory and must never enter Git, reports or chat. Registering a runner authorizes GitHub jobs to execute as the local OS user; a disposable checkout is workspace isolation, not a security sandbox.

The job runs full EditMode/PlayMode, asset/DI validation, both platform contract checks, real HTTP simulation, physically trimmed module combinations and exports. Reports/XML are uploaded even on failure; databases and bearer-token storage are excluded. The local reference service is started/stopped by the tests. Its HTTP tests include actual process restarts and post-commit socket disconnection.

## Freeze decision

`api-baseline.json` is still a candidate. Its current API content is unchanged by the service simulation work. Normal checks never rewrite it, and `--write-candidate` now refuses a frozen baseline.

Before declaring the public contract frozen, bind the selected commit to successful source and Unity CI runs, retain fixed consumers/adapters/serialized fixtures, and record the contract version, supported source/behavior compatibility and upgrade policy. The user's local-service test scope supplies simulated backend/payment integration evidence; it does not certify a specific real store or identity provider. Device performance and production channel acceptance remain release gates after contract review. A metadata edit alone does not establish a stable release.

Only make successful checks required in branch protection after their exact names and behavior have been verified in GitHub. Avoid requiring a manually provisioned Unity job on every PR without an available runner/provisioning process.
