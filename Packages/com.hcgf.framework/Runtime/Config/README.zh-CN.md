# HCGF.Config

[English](README.md)

提供只读配置表加载（`IConfigService`）、键值本地化（`ILocalizationService`）与远程参数覆盖（`IRemoteConfigService`）。独立安装器允许游戏按需裁剪，仅引入实际使用的配置服务。

| | |
|---|---|
| 程序集 | `HCGF.Config`（命名空间 `HCGF.Config`）+ `HCGF.Config.Remote`（纯 C#，`noEngineReferences: true`） |
| 依赖 | `HCGF.Config.Remote`、`HCGF.Core`、`HCGF.Assets`、`UniTask`、`VContainer` |
| 安装方式 | `TableInstaller`（`tables`）、`LocalizationInstaller`（`localization`）、`RemoteConfigInstaller`（`remote`）、`LocalConfigInstaller` 或兼容预设 `ConfigInstaller`（`FrameworkLifetimeScope.InstallConfiguration`） |

## 适用场景

使用 `IConfigService` 读取 JSON 或 Luban 二进制配表，使用 `ILocalizationService` 切换语言，使用 `IRemoteConfigService` 读取远程 A/B 参数与功能开关。配表编写与导出流程见[配置管线文档](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.zh-CN.md)。

## 配置与安装

按游戏需求选择对应的安装器：

| 安装器 | 模块 ID | 注册服务 | 启动步骤 |
|---|---|---|---|
| `TableInstaller` | `hcgf.tables` | `IConfigService` | `LocalConfigBootStep`（`BootOrder.Config` = `200`） |
| `LocalizationInstaller` | `hcgf.localization` | `ILocalizationService` | 无 |
| `LocalConfigInstaller` | `hcgf.config` | `IConfigService`、`ILocalizationService` | `LocalConfigBootStep`（`200`） |
| `RemoteConfigInstaller(provider, fetchOnBoot)` | `hcgf.remote-config` | `IRemoteConfigService` | `fetchOnBoot: true` 时注册 `RemoteConfigBootStep`（`201`） |
| `ConfigInstaller`（兼容预设） | `hcgf.config` | 全部三项服务 | `ConfigBootStep`（`200`，并发等待本地加载与远程拉取） |

`FrameworkLifetimeScope.InstallConfiguration` 默认使用 `ConfigInstaller`。重写该方法即可独立组合 `LocalConfigInstaller`（或 `TableInstaller` + `LocalizationInstaller`）与 `RemoteConfigInstaller`，避免重复注册。

远程拉取策略：

- `new RemoteConfigInstaller()` 不会触发网络请求。内置 `RemoteConfigService.FetchAsync` 仅将 `IsFetched` 置为 `true`，且不提供持久化缓存。
- 若需可选在线刷新，由游戏自有网络层拉取并校验后调用 `ApplyOverrides`；失败时保留已有覆盖值或回退到查询默认值。
- 若需启动期强制拉取，使用 `new RemoteConfigInstaller(provider, fetchOnBoot: true)`。调用方自行管理 `provider` 的生命周期与超时；`RemoteConfigBootStep` 在本地表之后执行，遵循启动重试策略，最终失败会阻断进入游戏。

## 用法

| 类型 | 用途 |
|---|---|
| `IConfigService` / `ConfigService` | 顺序加载注册的 `TextAsset` 配置表，解析后立即释放 `AssetLease<TextAsset>`，执行 `IConfigReferenceValidator` 后原子发布整批数据。 |
| `IConfigReferenceValidator` | 可选的同步跨表引用校验接口，在发布前针对待发布批次运行。 |
| `ILocalizationService` / `LocalizationService` | 基于字典的 `Get(key)` 与 `Format(key, args)`（不变区域性），缺失时回退到 `"en"` 再回退原键；语言选择持久化于 `hcgf.loc.lang` 并发布 `LanguageChangedEvent`。 |
| `IRemoteConfigService` / `RemoteConfigService` | 基于暂存批量覆盖（`HCGF.Config.Remote.RemoteValues`）提供带默认值的类型化查询（`GetString`、`GetInt`、`GetFloat`、`GetBool`）。 |

```csharp
// 在 ConfigureGame() 中注册配置表
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// 启动完成后读取
var levels = _config.Get<LevelTable>();
var cooldown = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
var title = _localization.Format("ui.level_title", 3);
```

## 规则

- 每种配置表类型在加载开始前只能注册一次，开始加载后注册表即冻结；如需显式覆盖，仅可在首次加载前调用 `ConfigService.Replace<T>`。
- 禁止并发调用 `LoadAllAsync`（会抛出 `InvalidOperationException`）。加载失败或取消时，上一个完整版本保持可见，且所有已加载的 `AssetLease<TextAsset>` 都会被释放。
- 在 `IConfigReferenceValidator.ValidateReferences(resolve)` 中只能同步使用传入的 `resolve` 查询待发布批次，禁止保存该委托或读取上一代数据。
- 解析器应返回不可变表对象或防御性副本；`ConfigService` 不会通过反射深拷贝解析结果。
- 调用 `IRemoteConfigService` 查询方法时必须提供安全的默认值。非有限浮点数（`NaN`、`Infinity`）会回退到默认值；`ApplyOverrides` 遇到空白键会整批拒绝，不产生部分写入。
- 除非替换了真实远程提供方，否则切勿将 `RemoteConfigService.IsFetched == true` 视为网络拉取成功。

## 测试

- [ConfigBoundaryTests.cs](../../Tests/Editor/ConfigBoundaryTests.cs)：本地表与远程失败解耦、仅远程配置不自动拉取、批次失败回滚与租约释放、注册表冻结及远程校验与回退。
- [FrameworkEditModeTests.cs](../../Tests/Editor/FrameworkEditModeTests.cs)：`RemoteConfigService` 类型转换与 `LocalizationService` 回退及 `LanguageChangedEvent`。
