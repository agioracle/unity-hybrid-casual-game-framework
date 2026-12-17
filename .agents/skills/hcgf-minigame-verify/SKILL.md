---
name: hcgf-minigame-verify
description: Verify WeChat or Douyin Unity WebGL integration in HCGF, review SDK workspace sync, run isolated regressions and inspect local exports. Use for 微信小游戏、抖音小游戏、平台同步、资源检查 or SDK release evidence.
---

# Check one SDK per project

Read [platform delivery](../../../Docs/PLATFORM_SDK_AND_RELEASE.md) and [QA](../../../Docs/TROUBLESHOOTING_AND_QA.md). Identify the requested target, project and evidence level. Use Unity 2022.3.62f3 and WebGL Build Support. Never run batchmode against the root, checked-in Samples or an open project. Never remove a lock, stop a user editor or print raw process arguments.

## Pick exactly the relevant workflow

- **Game copy.** Use the initialized main game's `HCGF → Sync to Target Platforms` or `python3 Tools/sync_profiles.py --add WeChat` with the requested platform and closed targets. Sync All refreshes every selected profile. Check `.hcgf/last-sync.json`. Inspect `IsolatedProjects/Profiles/WeChat` or `Douyin` for its marker, SDK, Boot preset and actual defines. If Assets/Settings/Platforms/<target>.asset exists in the main game, verify the target Boot scope references its GUID. Check effective ad mappings and CDN settings after Boot. Keep the base game ID and salt unchanged. Run the game's own tests there. The framework sample sync would replace game content.
- **Temporary reference game.** From the uninitialized framework run `python3 Tools/verification/verify_sample.py --target wechat` or `--target douyin`. Add `--sdk-root <parent-of-IsolatedProjects>` when SDK donors are elsewhere. Use `--export` only for a requested local export check. By default, the runner removes temporary builds and projects. Use `--keep-project` when the output must remain inspectable.
- **New-game regressions.** Use `python3 Tools/verification/verify_creation.py --case generated --target wechat` or select douyin. Use `--case workflow` separately for wizard, reload and sync with both SDK donors. Check that the provider starts and that the tests exercise the SDK. Note missing platform build support.
- **Persistent framework QA.** Use the steps below only for the dedicated `IsolatedProjects/WeChatMiniGame` and `IsolatedProjects/DouyinMiniGame` workspaces. They contain local SDKs and `Assets/MiniGameVerification/Editor` tests and exporters.

## Review before changing persistent workspaces

Run from the repository root. For one target add `--target wechat` or `--target douyin` to the `check`, `plan-sync`, `test`, `validate` and `export` commands. The `apply-sync` command takes its targets from the plan. If the plan includes another target, generate and review a new plan for the requested target. Use a unique plan path.

```sh
runner=Tools/verification/platforms/minigames.py
python3 "$runner" check
python3 "$runner" plan-sync --plan /tmp/hcgf-review.json
```

Inspect the target, paths, hashes and deletions. The game, settings and link.xml come from Samples. Framework and template code come from the root. Generate the plan with `--keep-settings` when preserving existing local presets. For a review-only request stop before applying. Apply only authorized changes using the exact reviewed plan. If inputs change regenerate and review again.

```sh
python3 "$runner" apply-sync --plan /tmp/hcgf-review.json
python3 Tools/verification/verify_dependencies.py
python3 "$runner" test
python3 "$runner" validate
```

Run `python3 Tools/verification/verify_contracts.py --project IsolatedProjects/WeChatMiniGame` after compilation, substituting DouyinMiniGame for Douyin. For an authorized fresh export run `python3 "$runner" export --fresh` after checks pass. Use the retained build path in its report. Do not upload or publish as part of verification.

## Interpret evidence

Inspect logs and report.json under `IsolatedProjects/VerificationLogs` for this run. Require successful exits, nonempty XML with all tests passed, zero skips, validator completion and zero errors. For exports, check the success marker. Check that this run produced new game.js, game.json, WASM and data files. Identify warnings, hashes and remaining gaps. Separate SDK fallback, local export, IDE interaction, device behavior and channel acceptance. Mark missing prerequisites Blocked and skipped work NotRun.
