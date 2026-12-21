# UI feedback kit (HCGF.Template.UI)

[简体中文](README.zh-CN.md)

Lightweight floating toast notifications and pooled Bézier flying-reward bursts rendered on `HCGF.UI` layers. Works with zero prefabs for prototyping and accepts custom prefabs and fonts for production.

| | |
|---|---|
| Assembly | `HCGF.Template.UI` (namespace `HCGF.Template.UI`) |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.md), [HCGF.UI](../../../../Packages/com.hcgf.framework/Runtime/UI/README.md), UniTask, VContainer, R3.Unity, `UnityEngine.UI` |
| Installed by | `ToastInstaller` (module ID `toast`), `FlyingRewardInstaller` (module ID `flying`), or `TemplateUIInstaller` (both) |

## When to use

Install `toast` for transient non-blocking messages and `flying` for animated coin/gem icon bursts toward HUD counters. Both are visual-feedback services only; red-dot badges (`RedDotViewBase`, `RedDotBadgeView`) and localized labels (`LocalizedTextViewBase`, `LocalizedTextView`) live in [HCGF.UI](../../../../Packages/com.hcgf.framework/Runtime/UI/README.md).

## Setup

Install both services together with `TemplateUIInstaller`, or install `ToastInstaller` / `FlyingRewardInstaller` independently in `ConfigureGame`:

```csharp
new TemplateUIInstaller(new TemplateUISettings
{
    customFont = uiFont,             // Recommended for CJK glyphs in fallback toasts
    toastPrefab = customToastPrefab, // Optional ToastViewBase subclass
    flyingIconPrefab = coinIconPrefab, // Optional Image prefab
}).Install(builder);
```

When using `ToastInstaller` or `FlyingRewardInstaller` individually, register your `TemplateUISettings` instance before calling the installer (each installer registers a default `TemplateUISettings` only if none exists). Installing `ToastInstaller` alone does not register a per-frame `ITickable`.

## Usage

| Type | Purpose |
|---|---|
| `TemplateUISettings` | Holds optional `customFont`, `toastPrefab` (`ToastViewBase`) and `flyingIconPrefab` (`Image`). |
| `ToastViewBase` | Abstract `MonoBehaviour` base for custom toast prefabs (`CanvasGroup`, `SetMessage`, virtual `SetFont`). |
| `IToastService` | `Show(string message, float durationSeconds = 1.6f)` and `SetFont(Font font)` on `UILayer.Toast`. |
| `FlyingRewardRequest` | Readonly struct with `FromAnchoredPos`, `ToAnchoredPos`, `Tint`, `Count` (clamped `1..20`), `Sprite`, `OnEachArrived`, `OnAllArrived`. |
| `IFlyingRewardService` | Pooled quadratic-Bézier icon burst on `UILayer.Overlay` (`0.45s` flight, `0.035s` stagger). |

```csharp
_toast.Show("Reward claimed!");

_flying.PlayBurst(new FlyingRewardRequest(
    fromAnchoredPos: buttonPos,
    toAnchoredPos: hudCoinPos,
    tint: Color.white,
    count: 8,
    sprite: coinSprite,
    onEachArrived: () => _hud.PunchCoinIcon(),
    onAllArrived: () => _audio.PlaySfx("coin_finish")));
```

## Rules

- Never grant gameplay or economy rewards inside `OnEachArrived` or `OnAllArrived`; commit rewards in the domain service first and use callbacks strictly for HUD punch, counter roll-up or SFX.
- Always supply `TemplateUISettings.customFont` (or a TMP-backed `ToastViewBase` prefab) if your game displays CJK or non-ASCII text on WebGL, WeChat or Douyin; the procedural fallback uses `LegacyRuntime.ttf`.
- Rate-limit SFX triggered from `OnEachArrived` when spawning large bursts (up to 20 icons).

## Tests

PlayMode and EditMode usage is exercised in `Samples/Assets/Game/Tests/PlayMode/GamePlayModeTests.cs` and `Assets/Template/Tests/Editor/TemplateEditModeTests.cs`.
