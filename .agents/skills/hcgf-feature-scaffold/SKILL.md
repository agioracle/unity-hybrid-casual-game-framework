---
name: hcgf-feature-scaffold
description: >-
  Scaffolds or refactors vertical game feature slices (Model, Domain Service, Passive View, Presenter,
  Game.Core contracts, and EditMode unit tests) in HCGF projects. Use whenever the user asks to add a
  new gameplay or meta-game feature, UI screen, popup, shop, upgrade, or progression system under Assets/Game/.
---

# HCGF Feature Scaffolding Runbook

Follow this procedure whenever adding or modifying a vertical feature slice under `Assets/Game/Features/<FeatureName>/`.

## 1. Pre-Flight Context Check

1. Read [Docs/CHEATSHEET.md](../../../Docs/CHEATSHEET.md) for `BootOrder`, `UILayer` settings, and built-in `struct` events.
2. Read [Docs/FEATURE_COOKBOOK.md](../../../Docs/FEATURE_COOKBOOK.md) (Recipe 1) for canonical C# templates.

## 2. File Placement & Peer Isolation Rules

- **Directory Layout**:
  - Standard feature (`<= 6` scripts): `Assets/Game/Features/<FeatureName>/Scripts/` + `Prefabs/` (omit `Prefabs/` if logic-only).
  - Shared contracts/events needed by `>= 2` sibling features (e.g., `Home` opening `<FeatureName>`): place interfaces and `readonly struct` events in `Assets/Game/Core/Contracts/` (`Game.Core.asmdef`) and wire navigation in `Assets/Game/Bootstrap/GameFlowNavigator.cs`.
  - **Hard Rule**: Never add `using Game.Features.<OtherSibling>;` inside any file under `Assets/Game/Features/<FeatureName>/` (enforced by `GameEditModeTests.PeerFeatures_HaveZeroCrossSiblingNamespaceReferences`).

## 3. Implementation Checklist (Anti-Overengineering & IL2CPP Safety)

1. **Model (`SaveableModel<TDto>`)**:
   - Declare `[Serializable]` DTO with `public int version = 1;`.
   - Set a globally unique, non-empty `SaveKey` (e.g., `"game.<snake_name>"`).
   - Expose `ReadOnlyReactiveProperty<T>` publicly; keep mutators `internal` and always call `MarkDirty()`.
   - Implement `IDisposable` to dispose owned `ReactiveProperty<T>` fields.
2. **Domain Service**:
   - Write direct interface methods (e.g., `bool TryClaim()`, `UniTask<bool> TryPurchaseAsync(CancellationToken ct)`).
   - **Do NOT** create `XxxCommand` + `XxxCommandHandler` boilerplate unless Undo/Redo (`IUndoableCommand`) or serialized async queuing (`AsyncCommandQueue`) is required.
   - **MANDATORY**: Annotate every parameterized constructor with `[UnityEngine.Scripting.Preserve]` so WebGL `ManagedStrippingLevel.High` never strips it.
   - **NEVER** inject `IObjectResolver` or `IContainerBuilder`.
3. **View (`ViewBase`) & Presenter (`Presenter<TView>` / `Presenter<TView, TArgs>`)**:
   - `ViewBase` holds serialized UI widget fields only (zero service/model references); place HUD/interactive elements inside `UIRoot.CreateSafeAreaContainer` / `SafeAreaFitter`.
   - Annotate `Presenter` constructor with `[UnityEngine.Scripting.Preserve]`.
   - Wire button clicks in `OnBind()` with `.AddTo(Bindings)`; wire model/event subscriptions in `OnOpenAsync` with `.AddTo(OpenBindings)`; pass `OpenToken` to all async calls.
4. **Composition Root (`Assets/Game/Bootstrap/GameLifetimeScope.cs`)**:
   - Register via `builder.RegisterSaveable<TModel>()`, `builder.Register<TService>(Lifetime.Singleton).As<ITService>()`, and `builder.RegisterWindow<TPresenter>(new UIWindowConfig(...))`.

## 4. Mandatory Verification

1. Add an EditMode unit test in `Assets/Game/Tests/Editor/GameEditModeTests.cs` testing model persistence across reload + service edge cases.
2. Run isolated verification using the `hcgf-minigame-verify` skill (`./Tools/sync_isolated_projects.sh` + EditMode tests + `MiniGameAssetValidator`) to confirm `0` test failures, `0` peer-reference violations, and `0` IL2CPP DI stripping errors.
