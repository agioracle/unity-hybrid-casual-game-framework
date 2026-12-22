# 速查表

[English](CHEATSHEET.md)

一页速查 HCGF 的 Unity 菜单、CLI 命令、VContainer 注册、常用服务调用与生命周期信号。游戏内路径相对于当前已初始化的游戏主工程；`Tools/verification/` 验证脚本在未初始化的框架根目录执行。

## Unity 菜单

| 菜单路径 | 适用工作区 | 用途与检查项 |
|---|---|---|
| **HCGF → Create Game** | 干净宿主 | 一次性初始化当前工程；生成 `game-profile.json` 与 `game-platforms.json`。 |
| **HCGF → Manage Modules** | 游戏主工程 | 预览并增量添加可选模块；应用后先验证 Boot 再同步目标平台。 |
| **HCGF → Sync to Target Platforms** | 游戏主工程 | 关闭所有平台副本后点击 **Sync All**。副本位于 `TargetPlatforms/{GameName}_{PlatformName}`，各平台结果见 `.hcgf/last-sync.json`。 |
| **HCGF → Config → Export Configs** | 游戏主工程（含配表） | 导出配表与多语言至运行时 JSON、生成 C# 代码及 `ConfigManifest.asset`。 |
| **HCGF → Config → Validate Configs** | 游戏主工程（含配表） | 对导出的配置与 Manifest 绑定执行 `--check` 校验。 |
| **HCGF → Config → Open Config Source** | 游戏主工程（含配表） | 在系统文件管理器中打开 `Sources/ConfigSource/`。 |
| **HCGF → Validate Mini-Game Assets** | 任意工程 | 检查纹理尺寸/Read-Write、音频压缩与小游戏资源预算，确保 0 错误。 |
| **HCGF → Apply \<Platform\> Profile** | 目标副本 | 在已同步的目标副本中重新应用对应平台设置（`Android`、`iOS`、`WeChat`、`Douyin`）。 |

## CLI 命令

工程工具在游戏工程根目录运行；框架验证脚本在干净框架根目录运行。完整参数见[模块说明](MODULES.zh-CN.md)与[测试指南](TESTING.zh-CN.md)。

```sh
# 仅预览。去掉 --preview 才会初始化当前副本并生成 TargetPlatforms/Demo_Android
python3 Tools/create_game.py --preview --id com.demo.game --name "Demo" --config json --platform Android --module economy

# 在已初始化的游戏主工程中预览或应用增量模块安装
python3 Tools/manage_modules.py --add quests
python3 Tools/manage_modules.py --add quests --apply <preview-token>

# 关闭所有平台副本后，在主工程添加微信并同步全部已选平台
python3 Tools/sync_profiles.py --add WeChat

# 后续同步无需重复指定平台
python3 Tools/sync_profiles.py

# 预览将生成的广告游戏升级为混合变现（含模拟内购）
python3 Tools/upgrade_game.py <source-game-dir>

# 在含配表的游戏中校验导出配置
python3 Sources/ConfigSource/export_configs.py --check

# 框架验证（在干净框架根目录执行）
python3 -m unittest Tools.tests.test_host_skeleton -v
python3 Tools/verification/verify_dependencies.py
python3 Tools/verification/verify_sample.py
python3 Tools/verification/verify_contracts.py --project <isolated-compiled-project>
```

## VContainer 注册

在 `Assets/Game/Bootstrap/GameLifetimeScope.cs` 的 `ConfigureGame(IContainerBuilder)` 中注册服务、模型、状态、窗口与 `IGameEntry`。启动模板中保留 `InstallSelection(builder)`，且全工程仅注册一个 `IGameEntry`。

```csharp
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
builder.RegisterSaveable<PlayerModel>();
builder.RegisterState<HomeState>();
builder.RegisterWindow<InfoPresenter>(new UIWindowConfig("UI/Info", UILayer.Screen)
{
    Fullscreen = true,
    CacheOnClose = false,
    CloseOnBack = true,
});
```

显式声明 VContainer 解析的构造函数，包括无参构造函数，并在构造函数上标注 `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`。类级 `[Preserve]` 只能保留默认构造函数。

## 常用服务调用

