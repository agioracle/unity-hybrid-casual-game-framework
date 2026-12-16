# HCGF.Config

[English](README.md)

通过 `IConfigService` 读取游戏表，通过 `IRemoteConfigService` 读取远程参数，通过 `ILocalizationService` 选择语言。

## 注册与加载配置表

1. 每个类型只注册一次。确需替换时，在开始加载前调用 `ConfigService.Replace<T>`。加载开始后注册表冻结。
2. `ConfigBootStep` 依次加载已注册的 `TextAsset` 表。`ConfigService` 使用指定的解析器处理 JSON 或二进制数据，并立即释放每个 `AssetLease<TextAsset>`。
3. 实现 `IConfigReferenceValidator` 的表根据完整候选数据校验引用。同步使用传入的查询接口。不要保留该接口，也不要在校验期间读取上一版数据。
4. 服务串行加载，一次性发布全部表。失败时保留上一版完整数据。解析器须像示例生成代码一样返回不可变表或独立副本。框架不会通过反射复制任意解析结果。

## 读取远程参数与译文

`ConfigBootStep` 同时获取远程参数。`RemoteConfigService` 一次准备整批覆盖值。调用 `GetInt`、`GetFloat`、`GetBool` 或 `GetString` 时指定默认值。浮点数不是有限值时，接口返回指定的默认值。

`LocalizationService` 通过字典实现 `Get(key)` 和 `Format(key, args)`，缺少译文时回退到 `"en"`。`SetLanguage(code)` 保存语言选择并发布 `LanguageChangedEvent`。

```csharp
// Register a JSON or Luban binary table in ConfigureGame()
builder.RegisterConfig("Config/levels", asset => JsonUtility.FromJson<LevelTable>(asset.text));

// Read a remote A/B parameter
float cd = _remoteConfig.GetFloat("ads.interstitial_cd", 45f);
```

## 只使用远程参数

显式注册 `IRemoteConfigService`。在游戏代码中发起获取请求。此组合不包含本地表、多语言和 `ConfigBootStep`。在框架根目录运行 `python3 Tools/verification/verify_combinations.py --case iaa`。详见 [JSON 与 Excel 配表](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.zh-CN.md)。
