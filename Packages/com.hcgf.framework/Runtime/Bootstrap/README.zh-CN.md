# HCGF.Bootstrap

[English](README.md) | 简体中文

`HCGF.Bootstrap` 仅依赖 Core、UniTask 和 VContainer。`MinimalFrameworkLifetimeScope` 安装 Core 和启动管线；游戏在 `ConfigureGame` 中显式安装所需模块并注册 `IGameEntry`，不需要完整配置资产。`BootSettings` 只包含重试策略。

`BootPipeline` 仅执行已注册的 `IBootStep`，按 Order 排序、同步发布加权进度、按步骤声明重试，最后调用 `IGameEntry`。它不再引用平台、UI 或完整预设。

`Preset/` 的 `HCGF.Bootstrap.Preset` 提供便利的 `FrameworkLifetimeScope` 与 `FrameworkSettings`，安装现有完整模块组合；已有游戏继续覆盖 `ConfigureGame`。两类的命名空间、脚本 GUID 和设置字段保留，引用它们的 asmdef 需增加 `HCGF.Bootstrap.Preset`。直接构造 BootPipeline 的消费者改用 `(steps, bus, new BootSettings(retries, delay), entry)`；这是基线冻结前的接口调整。

完整预设显式注册 UI 的 `SafeAreaBootStep`，在平台初始化后（Order 1）绑定安全区，Dispose 时只解除自身绑定。最小组合按需要注册此桥接，或使用 UI 默认的 Screen.safeArea。

物理裁剪时移除完整 Preset、未选实现及其 Editor/Tests/示例引用；保留 Core 和基础 Bootstrap。完整 Editor 工具仍依赖完整预设，不属于最小组合。模块内部的进一步契约拆分与能力验证仍按 P1-core 推进；本地会话和关闭协调器已实现，迁移与自定义持有者集成仍待完成。

## 正常替换作用域

等待 `scope.ShutdownAsync(waitCancellation)`：依次排空启动、FSM、弹窗队列、UI、音频、预加载、对象池和默认场景，再释放容器并销毁根节点。取消仅结束调用方等待，可再次调用继续等待或重试失败清理。排空期间不得销毁根节点。自定义异步持有者须在 Installer 注册关闭步骤。系统杀进程仍依赖持久化恢复；旧云同步/存档尚未接入新的快照协调流程。
