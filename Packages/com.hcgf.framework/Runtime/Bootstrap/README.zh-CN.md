# HCGF.Bootstrap

[English](README.md) | 简体中文

`HCGF.Bootstrap` 仅依赖 Core、UniTask 和 VContainer。`MinimalFrameworkLifetimeScope` 安装 Core 和启动管线；游戏在 `ConfigureGame` 中显式安装所需模块并注册 `IGameEntry`，不需要完整配置资产。`BootSettings` 只包含重试策略。

`BootPipeline` 仅执行已注册的 `IBootStep`，按 Order 排序、同步发布加权进度、按步骤声明重试，最后调用 `IGameEntry`。它不再引用平台、UI 或完整预设。

`Preset/` 的 `HCGF.Bootstrap.Preset` 提供便利的 `FrameworkLifetimeScope` 与 `FrameworkSettings`，安装现有完整模块组合；已有游戏继续覆盖 `ConfigureGame`。两类的命名空间、脚本 GUID 和设置字段保留，引用它们的 asmdef 需增加 `HCGF.Bootstrap.Preset`。直接构造 BootPipeline 的消费者改用 `(steps, bus, new BootSettings(retries, delay), entry)`；此调整发生于契约 1.0 冻结之前，后续变更遵循冻结后的兼容政策。

完整预设显式注册 UI 的 `SafeAreaBootStep`，在平台初始化后（Order 1）绑定安全区，Dispose 时只解除自身绑定。最小组合按需要注册此桥接，或使用 UI 默认的 Screen.safeArea。

物理裁剪时移除完整 Preset、未选实现及其 Editor/Tests/示例引用；保留 Core 和基础 Bootstrap。完整 Editor 工具仍依赖完整预设，不属于最小组合。会话、实际安装能力验证与关闭协调已提供；账号/云迁移按需安装。自定义异步持有者须注册自己的关闭步骤。

## 正常替换作用域

等待 `scope.ShutdownAsync(waitCancellation)`：依次排空启动、FSM、弹窗队列、UI、音频、预加载、对象池和默认场景，再释放容器并销毁根节点。取消仅结束调用方等待，可再次调用继续等待或重试失败清理。排空期间不得销毁根节点。自定义异步持有者须在 Installer 注册关闭步骤。系统杀进程依赖持久化恢复。可选云、账号、迁移和购买 Installer 注册其拥有的关闭步骤；旧原始 KV 云适配器不得绕过快照协调器。

Ready 进度表示启动步骤结束。需要等待首屏时，让入口等待窗口打开并监听 `GameEntryCompletedEvent`。入口异常发布步骤为 `IGameEntry` 的 `BootFailedEvent` 并继续抛出。自定义预设可复用 `SessionPlatformId` 保持平台存储空间稳定。

预设装配根的 `SessionGameId` 默认使用 `Settings.gameId`。仅在独立环境中覆写此属性，例如示例的编辑器沙盒。同一正式游戏必须保持 ID 不变。
