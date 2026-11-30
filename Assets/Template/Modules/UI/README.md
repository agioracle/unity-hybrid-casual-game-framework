# HCGF.Template.UI

English | [简体中文](README.zh-CN.md)

Pluggable Game Template kit containing reusable uGUI widgets and pooled visual feedback services.

## Key Components

- **`RedDotBadgeWidget`**: Binds a UI dot + count label to `IRedDotService.Observe(path)` (zero per-frame polling; auto-disposes on destroy).
- **`LocalizedTextWidget`**: Binds a `UnityEngine.UI.Text` to `ILocalizationService` and auto-refreshes on `LanguageChangedEvent`.
- **`IToastService` / `ToastService`**: Zero-prefab floating toast message rendered on `UILayer.Toast` with smooth unscaled fade-out.
- **`IFlyingRewardService` / `FlyingRewardService`**: Pooled quadratic-bezier coin/gem burst rendered on `UILayer.Overlay`. Completely decoupled from economy math (currency is persisted before the animation plays).
- **`TemplateUIInstaller`**: Registers `IToastService` and `IFlyingRewardService`.

## Quick Usage

```csharp
_toast.Show("Daily Check-In claimed!");
_flying.PlayBurst(fromAnchoredPos, toAnchoredPos, Color.yellow, count: 10);
```