```csharp
// 打开与关闭带参窗口（无参窗口使用 OpenAsync<TPresenter>(ct)）
await ui.OpenAsync<InfoPresenter, string>("Ready", ct);
await ui.CloseAsync<InfoPresenter>(ct);

// 状态切换（在 EnterAsync / ExitAsync 内必须使用 DeferStateChange）
await states.ChangeStateAsync<HomeState>(ct);
states.DeferStateChange<HomeState>(ct);
```

注入可选服务前请先确认 `game-profile.json` 与实际安装器：

| 契约接口 | 常用调用 | 注意事项与失败处理 |
|---|---|---|
| `IEventBus` | `Subscribe<T>(handler)`、`Publish(evt)` | `T` 必须为 `struct`。随监听者生命周期释放返回的 `IDisposable`。 |
| `IUIService` | `OpenAsync<T>(ct)`、`OpenAsync<T, TArgs>(args, ct)`、`CloseAsync<T>(ct)`、`IsOpen<T>()` | `IPresenter<TArgs>` 必须使用双泛型重载（`HCGF007`）。 |
| `IGameStateMachine` | `ChangeStateAsync<TState>(ct)`、`DeferStateChange<TState>(ct)` | 严禁在 `EnterAsync`/`ExitAsync` 内调用 `ChangeStateAsync`（`HCGF005`）。 |
| `IConfigService` | `Get<T>()`、`TryGet<T>(out var table)` | 需启用配表（`json`/`excel`），在 `LocalConfigBootStep`（顺序 `200`）之后读取。 |
| `ILocalizationService` | `Get(key)`、`Format(key, args)`、`SetLanguage(code)` | 切换语言会发布 `LanguageChangedEvent`，注意检查字体字形覆盖。 |
| `IRemoteConfigService` | `GetInt(key, defaultValue)`、`FetchAsync(ct)`、`ApplyOverrides(dict)` | 可选模块。仅注册不会自动发起网络拉取。 |
| `IAssetService` | `LoadAsync<T>(location, ct)`、`InstantiateAsync(location, parent, ct)` | 使用完毕后必须释放每个 `AssetLease<T>`。 |
| `ISceneService` | `LoadSceneAsync(location, mode, progress, ct)`、`UnloadSceneAsync(location)` | 需要已注册的场景后端（如 YooAsset）。 |
| `ISaveService` | `BeginBatch()` → `batch.Edit(model)` → `Commit(batch)` | 必须检查 `SaveCommitResult`（`Status`、`CommitId`、`CapacityExceeded`）（`HCGF004`）。 |
| `ISaveService` | `ResetProgress(scope, epoch)`、`RecoverPending()` | 重置前须捕获当前 `SaveScope` 与已提交 `epoch`。 |
| `IPurchaseService` | `PurchaseAsync(productId, ct)`、`RecoverAsync(ct)` | 必须检查 `OperationResult`（`HCGF004`）。`AcceptNewPurchases = false` 不影响恢复。 |
| `IHttpService` | `GetAsync(path, headers, allowRetry, ct)`、`PostJsonAsync(path, json, headers, allowRetry, ct)` | 非幂等 POST 保持 `allowRetry: false`（默认值）。 |

## 生命周期信号与状态码

- **启动事件：** `BootProgressEvent(Progress, Description)` 驱动加载进度条（`1f, "Ready"` 早于 `IGameEntry` 触发）；完整启动就绪需等待 `GameEntryCompletedEvent`；步骤或入口失败时发布 `BootFailedEvent(Step, Exception)`。详见[架构设计](ARCHITECTURE.zh-CN.md)。
- **Presenter 作用域：** 在 `OnBind()` 中用 `Bindings` 一次性绑定控件输入；在 `OnOpenAsync` 中用 `OpenBindings` 订阅模型；首个 `await` 前捕获 `OpenToken`。详见[功能实战](FEATURE_COOKBOOK.zh-CN.md)。
- **`OperationStatus`：** `Completed`（展示成功）、`Rejected` / `Unavailable`（呈现 `Reason`，不发放）、`Cancelled`（正常结束等待）、`PendingRecovery`（保留 `Receipt`，阻止重复派发并交由所属服务恢复）。详见[架构设计](ARCHITECTURE.zh-CN.md)与[故障排查](TROUBLESHOOTING.zh-CN.md)。
