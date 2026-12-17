# HCGF.Template.UI

[English](README.md)

`TemplateUIInstaller` 注册 `TemplateUISettings`、`IToastService` 和 `IFlyingRewardService`。这些服务负责界面反馈，库存变更由游戏服务处理。

分别使用 `ToastInstaller` 和 `FlyingRewardInstaller`。仅选择 Toast 时不创建飞行动效的逐帧服务。若要自定义设置，在这两个安装器之前注册同一个 `TemplateUISettings` 实例。

## 显示提示

`ToastService` 在 `UILayer.Toast` 显示不阻塞操作的提示。提示逐渐淡出。没有预制体时，服务可直接创建提示条。

- 根据中文、日文或韩文等字符需求设置 `TemplateUISettings.customFont`。
- 若使用自定义美术或 TextMesh Pro，将 `ToastViewBase` 预制体绑定到 `TemplateUISettings.toastPrefab`。

## 播放奖励图标动画

`FlyingRewardService` 在 `UILayer.Overlay` 复用图标。图标沿二次贝塞尔曲线移动。通过 `TemplateUISettings.flyingIconPrefab` 指定自定义图标，在每个 `FlyingRewardRequest` 中设置 `Sprite` 和 `Tint`。

使用 `OnEachArrived` 和 `OnAllArrived` 更新计数动画、突出显示控件或限频播放音效。禁止通过这些回调发放奖励。

`HCGF.UI` 提供 `RedDotViewBase`、`RedDotBadgeView`、`LocalizedTextViewBase` 和 `LocalizedTextView`。
