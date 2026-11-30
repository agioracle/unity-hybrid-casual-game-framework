# HCGF.Template.UI

[English](README.md) | 简体中文

可插拔游戏模板套件，提供通用 uGUI 业务组件与对象池化视听反馈服务。

## 核心组件

- **`RedDotBadgeWidget`**：绑定框架 `IRedDotService.Observe(path)` 自动显隐红点与数字角标（零每帧轮询，销毁自动退订）。
- **`LocalizedTextWidget`**：绑定 `ILocalizationService` 到 `UnityEngine.UI.Text`，并在 `LanguageChangedEvent` 时自动刷新。
- **`IToastService` / `ToastService`**：零预制体浮动提示条，渲染在 `UILayer.Toast` 并带平滑淡出。
- **`IFlyingRewardService` / `FlyingRewardService`**：对象池化二次贝塞尔曲线飞金币/飞奖励动效，渲染在 `UILayer.Overlay`，与数值落盘完全解耦。
- **`TemplateUIInstaller`**：注册 `IToastService` 与 `IFlyingRewardService`。
