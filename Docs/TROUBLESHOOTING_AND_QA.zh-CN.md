# HCGF 常见故障排错字典与跨职能 QA 验收清单

[English](TROUBLESHOOTING_AND_QA.md) | 简体中文

本手册上半部分为面向**程序与 AI Agent 的高频故障排错字典**，下半部分为面向**无专职 TA 团队的美术、策划、QA 一页纸交付验收卡**。

---

## 1. 程序与 AI Agent 高频故障排错字典

| 故障现象 / 报错信息 | 根本原因 | 标准修复动作 |
|---|---|---|
| WebGL / IL2CPP 真机启动报 `VContainerException: No such constructor` 或 `MissingMethodException` | IL2CPP `High` 裁剪剥离了 DI 服务的有参构造函数（注意：在 `class` 上标 `[Preserve]` **只会保留无参构造**！）。 | 在**有参构造函数上直接标注** `[UnityEngine.Scripting.Preserve]` 或 `[VContainer.Inject]`，并执行 `HCGF -> Validate Mini-Game Assets` 复核。 |
| 读取 `SaveableModel` 属性永远是默认值（`0` / `false`） | 在构造函数或 `IInitializable.Initialize()` 中过早读取了模型，此时 `SaveBootStep（Order = 300）` 尚未执行 `LoadAll()`。 | 改为在 `IGameEntry.OnBootCompletedAsync`、`Presenter.OnOpenAsync` 中读取，或通过 `Observe()` 响应式订阅。 |
| 启动抛出 `Duplicate SaveKey '...' detected` | 两个 `SaveableModel<T>` 使用了相同的 `SaveKey`（常见于复制粘贴旧 Model 文件未改 Key）。 | 为新 Model 指定全局唯一 `SaveKey`（如 `"game.<feature>"`）；线上已发布的 `SaveKey` 严禁改名。 |
| 抛出 `InvalidOperationException: Already continuation registered, can not await twice` | 多个并发异步调用方同时 `await` 了尚未完成的 `UniTask<T>.Preserve()`（`MemoizeSource<T>` 仅支持单等待者）。 | 改用 `UniTaskCompletionSource<T>` 共享加载任务，并对每个调用方单独调用 `.Task.AttachExternalCancellation(ct)`（参考 `UIService` 与 `GameObjectPool`）。 |
| WebGL 取消 `UniTask` 或存档验签抛异常时直接触发 Emscripten `abort()` 崩溃 | `PlayerSettings.WebGL.exceptionSupport` 被设为了 `None`，导致 C# 受控异常触发底层 WASM 中断。 | 点击菜单 `HCGF -> Switch Profile -> WeChat / Douyin Mini Game (WebGL)` 自动开启 `ExplicitlyThrownExceptionsOnly`。 |
| 微信 / 抖音 WebGL 真机中文显示为空白或 `□□□` 方块 | WebGL 无法读取手机系统默认字体，且内置 `LegacyRuntime.ttf` 不含中文字形。 | 使用子集化静态 `TMP_FontAsset`（可选配 `WX.GetWXFont` 回退），或在原型期给 `TemplateUISettings.customFont` 指定中文字体（详见 [ASSET_AND_YOOASSET_GUIDE.zh-CN.md](ASSET_AND_YOOASSET_GUIDE.zh-CN.md)）。 |
| UI 界面已显示，但所有按钮点击无反应 | 1. 自定义 `ViewBase` 预制体根节点漏挂 `GraphicRaycaster` 或 `CanvasGroup`；<br>2. 上层装饰背景图未取消勾选 `Raycast Target`。 | 确保窗口预制体根节点包含 `Canvas + GraphicRaycaster + CanvasGroup`，非交互图片/文本一律关闭 `Raycast Target`。 |
| 弹出 `[HCGF] SDK Conflict Detected` 或导出小游戏脚本冲突 | 同一 Unity 工程中同时导入了微信（`WX-WASM-SDK-V2`）与抖音（`com.bytedance.starksdk`）SDK。 | 主干 `Assets/` 严禁提交小游戏 SDK；使用 `./Tools/sync_isolated_projects.sh` 同步至 `IsolatedProjects/` 各自独立构建。 |
| 命令行跑测试报 `"another Unity instance is running with this project open"` | 桌面 Unity 编辑器已打开主干工程并持有单实例锁。 | 严禁对已打开的主工程跑 `-batchmode`；对 `IsolatedProjects/WeChatMiniGame` 或 `DouyinMiniGame` 执行命令行测试。 |

---

## 2. 跨职能协作自检卡（面向无专职 TA 的敏捷小团队）

