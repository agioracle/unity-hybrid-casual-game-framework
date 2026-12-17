# HCGF.Template.UI

[简体中文](README.zh-CN.md)

`TemplateUIInstaller` registers `TemplateUISettings`, `IToastService` and `IFlyingRewardService`. Use these services for visual feedback. Keep inventory changes in the game service.

Use `ToastInstaller` or `FlyingRewardInstaller` separately. Toast alone installs no flight tick. Register one custom `TemplateUISettings` instance before these installers to share settings.

## Show a notification

`ToastService` shows a nonblocking message on `UILayer.Toast`. The message fades before it disappears. The service can create the bar without a prefab.

- Set `TemplateUISettings.customFont` for the required glyphs, including Chinese, Japanese or Korean.
- Assign a `ToastViewBase` prefab to `TemplateUISettings.toastPrefab` for custom art or TextMesh Pro.

## Animate reward icons

`FlyingRewardService` reuses icons on `UILayer.Overlay`. The icons follow quadratic Bézier curves. Assign `TemplateUISettings.flyingIconPrefab` for a custom icon. Set `Sprite` and `Tint` on each `FlyingRewardRequest`.

Use `OnEachArrived` and `OnAllArrived` for counter animations, visual emphasis or sound effects with a rate limit. Never use these callbacks to grant rewards.

`HCGF.UI` contains `RedDotViewBase`, `RedDotBadgeView`, `LocalizedTextViewBase` and `LocalizedTextView`.
