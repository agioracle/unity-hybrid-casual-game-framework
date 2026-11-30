# HCGF.Template.Debug

[English](README.md) | 简体中文

仅研发与 QA 期生效的 GM 作弊与性能监视浮窗套件。全代码包裹在 `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 下，**Release 与小游戏正式包零包体、零性能开销**。

## 核心组件

- **`DebugToolsInstaller`**：仅在 Editor 与 Development Build 下注册 `GMDebugOverlay`，Release 下编译为空操作。
- **`GMDebugOverlay`**：左上角可折叠状态胶囊（`GM | 60 FPS | 42.0 MB`），展开后支持一键操作：
  - `+500 Coins` / `+10 Energy`（通过 `GrantItemCommand`）
  - `Win Current Level`（通过 `CompleteLevelCommand`）
  - `Trigger LowMemory Trim`（测试 `IMemoryPressureService` 内存清理）
  - `Reset All Saves`（通过 `ISaveService.DeleteAll()`）
