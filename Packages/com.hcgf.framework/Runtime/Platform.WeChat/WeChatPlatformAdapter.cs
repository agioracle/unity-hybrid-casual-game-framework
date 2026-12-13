#if HCGF_WECHAT_MINIGAME
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using UnityEngine;
using WeChatWASM;

namespace HCGF.Platform.WeChat
{
    /// <summary>
    /// WeChat Mini Game storage backed by <c>WX.StorageSetStringSync</c> / <c>WX.StorageGetStringSync</c>.
    /// WebGL uses direct host synchronous storage; Editor uses the SDK test adapter.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class WeChatStorage : IKeyValueStorage
    {
        public bool HasKey(string key)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return MiniGameSyncStorage.HasKey(key);
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) return PlayerPrefs.HasKey(key);
#endif
            return WX.StorageHasKeySync(key);
#endif
        }

        public string GetString(string key, string defaultValue = null)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return MiniGameSyncStorage.GetString(key, defaultValue);
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) return PlayerPrefs.GetString(key, defaultValue ?? string.Empty);
#endif
            return WX.StorageGetStringSync(key, defaultValue ?? string.Empty);
#endif
        }

        public void SetString(string key, string value)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            MiniGameSyncStorage.SetString(key, value);
            return;
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) { PlayerPrefs.SetString(key, value ?? string.Empty); return; }
#endif
            WX.StorageSetStringSync(key, value ?? string.Empty);
#endif
        }

        public int GetInt(string key, int defaultValue = 0)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return MiniGameSyncStorage.GetInt(key, defaultValue);
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) return PlayerPrefs.GetInt(key, defaultValue);
#endif
            return WX.StorageGetIntSync(key, defaultValue);
#endif
        }

        public void SetInt(string key, int value)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            MiniGameSyncStorage.SetInt(key, value);
            return;
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) { PlayerPrefs.SetInt(key, value); return; }
#endif
            WX.StorageSetIntSync(key, value);
#endif
        }

        public void Delete(string key)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            MiniGameSyncStorage.Delete(key);
            return;
#else
#if UNITY_EDITOR
            if (!Application.isPlaying) { PlayerPrefs.DeleteKey(key); return; }
#endif
            WX.StorageDeleteKeySync(key);
#endif
        }

        public void Flush()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) PlayerPrefs.Save();
