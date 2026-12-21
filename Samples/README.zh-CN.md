# HCGF 参考示例工程（`Samples/`）

[English](README.md)

独立可运行的 Unity **2022.3.62f3** 参考游戏工程，完整展示 `com.hcgf.framework` 与全部 5 个模板功能套件（`Economy`、`Monetization`、`LiveOps`、`UI`、`Debug`）的协作方式。工程通过 [Packages/manifest.json](Packages/manifest.json) 中的相对 `file:` 路径引用本地包，使仓库根目录保持未初始化状态。

## 打开与试玩

1. 在 Unity `2022.3.62f3` 中直接打开 `Samples/` 目录（保持其位于仓库内原位置）。
2. 打开 `Assets/Game/Scenes/Boot.unity`（Build Settings 中唯一启用的场景）并点击 **Play**。
3. 跑通主循环：从 Home 进入关卡、攻击 Boss、测试技能冷却与战斗撤销/重做、暂停/继续、结算并在 Result 领取激励广告多倍奖励，返回 Home。
4. 体验英雄升级、7 日签到、每日任务、商店（`remove_ads`）、中英文切换，以及 GM 调试面板（**LiveOps → Toggle A/B RemoteCfg** 可在内存中切换体力消耗与广告倍率）。
5. 停止并重新进入 Play Mode，确认进度持久化且不会重复发放奖励。

### 本地账号与商店沙盒

在停止 Play Mode 且打开 `Assets/Game/Scenes/Boot.unity` 时，执行菜单 `HCGF → Samples → Play Local Account and Store`。该入口会以独立会话游戏 ID（`hcgf.showcase.sandbox`）启用 `DevelopmentAccountInstaller` 与 `DevelopmentStoreInstaller`，用于验证 `remove_ads`、**Simulation** 调试命令（停售、补单恢复、同步）和本地云同步，不影响常规离线 Play Mode。

## 展示内容

- **组合根与启动流程**：[GameLifetimeScope.cs](Assets/Game/Bootstrap/GameLifetimeScope.cs) 装配框架、全部 5 个模板套件、本地与远程配置（`LocalConfigInstaller` + `RemoteConfigInstaller`）及垂直功能切片。
- **预制体 UI 与本地资产后端**：`SampleAssetService` 通过 `GameLifetimeScope` 上序列化的 `Starter Prefabs` 映射加载预制体，无需构建 YooAsset 资源包。
- **玩法与模拟**：配表驱动的 Boss 战斗、对象池飘字、`CommandHistory` 撤销/重做，以及独立的 `HCGF.UtilityAI`（`Forager`）和 `HCGF.Rewind`（`LocalHistory`、`RewindExample`）示例。
- **安全进度与存档**：Schema 5 入场票据、原子 `SaveBatch` 领取，以及旧版本存档迁移的隔离测试。

完整代码结构与功能列表见 [Assets/Game/README.zh-CN.md](Assets/Game/README.zh-CN.md)。

## 示例内置编辑器工具

在停止 Play Mode 且打开 `Boot.unity` 时，可使用 [StarterPrefabMenu.cs](Assets/Game/Editor/StarterPrefabMenu.cs) 提供的工具：

- `HCGF → Starter → Startup Diagnostics`：查看当前编辑器会话最近一次启动失败信息，并快速跳转到 `GameUIInstaller.cs` 或 `Boot.unity`。
- `HCGF → Starter → Check Prefabs`：校验所有 `Starter Prefabs` 地址、丢失脚本以及必需的根 UI 组件（`ViewBase`、`Canvas`、`CanvasGroup`、`GraphicRaycaster`、`SafeAreaFitter`）。
- `HCGF → Starter → Bind Selected Prefab`：将在 Project 窗口选中的根预制体以 `UI/<prefab-name>` 绑定到 `GameLifetimeScope`。随后在 `GameUIInstaller.cs` 中注册相同地址并保存 `Boot.unity`。

## 运行测试与验证

在**仓库根目录**执行以下命令：

```sh
# 修改 Samples/Sources/ConfigSource/JSON/ 后重新导表并校验
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check

# 完整隔离验证（自动复制到临时工作区运行）
python3 Tools/verification/verify_sample.py
```

`verify_sample.py` 会检查依赖版本与 NuGet 一致性、验证配置导出无脏差异，并在临时副本中依次执行 EditMode、PlayMode、`MiniGameAssetValidator.ValidateProjectAssetsBatch` 与 `verify_contracts.py`，结果写入 `Evidence/`。可选参数：`--target wechat|douyin|ios`、`--sdk-root <dir>`、`--export`、`--keep-project`。详见 [TESTING.zh-CN.md](../Docs/TESTING.zh-CN.md)。

## 规则

- 保持 `Samples/` 在仓库中的原始位置，移动会破坏 `Samples/Packages/manifest.json` 中的相对 `file:../../` 包引用。
- 在此编写真实的示例预制体、演示玩法及其测试；可复用的通用机制应放在 `Packages/com.hcgf.framework/` 或 `Assets/Template/`。
- 切勿直接对仓库内的 `Samples/` 目录运行 Unity `-batchmode`，必须通过 `python3 Tools/verification/verify_sample.py` 在临时副本中运行。
- 切勿将微信/抖音 SDK 或构建产物放入 `Samples/`；平台目标副本流程见 [PLATFORM_SDK_AND_RELEASE.zh-CN.md](../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。
- 新建游戏时不要复制 `Samples/`，请按 [QUICKSTART.zh-CN.md](../Docs/QUICKSTART.zh-CN.md) 使用 `HCGF → Create Game`，功能开发参考 [FEATURE_COOKBOOK.zh-CN.md](../Docs/FEATURE_COOKBOOK.zh-CN.md)。
- `SampleAssetService`、沙盒账号/商店和默认存档盐值仅用于开发演示，正式发布前必须替换为生产实现。
