# HCGF.Template.UI

English | [简体中文](README.zh-CN.md)

Pluggable Template Feature Kit providing customizable Toast notifications and pooled quadratic-bezier flying-reward animations (note: domain-agnostic `RedDotViewBase` / `RedDotBadgeView` and `LocalizedTextViewBase` / `LocalizedTextView` live in Tier 1 `HCGF.UI`).

## Key Components

- **`IToastService` / `ToastService` (`ToastViewBase`)**:
  - Renders floating non-blocking notifications on `UILayer.Toast` with smooth fade-out.
  - Works out-of-the-box with zero assets (procedural fallback bar + optional CJK `TemplateUISettings.customFont`), and swaps cleanly to production art/TMP prefabs via `TemplateUISettings.toastPrefab`.
- **`IFlyingRewardService` / `FlyingRewardService` (`FlyingRewardRequest`)**:
  - Pooled quadratic-bezier icon bursts rendered on `UILayer.Overlay`, completely decoupled from economy ledger persistence.
  - Supports custom `TemplateUISettings.flyingIconPrefab`, per-burst `Sprite` and `Tint`, plus `OnEachArrived` and `OnAllArrived` callbacks for HUD counter roll-ups, punch animations, and throttled SFX.
- **`TemplateUIInstaller`**: Registers `TemplateUISettings`, `IToastService`, and `IFlyingRewardService`.
