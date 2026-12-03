# HCGF.UI

[English](README.md) | 简体中文

基于 uGUI、R3、UniTask 与 VContainer 构建的高性能 **被动视图 MVP（Passive View）** UI 框架。

## 核心组件

- **`ViewBase` / `IView`**：挂载在嵌套 `Canvas` 上的被动视图组件；使用 `Canvas.enabled` + `GraphicRaycaster.enabled` + `CanvasGroup.blocksRaycasts` 替代 `GameObject.SetActive`，规避 Layout 重建与 GC 峰值；支持插拔 `IViewTransition`（内置 `FadeScaleTransition`）。
- **`Presenter<TView>` / `Presenter<TView, TArgs>`**：纯 C# 构造注入 Presenter，内置 `Bindings`（视图生命周期）、`OpenBindings`（打开期订阅）与 `OpenToken`（关闭自动取消），支持结构体参数零装箱传递。
- **`IUIService` / `UIService`**：
  - 多层窗口栈（`Background / Screen / Popup / Overlay / Toast / Loading`）。
  - 全屏遮挡剔除（`Fullscreen = true` 自动对下层窗口调用 `SetCovered(true)` 关闭渲染，消除隐藏界面 Overdraw）。
  - 引用计数过渡输入锁 `InputBlocker`、关闭动画期间安全重开等待，以及基于 `UniTaskCompletionSource` 的多调用方并发加载共享与独立取消隔离。
- **`UIRoot` & `SafeAreaFitter`**：全出血（`0..1`）多层嵌套 `Canvas` 搭配内部 `UIRoot.CreateSafeAreaContainer` / `SafeAreaFitter`，在平台 SDK 初始化完成与 `AppPauseEvent(false)`（`WX.OnShow` / `TT.OnShow`）时自动失效重算胶囊安全区（零每帧 JS 桥接轮询），并随容器 `Dispose` 自动清理。
- **`IRedDotService` & `RedDotViewBase`（`RedDotBadgeView`）**：O(depth) 前缀树（Trie）响应式红点引擎与可扩展红点视图基类（支持自定义红点/升级箭头/TMP 角标）。
- **`LocalizedTextViewBase`（`LocalizedTextView`）**：可扩展多语言文本绑定基类，响应 `LanguageChangedEvent` 自动刷新。
- **`IPopupQueue` / `PopupQueue`**：支持优先级排序、展示前动态 `canShow` 校验及暂停/清空的串行弹窗调度器。
