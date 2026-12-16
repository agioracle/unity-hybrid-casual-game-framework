# HCGF.Session

[English](README.md)

`SaveScope` 标识游戏、平台和存档主体。每个平台有独立命名空间，不会自动共享账号。会话代次只标识运行中的会话，不能用作存储键。

## 配置身份

1. 在最小作用域中先提供存储，再安装 `SessionInstaller(new SessionSettings(gameId, platformId))`。完整预设在平台配置后自动配置会话。
2. 如果平台工厂已注册 `SessionSettings`，调用 `SessionInstaller.InstallWithRegisteredSettings(builder)`。两种安装方式的关闭顺序相同。
3. 发布前设置 `FrameworkSettings.gameId`。初始值为 `hcgf.sample`。小游戏的 `Application.identifier` 可能为空。除非执行数据迁移，否则不要更改游戏 ID。

首次缺少游客身份时，会话创建身份并在进入 `Ready` 前保存。身份为空、损坏或写入失败时进入 `RecoveryRequired`。若已注册平台快照存储，由它确认写入。否则使用本地或编辑器存储。

## 拒绝过期回调

异步操作前保存完整的 `IPlayerSession.Current` 快照。应用结果前调用 `IsCurrent`。会话开始切换时，旧回调立即失效，过期凭据不能完成切换。

只有协调器使用 `BeginTransition` 与 `CompleteTransition`。Presenter 通过[账号服务](../Cloud/README.zh-CN.md)发起登录或迁移。后端登录需要安装认证器。会话模块本身不能迁移账号或证明生产身份。

正常关闭时，会话模块拒绝新切换，等待各服务完成当前主体的工作。存档模块完成处理后，会话进入 `Stopped`。直接调用 `PlayerSession.Stop()` 会立即让当前代次失效。
