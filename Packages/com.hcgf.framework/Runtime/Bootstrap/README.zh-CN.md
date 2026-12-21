# HCGF.Bootstrap

[English](README.md)

Bootstrap 提供根级 VContainer `LifetimeScope`、按序执行的异步启动管线 `BootPipeline`，以及面向 `Boot.unity` 装配全部内置框架模块的可选预设（`FrameworkLifetimeScope` 与 `FrameworkSettings`）。

| | |
|---|---|
| 程序集 | `HCGF.Bootstrap`（最小化核心与启动）与 `HCGF.Bootstrap.Preset`（完整模块预设，位于 `Preset/`）；两者均使用命名空间 `HCGF.Bootstrap` |
| 依赖 | `HCGF.Bootstrap`：`HCGF.Core`、`UniTask`、`VContainer`。`HCGF.Bootstrap.Preset`：额外依赖 `HCGF.Session`、`HCGF.Network`、`HCGF.Assets`、`HCGF.Save`、`HCGF.Config`、`HCGF.Audio`、`HCGF.UI`、`HCGF.Platform`、`HCGF.Platform.WeChat`、`HCGF.Platform.Douyin` |
| 安装方式 | 将 `FrameworkLifetimeScope` 或 `MinimalFrameworkLifetimeScope` 的子类挂载到 `Boot.unity` 的根 GameObject |

## 适用场景

- **使用 `FrameworkLifetimeScope`（`HCGF.Bootstrap.Preset`）**：标准游戏、`Samples` 以及通过 **HCGF → Create Game** 生成的项目。
- **使用 `MinimalFrameworkLifetimeScope`（仅 `HCGF.Bootstrap`）**：需要物理裁剪未使用的框架程序集，或不依赖 `FrameworkSettings` 资产手动装配每个可选模块时。

## 接入配置

### 完整预设（`FrameworkLifetimeScope`）

1. 在 `Game.Bootstrap.asmdef` 中引用 `HCGF.Bootstrap.Preset`。
2. 通过 **Assets → Create → HCGF/Framework Settings** 创建 `FrameworkSettings` 资产并赋给作用域的 `settings` 字段。上线前固定 `gameId`（默认 `"hcgf.sample"`）。
3. 继承 `FrameworkLifetimeScope`，重写 `ConfigureGame(IContainerBuilder)`，并注册且仅注册一个 `IGameEntry`。

`FrameworkLifetimeScope.InstallFrameworkModules` 会依次安装 `PlatformInstaller`（启用对应 SDK 宏时自动叠加 `WeChatPlatformInstaller` 或 `DouyinPlatformInstaller`）、`SessionInstaller`、`NetworkInstaller`、`AssetsInstaller`、`ConfigInstaller`（经由 `InstallConfiguration`）、`SaveInstaller`、`AudioInstaller`、`UIInstaller`、`SafeAreaBootStep`，并绑定默认低内存响应（`IGameObjectPool.TrimInactive`、`IAudioService.ReleaseSfxCache`、`IPlatformService.TriggerGC`）。

`FrameworkLifetimeScope` 可扩展钩子：

| 钩子 | 用途 |
|---|---|
| `ConfigureGame(builder)` | 必选。注册游戏套件、状态、模型、窗口与 `IGameEntry`。 |
| `InstallFrameworkModules(builder)` | 重写以自定义安装的框架模块集合（Create Game 生成的 `GameLifetimeScope` 即采用此方式）。 |
| `InstallConfiguration(builder)` | 默认调用 `ConfigInstaller`。可重写拆分为 `LocalConfigInstaller` / `RemoteConfigInstaller`（如 `Samples`）。 |
| `RegisterCustomAssetBackend(builder, assetSettings)` | 注册自定义 `IAssetService` 后返回 `true`，同时保留标准对象池、预加载与低内存服务。 |
| `CreateYooParametersFactory()` | 重写以提供自定义 YooAsset 初始化参数（如小游戏文件系统）。 |
| `SessionGameId` | 默认返回 `Settings.gameId`。仅在隔离沙盒（如编辑器预览）时重写。 |
| `BootConfiguration` | 重写 `BootSettings`（`MaxStepRetries`、`RetryDelaySeconds`）。 |

各平台目标副本可挂载内部资产 `PlatformSettingsOverride`，仅覆盖帧率、API 地址、CDN 地址与广告位，而不改变 `gameId` 与存档策略。

### 最小化作用域（`MinimalFrameworkLifetimeScope`）

仅引用 `HCGF.Bootstrap` 与 `HCGF.Core`。`MinimalFrameworkLifetimeScope` 只安装 `CoreInstaller`、`BootSettings`、`BootPipeline` 与 `ShutdownStep("hcgf.boot", 1100, ...)`。请在 `InstallFrameworkModules` 或 `ConfigureGame` 中显式安装所需模块（包括按需注册 `SafeAreaBootStep`）。

## 核心用法

