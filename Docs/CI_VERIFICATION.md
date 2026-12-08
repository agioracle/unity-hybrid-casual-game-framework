# CI verification and API freeze

[简体中文](CI_VERIFICATION.zh-CN.md)

Source checks run on GitHub-hosted Ubuntu for pushes and pull requests. Unity candidate checks run on a provisioned macOS runner by manual dispatch after provisioning the exact requested SHA; pull-request code never automatically executes on this runner. Both workflows request read-only repository permissions. A queued job is not a successful run.

## Unity runner preparation

Use a disposable checkout with the exact workflow SHA, Unity 2022.3.62f3 and its existing valid license, Python, and separately installed WeChat/Douyin SDK projects. Export `HCGF_VERIFICATION_ROOT` to the disposable checkout before starting the runner. Do not point it at the developer's active Unity project. Review/apply `verify_minigames.py plan-sync` and confirm a second plan has zero changes. The workflow verifies clean tracked/untracked inputs and the matching SHA before invoking Unity.

For the first run, prefer a repository-scoped **ephemeral** runner with labels `self-hosted,macOS,hcgf-unity-2022`. It accepts one job and unregisters; do not install a persistent system service. Registration credentials stay in the ignored isolated runner directory and must never enter Git, reports or chat. Registering a runner authorizes GitHub jobs to execute as the local OS user; a disposable checkout is workspace isolation, not a security sandbox.

The job runs full EditMode/PlayMode, asset/DI validation, both platform contract checks, real HTTP simulation, physically trimmed module combinations and exports. Reports/XML are uploaded even on failure; databases and bearer-token storage are excluded. The local reference service is started/stopped by the tests. Its HTTP tests include actual process restarts and post-commit socket disconnection.

Provision the disposable checkout's root `Library/PackageCache` as well as each isolated project cache. The physical-composition runner copies the pinned UniTask, VContainer, test-framework, NUnit, R3.Unity and YooAsset packages from that root cache. An APFS copy from a verified isolated cache is sufficient; do not launch Unity against the active developer project. The first CI attempt exposed this missing prerequisite.

The bootstrap branch temporarily enabled trusted push triggers to run a workflow not yet present on the default branch. After the first verified run, Unity returns to manual dispatch because no persistent runner is installed. GitHub dispatch requires the workflow to exist on the default branch; until merged, the recorded run remains rerunnable. Source CI continues automatically.

## Freeze decision

Public contract 1.0.0 is frozen with unchanged API content. Normal checks never rewrite the baseline, and `--write-candidate` refuses a frozen baseline. See the [freeze record](API_CONTRACT_FREEZE.md) for the commit, CI results, compatibility window and production acceptance boundary.

The verified source job is named `check`; the Unity job is `candidate`. Source CI runs automatically, but a passing run does not imply branch protection is enabled. Repository branch-protection policy is separate from this verification setup. Do not require a manually provisioned Unity job on every PR without an available runner/provisioning process.
