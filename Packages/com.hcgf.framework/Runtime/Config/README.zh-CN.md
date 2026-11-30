# HCGF.Config

[English](README.md) | 简体中文

只读游戏配置表加载、远程 A/B 配置（云控）与轻量键值多语言模块。

## 核心组件

- **`IConfigService` / `ConfigService`**：在 `ConfigBootStep` 阶段并行加载并解析所有注册的 `TextAsset`（支持 JSON 与 Luban 二进制），解析完成后立即释放原始 `AssetLease<TextAsset>`。
- **`IRemoteConfigService` / `RemoteConfigService`**：强类型 `GetInt/GetFloat/GetBool/GetString` 查询与默认值回退，随 `ConfigBootStep` 自动并发拉取。
- **`ILocalizationService` / `LocalizationService`**：轻量字典查表 `Get(key)` / `Format(key, args)`，内置 `"en"` 回退；调用 `SetLanguage(code)` 自动持久化并发布 `LanguageChangedEvent`。
