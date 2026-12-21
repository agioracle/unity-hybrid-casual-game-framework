# 界面反馈套件（HCGF.Template.UI）

[English](README.md)

基于 `HCGF.UI` 层级的轻量级浮动提示（Toast）和对象池化贝塞尔飞行奖励动效。原型阶段零预制体即可运行，正式项目可替换为自定义预制体与字体。

| | |
|---|---|
| Assembly | `HCGF.Template.UI`（命名空间 `HCGF.Template.UI`） |
| Depends on | [HCGF.Core](../../../../Packages/com.hcgf.framework/Runtime/Core/README.zh-CN.md)、[HCGF.UI](../../../../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md)、UniTask、VContainer、R3.Unity、`UnityEngine.UI` |
| Installed by | `ToastInstaller`（模块 ID `toast`）、`FlyingRewardInstaller`（模块 ID `flying`）或 `TemplateUIInstaller`（同时安装） |

## 适用场景

需要非阻塞短提示时安装 `toast`，需要金币/宝石飞向 HUD 计数器的动效时安装 `flying`。两者均只负责视觉反馈；红点组件（`RedDotViewBase`、`RedDotBadgeView`）和多语言文本组件（`LocalizedTextViewBase`、`LocalizedTextView`）位于 [HCGF.UI](../../../../Packages/com.hcgf.framework/Runtime/UI/README.zh-CN.md)。

## 安装与配置

在 `ConfigureGame` 中通过 `TemplateUIInstaller` 一起安装，或单独注册 `ToastInstaller` / `FlyingRewardInstaller`：

```csharp
new TemplateUIInstaller(new TemplateUISettings
{
    customFont = uiFont,               // 推荐为回退 Toast 提供支持 CJK 的字体
    toastPrefab = customToastPrefab,   // 可选的 ToastViewBase 子类预制体
    flyingIconPrefab = coinIconPrefab, // 可选的 Image 预制体
}).Install(builder);
```

单独使用 `ToastInstaller` 或 `FlyingRewardInstaller` 时，如需自定义配置，请先注册自己的 `TemplateUISettings` 实例（两个安装器仅在容器中尚无 `TemplateUISettings` 时才注册默认实例）。仅安装 `ToastInstaller` 不会注册逐帧 `ITickable`。

## 用法

| 类型 | 用途 |
|---|---|
| `TemplateUISettings` | 配置可选的 `customFont`、`toastPrefab`（`ToastViewBase`）和 `flyingIconPrefab`（`Image`）。 |
| `ToastViewBase` | 自定义 Toast 预制体的抽象 `MonoBehaviour` 基类（`CanvasGroup`、`SetMessage`、虚方法 `SetFont`）。 |
| `IToastService` | 在 `UILayer.Toast` 上提供 `Show(string message, float durationSeconds = 1.6f)` 与 `SetFont(Font font)`。 |
| `FlyingRewardRequest` | 只读结构，包含 `FromAnchoredPos`、`ToAnchoredPos`、`Tint`、`Count`（限制在 `1..20`）、`Sprite`、`OnEachArrived`、`OnAllArrived`。 |
| `IFlyingRewardService` | 在 `UILayer.Overlay` 上运行对象池化的二次贝塞尔图标飞行动效（飞行 `0.45s`，错峰 `0.035s`）。 |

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

## 规则

- 禁止在 `OnEachArrived` 或 `OnAllArrived` 回调中发放玩法或经济奖励；必须先在领域服务中提交奖励，回调仅用于 HUD 弹跳、数字滚动或音效。
- 若游戏在 WebGL、微信或抖音小游戏上显示中文或其他非 ASCII 文本，务必设置 `TemplateUISettings.customFont`（或使用基于 TMP 的 `ToastViewBase` 预制体）；默认回退实现使用 `LegacyRuntime.ttf`。
- 单次最多触发 20 个图标，在 `OnEachArrived` 中播放音效时请做好限频。

## 测试

PlayMode 与 EditMode 用法覆盖在 `Samples/Assets/Game/Tests/PlayMode/GamePlayModeTests.cs` 和 `Assets/Template/Tests/Editor/TemplateEditModeTests.cs`。
