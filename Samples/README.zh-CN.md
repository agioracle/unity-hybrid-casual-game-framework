# 运行与验证 HCGF 示例游戏

[English](README.md)

用 Unity 2022.3.62f3 打开本目录。[包清单](Packages/manifest.json)通过本地 UPM 路径引用上级仓库的框架和模板套件。保留 `Samples/` 的相对位置，根工程无需初始化。

## 一次完整体验

1. 打开 `Assets/Game/Scenes/Boot.unity` 并点击 Play。从首页进入对局，暂停、继续、完成结算并返回首页。记录结算前后的余额。
2. 尝试英雄升级、任务或签到、商店和语言切换。检查未解锁和已领取状态。重启后确认进度保留，奖励没有重复发放。
3. 停止运行，保持 Boot 打开，选择 **HCGF → Samples → Play Local Account and Store**。在商店测试去广告，用调试面板的 Simulation 命令验证停售、恢复和同步。再次正常 Play 回到离线存档。

从 [GameLifetimeScope](Assets/Game/Bootstrap/GameLifetimeScope.cs) 追踪服务注册，从 [Features](Assets/Game/Features) 查找界面与玩法。示例业务规则留在这里，通用机制在上级框架和套件实现。开发新游戏请使用[建项向导](../Docs/QUICKSTART.zh-CN.md)。

## 排查示例预制体

停止运行并打开 Boot。通过 **HCGF → Starter → Startup Diagnostics** 查看本次编辑器会话的启动错误，用 **Check Prefabs** 核查地址和引用。需要加入预制体时，在 Project 选择预制体根资源并执行 **Bind Selected Prefab**。工具按 `UI/预制体名` 写入 Starter Prefabs。确认窗口使用相同地址后保存 Boot。这些菜单来自[示例编辑器脚本](Assets/Game/Editor/StarterPrefabMenu.cs)，新游戏的本地加载器接入方式见[计分教程](../Docs/FEATURE_COOKBOOK.zh-CN.md)。

## 修改并验证示例

从**仓库根目录**执行。修改 `Samples/Sources/ConfigSource/JSON/` 后先运行第一条命令并审查生成差异。只读验证从第二条开始。

```sh
python3 Sources/ConfigSource/export_configs.py --sample
python3 Sources/ConfigSource/export_configs.py --sample --check
python3 Tools/verification/verify_sample.py
```

验证器把输入复制到临时目录，检查本地包，执行 EditMode、PlayMode、资产与契约检查。平台验证见 [SDK 接入](../Docs/PLATFORM_SDK_AND_RELEASE.zh-CN.md)。不要把 SDK 或构建产物放入本目录。

本地预制体目录、测试账号、模拟商店、本机同步和默认存档盐用于开发验证。发布前须完成相应替换和[设备及渠道验收](../Docs/TROUBLESHOOTING_AND_QA.zh-CN.md)。
