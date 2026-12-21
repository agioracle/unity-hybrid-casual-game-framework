# HCGF.UI

[English](README.md)

基于 uGUI、R3、UniTask 与 VContainer 的 MVP 窗口框架。被动视图 `ViewBase` 只负责渲染与暴露输入事件；纯 C# `Presenter` 负责业务逻辑、模型订阅与服务调用，不持有 Unity 对象生命周期。

| | |
|---|---|
| 程序集 | `HCGF.UI`（命名空间 `HCGF.UI`） |
| 依赖 | `HCGF.Core`、`HCGF.Assets`、`HCGF.Config`、`UniTask`、`VContainer`、`R3.Unity`、`UnityEngine.UI` |
| 安装方式 | `UIInstaller`；Create Game 必选模块 `ui`；`FrameworkLifetimeScope` |

## 适用场景

适用于所有游戏界面、弹窗、全局遮罩、红点提示与顺序弹窗队列。

## 配置与安装

`UIInstaller(cfg.ui)` 注册 `UISettings`、`UIRegistry`、`UIRoot`、`UIService`（`IUIService`，停机顺序 `900`）、`RedDotService`（`IRedDotService`）、`PopupQueue`（`IPopupQueue`，停机顺序 `950`）以及 `UIBackButtonHandler`（Android/Editor 旧输入系统返回键处理）。

`FrameworkLifetimeScope` 还会注册 `SafeAreaBootStep`（`BootOrder.Platform + 1`），将 `SafeAreaFitter.SafeAreaProvider` 绑定到 `IPlatformService.GetSafeArea`。若基于 `MinimalFrameworkLifetimeScope` 手动组装容器，请在需要安全区适配时显式注册 `SafeAreaBootStep`。

在根容器（`ConfigureGame`）中注册所有窗口：

```csharp
builder.RegisterWindow<HomePresenter>(new UIWindowConfig("UI/HomeView", UILayer.Screen)
    { CacheOnClose = true, Fullscreen = true, CloseOnBack = false });

builder.RegisterWindow<RewardPopupPresenter>(new UIWindowConfig("UI/RewardPopupView", UILayer.Popup));
```

## 用法

| 类型 | 用途 |
|---|---|
| `ViewBase` / `IView` | 被动视图 `MonoBehaviour`。通过切换嵌套 `Canvas.enabled`、`GraphicRaycaster.enabled` 与 `CanvasGroup.blocksRaycasts` 控制显隐，避免 `SetActive` 触发布局重建；支持可选 `IViewTransition`（如 `FadeScaleTransition`）。 |
| `Presenter<TView>` | 构造函数注入的 Presenter。在 `OnBind()` 中用 `Bindings` 一次性绑定视图输入；在 `OnOpenAsync` 中用 `OpenBindings` 订阅模型；异步操作传入 `OpenToken`。 |
| `Presenter<TView, TArgs>` | 强类型参数 Presenter（`IPresenter<TArgs>`），结构体参数零装箱。 |
| `IUIService` / `UIService` | 管理窗口打开、关闭与预加载；相同参数的并发打开共享同一次任务；过渡期间全局阻塞输入；隐藏被 `Fullscreen = true` 覆盖的下层窗口；通过 `HandleBack` 分发返回键。 |
| `UIWindowConfig` / `UILayer` | 窗口 Prefab 地址、层级（`Background = 0`、`Screen = 1000`、`Popup = 2000`、`Overlay = 3000`、`Toast = 4000`、`Loading = 5000`）、`CacheOnClose`（默认 `false`）、`Fullscreen`（默认 `false`）、`CloseOnBack`（默认 `true`）。 |
| `UIRoot` / `SafeAreaFitter` | 运行时构建全屏层级 Canvas 与引用计数 `InputBlocker`。在窗口内层内容节点挂载 `SafeAreaFitter`（或调用 `UIRoot.CreateSafeAreaContainer`）；仅在分辨率变化或 `SafeAreaFitter.InvalidateAll()`（由 `AppPauseEvent(false)` 触发）时刷新。 |
| `IPopupQueue` / `PopupQueue` | 按优先级顺序弹出窗口，支持展示前 `canShow` 校验、`Pause`、`Resume` 与 `Clear`。 |
| `IRedDotService` / `RedDotBadgeView` | `'/'` 分隔的层级红点前缀树，`O(depth)` 冒泡更新并提供 R3 `Observe(path)`；通过 `RedDotViewBase` 或 `RedDotBadgeView` 绑定。 |
| `LocalizedTextViewBase` / `LocalizedTextView` | 监听 `LanguageChangedEvent` 自动刷新的本地化文本绑定组件。 |

