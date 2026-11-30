# HCGF.Audio

English | [简体中文](README.zh-CN.md)

Allocation-free BGM and SFX playback with fixed voice pooling, spam throttling, and automatic pause/ad-interrupt isolation.

## Key Components

- **`IAudioService` / `AudioService`**:
  - Dedicated looping BGM `AudioSource` with smooth unscaled-time fade-in/out and automatic unloading of previous BGM `AssetLease<AudioClip>` to minimize WASM memory.
  - Fixed 8-voice SFX pool preferring idle `AudioSource`s first (prevents pitch warping) before round-robin stealing.
  - Per-clip throttling (`50 ms`) to prevent audio clipping during coin showers.
  - Independently tracks `_isAppPaused` (`AppPauseEvent`) and `_isAdInterrupted` (`AudioInterruptEvent`) so ad teardown never unmutes audio while backgrounded.
  - Wired into `IMemoryPressureService` by `FrameworkLifetimeScope` to release cached SFX under low-memory pressure.

## Quick Usage

```csharp
await _audio.PlayMusicAsync("Audio/BGM_Lobby", fadeSeconds: 0.5f, ct);
_audio.PlaySfx("Audio/SFX_Coin", volume: 0.8f, pitch: 1.05f);
```
