# Play and verify the HCGF reference game

[简体中文](README.zh-CN.md)

Open this folder in Unity 2022.3.62f3. Its [manifest](Packages/manifest.json) resolves the framework and template modules from the parent checkout through local UPM paths. Keep `Samples/` at its current depth. The root can remain uninitialized.

## A short acceptance run

1. Open `Assets/Game/Scenes/Boot.unity` and press Play. From Home enter gameplay, pause and resume, finish a round and return from the result screen. Record the balance before and after the result.
2. Try a hero upgrade, a quest or check-in, the shop and language switching. Check locked and already-claimed states. Restart and verify progress without repeating rewards.
3. Stop Play, keep Boot open and select **HCGF → Samples → Play Local Account and Store**. Exercise no-ads in the shop and the Simulation debug commands for stopping sales, recovery and sync. A normal Play session returns to offline storage.

Use [GameLifetimeScope](Assets/Game/Bootstrap/GameLifetimeScope.cs) to trace registrations and [Features](Assets/Game/Features) for the UI and gameplay. Keep sample-specific policies here. Implement reusable mechanisms in the parent packages. New games start through the [creation wizard](../Docs/QUICKSTART.md).

## Inspect sample prefabs

Stop Play and open Boot. Use **HCGF → Starter → Startup Diagnostics** to inspect the session failure, then **Check Prefabs** to validate addresses and references. To add an entry select the root prefab asset in Project and choose **Bind Selected Prefab**. The tool adds `UI/<prefab-name>` to Starter Prefabs. Register that address and save Boot. These [editor tools](Assets/Game/Editor/StarterPrefabMenu.cs) belong to Samples. For a new game use the [score walkthrough](../Docs/FEATURE_COOKBOOK.md).

## Change and test the sample

Run from the **repository root**. After editing `Samples/Sources/ConfigSource/JSON/` run the first command, then check the generated diff. For read-only verification start with the second command.

```sh
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

The runner copies source inputs into a temporary layout, checks local packages, runs EditMode, PlayMode, the asset validator and contract checks. For platforms follow [SDK setup](../Docs/PLATFORM_SDK_AND_RELEASE.md). Keep SDKs and builds out of this folder.

The local prefab catalog, test accounts, simulated store, local sync and default integrity salt are development choices. Before release replace the relevant integrations and complete [device and channel checks](../Docs/TROUBLESHOOTING_AND_QA.md).
