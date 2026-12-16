# HCGF.UI

[English](README.md)

界面使用 uGUI、R3、UniTask 和 VContainer。被动视图暴露控件，Presenter 负责将控件连接到游戏服务。

## 注册与打开窗口

1. 从 `ViewBase` 派生具体的视图类。基类已实现 `IView` 接口。将派生类组件挂到嵌套的 `Canvas` 上。视图通过 `Canvas.enabled`、`GraphicRaycaster.enabled` 和 `CanvasGroup.blocksRaycasts` 控制显示和交互，减少布局变化。动画可使用 `IViewTransition` 的实现，例如 `FadeScaleTransition`。
2. 通过 `Presenter<TView>` 或 `Presenter<TView, TArgs>` 的构造函数注入依赖。常驻订阅存入 `Bindings`，每次打开期间的订阅存入 `OpenBindings`。异步操作前保存 `OpenToken`。窗口打开前和关闭后，令牌处于已取消状态。
3. 在 `UIRegistry` 注册 Presenter。注册表复制配置并拒绝重复注册。仅在首次解析或调用 `Freeze` 前使用 `Replace`，之后的修改会失败。
4. 对 `IPresenter<TArgs>` 使用 `OpenAsync<TPresenter,TArgs>`，可避免结构体参数装箱。缺少参数时，调用在加载资源前失败。检查器通过 `HCGF007` 报告可识别的错误调用。

## 并发请求与关闭

`IUIService` 及其实现 `UIService` 通过 `UniTaskCompletionSource` 让参数相同的请求共享一次打开结果。打开期间参数冲突会导致请求失败。后续调用方取消时只结束自己的等待。创建或绑定失败时释放 Presenter 和实例。服务释放后拒绝新加载。

自定义 Presenter 必须实现 `IPresenter.BeginClose()`。该方法在隐藏动画前取消本次打开的作用域。动画结束后执行 `OnCloseAsync`。对旧 Presenter 的关闭请求不会关闭新实例。

## 布局与通知

- 从下到上依次为 `Background`、`Screen`、`Popup`、`Overlay`、`Toast` 和 `Loading`。设置 `Fullscreen = true` 后，下方窗口会收到 `SetCovered(true)` 调用。`InputBlocker` 统计正在执行的过渡。
- `UIRoot` 让各层铺满屏幕。交互内容使用 `UIRoot.CreateSafeAreaContainer` 和 `SafeAreaFitter`。SDK 初始化后，以及 `WX.OnShow` 或 `TT.GetAppLifeCycle().OnShow` 触发 `AppPauseEvent(false)` 时，系统刷新安全区，无需每帧调用 JavaScript。根作用域负责释放绑定。
- `IRedDotService` 使用前缀树，更新复杂度为 `O(depth)`。通过 `RedDotViewBase` 或 `RedDotBadgeView` 绑定角标。`LocalizedTextViewBase` 和 `LocalizedTextView` 在收到 `LanguageChangedEvent` 时刷新。
- `IPopupQueue` 和 `PopupQueue` 按优先级依次展示弹窗。显示前才判断 `canShow`，支持 `Pause`、`Resume` 和 `Clear`。
