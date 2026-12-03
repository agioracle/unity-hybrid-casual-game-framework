# HCGF.Template.Debug

English | [简体中文](README.zh-CN.md)

Development- and QA-only GM cheat command registry and performance monitor pill. Compiled to a zero-overhead no-op in Release and Mini-Game production builds (`0 bytes` UI overhead).

## Key Components

- **`IDebugCommandRegistry`**:
  - Domain-decoupled command registration contract (`IDisposable Register(string group, string label, Action action)`).
  - Resolves to `DebugCommandRegistry` under `UNITY_EDITOR || DEVELOPMENT_BUILD`, and to a singleton `NullDebugCommandRegistry` in Release builds so game startup code (`GameEntry`) can register GM actions without `#if` clutter.
- **`GMDebugOverlay`**:
  - Top-left safe-area-aware collapsible pill (`GM | 60 FPS | 42.0 MB`) with scrollable grouped command buttons.
  - Automatically registers `[System] Trigger LowMemory Trim` (`IMemoryPressureService.TrimMemoryAsync(1)`) and `[System] Reset All Saves` (`ISaveService.DeleteAll()`).
- **`DebugToolsInstaller`**: Standalone installer requiring only Tier 1 `HCGF.Save` and `HCGF.Assets` contracts.
