# HCGF.Template.Debug

[简体中文](README.zh-CN.md)

Use `DebugToolsInstaller` for development commands and a performance display. The overlay needs `IPlayerSession`, `ISaveService` and `IMemoryPressureService`. In Create Game, select **Debug tools** explicitly. Account, purchases and cloud save operate without the overlay.

## Register a command

1. Inject `IDebugCommandRegistry` into `GameEntry` or the service that owns the command.
2. Call `IDisposable Register(string group, string label, Action action)`.
3. Dispose the registration when its owner stops.

Under `UNITY_EDITOR || DEVELOPMENT_BUILD`, the installer selects `DebugCommandRegistry`. Release builds use the singleton `NullDebugCommandRegistry`. Game code can register commands without `#if`. Production players and mini-games omit the overlay UI.

## Test memory and reset behavior

`GMDebugOverlay` displays FPS and memory in the upper left of the safe area. For example, `GM | 60 FPS | 42.0 MB` displays the current readings. Expand the display to see command groups.

- `[System] Trigger LowMemory Trim` calls `IMemoryPressureService.TrimMemoryAsync(1)`.
- Use `[System] Reset Progress` only on test saves. It calls `ResetProgress` with the current player scope and reset epoch. Protected records survive. Check recovery status if the commit is unconfirmed.
