# 从干净仓库到第一次可见修改

[English](QUICKSTART.md)

**体验示例游戏**时，直接打开 [Samples](../Samples/README.zh-CN.md)。

2.3 的 **Local services** 默认同时启用表和多语言。只做广告时勾选 Advertising 即可。要测试去广告购买，请选 In-app purchases 和 Permanent entitlements。下文的广告版升级命令会自动选择这两项。

**创建游戏**时，请使用单独的框架副本。初始化会替换副本中由框架管理的启动文件，并删除未选择的套件。

初始化前，`Assets/Game` 只有带相机的 `Scenes/Boot.unity` 和 Unity 元数据。此时点击 Play 不会显示游戏界面。创建完成并等待编译后，重新打开 Boot 场景再运行。

## 1. 准备工作副本

1. 使用 Git LFS 重新检出一份工程。保留隐藏文件、`LICENSE`、Unity 元数据、Packages、Sources 和 Tools。不要复制 Library、Temp、日志或已有的隔离工程。初始化前，保存一个可以回退的干净版本。
2. 安装 Unity **2022.3.62f3** 和目标平台的构建模块。初次使用建议选择 JSON，并安装 Python 3.9 或更高版本。如果 Unity 找不到 Python，请在启动编辑器前将环境变量 `HCGF_PYTHON` 设为解释器路径。只有选择 Excel 时才需要安装[配套工具](CONFIG_PIPELINE.zh-CN.md)。
3. 打开同时包含 `Assets`、`Packages` 和 `ProjectSettings` 的目录，等待编译完成。如果存在 `.hcgf-profile.json`，当前工程是平台副本，请回到游戏主工程修改共享代码。如果存在 `game-profile.json`，说明工程已初始化，请跳过建项步骤。

## 2. 只初始化一次

以下两种方式**只选一种**。两种方式都会修改当前副本。

### Unity 编辑器

打开 **HCGF → Create Game**。

1. **Project**。显示名填 `Orbit`，用自己的永久小写存档 ID 替换示例 `com.studio.orbit`。先不勾选目标平台，点击 **Next**。
2. **Features**。保留 JSON。无需远程参数时，保持 Remote Config 未勾选。展开 **Included framework** 查看内置能力。基础工程无需额外勾选。若要练习后面的广告版升级，现在勾选 Advertising。**Automatic dependencies** 只显示额外引入的能力，每项下方的 **Required by** 标明引入原因。点击 **Preview**。
3. **Review**。核对输出目录、自动依赖、套件和模拟服务提示。点击 **Initialize project** 并等待重新导入。输入变化时重新预览。

### 命令行

关闭 Unity，在**游戏副本根目录**运行第一条命令。核对计划后再运行第二条命令。第二条命令会重新计算计划。需要广告时，给两条命令都追加 `--module ads`。需要 Android 和微信副本时，给两条命令都追加 `--platform Android --platform WeChat`。

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

### 检查初始化结果

检查 `game-profile.json` 的 平台字段为 `platform: Shared`，并确认生成 `game-platforms.json` 和 `.hcgf/` 本地备份。两份设置预设会写入游戏 ID 和同一份随机生成的存档盐。后续版本保留这两项。主工程创建成功而某个平台失败时，只重试同步。

初始化会裁剪示例依赖的套件。需要运行 Samples 或查看完整模块说明时，请使用保留的未初始化仓库。升级命令只接受游戏主工程，不要传入平台副本。

## 3. 验证游戏读取了自己的数据

打开 `Assets/Game/Scenes/Boot.unity` 并点击 Play。使用默认 JSON 设置时，首屏应显示产品名和翻译后的就绪文字。停止 Play。

下面的翻译练习需要 JSON 和多语言服务。**Localization Only** 直接读取 `startup.ready`。**Tables Only** 和 **None** 显示 `Framework ready`。如果 JSON 工程只启用了表格，请先在 **Manage Modules** 增装 **Localization**。详见[本地服务选择](INTRODUCTION.zh-CN.md)。

JSON 模式下打开 `Sources/ConfigSource/JSON/Localization/loc_en.json` 和 `loc_zh.json`。把两份文件中 `startup.ready` 的 `value` 改成容易识别的测试文字，保持 `settings.json` 对该键的引用。依次使用 **HCGF → Config → Export Configs** 和 **Validate Configs**，或运行下面两条命令。重新启动 Boot，应看到新文字。

```sh
python3 Sources/ConfigSource/export_configs.py
python3 Sources/ConfigSource/export_configs.py --check
```

在 Unity Test Runner 的 PlayMode 页运行 `StarterPlayTests.BootInteractAndReload`。默认断言检查产品名，新文字需要另行核对。接下来可制作[计分界面](FEATURE_COOKBOOK.zh-CN.md)。

## 4. 添加平台

关闭目标平台编辑器，在游戏主工程选择 **HCGF → Sync to Target Platforms**，勾选目标并点击 **Sync All**。从成功行点击 **Open**。也可从主工程运行以下命令。

```sh
python3 Tools/sync_profiles.py --add Android
python3 Tools/sync_profiles.py
```

检查 `IsolatedProjects/Profiles/Android` 和 `.hcgf/last-sync.json`。无修改时再次同步，更新与删除数应为零。SDK 接入见[平台交付](PLATFORM_SDK_AND_RELEASE.zh-CN.md)。

初始化后需要新增功能时，在游戏主工程打开 **HCGF → Manage Modules**，按[增量安装指南](INTRODUCTION.zh-CN.md)预览并应用变更。

## 5. 可选的广告版升级

准备**生成器版本相同的未初始化框架仓库**，与已关闭的广告版游戏目录 `Orbit` 同级。原游戏应有广告且未启用账号。第一条预览，第二条写入尚不存在的同级新目录。仅需内购而不需要云进度时，两条都去掉 `--cloud`。

```sh
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

遇到自定义装配冲突时手动合并。升级复制标准 Unity 输入、Sources、项目清单、Tools 和部分根文件。单独核对额外根目录资料。重建平台副本，确认旧档、归属和订单恢复后再开放购买。见[恢复指南](TROUBLESHOOTING_AND_QA.zh-CN.md)。
