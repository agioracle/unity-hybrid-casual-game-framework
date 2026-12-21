# Debug kit (HCGF.Template.Debug)

[简体中文](README.zh-CN.md)

Extensible IMGUI GM command overlay with live FPS and allocated-memory readout for Editor and Development Builds. Compiles down to a zero-overhead no-op registry in Release builds.

| | |
|---|---|
| Assembly | `HCGF.Template.Debug` (namespace `HCGF.Template.DebugTools`) |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.md), [HCGF.Assets](../../../../Packages/com.hcgf.framework/Runtime/Assets/README.md), [HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.md), UniTask, VContainer |
| Installed by | `DebugToolsInstaller` / module ID `debug` in **HCGF → Create Game** |

## When to use

Select `debug` when you want an in-game GM command menu and FPS/memory pill during development and QA. It is strictly optional—account, IAP and cloud save do not require it.

## Setup

Register `DebugToolsInstaller` in `ConfigureGame`:

```csharp
new DebugToolsInstaller().Install(builder);
```

- Under `UNITY_EDITOR || DEVELOPMENT_BUILD`, it registers `DebugCommandRegistry` (as `IDebugCommandRegistry`) and `GMDebugOverlay` (`IInitializable, IDisposable`), which requires `ISaveService`, `IPlayerSession` and `IMemoryPressureService`.
- In Release builds (including production mini-game builds), it registers `NullDebugCommandRegistry` as `IDebugCommandRegistry` and creates no overlay `GameObject`.

## Usage

| Type | Purpose |
|---|---|
| `IDebugCommandRegistry` | `IDisposable Register(string group, string label, Action action)` to add a grouped button to the GM menu. |
| `DebugCommandEntry` | Readonly struct storing `Group` (defaults to `"General"`), `Label` and `Callback`. |

Register game-specific GM commands from `GameEntry` or any owning service without `#if` guards, and dispose the returned handles on shutdown:

```csharp
_debugSubs.Add(_debug.Register("Economy", "+1000 Coins", () => _economy.Grant(ItemIds.Coin, 1000, "gm")));
```

Built-in overlay features (Editor and Development Builds only):
- Top-left safe-area pill displaying `GM | <FPS> FPS | <MB> MB`; tap to expand the scrollable command list.
- `[System] Trigger LowMemory Trim` — calls `IMemoryPressureService.TrimMemoryAsync(1)`.
- `[System] Reset Progress` — calls `ISaveService.ResetProgress(session.Current.Scope, save.CommittedSnapshot.epoch)` when loaded and not in recovery.

## Rules

- Always dispose the `IDisposable` handle returned by `Register` when the owning service or feature shuts down so stale delegates are removed.
- Never run `[System] Reset Progress` against a save you want to keep; it resets ordinary progress for the active scope while preserving protected records.
- Keep `IDebugCommandRegistry` calls free of `#if UNITY_EDITOR` boilerplate—`NullDebugCommandRegistry` makes them safe no-ops in Release builds.

## Tests

EditMode coverage lives in `Assets/Template/Tests/Editor/TemplateEditModeTests.cs` (`DebugTools_WorksStandalone_WithoutEconomyOrLiveOps`).