| 类型 | 用途 |
|---|---|
| `MinimalFrameworkLifetimeScope` | 基础 `LifetimeScope`（`DontDestroyOnLoad`、密封的 `Configure`、`ShutdownAsync`、模块校验、`IGameEntry` 校验）。 |
| `FrameworkLifetimeScope` | 基于 `FrameworkSettings` 的预设子类。 |
| `FrameworkSettings` | ScriptableObject，集中配置 `gameId`、各模块参数（`platform`、`network`、`assets`、`ui`、`save`）及启动重试策略（`maxStepRetries = 2`、`retryDelaySeconds = 1.0f`）。 |
| `BootPipeline` | `IAsyncStartable` 入口，按 `Order` 升序执行 `IBootStep`、发布进度与失败事件并调用 `IGameEntry`。 |
| `BootSettings` | 独立的启动重试策略（`MaxStepRetries`、`RetryDelaySeconds`），不依赖预设。 |
| `IBootStep` / `BootOrder` | 有序启动步骤契约（定义于 `HCGF.Core.Lifecycle`）。 |
| `IGameEntry` | 所有启动步骤成功后调用的游戏入口（定义于 `HCGF.Core.Lifecycle`）。 |

### 启动顺序

`BootPipeline` 按 `Order` 升序排列所有已注册的 `IBootStep`（相同 `Order` 保持注册顺序）：

| `BootOrder` 常量 | 数值 | 内置步骤 |
|---|---|---|
| `BootOrder.Platform` | `0` | `PlatformBootStep`（`0`）、`AdsBootStep`（`1`）、`SafeAreaBootStep`（`1`）、`SessionBootStep`（`10`）、`AccountMigrationBootStep`（`20`） |
| `BootOrder.Assets` | `100` | `AssetsBootStep`（`100`） |
| `BootOrder.Config` | `200` | `ConfigBootStep`（`200`）、`RemoteConfigBootStep`（`201`） |
| `BootOrder.Save` | `300` | `SaveBootStep`（`300`） |
| `BootOrder.Services` | `400` | 游戏/模板服务初始化 |
| `BootOrder.Game` | `1000` | 游戏自定义启动步骤 |

所有步骤完成后，`BootPipeline` 发布 `BootProgressEvent(1f, "Ready")`，等待 `IGameEntry.OnBootCompletedAsync(ct)`，随后发布 `GameEntryCompletedEvent`。若步骤重试耗尽或 `IGameEntry` 抛异常，则发布 `BootFailedEvent` 并继续抛出异常。

```csharp
public sealed class GameLifetimeScope : FrameworkLifetimeScope
{
    protected override void ConfigureGame(IContainerBuilder builder)
    {
        builder.RegisterState<HomeState>();
        builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
    }
}

[UnityEngine.Scripting.Preserve]
public sealed class GameEntry : IGameEntry
{
    private readonly IGameStateMachine _fsm;

    [UnityEngine.Scripting.Preserve]
    public GameEntry(IGameStateMachine fsm) => _fsm = fsm;

    public UniTask OnBootCompletedAsync(CancellationToken ct)
        => _fsm.ChangeStateAsync<HomeState>(ct);
}
```

### 替换或关闭作用域

销毁根 GameObject 前必须等待 `scope.ShutdownAsync(waitCancellation)`。`IShutdownCoordinator` 会先停止生产者，再按降序依次排空启动（`1100`）、广告、内购、状态机、云端、UI、预加载、对象池、场景、存档（`650`）与会话（`600`），最后释放容器。

## 约束与避坑

- **只重写 `ConfigureGame`，不要重写 `Configure`。** `Configure` 为 `sealed`，确保 `CoreInstaller`、`ValidateModules()`、`IGameEntry` 检查与 `BootPipeline` 注册必然执行。
- **必须注册且仅注册一个 `IGameEntry`。** 缺失会在容器构建阶段抛出 `InvalidOperationException`。
- **确保 `IBootStep` 元数据合法。** `Description` 不能为空、`Weight` 必须为有限正数，且禁止重复注册同一实例。
- **仅对瞬态可重试步骤设置 `Retryable = true`。** `BootPipeline` 仅重试 `Retryable` 步骤，采用线性退避（`RetryDelaySeconds * attempt`，最多 `MaxStepRetries` 次）。
- **检查首屏状态前应等待 `GameEntryCompletedEvent`，而非 `"Ready"`。** `BootProgressEvent(1f, "Ready")` 在 `IGameEntry.OnBootCompletedAsync` 完成前就会触发。
- **`ShutdownAsync` 等待被取消时保持根对象存活。** 取消只结束调用方的等待；再次调用 `ShutdownAsync` 可继续等待或重试失败的排空步骤。
- **未做迁移前禁止修改线上 `FrameworkSettings.gameId`。** 修改 `gameId` 会将玩家切入全新的存档命名空间。
- **使用 `MinimalFrameworkLifetimeScope` 进行物理裁剪。** 移除 `HCGF.Bootstrap.Preset` 及未使用模块时，需一并移除依赖预设的编辑器工具、测试与示例代码。

## 测试覆盖

- [BootContractTests.cs](../../Tests/Editor/BootContractTests.cs) — 启动排序、加权进度、重试退避、`GameEntryCompletedEvent` 与 `BootFailedEvent`。
- [MinimalBootTests.cs](../../Tests/Minimal/MinimalBootTests.cs) — 不引用 `HCGF.Bootstrap.Preset` 时启动 `MinimalFrameworkLifetimeScope`。
