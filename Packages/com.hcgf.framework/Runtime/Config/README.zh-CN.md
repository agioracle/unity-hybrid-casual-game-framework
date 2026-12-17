# HCGF.Config

[English](README.md)

通过 `IConfigService` 读取游戏表，通过 `IRemoteConfigService` 读取远程参数，通过 `ILocalizationService` 选择语言。

2.3 用 `TableInstaller`、`LocalizationInstaller` 独立注册。原有组合安装器继续可用。`HCGF.Config.Remote` 独立实现参数存储、批量覆盖和类型转换，不引用 Unity 和本地资源。原有公开 API 仍属于 `HCGF.Config`。

## 安装与获取策略

- 仅在选择远程配置时注册 `RemoteConfigInstaller`。每个安装器只注册一次。默认远程服务不会拉取数据。内置 `FetchAsync` 只将 `IsFetched` 设为 true，不代表联网成功。
- 需要可选更新时，游戏通过自己的传输层获取并校验数据，成功后调用 `ApplyOverrides`。失败时保留上一次覆盖值或读取默认值。内置实现不提供跨启动缓存。
- 手动装配且必须在启动时获取参数时，使用 `new RemoteConfigInstaller(provider, fetchOnBoot: true).Install(builder)` 替代默认远程安装器。由调用方管理提供方生命周期和超时，提供方需响应取消。独立的 `RemoteConfigBootStep` 在本地步骤之后运行，失败按启动策略重试，耗尽后阻止进入游戏。
- 原有 `ConfigInstaller` 与 `ConfigBootStep` 仍组合注册并并行等待两项操作。完整预设默认沿用此行为。参考 Samples 重写 `InstallConfiguration` 使用独立安装器，避免重复注册。

## 注册与加载配置表

1. 每个类型只注册一次。确需替换时，在开始加载前调用 `ConfigService.Replace<T>`。加载开始后注册表冻结。
2. `LocalConfigBootStep` 依次加载已注册的 `TextAsset` 表。`ConfigService` 使用指定的解析器处理 JSON 或二进制数据，并立即释放每个 `AssetLease<TextAsset>`。
3. 实现 `IConfigReferenceValidator` 的表根据完整候选数据校验引用。同步使用传入的查询接口。不要保留该接口，也不要在校验期间读取上一版数据。
4. 服务串行加载，一次性发布全部表。失败时保留上一版完整数据。解析器须像示例生成代码一样返回不可变表或独立副本。框架不会通过反射复制任意解析结果。

## 读取远程参数与译文

`RemoteConfigService` 一次准备整批覆盖值。调用 `GetInt`、`GetFloat`、`GetBool` 或 `GetString` 时指定默认值。浮点数不是有限值时，接口返回指定的默认值。

`LocalizationService` 通过字典实现 `Get(key)` 和 `Format(key, args)`，缺少译文时回退到 `"en"`。`SetLanguage(code)` 保存语言选择并发布 `LanguageChangedEvent`。

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```

## 只使用远程参数

单独安装 `RemoteConfigInstaller` 可跳过本地服务。运行 `python3 Tools/verification/verify_creation.py --case remote-only` 验证生成工程。运行 `python3 Tools/verification/verify_combinations.py --case iaa --case local-config` 分别验证远程和本地组合的物理裁剪。详见 [JSON 与 Excel 配表](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.zh-CN.md)。
