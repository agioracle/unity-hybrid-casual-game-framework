# 调试套件（HCGF.Template.Debug）

[English](README.md)

面向 Editor 和 Development Build 的可扩展 IMGUI GM 命令面板，实时显示 FPS 和已分配内存。在 Release 构建中自动退化为零开销空实现。

| | |
|---|---|
| Assembly | `HCGF.Template.Debug`（命名空间 `HCGF.Template.DebugTools`） |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md)、[HCGF.Assets](../../../../Packages/com.hcgf.framework/Runtime/Assets/README.zh-CN.md)、[HCGF.Save](../../../../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)、UniTask、VContainer |
| Installed by | `DebugToolsInstaller` / **HCGF → Create Game** 中的模块 ID `debug` |

## 适用场景

当开发与测试阶段需要游戏内 GM 菜单和 FPS/内存浮窗时勾选 `debug`。该套件完全可选——账号、内购和云存档均不依赖它。

## 安装与配置

在 `ConfigureGame` 中注册 `DebugToolsInstaller`：

```csharp
new DebugToolsInstaller().Install(builder);
```

- 在 `UNITY_EDITOR || DEVELOPMENT_BUILD` 下，安装器注册 `DebugCommandRegistry`（作为 `IDebugCommandRegistry`）以及 `GMDebugOverlay`（`IInitializable, IDisposable`），后者依赖 `ISaveService`、`IPlayerSession` 和 `IMemoryPressureService`。
- 在 Release 构建（包括正式小游戏包）中，安装器仅注册 `NullDebugCommandRegistry` 作为 `IDebugCommandRegistry`，不创建任何面板 `GameObject`。

## 用法

| 类型 | 用途 |
|---|---|
| `IDebugCommandRegistry` | 提供 `IDisposable Register(string group, string label, Action action)`，向 GM 菜单添加分组按钮。 |
| `DebugCommandEntry` | 只读结构，保存 `Group`（默认 `"General"`）、`Label` 和 `Callback`。 |

在 `GameEntry` 或所属服务中直接注册游戏 GM 命令，无需 `#if` 宏，并在停用时释放返回的句柄：

```csharp
_debugSubs.Add(_debug.Register("Economy", "+1000 Coins", () => _economy.Grant(ItemIds.Coin, 1000, "gm")));
```

内置面板功能（仅 Editor 和 Development Build）：
- 安全区左上角浮标显示 `GM | <FPS> FPS | <MB> MB`，点击展开可滚动的命令列表。
- `[System] Trigger LowMemory Trim` — 调用 `IMemoryPressureService.TrimMemoryAsync(1)`。
- `[System] Reset Progress` — 在存档已加载且未处于恢复状态时，调用 `ISaveService.ResetProgress(session.Current.Scope, save.CommittedSnapshot.epoch)`。

## 规则

- 所属服务或功能停用时，务必 `Dispose` `Register` 返回的 `IDisposable` 句柄，避免残留失效委托。
- 仅在测试存档上使用 `[System] Reset Progress`；它会重置当前作用域下的普通进度并保留受保护记录。
- 注册命令时无需包裹 `#if UNITY_EDITOR`，Release 构建中的 `NullDebugCommandRegistry` 会将其安全处理为空操作。

## 测试

EditMode 测试位于 `Assets/Template/Tests/Editor/TemplateEditModeTests.cs`（`DebugTools_WorksStandalone_WithoutEconomyOrLiveOps`）。
