# HCGF YooAsset 分包、热更与小游戏字体实战指南

[English](ASSET_AND_YOOASSET_GUIDE.md) | 简体中文

本指南指导团队如何从内置零资源原型（`ProceduralSampleAssetService`）平滑切换至正式的 **YooAsset `2.3.x`** 资源管线，满足小游戏 **`< 4 MB` 首包**、**`< 3 秒` 首屏启动**、微信/抖音本地缓存文件系统接入与 WebGL 中文字体渲染要求。

---

## 1. 拆除原型脚手架，正式启用 `YooAssetService`

起步工程在 `GameLifetimeScope.RegisterCustomAssetBackend` 中临时注册了 `ProceduralSampleAssetService`，以便新克隆仓库无需任何二进制 Prefab 即可直接运行。导入真实 UI Prefab 与音效后：

1. 按下方第 2 节配置 YooAsset Collector 分组并完成首次构建（或开启 `EditorSimulate` 模式）。
2. 在 `GameLifetimeScope.cs` 删除 `RegisterCustomAssetBackend` 覆写。保留 `ConfigureGame` 中的 `GameConfigBootStep.Register(builder, Manifest)`，它独立注册配置清单和启动步骤。计数器示例依赖原型 UI，移除原型后需提供对应资源或禁用示例菜单。
3. 在 `Boot.unity` 的 `GameLifetimeScope` Inspector 中按目标端挂载 `Assets/Settings/FrameworkSettings_App.asset` 或 `FrameworkSettings_MiniGame.asset`。

---

## 2. YooAsset Collector 标准收集配置表

严格对齐 [PROJECT_STRUCTURE.zh-CN.md](PROJECT_STRUCTURE.zh-CN.md)，确保只扫描入口目录，自动隔离 `.cs` 脚本与 `Assets/Game/Art/` 下的散图/FBX 子资产：

| 收集目录 | `CollectorType` | `PackRule` | 地址规则示例 | 推荐 Tag | 用途说明 |
|---|---|---|---|---|---|
| `Assets/Game/Shared/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` | `boot;common` | 通用确认框、Toast、飞币图标 Prefab（严控首包体积） |
| `Assets/Game/Data/Configs/Tables` | `MainAssetCollector` | `PackDirectory` | `Configs/Tables/<FileName>` | `boot` | `Configs/Tables/levels`, `Configs/Tables/shop` |
| `Assets/Game/Features/Home/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` | `boot` | 首屏必需的大厅主界面（`UI/HomeView`） |
| `Assets/Game/Features/<Meta>/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/<FileName>` | `feature_<name>` | 局外按需弹窗（`UI/ShopPopupView`、`UI/ResultPopupView`） |
| `Assets/Game/Features/Gameplay/Prefabs` | `MainAssetCollector` | `PackDirectory` | `UI/GameplayHudView` / `UI/GameplayPausePopupView` / `VFX/<FileName>` | `feature_gameplay` | 战斗 HUD 与高频池化实体 Prefab |
| `Assets/Game/Features/Gameplay/Levels` | `MainAssetCollector` | `PackSeparately` | `Levels/<FileName>` | `level_01`..`level_NN` | 方式 B：按关卡 Prefab 独立打小包 |
| `Assets/Game/Features/Gameplay/Scenes` | `MainAssetCollector` | `PackTopDirectory` | `Scenes/<FileName>` | `level_01`..`level_NN` | 方式 A：按关卡场景打分包（**严禁勾选进 Build Settings！**） |
| `Assets/Game/Art/Audio/BGM` | `MainAssetCollector` | `PackSeparately` | `Audio/Music/<FileName>` | `audio_bgm` | Vorbis 压缩长背景音乐独立分包 |
| `Assets/Game/Art/Audio/SFX` | `MainAssetCollector` | `PackDirectory` | `Audio/Sfx/<FileName>` | `boot` / `feature_gameplay` | ADPCM 短音效合包 |
| `Assets/Game/Art/Shaders` | `StaticAssetCollector` | `PackDirectory` | — | `boot` | 公共 Shader 依赖包，防止多 Bundle 重复编译 Shader |
| `Assets/Game/Art/Textures/Atlases` | `StaticAssetCollector` | `PackSeparately` | — | `boot` / `common` | 共享 `SpriteAtlas` 图集包，消除跨界面碎图冗余 |

