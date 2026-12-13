# 玩家会话

最小根在提供存储后安装 `SessionInstaller(new SessionSettings(gameId, platformId))`；完整预设在平台初始化后自动执行。游戏读取 `IPlayerSession.Current`，异步前捕获完整快照，并通过 `IsCurrent` 拒绝旧回调。持久 `SaveScope` 标识游戏/平台/主体；瞬时 generation 不作为存储命名空间。

匿名身份仅在确认缺失时创建，持久化成功后才进入 Ready。空值、损坏或持久化失败进入 RecoveryRequired。开始切换立即使旧回调失效，过期 ticket 不能完成切换。`BeginTransition` / `CompleteTransition` 属于协调器 SPI，不是 Presenter 登录入口。持久账号切换及迁移回执由可选[账号/云协调器](../Cloud/README.zh-CN.md)实现，后端登录须安装选定的认证适配器；仅安装 Session 不会执行账号迁移或认证生产身份。

如已注册平台快照存储，则由其确认身份持久化；否则使用本地/Editor 存储。不同平台的命名空间独立，不隐式共享账号。

完整预设使用显式 FrameworkSettings.gameId（示例为 hcgf.sample），因为小游戏 WASM 中 Application.identifier 可能为空。发布前设置游戏命名空间并保持稳定，改名必须安排数据迁移。

协调退出时，Session 先拒绝新的账号切换，让已发起的操作按原玩家身份完成。存档清理完成后会话进入 Stopped。直接调用 `PlayerSession.Stop()` 仍会立即使当前代次失效。

平台工厂已注册 SessionSettings 时，调用 `SessionInstaller.InstallWithRegisteredSettings(builder)`，保留和标准安装器一致的关闭顺序。
