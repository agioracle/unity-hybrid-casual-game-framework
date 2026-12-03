# HCGF.Template.Debug

[English](README.md) | 简体中文

仅研发与 QA 测试期生效的可扩展 GM 命令注册表与性能监视浮窗套件。在 Release 与小游戏正式包中自动退化为零开销空实现（`0` 字节 UI 包体开销）。

## 核心组件

- **`IDebugCommandRegistry`**：
  - 与具体业务完全解耦的 GM 命令注册契约（`IDisposable Register(string group, string label, Action action)`）。
  - 在 `UNITY_EDITOR || DEVELOPMENT_BUILD` 下激活 `DebugCommandRegistry`，在 Release 构建下自动切换为 `NullDebugCommandRegistry`，业务入口（如 `GameEntry`）可直接注册作弊命令而无需到处编写 `#if` 宏。
- **`GMDebugOverlay`**：
  - 自动避让刘海/安全区的左上角可折叠胶囊（`GM | 60 FPS | 42.0 MB`），展开后按分组滚动展示所有 GM 按钮。
  - 默认内置 `[System] Trigger LowMemory Trim`（模拟小游戏低内存强制回收）与 `[System] Reset All Saves`（一键清空并重载全部存档）。
- **`DebugToolsInstaller`**：独立安装器，不依赖经济或活动套件。
