# HCGF.Save

[English](README.md) | 简体中文

基于脏标记追踪的持久化存档系统，内置 Schema 迁移钩子与 Release 构建 HMAC-SHA256 完整性防篡改保护。

## 核心组件

- **`SaveableModel<TData>`**：持久化 MVP Model 基类，仅当 `IsDirty == true` 时落盘，避免小游戏同步存储桥接开销；覆盖写入前自动轮转 `.bak` 备份槽位以防止意外断电损坏，并提供 `Migrate(TData)`、`OnLoaded()` 与 `OnBeforeSave()` 钩子。
- **`ISaveService` / `SaveService`**：注册期强制校验 `SaveKey` 非空且全局唯一（防止复制粘贴重复 `SaveKey` 导致存档静默互踩）；在 `SaveBootStep` 统一加载存档，支持定时自动保存（`SaveSettings.autoSaveInterval`），并在切后台（`AppPauseEvent`：`OnApplicationPause` / `WX.OnHide` / `TT.OnHide`）与退出时立即落盘。
- **`IntegritySerializer`**：`ISerializer` 装饰器，对序列化文本做 HMAC-SHA256 签名与可选 XOR/Base64 混淆；非 Editor 构建默认开启（`enableIntegrityInRelease = true`），无缝兼容读取旧明文 JSON，并在 Release 打包预检时对未修改默认盐值（`SaveSettings.DefaultIntegritySalt`）给出告警。
- **`ICloudSaveSync`**：端到端云存档同步契约（默认 `NullCloudSaveSync`）：在 `SaveBootStep` 本地反序列化前自动执行 `PullAsync` 拉取，并在脏数据落盘后合并触发非阻塞异步 `PushAsync`。
