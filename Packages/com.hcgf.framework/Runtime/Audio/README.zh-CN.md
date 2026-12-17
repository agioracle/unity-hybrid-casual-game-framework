# HCGF.Audio

[English](README.md)

通过 `IAudioService` 控制背景音乐和音效。`AudioService` 管理播放、中断和音频缓存。

## 播放与内存管理

- 初始化时读取偏好并订阅中断事件。首次成功加载并播放音乐或音效时才创建音源。仅预加载音效不会创建音源。
- 背景音乐使用独立的 `AudioSource` 循环播放。淡入淡出不受时间缩放影响。切换曲目时释放上一个 `AssetLease<AudioClip>`，减少 WebAssembly 内存占用。
- 音效池复用 8 个音源。优先选取空闲音源，避免改变正在播放的音效音高。全部占用时轮流复用。同一音效的最小播放间隔为 50 ms。
- `AppPauseEvent` 更新 `_isAppPaused`，`AudioInterruptEvent` 更新 `_isAdInterrupted`。应用在后台时，即使广告结束也不会恢复播放。
- 完整的 `FrameworkLifetimeScope` 预设将缓存接入 `IMemoryPressureService`。收到内存警告时释放闲置音效。

## 使用游戏自定义地址

```csharp
await _audio.PlayMusicAsync("Audio/BGM_Lobby", fadeSeconds: 0.5f, ct);
_audio.PlaySfx("Audio/SFX_Coin", volume: 0.8f, pitch: 1.05f);
```