> **子资产铁律**：`Assets/Game/Art/{Models,Materials,Textures}` 下的散图、材质与 FBX **不建 Collector**，由引用它们的 Prefab / 场景 / 图集通过 GUID 自动收集依赖。

---

## 3. 接入微信 / 抖音小游戏专用 YooAsset 文件系统

在微信与抖音 WebGL 环境中，浏览器默认 IndexedDB 无法直接利用 `wx.env.USER_DATA_PATH` / `ttfile://user` 的本地缓存与自动清理能力。请在各自的**小游戏隔离工程**中导入 YooAsset 官方 **MiniGame 扩展采样脚本**，并在 `GameLifetimeScope` 中重写 `CreateYooParametersFactory()`：

```csharp
using HCGF.Assets;
using YooAsset;

public sealed class MiniGameYooParametersFactory : DefaultYooInitParametersFactory
{
    protected override InitializeParameters CreateWeb(AssetSettings settings)
    {
        var remote = CreateRemoteServices(settings);
#if HCGF_WECHAT_MINIGAME && HCGF_WECHAT_SDK_INSTALLED
        var packageRoot = $"{WeChatWASM.WX.env.USER_DATA_PATH}/__GAME_FILE_CACHE/yoo";
        return new WebPlayModeParameters
        {
            WebServerFileSystemParameters = WechatFileSystemCreater.CreateFileSystemParameters(packageRoot, remote),
        };
#elif HCGF_DOUYIN_MINIGAME && HCGF_DOUYIN_SDK_INSTALLED
        return new WebPlayModeParameters
        {
            WebServerFileSystemParameters = TiktokFileSystemCreater.CreateFileSystemParameters("yoo", remote),
        };
#else
        return base.CreateWeb(settings);
#endif
    }
}
```

随后在 `GameLifetimeScope` 中挂载一行：
```csharp
protected override IYooInitParametersFactory CreateYooParametersFactory() => new MiniGameYooParametersFactory();
```

---

## 4. 小游戏首屏秒开与后台静默预下载策略

1. **启动期零阻塞下载**：保持 `FrameworkSettings_MiniGame.assets.bootDownloadTags = []` 且 `downloadAllOnBootForApp = false`，确保启动阶段只拉取几 KB 的 Manifest 清单，`< 3 秒` 直达大厅。
2. **大厅空闲期静默预热**：在 `HomeState.EnterAsync` 中将下一关与核心战斗 Tag 推入 `IPreloadService`：
   ```csharp
   _preload.EnqueueTags("feature_gameplay", $"level_{nextLevel:D2}");
   _preload.Resume();
   ```
3. **进战斗自动让出带宽与帧耗时**：在 `GameplayState.EnterAsync` 调用 `_preload.Pause()`，战斗期间暂停 CDN 并发下载。

---

## 5. WebGL 小游戏中文字体最佳实践（防中文口字乱码）

> **WebGL 必知陷阱**：Unity WebGL **不支持**读取宿主操作系统字库，且 Unity 内置 `LegacyRuntime.ttf` **不含任何中文字形**（直接渲染中文会变成空白或 `□□□` 方块）。

生产项目标准落地方式：
1. **全面采用 `TextMeshPro`（`TMP_FontAsset`）**：
   - 继承 `HCGF.UI.LocalizedTextViewBase` 编写 `TmpLocalizedTextView`（写入 `TMP_Text.text`），继承 `HCGF.Template.UI.ToastViewBase` 制作带 TMP 文本的正式 Toast 预制体并拖入 `TemplateUISettings.toastPrefab`。
2. **首包静态子集化字库（`< 800 KB`）+ 系统字体回退**：
   - 扫描 `Assets/Game/Data/Configs/Localization/*.json` 提取全项目多语言去重字符集（含常用标点与数字，通常 `1,500–2,500` 字），烘焙一张 **Static `TMP_FontAsset`**（体积仅 `~500 KB`），放入 `Assets/Game/Art/Fonts/` 设为 `StaticAssetCollector`（避免被复制进多个 UI Bundle）。
   - 若涉及玩家微信/抖音昵称等生僻字展示，进入大厅后通过微信 `WX.GetWXFont` 获取宿主系统字体注入动态 Fallback `TMP_FontAsset`，兼顾首包体积与零缺字体验。
