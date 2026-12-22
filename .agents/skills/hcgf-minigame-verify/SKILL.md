---
name: hcgf-minigame-verify
description: Verify WeChat or Douyin Unity WebGL integration in HCGF, review SDK workspace sync, run isolated regressions and inspect local exports. Use for 微信小游戏、抖音小游戏、平台同步、资源检查 or SDK release evidence.
---

# Verify WeChat or Douyin mini-game integration

Read [PLATFORM_SDK_AND_RELEASE.md](../../../Docs/PLATFORM_SDK_AND_RELEASE.md), [TESTING.md](../../../Docs/TESTING.md) and [TROUBLESHOOTING.md](../../../Docs/TROUBLESHOOTING.md). Requires Unity `2022.3.62f3` with WebGL Build Support.

## Hard safety rules

- Never run Unity batchmode against the authoring root, checked-in `Samples/` or any open Unity project.
- Never kill user Unity editors, delete lock files, clear global PlayerPrefs, copy both mini-game SDKs into one project or print raw process arguments.
- Never upload or publish builds as part of verification.

## Steps

### 1. Choose the matching workflow

- **Initialized main game copy**: close target projects, then run **HCGF → Sync to Target Platforms** or:
  ```sh
  python3 Tools/sync_profiles.py --add WeChat   # or Douyin
  ```
  Inspect `.hcgf/last-sync.json` and `TargetPlatforms/{GameName}_{PlatformName}` for `.hcgf-profile.json`, installed SDK, Boot settings preset (matching `Assets/Settings/Platforms/<target>.asset` GUID when present), active scripting defines, effective ad mappings and CDN settings after Boot. Keep base `gameId` and salt unchanged. Run the game's own tests there; never run the framework sample sync on a game.
- **Disposable reference sample**: run from the clean framework root:
  ```sh
  python3 Tools/verification/verify_sample.py --target wechat   # or douyin
  ```
  Add `--sdk-root <parent-of-IsolatedProjects>` if SDK donors live elsewhere, `--export` only when a local package check is requested, and `--keep-project` to retain the temporary project for inspection.
- **Four-platform Create Game regression**: from a clean framework host, use a trusted candidate ZIP and Unity with Android, iOS and WebGL Build Support.
  ```sh
  python3 Tools/verification/verify_four_platforms.py --release-zip /path/to/candidate.zip
  ```
  Add `--android-unity <executable>` for a separate matching Android Editor. Check the closed copies before reopening, including the shared YooAsset collector GUID and platform settings. This regression runs without SDKs. Report it separately from SDK tests.
- **Generated-game SDK regressions**:
  ```sh
  python3 Tools/verification/verify_creation.py --case generated --target wechat   # or douyin
  python3 Tools/verification/verify_creation.py --case workflow
  ```
  Confirm the platform provider initializes and tests exercise the SDK; note missing build support as Blocked.
- **Persistent framework QA workspaces** (`IsolatedProjects/WeChatMiniGame` and `IsolatedProjects/DouyinMiniGame`): use the plan/apply workflow in Step 2.

### 2. Review, sync and test persistent QA workspaces

Run from the repository root. Pass `--target wechat` or `--target douyin` to `check`, `plan-sync`, `test`, `validate` and `export` when checking a single platform (`apply-sync` uses the targets recorded in the plan). Use a unique `--plan` path.

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check --target wechat
python3 "$runner" plan-sync --target wechat --plan /tmp/hcgf-wechat-review.json
```

Review the plan's target, paths, hashes and deletions (`Samples/` supplies game code, settings and `link.xml`; root supplies framework and template code). Pass `--keep-settings` to `plan-sync` when preserving existing local presets and salts. Stop here for review-only requests; if inputs change, regenerate the plan before applying.

Apply the exact reviewed plan and run checks:

```sh
python3 "$runner" apply-sync --plan /tmp/hcgf-wechat-review.json
python3 Tools/verification/verify_dependencies.py
python3 "$runner" test --target wechat
python3 "$runner" validate --target wechat
python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame
```

Substitute `douyin` / `IsolatedProjects/DouyinMiniGame` for Douyin. After all checks pass, run an authorized local export only when requested:

```sh
python3 "$runner" export --target wechat --fresh
```

### 3. Inspect and classify evidence

Check logs and `report.json` under `IsolatedProjects/VerificationLogs` for the current run:
- Require zero exit codes, non-empty test XML with zero failures and zero skips, validator completion with zero errors and passing contract checks.
- For `--fresh` exports, confirm the success marker and newly generated `game.js`, `game.json`, WASM and data files at the reported build path.

## Evidence to report

Report: target platform(s), workflow used, exact commands and log/report paths, test pass/fail/skip counts, validator errors/warnings, export artifact hashes (if exported), and explicit evidence level—separating local simulation, editor/SDK tests, local export, IDE preview, device testing and channel approval. Mark missing prerequisites **Blocked** and unexecuted steps **NotRun**.