### 2.1 美术资产提交自检 5 条
1. **源工程不进 `Assets/`**：`.psd`、`.blend`、`.max`、`.aep` 与未压缩原始 `.wav` 一律放 `Sources/ArtSource/`，避免撑爆 Unity 导入耗时。
2. **子资产与入口 Prefab 分离**：贴图、材质、模型、音效放 `Assets/Game/Art/`；供程序加载的 UI/特效 Prefab 放 `Assets/Game/Shared/Prefabs/` 或 `Features/<Name>/Prefabs/`；**严禁新建任何 `Resources/` 文件夹**。
3. **贴图红线**：一律关闭 **Read/Write Enabled**；UI 图标散图 `<= 1024px`、图集 `<= 2048px`；裁掉四周大面积全透明像素降低移动端 Overdraw。
4. **音频红线**：短音效（`<= 2s`）设 `Decompress On Load` + **ADPCM**；长 BGM（`> 2s`）设 **Vorbis** 压缩（小游戏推荐勾选 `Force To Mono` 体积减半）。
5. **UI 窗口根节点规范**：所有界面 Prefab 根节点必挂 `Canvas` + `GraphicRaycaster` + `CanvasGroup`，顶部货币栏与右上角按钮必须放在 `SafeAreaFitter` 子节点内。

### 2.2 策划配表与关卡制作自检 4 条
1. **配表唯一入口**：在 `Sources/ConfigSource/` 修改源表并运行导出脚本，回 Unity 点击 **`Game -> Refresh Config Manifest`**，严禁手改 `Core/Configs/Generated/` 生成代码。
2. **零改代码扩充道具**：新增货币、门票、英雄碎片只需在配表中定义新的英文小写字符串 ID（如 `"skin_token"`），无需程序修改框架枚举。
3. **关卡场景红线**：关卡 Prefab 放 `Features/Gameplay/Levels/`，关卡 `.unity` 场景放 `Features/Gameplay/Scenes/`；**严禁将关卡场景拖入 `File -> Build Settings`**（否则会被强打进首包并触发构建报错）。
4. **云控兜底值**：所有接入 `IRemoteConfigService` 的实验参数必须在文档与代码中标明离线默认值，确保玩家无网启动体验正常。

---

## 3. QA 上线前真机与小游戏必测 8 项极端用例

每次提审或大版本发包前，必须在 **iOS / Android 真机（微信、抖音宿主客户端及原生安装包）** 逐项打勾验收：

| 序号 | 验收场景 | 通过标准 |
|---:|---|---|
| 1 | **首屏冷启动与弱网重试** | 常规网络 `< 3 秒` 进入大厅；启动期切飞行模式能正常自动重试，恢复网络后顺利进入游戏不卡死。 |
| 2 | **切后台直接上滑杀进程防回档** | 领取签到或升级属性后，1 秒内切回手机桌面并直接划掉微信/抖音进程；重进游戏验证数值 100% 保留无回档。 |
| 3 | **激励视频中途退出 vs 完整看完** | 播放广告未满时长提前点关闭：**不发奖**且背景音乐正常恢复（不静音卡死）；完整看完：精准发放一次奖励。 |
| 4 | **激励后插屏保护与免广告权益** | 看完激励广告后不会立刻连弹插屏广告；购买免广告权益后立即隐藏 Banner、不再弹插屏，杀进程重进依然生效。 |
| 5 | **灵动岛 / 刘海屏 / 右上角胶囊避让** | 在 iPhone 灵动岛机型及微信/抖音竖屏下，右上角原生胶囊绝不遮挡金币栏、关闭键与红点；切后台再切回（`OnShow`）布局不偏移。 |
| 6 | **小游戏挂后台跨零点唤醒刷新** | 小游戏保留在微信/抖音后台跨过每日重置时间（或调测试服时间后切前后台），无需重启即可自动亮起新一天的签到与任务红点。 |
| 7 | **iOS 低内存抗压测试** | 在开发包连续进出战斗并连点 5 次 `GM -> [System] Trigger LowMemory Trim`：无贴图丢失粉块、无音效丢失、iOS 小游戏内存稳定在安全水位。 |
| 8 | **平台专属过审项与正式包纯净度** | 抖音端验证“去侧边栏 -> 从侧边栏复访领奖”全链路及 `< 3 秒` 短对局录屏提示；正式 Release 包确认左上角 GM 浮窗彻底消失，且 `Validate Mini-Game Assets` 0 Error / 0 Warning。 |

## 快照存档迁移

存档服务现需已就绪玩家会话与确认持久化的快照存储。关联领取/奖励须使用脱离实时模型的 SaveBatch 并检查提交三态；旧的原始 KV 云适配器会被拒绝。进度重置保留商业及恢复记录。恢复、导入水位和测试存储隔离见 [Save 模块](../Packages/com.hcgf.framework/Runtime/Save/README.zh-CN.md)。领域 API 迁移仍在实施。
