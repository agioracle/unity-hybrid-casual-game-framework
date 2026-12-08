---
name: hcgf-minigame-verify
description: >-
  Safely syncs trunk changes into isolated WeChat and Douyin Mini-Game Unity workspaces and executes
  headless Unity 2022.3.62f3 EditMode tests, PlayMode tests, and MiniGameAssetValidator compliance scans.
  Use whenever verifying code changes, running Unity tests from CLI, or preparing WeChat/Douyin exports.
---

# HCGF Isolated Mini-Game Sync & Verification Skill

Unity enforces a single-instance project lock, and WeChat (`WX-WASM-SDK-V2`) + Douyin (`com.bytedance.starksdk`) SDKs must never coexist in the same Unity project. Always run headless CLI verification against `IsolatedProjects/` rather than a trunk directory open in the desktop Unity Editor.

## 1. Check Editor Locks & Sync Isolated Workspaces

1. Run `python3 Tools/verify_minigames.py check`. Never print raw process arguments (Unity Hub can include credentials). Never remove locks or stop user Editors. The runner leaves unowned stale lock files for Unity itself to recover after process and open-file checks.
2. Sync authoritative trunk code (`Packages/com.hcgf.framework`, `Assets/Game`, `Assets/Template`, `Assets/Settings`, `Assets/link.xml`) into the isolated mini-game workspaces using [sync_isolated_projects.sh](../../../Tools/sync_isolated_projects.sh):
   ```bash
   python3 Tools/verify_minigames.py plan-sync --plan /tmp/hcgf-sync.json
   # Review the exact changes, then apply. Changed inputs invalidate the plan.
   python3 Tools/verify_minigames.py apply-sync --plan /tmp/hcgf-sync.json
   ```
   *(This script preserves each workspace's `WX-WASM-SDK-V2`, `WebGLTemplates`, `Packages/com.bytedance.starksdk`, and `MiniGameVerification` suites.)*

## 2. Run EditMode & PlayMode Regression Suites (`Unity 2022.3.62f3`)

Run against `IsolatedProjects/WeChatMiniGame` and/or `IsolatedProjects/DouyinMiniGame` sequentially:

Prefer `python3 Tools/verify_minigames.py test` (both platforms and suites). Use `--target wechat|douyin` or `--suite EditMode|PlayMode` for a narrower check. The runner requires non-empty result XML with all tests passed and preserves per-check JSON and logs. PlayMode fixtures inject temporary storage: do not call global `PlayerPrefs.DeleteAll`.

```bash
UNITY="/Applications/Unity/Hub/Editor/2022.3.62f3/Unity.app/Contents/MacOS/Unity"
PROJ="$PWD/IsolatedProjects/WeChatMiniGame" # or DouyinMiniGame

# 1. EditMode unit tests (Framework + Template + Game + SDK Adapter + Doc Consistency)
"$UNITY" -batchmode -nographics \
  -projectPath "$PROJ" \
  -runTests -testPlatform EditMode \
  -testResults "$PROJ/VerificationLogs/editmode_results.xml" \
  -logFile "$PROJ/VerificationLogs/2_editmode.log"

grep -E "<test-run " "$PROJ/VerificationLogs/editmode_results.xml"

# 2. PlayMode end-to-end integration tests (Boot.unity + Full Hybrid-Casual Loop)
"$UNITY" -batchmode -nographics \
  -projectPath "$PROJ" \
  -runTests -testPlatform PlayMode \
  -testResults "$PROJ/VerificationLogs/playmode_results.xml" \
  -logFile "$PROJ/VerificationLogs/3_playmode.log"

grep -E "<test-run " "$PROJ/VerificationLogs/playmode_results.xml"
```

## 3. Run Pre-Build Asset & IL2CPP Guardrail Scan

Prefer `python3 Tools/verify_minigames.py validate`. It runs the fail-closed batch entry point and checks the completed report, not just the process exit code.

```bash
"$UNITY" -batchmode -nographics -quit \
  -projectPath "$PROJ" \
  -executeMethod HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssetsBatch \
  -logFile "$PROJ/VerificationLogs/validator.log"

grep "\[HCGF Validator\]" -A 10 "$PROJ/VerificationLogs/validator.log"
```

## 4. Pass Criteria

- EditMode & PlayMode XML `<test-run>` lines MUST report `result="Passed"` and `failed="0"`.
- `MiniGameAssetValidator` MUST report `0 error(s)` (note: default `SaveSettings.integritySalt` emits an expected warning on starter preset assets until replaced for a commercial release).
- Detailed troubleshooting: [Docs/TROUBLESHOOTING_AND_QA.md](../../../Docs/TROUBLESHOOTING_AND_QA.md).

## 5. Export for developer-tool acceptance

Run `python3 Tools/verify_minigames.py export` after tests and validation pass. It invokes the existing isolated platform exporters, checks fresh WASM/data artifacts, and records source/exporter/artifact hashes. Missing exporters are Blocked. This exports locally without upload. Refresh each IDE against the recorded output and collect screen plus runtime-log evidence; do not infer interaction success from export success. On the current WeChat Unity canvas, use native window input if CLI touch reports `canvas not found`; do not patch the SDK or canvas ID.
