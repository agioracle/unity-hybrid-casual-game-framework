# HCGF.Sample

English | [简体中文](README.zh-CN.md)

Zero-asset runnable Hybrid-Casual demo demonstrating **Tier 1 Framework v0.2** + **all 5 Tier 2 Game Template Feature Kits** working together end-to-end.

## What It Demonstrates

1. **Composition Root (`SampleLifetimeScope`)**: Subclasses `FrameworkLifetimeScope`, installs `EconomyInstaller`, `MonetizationInstaller`, `LiveOpsInstaller`, `TemplateUIInstaller`, and `DebugToolsInstaller`, and swaps `YooAssetService` with `SampleProceduralAssetService` so no binary prefabs are needed to test.
2. **Home Lobby (`HomeState` / `HomePresenter`)**: R3 reactive bindings for Coins/Gems/Energy, Tap Power upgrades (`UpgradeHeroPowerCommand`), Red-Dot driven 7-Day Check-In with flying coin burst + toast feedback.
3. **Core Loop (`GameplayState` / `GameplayHudPresenter`)**: Pauses background `IPreloadService`, starts Douyin `IGameRecorderService` when available, runs boss tap combat with `CommandHistory` Undo Move.
4. **Result & Hybrid Monetization (`ResultState` / `ResultPopupPresenter`)**: Zero-boxing `OpenAsync<ResultPopupPresenter, LevelOutcomeArgs>`, x3 Rewarded Ad (`ClaimAdRewardCommand`), and NoAds-aware interstitials (`HybridAdsGate`).

## How to Run

1. Open the project in **Unity 2022.3.62f3**.
2. Create an empty scene, add a `GameObject`, attach `HCGF.Sample.SampleLifetimeScope`, and press **Play**.
