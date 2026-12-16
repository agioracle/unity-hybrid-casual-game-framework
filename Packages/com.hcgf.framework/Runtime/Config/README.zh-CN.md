# HCGF.Config

[English](README.md) | 简体中文

只读游戏配置表加载、远程 A/B 配置（云控）与轻量键值多语言模块。

## 核心组件

- **`IConfigService` / `ConfigService`**：在 `ConfigBootStep` 阶段顺序加载并解析所有注册的 `TextAsset`（支持 JSON 与 Luban 二进制），解析完成后立即释放原始 `AssetLease<TextAsset>`。
- **`IRemoteConfigService` / `RemoteConfigService`**：强类型 `GetInt/GetFloat/GetBool/GetString` 查询与默认值回退，随 `ConfigBootStep` 自动并发拉取。
- **`ILocalizationService` / `LocalizationService`**：轻量字典查表 `Get(key)` / `Format(key, args)`，内置 `"en"` 回退；调用 `SetLanguage(code)` 自动持久化并发布 `LanguageChangedEvent`。

配置注册拒绝重复类型，首次加载开始后冻结；有意覆盖请在此前调用具体 `ConfigService.Replace<T>`。加载串行执行，全部表成功才一次发布；失败保留上一套完整配置。解析器须返回不可变表或提供防御性副本（生成的示例已实现），框架不会反射复制任意外部解析对象。远程覆盖整批暂存，非有限浮点值使用调用方的默认值。

裁剪工程可通过 `Tools/create_trimmed_module.py RemoteConfig <新目录>` 仅保留远程参数契约与默认实现。显式注册 `IRemoteConfigService`，自行触发拉取。该组合不包含表加载、多语言和 ConfigBootStep。

表可选实现 `IConfigReferenceValidator`，在发布前检查本批次全部表的引用。仅在同步校验期间使用传入的查询函数，不缓存它，也不查询上一批已发布的数据。参见[配置表管线](https://github.com/agioracle/unity-hybrid-casual-game-framework/blob/main/Docs/CONFIG_PIPELINE.zh-CN.md)。
