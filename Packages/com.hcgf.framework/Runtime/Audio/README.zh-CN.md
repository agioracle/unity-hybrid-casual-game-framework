# HCGF.Audio

[English](README.md)

通过 `IAudioService` 统一管理背景音乐、池化音效、持久化静音开关与中断静音逻辑。所有音频均经由 `IAssetService` 异步加载，并通过 `AssetLease<AudioClip>` 释放引用。

| | |
|---|---|
| 程序集 | `HCGF.Audio`（命名空间 `HCGF.Audio`） |
| 依赖 | `HCGF.Core`、`HCGF.Assets`、`UniTask`、`VContainer` |
| 安装方式 | `AudioInstaller`（模块 `hcgf.audio`）；Create Game 模块 ID `audio`；`FrameworkLifetimeScope` |

## 适用场景

所有背景音乐与界面/玩法音效都应通过 `HCGF.Audio` 播放，以自动响应切后台、广告中断、静音偏好与低内存释放。

## 配置与安装

`AudioInstaller` 将 `AudioService` 注册为入口点（`IAudioService`、`IInitializable`、`IDisposable`），并注册停机步骤 `hcgf.audio`（顺序 `875`）。它依赖 `IAssetService`、`IEventBus` 与 `IKeyValueStorage`。

在 `FrameworkLifetimeScope` 中，`AudioService.ReleaseSfxCache()` 会自动接入 `IMemoryPressureService`，收到低内存警告时释放已缓存的音效租约。

在微信或抖音小游戏平台，平台安装器可用基于 `InnerAudioContext` 的实现替换 `IAudioService`，以降低延迟和内存占用。

## 用法

| 类型 / 成员 | 用途 |
|---|---|
| `IAudioService` / `AudioService` | 音乐与音效服务：1 个循环音乐 `AudioSource` + 8 路音效池（首次实际播放时才延迟创建）。 |
| `MusicEnabled` / `SfxEnabled` | 静音开关，持久化到 `IKeyValueStorage`（键 `hcgf.audio.music`、`hcgf.audio.sfx`，默认开启）。 |
| `PlayMusicAsync` / `StopMusic` | 通过 `IAssetService` 加载音乐，按非缩放时间淡入淡出，切歌或停止时释放旧的 `AssetLease<AudioClip>`。 |
| `PreloadSfxAsync` | 预加载并缓存音效 `AssetLease<AudioClip>`，不提前创建 `AudioSource` 池。 |
| `PlaySfx` | 即发即忘音效播放，同一地址 50 ms 限流；优先选择空闲声道以防修改 `pitch` 影响正在播放的音效，全部繁忙时轮询复用。 |
| `ReleaseSfxCache` | 停止所有音效声道并释放全部已缓存的 `AssetLease<AudioClip>`。 |

```csharp
// 进入玩法前预加载高频音效
await _audio.PreloadSfxAsync("Audio/Sfx/Coin", ct);

// 使用游戏侧定义的资源地址播放循环背景音乐和限流音效
await _audio.PlayMusicAsync("Audio/Bgm/Lobby", fadeSeconds: 0.5f, ct);
_audio.PlaySfx("Audio/Sfx/Coin", volume: 0.8f, pitch: 1.05f);

// 离开场景或玩法模式时释放音效缓存
_audio.ReleaseSfxCache();
```

## 规则

- 必须传入在当前 `IAssetService` 后端中有效的游戏自定义资源地址；`HCGF.Audio` 不内置任何默认音频资源或地址。
- 在战斗或高频交互前用 `PreloadSfxAsync` 预加载常用音效，否则首次调用 `PlaySfx` 会先异步加载再播放。
- 在大场景或模式切换时调用 `ReleaseSfxCache()`，控制 WebGL 与小游戏的内存占用。
- 禁止在业务代码中直接修改 `AudioListener.pause`；应发布 `AppPauseEvent` 或 `AudioInterruptEvent`。`AudioService` 独立维护两个标志位，确保后台期间广告结束不会误恢复播放。
- 超过 2 秒的音频应启用压缩，以满足小游戏内存预算。
