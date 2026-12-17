# HCGF.Bootstrap

[English](README.md)

根据游戏所需模块选择作用域。

- `MinimalFrameworkLifetimeScope` 安装 Core 和启动管线。`HCGF.Bootstrap` 只依赖 Core、UniTask 和 VContainer。按需显式安装其他模块。在 `ConfigureGame` 中注册 `IGameEntry`，无需完整的设置资源。
- `Preset/` 包含 `FrameworkLifetimeScope` 和 `FrameworkSettings`。使用预设的程序集须在 asmdef 中引用 `HCGF.Bootstrap.Preset`。保留原命名空间、脚本 GUID、序列化字段和 `ConfigureGame` 重写。
- 物理裁剪时保留 Core 和基础 Bootstrap。移除 Preset 与未使用的实现。排除依赖它们的编辑器工具、测试和示例代码。完整编辑器工具依赖预设。

完整预设通过 `InstallConfiguration` 调用 `ConfigInstaller`，同时加载本地表和获取远程参数。Samples 重写该方法，分别安装 `LocalConfigInstaller` 和 `RemoteConfigInstaller`，启动时不拉取远程参数。Create Game 生成的工程重写 `InstallFrameworkModules`，通过 `InstallSelection` 注册选中的服务。注入配置服务前请核对生成的 `SelectionInstaller.cs`。

## 启动顺序与身份

使用 `(steps, bus, new BootSettings(retries, delay), entry)` 构造 `BootPipeline`。这个签名在 1.0 契约冻结前已确定。`BootSettings` 只包含重试策略。管线不依赖平台、UI 或预设。

1. 管线按 `Order` 执行已注册的 `IBootStep`，同步报告加权进度，只重试允许重试的步骤。
2. 完整预设在平台初始化后以顺序值 1 执行 `SafeAreaBootStep`。释放时只移除自己的绑定。最小工程可以注册此步骤或使用 `Screen.safeArea`。
3. `Ready` 表示启动步骤已完成。管线随后调用 `IGameEntry`。检查首屏前等待 `GameEntryCompletedEvent`。入口失败时，管线针对 `IGameEntry` 发布 `BootFailedEvent`，并向调用方传递异常。

自定义预设可复用 `SessionPlatformId` 保持存储命名空间稳定。`SessionGameId` 默认取 `Settings.gameId`。仅在示例编辑器沙箱等隔离环境中重写。未经迁移不得更改生产身份。

## 替换作用域

1. 等待 `scope.ShutdownAsync(waitCancellation)`。协调器等待启动、状态切换、弹窗、界面、音频、预加载、对象池与默认场景的清理工作完成。随后释放容器并销毁根对象。
2. 取消只结束调用方的等待。清理完成前保留根对象。再次调用关闭方法可继续等待或重试失败的清理。强制退出后需从持久数据恢复。

框架支持会话管理，并检查游戏已安装的能力。云存档、账号、迁移和购买安装器分别注册自己的关闭步骤。持有异步任务的自定义服务也必须注册。旧云适配器不能直接写键值来绕过快照协调。
