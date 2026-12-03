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

1. Check whether any Unity process holds a lock on the target isolated directory:
   `ps aux | grep -i "[U]nity" || true`
2. Sync authoritative trunk code (`Packages/com.hcgf.framework`, `Assets/Game`, `Assets/Template`, `Assets/Settings`, `Assets/link.xml`) into the isolated mini-game workspaces using [sync_isolated_projects.sh](../../../Tools/sync_isolated_projects.sh):
   ```bash
   ./Tools/sync_isolated_projects.sh all
   ```
   *(This script preserves each workspace's `WX-WASM-SDK-V2`, `WebGLTemplates`, `Packages/com.bytedance.starksdk`, and `MiniGameVerification` suites.)*

## 2. Run EditMode & PlayMode Regression Suites (`Unity 2022.3.62f3`)

Run against `IsolatedProjects/WeChatMiniGame` and/or `IsolatedProjects/DouyinMiniGame` sequentially:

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

```bash
"$UNITY" -batchmode -nographics -quit \
  -projectPath "$PROJ" \
  -executeMethod HCGF.Editor.MiniGameAssetValidator.ValidateProjectAssets \
  -logFile "$PROJ/VerificationLogs/validator.log"

grep "\[HCGF Validator\]" -A 10 "$PROJ/VerificationLogs/validator.log"
```

## 4. Pass Criteria

- EditMode & PlayMode XML `<test-run>` lines MUST report `result="Passed"` and `failed="0"`.
- `MiniGameAssetValidator` MUST report `0 error(s)` (note: default `SaveSettings.integritySalt` emits an expected warning on starter preset assets until replaced for a commercial release).
- Detailed troubleshooting: [Docs/TROUBLESHOOTING_AND_QA.md](../../../Docs/TROUBLESHOOTING_AND_QA.md).
