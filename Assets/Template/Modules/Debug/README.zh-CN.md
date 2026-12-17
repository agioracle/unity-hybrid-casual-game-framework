# HCGF.Template.Debug

[English](README.md)

通过 `DebugToolsInstaller` 添加开发命令与性能显示。面板依赖 `IPlayerSession`、`ISaveService` 和 `IMemoryPressureService`。在 Create Game 中单独勾选 **Debug tools**。账号、内购和云存档均可独立于调试面板运行。

## 注册调试命令

1. 在 `GameEntry` 或负责执行命令的服务中注入 `IDebugCommandRegistry`。
2. 调用 `IDisposable Register(string group, string label, Action action)`。
3. 所属服务停止时释放注册凭据。

满足 `UNITY_EDITOR || DEVELOPMENT_BUILD` 时，安装器使用 `DebugCommandRegistry`。发布构建使用单例 `NullDebugCommandRegistry`。游戏代码可以直接注册命令，无需添加 `#if`。正式应用和小游戏不包含调试界面。

## 测试内存回收与进度重置

`GMDebugOverlay` 在安全区左上角显示帧率和内存占用。例如，`GM | 60 FPS | 42.0 MB` 表示当前帧率为 60 FPS，内存占用为 42.0 MB。展开面板可查看命令分组。

- `[System] Trigger LowMemory Trim` 调用 `IMemoryPressureService.TrimMemoryAsync(1)`。
- 仅对测试存档执行 `[System] Reset Progress`。命令使用当前玩家的存档范围和重置代次调用 `ResetProgress`，只重置允许清除的进度。提交未确认时请先检查恢复状态。
