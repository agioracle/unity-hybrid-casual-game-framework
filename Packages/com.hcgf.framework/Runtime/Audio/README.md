# HCGF.Audio

[简体中文](README.zh-CN.md)

Manages background music, pooled sound effects, persisted mute toggles, and interruption handling through `IAudioService`. Clips are loaded asynchronously through `IAssetService` and released via `AssetLease<AudioClip>`.

| | |
|---|---|
| Assembly | `HCGF.Audio` (namespace `HCGF.Audio`) |
| Depends on | `HCGF.Core`, `HCGF.Assets`, `UniTask`, `VContainer` |
| Installed by | `AudioInstaller` (module `hcgf.audio`); module ID `audio` in Create Game; `FrameworkLifetimeScope` |

## When to use

Use `HCGF.Audio` for all music and UI/gameplay SFX so playback automatically respects app pause, ad interruptions, mute preferences, and low-memory cleanup.

## Setup

`AudioInstaller` registers `AudioService` as an entry point (`IAudioService`, `IInitializable`, `IDisposable`) and registers shutdown step `hcgf.audio` (order `875`). It requires `IAssetService`, `IEventBus`, and `IKeyValueStorage`.

In `FrameworkLifetimeScope`, `AudioService.ReleaseSfxCache()` is also wired to `IMemoryPressureService` so low-memory warnings free cached SFX clips.

For WeChat or Douyin mini-games, a platform installer can replace `IAudioService` with an `InnerAudioContext`-based implementation for lower latency and memory usage.

## Usage

| Type / Member | Purpose |
|---|---|
| `IAudioService` / `AudioService` | Music and SFX playback service with 1 looping music source and an 8-voice SFX pool (created lazily on first playback). |
| `MusicEnabled` / `SfxEnabled` | Mute toggles persisted to `IKeyValueStorage` under `hcgf.audio.music` and `hcgf.audio.sfx` (default enabled). |
| `PlayMusicAsync` / `StopMusic` | Loads a music clip via `IAssetService`, cross-fades in unscaled time, and disposes the previous `AssetLease<AudioClip>` on switch or stop. |
| `PreloadSfxAsync` | Loads and caches an `AudioClip` lease without allocating `AudioSource` voices. |
| `PlaySfx` | Fire-and-forget SFX playback with a 50 ms per-clip rate limit; picks an idle voice first (preserving pitch on active clips) before round-robin stealing. |
| `ReleaseSfxCache` | Stops active SFX voices and disposes all cached `AssetLease<AudioClip>` handles. |

```csharp
// Preload frequent SFX before entering gameplay
await _audio.PreloadSfxAsync("Audio/Sfx/Coin", ct);

// Play looping BGM and rate-limited SFX using game-defined asset addresses
await _audio.PlayMusicAsync("Audio/Bgm/Lobby", fadeSeconds: 0.5f, ct);
_audio.PlaySfx("Audio/Sfx/Coin", volume: 0.8f, pitch: 1.05f);

// Release cached SFX leases when leaving a scene or gameplay mode
_audio.ReleaseSfxCache();
```

## Rules

- Supply game-defined asset addresses that exist in the active `IAssetService` backend; `HCGF.Audio` ships no default clips or addresses.
- Preload frequent gameplay SFX with `PreloadSfxAsync` before combat or fast interactions; otherwise the first `PlaySfx` call loads asynchronously before playing.
- Call `ReleaseSfxCache()` on major scene or mode transitions to keep WebGL/mini-game memory bounded.
- Never toggle `AudioListener.pause` directly from gameplay; publish `AppPauseEvent` or `AudioInterruptEvent` instead. `AudioService` tracks both flags independently so an ad ending while backgrounded never unpauses audio.
- Compress audio clips longer than two seconds to stay within mini-game memory budgets.
