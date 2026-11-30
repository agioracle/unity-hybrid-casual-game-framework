# HCGF.Template.Debug

English | [简体中文](README.zh-CN.md)

Development-only GM / Cheat & Performance Overlay kit. Wrapped in `#if UNITY_EDITOR || DEVELOPMENT_BUILD` so **Release and Mini-Game production builds incur zero code size and zero runtime overhead**.

## Key Components

- **`DebugToolsInstaller`**: Installs `GMDebugOverlay` in Editor and Development Builds; compiles to a no-op in Release builds.
- **`GMDebugOverlay`**: Top-left collapsible HUD pill (`GM | 60 FPS | 42.0 MB`) expanding into quick QA controls:
  - `+500 Coins` / `+10 Energy` (via `GrantItemCommand`)
  - `Win Current Level` (via `CompleteLevelCommand`)
  - `Trigger LowMemory Trim` (tests `IMemoryPressureService` cache shedding)
  - `Reset All Saves` (via `ISaveService.DeleteAll()`)
