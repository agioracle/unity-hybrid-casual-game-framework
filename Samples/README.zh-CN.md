# 运行与验证 HCGF 示例游戏

[English](README.md)

用 Unity 2022.3.62f3 直接打开 `Samples/`，保留框架根工程的未初始化状态。请勿移动示例目录。[包清单](Packages/manifest.json)使用 UPM 相对路径，从上级仓库加载框架和模板套件。

在示例中，`GameLifetimeScope.InstallConfiguration` 分别安装本地表和远程参数服务。启动时只加载本地表。在调试面板选择 **LiveOps → Toggle A/B RemoteCfg**，观察体力消耗和广告奖励倍数变化。覆盖值只保存在内存中，示例不访问远程后端。

示例商店演示 `remove_ads`。**Test Credit** 是 Create Game 生成的模拟商店命令。示例中的 **[System] Reset Progress** 仅用于测试存档，会保留受保护记录，也不会删除账号或云端数据。

## 一次完整体验

1. 打开 `Assets/Game/Scenes/Boot.unity`，点击 Play。从首页开始对局，暂停后继续，直至本局结束。记录结算前后的余额，然后返回首页。
2. 尝试英雄升级、任务或签到、商店和语言切换。检查未解锁和已领取状态。重启后确认进度保留，奖励没有重复发放。
3. 停止运行，保持 Boot 打开，选择 **HCGF → Samples → Play Local Account and Store**。在商店测试去广告，用调试面板的 Simulation 命令验证停售、恢复和同步。再次正常 Play 回到离线存档。

从 [GameLifetimeScope](Assets/Game/Bootstrap/GameLifetimeScope.cs) 追踪服务注册，从 [Features](Assets/Game/Features) 查找界面与玩法。示例业务规则留在这里，通用机制在上级框架和套件实现。开发新游戏请使用[建项向导](../Docs/QUICKSTART.zh-CN.md)。

## 排查示例预制体

停止运行，打开 Boot。选择 **HCGF → Starter → Startup Diagnostics**，查看本次编辑器会话中的启动错误。选择 **Check Prefabs**，检查地址和引用。

要添加预制体，在 Project 窗口中选择预制体根资源，再选择 **Bind Selected Prefab**。工具会将 `UI/<prefab-name>` 写入 Starter Prefabs。用相同的地址注册窗口，然后保存 Boot。这些[编辑器工具](Assets/Game/Editor/StarterPrefabMenu.cs)仅用于示例工程。新游戏的接入步骤见[计分教程](../Docs/FEATURE_COOKBOOK.zh-CN.md)。

## 修改并验证示例

从**仓库根目录**执行。修改 `Samples/Sources/ConfigSource/JSON/` 后先运行第一条命令并审查生成差异。只读验证从第二条开始。

```sh
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

验证器把输入复制到临时目录，检查本地包，执行 EditMode、PlayMode、资产与契约检查。平台验证见 [SDK 接入](../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。不要把 SDK 或构建产物放入本目录。

本地预制体目录、测试账号、模拟商店、本机同步和默认存档盐用于开发验证。发布前须完成相应替换和[设备及渠道验收](../Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)。
