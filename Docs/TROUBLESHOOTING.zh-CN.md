# 故障排查与中断恢复

[English](TROUBLESHOOTING.md)

本指南用于快速定位 HCGF 常见故障、恢复中断的工作区事务以及整理可复现的错误报告。排查时请先提炼最短复现步骤，恢复前先备份未完成事务目录，且切勿将未完成的运行标为通过。

## 建项与模块管理

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| 找不到 **HCGF → Create Game** 菜单 | 工程标记（`game-profile.json`、`.hcgf-profile.json`）、Unity 编译错误，以及是否存在 `Assets/Editor/Creation`。 | 新建游戏请使用全新未初始化的框架根目录副本；已有游戏保留原配置即可。 |
| Create Game 或 Manage Modules 预览失败 | Python 路径（`HCGF_PYTHON`）、Excel 依赖（[CONFIG_PIPELINE.zh-CN.md](CONFIG_PIPELINE.zh-CN.md)）、相对 `Tools/creation/host-seed.json` 被改动的初始文件，或非法游戏 ID。 | 按报错修复输入项，对照源码版本比对受管文件后重新预览。 |
| Manage Modules 拒绝修改脚本或程序集 | `GameLifetimeScope.cs` 中的 `InstallSelection(builder);`、`DevelopmentAdapterGuard.cs`，或生成脚本中的手工改动。 | 恢复 `InstallSelection(builder);` 或手动合并自定义代码后重新预览。 |
| 建项中断 | 存在 `.hcgf/initializing` 目录。 | 执行[恢复中断的建项](#恢复中断的建项)。 |
| 模块安装中断 | 存在 `.hcgf/adding-modules` 目录。 | 执行[恢复中断的模块安装](#恢复中断的模块安装)。 |

## 平台同步与目标副本

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| 单个目标平台同步失败 | `.hcgf/last-sync.json`、编辑器占用锁（`Temp/UnityLockfile`）、未跟踪的平台本地同名文件冲突，或目标副本中 SDK 错误/混装。 | 关闭该目标平台编辑器，处理报错的文件冲突或 SDK 问题，再重新运行 **HCGF → Sync to Target Platforms**（或 `python3 Tools/sync_profiles.py`）。 |
| `AssetBundleCollectorSetting.asset.meta` 同步冲突 | 旧版工程分别运行 YooAsset 场景测试后，主工程与平台副本可能各自生成空配置，GUID 不同。 | 新版同步工具仅在双方均为未托管的默认空配置、导入器未定制时保留各自的 GUID。若存在自定义配置，先备份两边的资产和 `.meta`，核对 GUID 引用并在主工程合并配置，再同步。不要直接删除 `.meta`。 |
| `Both old and new platform paths exist` | 同一平台在新旧位置都有副本或未完成的同步记录。 | 关闭副本，备份两边的目录与同步记录。核对游戏 ID、平台标记和本地 SDK，将不再使用的副本及其同步记录移至两个目录之外。工具不会自动合并。 |
| `Sync pending` | 新目录或旧目录中有未完成的同步记录。 | 先执行[恢复中断的平台同步](#恢复中断的平台同步)。 |
| `platforms/minigames.py apply-sync` 提示输入已变化 | 执行 `plan-sync` 后主仓库或 SDK 验证工程中的文件发生了变更。 | 重新执行 `plan-sync`，评审新差异后应用新计划。 |
| 目标副本存在错误或混装的 SDK | 目标副本内的 `Assets/WX-WASM-SDK-V2`、`Packages/com.bytedance.starksdk` 与 `Packages/manifest.json`。 | 微信与抖音 SDK 必须隔离在各自目标副本中，严禁同装于同一工程或主游戏工程。 |

## 启动与 UI

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| Boot 到达 `Ready` 但屏幕空白 | `IGameEntry` 完成状态、当前 `IAssetService` 后端、窗口注册（`RegisterWindow`）、资源地址、`ViewBase` 类型以及根节点 `Canvas` / `CanvasGroup`。 | 追查启动链路中首个失败的 `await`，核对带参 `OpenAsync<TPresenter, TArgs>` 调用与预制体引用。 |
| 窗口打开后数据缺失或错误 | Presenter 是否实现了 `IPresenter<TArgs>` 以及打开方式是否正确。 | 对带参 Presenter 使用 `OpenAsync<TPresenter, TArgs>(args)`（对应 [TESTING.zh-CN.md](TESTING.zh-CN.md) 中的 `HCGF007`）。 |
| 窗口关闭或重开后旧回调仍触发 | 更新视图前是否校验 `OpenToken`，以及订阅是否正确区分 `OpenBindings` 与 `Bindings`。 | 静态输入在 `OnBind` 中绑定到 `Bindings`，模型/事件订阅在 `OnOpenAsync` 中绑定到 `OpenBindings`，并在每个 `await` 后检查 `OpenToken`。 |
| 状态切换卡死或死锁 | 是否在 `EnterAsync` 或 `ExitAsync` 内直接调用了 `ChangeStateAsync`。 | 改用 `DeferStateChange`（对应 [TESTING.zh-CN.md](TESTING.zh-CN.md) 中的 `HCGF005`）。 |

## 数据与配置

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| 运行时文本未更新或缺少配表 | `game-profile.json` 中 `resolvedModules` 是否包含 `tables` 与 `localization`，以及 `export_configs.py --check --bindings` 和 Boot 中的 `ConfigManifest` 引用。 | JSON 或 Excel 工程可通过 **HCGF → Manage Modules** 补装缺失服务；修改数据源后重新导表并重启 PlayMode。使用 `--config none` 创建的工程没有本地配置源。 |
| 导表工具报错“混合或缺失输入” | `Sources/ConfigSource/` 下的文件（JSON 与 Excel 不可混用）。 | 在 `Sources/ConfigSource/` 下只保留一种数据源格式（`JSON/` 或 `Luban/Excels/`）。 |
| CI 报配置漂移 | 是否手改了 `Assets/Game/Core/Configs/Generated/`、运行时 JSON 或 `ConfigManifest.asset`。 | 只编辑 `Sources/ConfigSource/`，重新运行 `export_configs.py` 并用 `--check` 验证。 |

## 存档、购买与奖励

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| 调试面板中找不到模拟商品 | `game-profile.json` 中 `resolvedModules` 是否包含 `iap`、`entitlements` 与 `debug`。 | 面板命令需要启用 Debug tools。启用 `iap` 后可测试 `test_credit`，加装 Permanent entitlements（`entitlements`）后可测试 `remove_ads`。 |
| 奖励重复发放或遗漏 | 当前玩家归属范围、业务领取 ID、未决提交（`PendingRecovery` / `Indeterminate`）与已确认交易记录。 | 暂停重复请求，通过归属领域服务（而非 UI 回调）执行核对，重启后确认持久化状态。 |
| 存档改动丢失或未落盘 | 模型是否通过 `RegisterSaveable<T>()` 注册、是否使用 `Mutate` 或 `ISaveService.BeginBatch()`，以及是否检查了 `SaveCommitResult`。 | 移除已注册模型上的旧 `Load`/`Save`/`Reset` 调用，并显式处理 `SaveCommitResult`。 |

## 构建与 IL2CPP 裁剪

| 症状 | 先检查 | 修复方法 |
|---|---|---|
| 仅在开启 IL2CPP 裁剪后运行失败 | 生效的平台配置、DI 构造函数选择、模拟提供方及 SDK 宏定义。 | 为 VContainer 选用的构造函数标注 `[VContainer.Inject]` 或 `[UnityEngine.Scripting.Preserve]`，运行 **HCGF → Validate Mini-Game Assets**，保持裁剪开启重新构建。 |
| 编辑器正常，小游戏启动空白，出现 `Type does not found injectable constructor` | 检查异常中的类型。旧版 Create Game 生成的 `StartupPresenter` 只有隐式无参构造函数，可能被 IL2CPP 裁剪。 | 在主工程 `Assets/Game/Features/Startup/Scripts/StartupView.cs` 的 `StartupPresenter` 内添加 `[UnityEngine.Scripting.Preserve] public StartupPresenter() { }`。保留已有业务逻辑。关闭目标编辑器，执行 Sync All、Validate Mini-Game Assets，保持 High 裁剪重新导出并在模拟器检查启动画面。 |
| 正式构建被开发适配器守卫拦截 | `game-profile.json` 中的 `simulations` 以及 `DevelopmentAdapterGuard.cs`。 | 构建非 Development 播放器前，将开发/模拟适配器替换为生产实现。 |
| `verify_contracts.py` 报错缺少平台程序集 | 隔离 SDK 工程是否已使用 `-buildTarget WebGL` 编译。 | 先以 `-buildTarget WebGL` 编译该隔离工程，再运行 `verify_contracts.py`。 |

## 恢复中断的操作

运行任何 CLI 恢复命令前，务必先关闭对应 Unity 编辑器，并备份未完成事务目录。

### 恢复中断的建项

若向导崩溃或中止后残留 `.hcgf/initializing`：

1. 关闭 Unity 以释放 `Temp/UnityLockfile`。
2. 备份 `.hcgf/initializing`。
3. 在该工程根目录运行：

```sh
python3 Tools/create_game.py --recover
```

4. 检查已恢复的文件和 `git status`，确认无误后再重试建项。

### 恢复中断的模块安装

若安装模块中断后残留 `.hcgf/adding-modules`：

1. 关闭 Unity。
2. 备份 `.hcgf/adding-modules`。
3. 在框架或游戏根目录运行（若原命令带 `--project`，恢复时传入同一路径）：

```sh
python3 Tools/manage_modules.py --recover
python3 Tools/manage_modules.py --project /path/to/game --recover
```

4. 再次预览前检查 `game-profile.json` 与受影响文件。恢复会保留已提交的变更，仅回滚未提交部分。

### 恢复中断的平台同步

以下以微信为例。其他平台请将目录和命令中的 `WeChat` 替换为 `Android`、`iOS` 或 `Douyin`。

1. 关闭该目标平台的 Unity 编辑器。
2. 备份 `TargetPlatforms/.WeChat-sync`。若在旧版同步期间中断，请备份 `IsolatedProjects/Profiles/.WeChat-sync`。保留原目录供恢复命令读取。
3. 在主游戏根目录运行：

```sh
python3 Tools/sync_profiles.py --recover WeChat
```

4. 重新执行 **HCGF → Sync to Target Platforms** 或 `python3 Tools/sync_profiles.py`。

## 如何提交故障报告

交接或提交问题时，请提供以下信息：

1. **工作区类型**（干净宿主、示例工程、已初始化主游戏、目标平台副本或 SDK QA 工程）与提交 SHA。
2. **环境版本**：Unity 版本（`2022.3.62f3`）、操作系统，以及相关的 Python / .NET / Node 版本。
3. **精确触发步骤**：完整的 CLI 命令与参数，或 Unity 菜单路径与勾选项。
4. **首条错误**：第一条报错原文与堆栈，而不仅仅是最终汇总失败。
5. **状态与证据**：区分报告 `Failed`、`Blocked`、`NotRun` 与部分运行，并附上 `IsolatedProjects/VerificationLogs/` 下的报告目录（`report.json`、XML 与日志）。
6. **脱敏要求**：切勿附带 SQLite 数据库文件、密钥、令牌或原始 Unity Hub 进程参数。
