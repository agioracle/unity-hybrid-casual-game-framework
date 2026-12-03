# HCGF.Template.UI

[English](README.md) | 简体中文

可插拔视觉反馈模板套件，提供支持自定义预制体的浮动 Toast 提示与对象池化二次贝塞尔飞币/飞奖励动效（注：通用的红点绑定基类 `RedDotViewBase` 与多语言文本基类 `LocalizedTextViewBase` 已沉淀在 L1 框架层 `HCGF.UI`）。

## 核心组件

- **`IToastService` / `ToastService`（`ToastViewBase`）**：
  - 在 `UILayer.Toast` 层渲染无射线遮挡的浮动提示并平滑淡出。
  - 零美术资源即可运行（内置程序化兜底条，可通过 `TemplateUISettings.customFont` 指定中文字体），正式期只需将继承 `ToastViewBase` 的美术/TMP Prefab 拖入 `TemplateUISettings.toastPrefab` 即可无感替换。
- **`IFlyingRewardService` / `FlyingRewardService`（`FlyingRewardRequest`）**：
  - 在 `UILayer.Overlay` 层执行对象池化的二次贝塞尔曲线爆散与飞入动效，与真实背包入账完全解耦。
  - 支持配置 `TemplateUISettings.flyingIconPrefab`、单次请求的图标 `Sprite` 与染色 `Tint`，并提供 `OnEachArrived`（单颗飞抵触发顶栏缩放/音效）与 `OnAllArrived`（全数飞抵回调）。
- **`TemplateUIInstaller`**：注册 `TemplateUISettings`、`IToastService` 与 `IFlyingRewardService`。
