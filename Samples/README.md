# Play and test the HCGF reference game

[简体中文](README.zh-CN.md)

Open `Samples/` directly in Unity 2022.3.62f3. Leave the framework root uninitialized. Keep the folder in its original location. The [package manifest](Packages/manifest.json) uses relative UPM paths to load the framework and template kits from the parent checkout.

The sample overrides `GameLifetimeScope.InstallConfiguration` to install both services separately. Boot loads only local tables. Use **LiveOps → Toggle A/B RemoteCfg** in the debug panel to change energy cost and the ad reward multiplier. These overrides stay in memory and use no remote backend.

## A short acceptance run

1. Open `Assets/Game/Scenes/Boot.unity` and press Play. Start a round from Home. Pause, resume and finish the round. Record the balance before and after settlement. Return to Home.
2. Try a hero upgrade, a quest or check-in, the shop and language switching. Check locked and already-claimed states. Restart the game. Check that progress persists and that the game grants no duplicate rewards.
3. Stop Play, keep Boot open and select **HCGF → Samples → Play Local Account and Store**. Exercise no-ads in the shop and the Simulation debug commands for stopping sales, recovery and sync. A normal Play session returns to offline storage.

Use [GameLifetimeScope](Assets/Game/Bootstrap/GameLifetimeScope.cs) to trace registrations and [Features](Assets/Game/Features) for the UI and gameplay. Keep sample-specific policies here. Implement reusable mechanisms in the parent packages. New games start through the [creation wizard](../Docs/QUICKSTART.md).

## Inspect sample prefabs

Stop Play and open Boot. Open **HCGF → Starter → Startup Diagnostics** to inspect startup errors for this editor session. Select **Check Prefabs** to check addresses and references.

To add a prefab, select its root asset in the Project window. Choose **Bind Selected Prefab**. The tool adds `UI/<prefab-name>` to Starter Prefabs. Register the same address for the window and save Boot. These [editor tools](Assets/Game/Editor/StarterPrefabMenu.cs) belong to Samples. For a new game, follow the [score tutorial](../Docs/FEATURE_COOKBOOK.md).

## Change and test the sample

Run from the **repository root**. After editing `Samples/Sources/ConfigSource/JSON/` run the first command, then check the generated diff. For read-only verification start with the second command.

```sh
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

The runner copies source inputs into a temporary layout, checks local packages, runs EditMode, PlayMode, the asset validator and contract checks. For platforms follow [SDK setup](../Docs/PLATFORM_SDK_AND_RELEASE.md). Keep SDKs and builds out of this folder.

The local prefab catalog, test accounts, simulated store, local sync and default integrity salt are development choices. Before release replace the relevant integrations and complete [device and channel checks](../Docs/TROUBLESHOOTING_AND_QA.md).
