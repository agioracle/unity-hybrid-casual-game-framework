# HCGF.UI

[English](README.md) | 简体中文

基于 uGUI、R3、UniTask 与 VContainer 构建的高性能 **被动视图 MVP（Passive View）** UI 框架。

## 核心组件

- **`ViewBase` / `IView`**：挂载在嵌套 `Canvas` 上的被动视图组件；使用 `Canvas.enabled` + `GraphicRaycaster.enabled` + `CanvasGroup.blocksRaycasts` 替代 `GameObject.SetActive`，彻底消除 Layout 重建、隐藏画布射线遍历与 GC 峰值；支持插拔 `IViewTransition`（内置 `FadeScaleTransition`）。
- **`Presenter<TView>` / `Presenter<TView, TArgs>`**：纯 C# 构造注入 Presenter，内置 `Bindings`（视图生命周期）、`OpenBindings`（打开期订阅）与 `OpenToken`（关闭自动取消）。`IPresenter<TArgs>` 支持结构体参数零装箱传递。
- **`IUIService` / `UIService`**：
  - 多层窗口栈（`Background / Screen / Popup / Overlay / Toast / Loading`）。
  - 全屏窗口（`Fullscreen = true`）自动对下层窗口进行遮挡剔除（`SetCovered(true)`），降低 Overdraw。
  - 过渡动画输入锁（空闲时彻底关闭 `InputBlocker` 的 `Canvas` 与 `GraphicRaycaster`），且安全处理关闭动画期间重开及并发创建取消隔离。
- **`UIRoot` & `SafeAreaFitter`**：全出血（`0..1`）多层嵌套 `Canvas`（确保全屏背景与半透明遮罩不被刘海/胶囊裁切），配合窗口内部 `UIRoot.CreateSafeAreaContainer` / `SafeAreaFitter` 适配微信/抖音胶囊安全区（仅在分辨率或版本号变化时查询桥接，彻底消除每帧 WASM-JS 轮询）。
- **`IRedDotService` / `RedDotService`**：纯 C# 前缀树（Trie）+ R3 响应式冒泡红点引擎，自动归一化路径首尾 `/`。
- **`IPopupQueue` / `PopupQueue`**：支持优先级排序、动态 `canShow` 过滤与进战斗清空的弹窗调度队列。
