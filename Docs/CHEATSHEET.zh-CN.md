# HCGF 开发速查

[English](CHEATSHEET.md)

游戏路径以当前 Unity 工程为起点。请在未初始化的框架根目录执行 `Tools/verification` 下的回归命令。注入可选服务前，先核对[模块选择](INTRODUCTION.zh-CN.md)。

## 入口与文件

| 任务 | 入口 | 核对项 |
|---|---|---|
| 一次性初始化 | HCGF → Create Game | `game-profile.json`、`game-platforms.json` |
| 增装功能 | HCGF → Manage Modules | 预览变更，应用后运行 Boot，再同步已关闭的目标副本。 |
| 追踪服务 | `Assets/Game/Bootstrap/GameLifetimeScope.cs` | `InstallFrameworkModules`、`ConfigureGame`，启动工程另查 `SelectionInstaller.cs` |
| 启动玩法 | `GameEntry.OnBootCompletedAsync` | 等待首个窗口或状态。 |
| 改数据 | HCGF → Config → Export Configs | Validate Configs 后重启 Boot |
| 更新副本 | HCGF → Sync to Target Platforms → Sync All | `.hcgf/last-sync.json` 中各平台结果 |
| 检查构建输入 | HCGF → Validate Mini-Game Assets | 完整报告且零错误 |

## 一次注册，通过接口使用

以下片段中的变量由调用方提供。注册写在装配入口，消费方通过构造函数获取接口。

```csharp
builder.Register<GameEntry>(Lifetime.Singleton).As<IGameEntry>();
builder.RegisterSaveable<PlayerModel>();
builder.RegisterState<HomeState>();
builder.RegisterWindow<InfoPresenter>(new UIWindowConfig("UI/Info", UILayer.Screen));
```

```csharp
await ui.OpenAsync<InfoPresenter, string>("Ready", ct);
await ui.CloseAsync<InfoPresenter>(ct);
await states.ChangeStateAsync<HomeState>(ct);
```

示例假设已有接收字符串的 `InfoPresenter`、对应资源和已注册的 `HomeState`。在 EnterAsync、ExitAsync 内改用 `states.DeferStateChange<HomeState>(ct)`。保留一个 GameEntry。

| 接口 | 常用调用 | 生命周期或失败处理 |
|---|---|---|
| `IEventBus` | `Subscribe<T>(handler)`、`Publish(evt)` | 结构体事件，随监听器释放订阅。 |
| `IUIService` | `IsOpen<T>()`、`OpenAsync<T>(ct)` | 有参窗口使用两个泛型参数的重载。 |
| `IConfigService` | `Get<T>()` | 需要 Game tables。加载后读取，处理键缺失。 |
| `ILocalizationService` | `Get(key)` | 校验翻译和字形覆盖。 |
| `IRemoteConfigService` | `GetInt(key, fallback)` | 单独选择 Remote Config。默认注册不会发起请求。 |
| `IAssetService` | `LoadAsync<T>(location, ct)` | 最后一次使用结束后释放租约。 |
| `ISceneService` | `LoadSceneAsync(location, cancellationToken: ct)` | 检查场景服务是否已注册。 |
| `ISaveService` | `BeginBatch()` → 草稿 `Edit(model)` → `Commit(batch)` | 检查 Status、CommitId、CapacityExceeded。 |
| `ISaveService` | `ResetProgress(scope, epoch)` | 捕获当前存档主体和已提交的重置代次，检查结果后再提示成功。 |
| `IPurchaseService` | `PurchaseAsync(productId, ct)`、`RecoverAsync(ct)` | 检查 `OperationResult`，停新购时保留恢复。 |
| `IHttpService` | `PostJsonAsync(path, json, cancellationToken: ct)` | 非幂等写请求保持 `allowRetry=false`。 |

## 信号与决策

- `BootProgressEvent` 更新进度，`GameEntryCompletedEvent` 表示游戏入口已返回，`BootFailedEvent` 标记失败阶段。见[启动顺序](ARCHITECTURE.zh-CN.md)。
- `Bindings` 随 Presenter 释放，`OpenBindings` 随窗口关闭释放。首次等待前保存 `OpenToken`，交易恢复交给服务。见[功能示例](FEATURE_COOKBOOK.zh-CN.md)。
- `Completed` 展示成功，`Unavailable` 和 `Rejected` 展示原因，`Cancelled` 结束当前等待，`PendingRecovery` 保留回执并阻止重复派发。重试前核对主体与已提交状态。见[恢复流程](TROUBLESHOOTING_AND_QA.zh-CN.md)。