```csharp
public sealed class RewardPopupPresenter : Presenter<RewardPopupView, RewardArgs>
{
    private readonly IRewardService _rewards;

    [UnityEngine.Scripting.Preserve]
    public RewardPopupPresenter(IRewardService rewards) => _rewards = rewards;

    protected override void OnBind()
    {
        View.CloseButton.OnClickAsObservable()
            .Subscribe(_ => CloseSelfAsync().Forget())
            .AddTo(Bindings);
    }

    protected override async UniTask OnOpenAsync(RewardArgs args, CancellationToken ct)
    {
        var token = OpenToken;
        var detail = await _rewards.LoadDetailAsync(args.Id, token);
        if (token.IsCancellationRequested) return;
        View.Render(detail);
    }
}

// 使用强类型参数打开（结构体参数不装箱）
await _ui.OpenAsync<RewardPopupPresenter, RewardArgs>(new RewardArgs(42), ct);
```

## 规则

- 保持 `ViewBase` 被动：不查询服务、不持有模型引用，也不对 Prefab 子节点做递归 DI 注入。窗口 Prefab 根节点应挂载 `Canvas`、`GraphicRaycaster` 与 `CanvasGroup`，并将交互控件放入 `SafeAreaFitter` 容器中。
- 在 `OnBind()` 中使用 `Bindings` 一次性绑定视图输入；在 `OnOpenAsync` 中使用 `OpenBindings` 订阅模型。在第一个 `await` 前捕获 `OpenToken`，恢复后再检查它才操作 `View`。
- 所有由 DI 解析的 Presenter 构造函数都必须标注 `[UnityEngine.Scripting.Preserve]`（或 `[VContainer.Inject]`），防止高强度代码裁剪移除构造函数。
- 打开 `Presenter<TView, TArgs>` 窗口必须调用 `OpenAsync<TPresenter, TArgs>`。调用无参 `OpenAsync<TPresenter>` 会在加载资源前抛出异常（静态契约检查会报 `HCGF007`）。
- 大型或低频弹窗保持 `CacheOnClose = false`（默认值）；仅对高频界面（如 Home 或 HUD）设置 `CacheOnClose = true`。
- 必须在首次解析前于根容器注册窗口。`UIRegistry` 会复制配置、拒绝重复注册并在首次查找后冻结（仅可在冻结前调用 `Replace`）。
- 自定义 `IPresenter` 必须在 `BeginClose()`（隐藏动画前执行）中取消打开期作用域，在 `CloseAsync()`（隐藏动画后执行）中完成收尾清理。
- 业务恢复逻辑（如广告发奖、内购补单）必须独立于窗口生命周期；关闭窗口会取消 `OpenToken`，绝不能丢弃已归属的奖励。

## 测试

- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs)：`SafeAreaFitter` 失效刷新与 `UIRoot` 清理、`RedDotService` 前缀树冒泡、`PopupQueue` 优先级调度、`UIService` 取消与异常清理。
- [FrameworkReliabilityTests.cs](../../Tests/Editor/FrameworkReliabilityTests.cs)：绑定失败时的 Presenter 与实例释放、已销毁服务拒绝加载、`BeginClose()` 取消时机。
- [ConfigBoundaryTests.cs](../../Tests/Editor/ConfigBoundaryTests.cs)：`UIRegistry` 冻结与不可变性、缺少强类型参数在资源加载前失败。