#endif
        }
    }

    /// <summary>
    /// Adapter for WeChat Mini Game (<c>WeChatWASM.WX</c>).
    /// Bridges <c>WX.OnShow</c>/<c>WX.OnHide</c> into <see cref="AppPauseEvent"/>, computes safe area below the
    /// WeChat capsule menu button, and binds login, share, haptics, rewarded video ads, and JS GC.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class WeChatPlatformService : IPlatformService, IDisposable
    {
        private readonly IEventBus _bus;
        private readonly PlatformSettings _settings;
        private Action<OnShowListenerResult> _onShow;
        private Action<GeneralCallbackResult> _onHide;
        private Action<OnMemoryWarningListenerResult> _onMemoryWarning;
        private Vector2Int _cachedSafeScreen;
        private Rect _cachedSafeRect;

        internal static bool IsSdkInitialized { get; private set; }

        [UnityEngine.Scripting.Preserve]
        public WeChatPlatformService(IEventBus bus, PlatformSettings settings)
        {
            _bus = bus;
            _settings = settings;
        }

        public PlatformKind Kind => PlatformKind.WeChatMiniGame;
        public bool IsMiniGame => true;
        public string AppVersion => Application.version;
        public string SystemLanguage
        {
            get
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) return Application.systemLanguage.ToString();
#endif
                if (!IsSdkInitialized) return Application.systemLanguage.ToString();
                var lang = WX.GetAppBaseInfo()?.language;
                return !string.IsNullOrEmpty(lang) ? lang : Application.systemLanguage.ToString();
            }
        }

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            var tcs = new UniTaskCompletionSource();
            WX.InitSDK(code =>
            {
                IsSdkInitialized = true;
                Log.Info("WeChat", $"WX.InitSDK completed ({code})");
                _onShow = _ =>
                {
                    _cachedSafeScreen = default;
                    _bus.Publish(new AppPauseEvent(false));
                };
                _onHide = _ => _bus.Publish(new AppPauseEvent(true));
                _onMemoryWarning = res => _bus.Publish(new MemoryWarningEvent(res != null && res.level >= 10 ? 1 : 0));
                WX.OnShow(_onShow);
                WX.OnHide(_onHide);
                WX.OnMemoryWarning(_onMemoryWarning);
                SetTargetFrameRate(_settings.targetFrameRate);
                SetKeepScreenOn(_settings.keepScreenOnInGameplay);
#if !UNITY_EDITOR
                WX.ReportGameStart();
#endif
                tcs.TrySetResult();
            });
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public Rect GetSafeArea()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) return Screen.safeArea;
#endif
            if (!IsSdkInitialized) return Screen.safeArea;
            if (_cachedSafeScreen.x == Screen.width && _cachedSafeScreen.y == Screen.height && _cachedSafeRect.width > 0f)
                return _cachedSafeRect;

            var info = WX.GetWindowInfo();
            var menu = WX.GetMenuButtonBoundingClientRect();
            if (info?.safeArea == null || info.windowWidth <= 0 || info.windowHeight <= 0) return Screen.safeArea;

            var scaleX = (float)Screen.width / (float)info.windowWidth;
            var scaleY = (float)Screen.height / (float)info.windowHeight;

            var safe = info.safeArea;
            var xMin = (float)safe.left * scaleX;
            var xMax = (float)safe.right * scaleX;
            var yMin = (float)(info.windowHeight - safe.bottom) * scaleY;
            // Reserve space below the top-right WeChat capsule button so top HUD currencies never overlap it.
            var topInsetPx = menu != null ? Math.Max(safe.top, menu.bottom + 4) : safe.top;
            var yMax = (float)(info.windowHeight - topInsetPx) * scaleY;

            _cachedSafeScreen = new Vector2Int(Screen.width, Screen.height);
            _cachedSafeRect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return _cachedSafeRect;
        }

        public UniTask<AuthUser> LoginAsync(CancellationToken cancellationToken = default)
        {
            var tcs = new UniTaskCompletionSource<AuthUser>();
            WX.Login(new LoginOption
            {
                success = res => tcs.TrySetResult(new AuthUser(null, res.code, null, null, false)),
                fail = err => tcs.TrySetException(new Exception($"WX.Login failed: {err.errMsg}")),
            });
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public UniTask<bool> ShareAsync(SharePayload payload, CancellationToken cancellationToken = default)
        {
            WX.ShareAppMessage(new ShareAppMessageOption
            {
                title = payload.Title,
                imageUrl = payload.ImageUrl,
                query = payload.Query,
            });
            return UniTask.FromResult(true);
        }

        public void TriggerGC()
        {
            GC.Collect();
            WX.TriggerGC();
        }

        public void SetTargetFrameRate(int fps) => Application.targetFrameRate = fps;

        public void SetKeepScreenOn(bool keepOn)
        {
            WX.SetKeepScreenOn(new SetKeepScreenOnOption { keepScreenOn = keepOn });
        }

        public void Dispose()
        {
            if (_onShow != null) WX.OffShow(_onShow);
            if (_onHide != null) WX.OffHide(_onHide);
            if (_onMemoryWarning != null) WX.OffMemoryWarning(_onMemoryWarning);
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class WeChatHapticsService : IHapticsService
    {
        private const string KeyEnabled = "hcgf.haptics.enabled";
        private readonly IKeyValueStorage _storage;
        private bool _enabled;

        [UnityEngine.Scripting.Preserve]
        public WeChatHapticsService(IKeyValueStorage storage)
        {
            _storage = storage;
            _enabled = _storage.GetInt(KeyEnabled, 1) == 1;
        }

        public bool Enabled
        {
            get => _enabled;
            set
            {
                _enabled = value;
                _storage.SetInt(KeyEnabled, value ? 1 : 0);
            }
        }

        public void Play(HapticStyle style)
        {
            if (!_enabled) return;
            var type = style switch
            {
                HapticStyle.Light => "light",
                HapticStyle.Medium => "medium",
                _ => "heavy",
            };
            WX.VibrateShort(new VibrateShortOption { type = type });
        }
    }

    [UnityEngine.Scripting.Preserve]
#if HCGF_WECHAT_SDK_INSTALLED
    [HCGF.Core.Modules.ProductionAdapter("WeChatMiniGame")]
#endif
    public sealed class WeChatAdProvider : IAdProvider
    {
        private readonly PlatformSettings _settings;
        private readonly System.Collections.Generic.Dictionary<string, RewardedSlot> _rewardedSlots =
            new System.Collections.Generic.Dictionary<string, RewardedSlot>();
        private readonly System.Collections.Generic.Dictionary<string, InterstitialSlot> _interstitialSlots =
            new System.Collections.Generic.Dictionary<string, InterstitialSlot>();

        [UnityEngine.Scripting.Preserve]
        public WeChatAdProvider(PlatformSettings settings) => _settings = settings;

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            // Pre-create default slots so first ad impression is warm.
            if (!string.IsNullOrEmpty(_settings.rewardedAdUnitId)) GetOrCreateRewarded(_settings.rewardedAdUnitId);
            if (!string.IsNullOrEmpty(_settings.interstitialAdUnitId)) GetOrCreateInterstitial(_settings.interstitialAdUnitId);
            return UniTask.CompletedTask;
        }

        public bool IsRewardedReady(string placement)
        {
            var unitId = _settings.ResolveRewardedUnitId(placement);
            if (string.IsNullOrEmpty(unitId)) return false;
            return GetOrCreateRewarded(unitId).Ready;
        }

        public bool IsInterstitialReady(string placement)
        {
            var unitId = _settings.ResolveInterstitialUnitId(placement);
            return !string.IsNullOrEmpty(unitId) && GetOrCreateInterstitial(unitId) != null;
        }

        public UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken)
        {
            var unitId = _settings.ResolveRewardedUnitId(placement);
            if (string.IsNullOrEmpty(unitId)) return UniTask.FromResult(AdResult.NotReady);
            return GetOrCreateRewarded(unitId).ShowAsync(cancellationToken);
        }

        public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken cancellationToken)
        {
            var unitId = _settings.ResolveInterstitialUnitId(placement);
            if (string.IsNullOrEmpty(unitId)) return UniTask.FromResult(AdResult.NotReady);
            return GetOrCreateInterstitial(unitId).ShowAsync(cancellationToken);
        }

        public void ShowBanner(string placement) { }
        public void HideBanner() { }

        private RewardedSlot GetOrCreateRewarded(string unitId)
        {
            if (!_rewardedSlots.TryGetValue(unitId, out var slot))
            {
                slot = new RewardedSlot(unitId);
                _rewardedSlots[unitId] = slot;
            }
            return slot;
        }

        private InterstitialSlot GetOrCreateInterstitial(string unitId)
        {
            if (!_interstitialSlots.TryGetValue(unitId, out var slot))
            {
                slot = new InterstitialSlot(unitId);
                _interstitialSlots[unitId] = slot;
            }
            return slot;
        }

        private sealed class RewardedSlot
        {
            private readonly WXRewardedVideoAd _ad;
            private UniTaskCompletionSource<AdResult> _pending;
            public bool Ready { get; private set; }

            public RewardedSlot(string unitId)
            {
                _ad = WX.CreateRewardedVideoAd(new WXCreateRewardedVideoAdParam { adUnitId = unitId, multiton = false });
                _ad.OnLoad(_ => Ready = true);
                _ad.OnError(err =>
                {
                    Ready = false;
                    Log.Warning("WeChat.Ads", $"Rewarded error ({unitId}): {err?.errMsg}");
                    var tcs = _pending;
                    _pending = null;
                    tcs?.TrySetResult(AdResult.Failed);
                });
                _ad.OnClose(res =>
                {
                    Ready = false;
                    var rewarded = res != null && res.isEnded;
                    var tcs = _pending;
                    _pending = null;
                    tcs?.TrySetResult(rewarded ? AdResult.Rewarded : AdResult.Dismissed);
                    _ad.Load(); // Preload next impression immediately so IsRewardedReady warms back up.
                });
            }

            public async UniTask<AdResult> ShowAsync(CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                if (_pending != null) return AdResult.NotReady;
                Ready = false;
                var tcs = new UniTaskCompletionSource<AdResult>();
                _pending = tcs;
                try
                {
                    _ad.Show(
                        _ => { },
                        err =>
                        {
                            Log.Warning("WeChat.Ads", $"Rewarded Show rejected: {err?.errMsg}");
                            if (ReferenceEquals(_pending, tcs)) _pending = null;
                            tcs.TrySetResult(AdResult.Failed);
                            _ad.Load();
                        });
                }
                catch
                {
                    if (ReferenceEquals(_pending, tcs)) _pending = null;
                    throw;
                }
                // Host callbacks have no request ID. Keep the receiver until OnClose or OnError.
                return await tcs.Task.AttachExternalCancellation(ct);
            }
        }

        private sealed class InterstitialSlot
        {
            private readonly WXInterstitialAd _ad;
            private UniTaskCompletionSource<AdResult> _pending;

            public InterstitialSlot(string unitId)
            {
                _ad = WX.CreateInterstitialAd(new WXCreateInterstitialAdParam { adUnitId = unitId });
                // Registered once per slot: zero listener leak across impressions, and errors never hang AdsService.
                _ad.OnError(err =>
                {
                    Log.Warning("WeChat.Ads", $"Interstitial error ({unitId}): {err?.errMsg}");
                    var tcs = _pending;
                    _pending = null;
                    tcs?.TrySetResult(AdResult.Failed);
                });
                _ad.OnClose(() =>
                {
                    var tcs = _pending;
                    _pending = null;
                    tcs?.TrySetResult(AdResult.Dismissed);
                });
            }

            public async UniTask<AdResult> ShowAsync(CancellationToken ct)
            {
                _pending?.TrySetResult(AdResult.Failed);
                var tcs = new UniTaskCompletionSource<AdResult>();
                _pending = tcs;
                using var reg = ct.Register(() =>
                {
                    if (ReferenceEquals(_pending, tcs)) _pending = null;
                    tcs.TrySetCanceled(ct);
                });
                _ad.Show(
                    _ => { },
                    err =>
                    {
                        Log.Warning("WeChat.Ads", $"Interstitial Show rejected: {err?.errMsg}");
                        if (ReferenceEquals(_pending, tcs)) _pending = null;
                        tcs.TrySetResult(AdResult.Failed);
                    });
                return await tcs.Task;
            }
        }
    }
}
#endif
