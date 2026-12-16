# 从干净仓库到第一次可见修改

[English](QUICKSTART.md)

**只想体验完整游戏**，直接打开 [Samples](../Samples/README.zh-CN.md)。**准备开发自己的游戏**，在单独的工作副本里按本页操作。初始化会在当前目录替换受管启动文件并移除未选套件。

## 1. 准备工作副本

1. 使用已拉取 Git LFS 内容的全新检出。保留隐藏文件、`LICENSE`、Unity 元数据、Packages、Sources 和 Tools。不要复制 Library、Temp、日志和已有隔离工程。初始化前保存一个可回退的干净版本。
2. 安装 Unity **2022.3.62f3** 和目标平台构建模块。初次使用建议选 JSON，准备 Python 3.9 以上版本。Unity 找不到 Python 时，在启动编辑器的环境中将 `HCGF_PYTHON` 指向解释器可执行文件。选 Excel 时再准备[导表依赖](CONFIG_PIPELINE.zh-CN.md)。
3. 打开同时包含 `Assets`、`Packages`、`ProjectSettings` 的文件夹，等编译结束。已有 `game-profile.json` 表示工程已初始化。存在 `.hcgf-profile.json` 表示当前是平台副本，修改共享代码请回到游戏主工程。

## 2. 只初始化一次

打开 **HCGF → Create Game**。编辑器与下方命令行方法任选其一。

1. **Project**。显示名填 `Orbit`，用自己的永久小写存档 ID 替换示例 `com.studio.orbit`。先不勾选目标平台，点击 **Next**。
2. **Modules**。保留 JSON。基础工程无需额外勾选。若要练习后面的广告版升级，现在勾选 Advertising。点击 **Preview**。
3. **Review**。核对输出目录、自动依赖、套件和模拟服务提示。点击 **Initialize project** 并等待重新导入。输入变化时重新预览。

使用命令行时先关闭 Unity。从**游戏副本根目录**运行第一条命令，核对计划后再运行第二条。命令行会重新计算计划。需要广告或平台副本时，给两条命令都追加 `--module ads` 或 `--platform Android --platform WeChat`。

```sh
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json --preview
python3 Tools/create_game.py --id com.studio.orbit --name Orbit --config json
```

检查 `game-profile.json` 的 `platform` 为 `Shared`，并确认生成 `game-platforms.json` 和 `.hcgf/` 本地备份。两份设置预设会写入游戏 ID 和同一份随机生成的存档盐。后续版本保留这两项。主工程创建成功而某个平台失败时，只重试同步。

初始化会裁剪示例依赖的套件。需要运行 Samples 或查看完整模块说明时，请使用保留的未初始化仓库。升级命令只接受游戏主工程，不要传入平台副本。

## 3. 验证游戏读取了自己的数据

打开 `Assets/Game/Scenes/Boot.unity` 并点击 Play。首屏应显示产品名和本地化就绪文字。这就是新游戏的起点。停止 Play。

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

## 5. 可选的广告版升级

准备**生成器版本相同的未初始化框架仓库**，与已关闭的广告版游戏目录 `Orbit` 同级。原游戏应有广告且未启用账号。第一条预览，第二条写入尚不存在的同级新目录。仅需内购而不需要云进度时，两条都去掉 `--cloud`。

```sh
python3 Tools/upgrade_game.py ../Orbit --cloud
python3 Tools/upgrade_game.py ../Orbit --cloud --output ../OrbitHybrid
```

遇到自定义装配冲突时手动合并。升级复制标准 Unity 输入、Sources、项目清单、Tools 和部分根文件。单独核对额外根目录资料。重建平台副本，确认旧档、归属和订单恢复后再开放购买。见[恢复指南](TROUBLESHOOTING_AND_QA.zh-CN.md)。
