using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using UnityEngine;

namespace HCGF.Platform
{
    /// <summary>
    /// Orchestrates <see cref="IAdProvider"/>: pauses audio via <see cref="AudioInterruptEvent"/>,
    /// enforces interstitial cooldowns, and tracks ad impressions in <see cref="IAnalyticsService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class AdsService : IAdsService
    {
        private readonly IAdProvider _provider;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly PlatformSettings _settings;
        private float _lastInterstitialTime = -999f;
        private bool _showing;

        [UnityEngine.Scripting.Preserve]
        public AdsService(IAdProvider provider, IEventBus bus, IAnalyticsService analytics, PlatformSettings settings)
        {
            _provider = provider;
            _bus = bus;
            _analytics = analytics;
            _settings = settings;
        }

        public bool IsRewardedReady(string placement = "default") => !_showing && _provider.IsRewardedReady(placement);

        public async UniTask<AdResult> ShowRewardedAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (_showing) return AdResult.Failed;
            if (!_provider.IsRewardedReady(placement)) return AdResult.NotReady;

            _showing = true;
            _bus.Publish(new AudioInterruptEvent(true));
            try
            {
                var result = await _provider.ShowRewardedAsync(placement, cancellationToken);
                _analytics.Track("ad_rewarded", new Dictionary<string, object>
                {
                    ["placement"] = placement,
                    ["result"] = result.ToString(),
                });
                if (result == AdResult.Rewarded)
                {
                    // Showing a rewarded ad resets interstitial timer so players aren't double-hit with ads.
                    _lastInterstitialTime = Time.realtimeSinceStartup;
                }
                return result;
            }
            finally
            {
                _showing = false;
                _bus.Publish(new AudioInterruptEvent(false));
            }
        }

        public UniTask<AdResult> TryShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (_showing) return UniTask.FromResult(AdResult.Failed);
            if (Time.realtimeSinceStartup - _lastInterstitialTime < _settings.interstitialCooldownSeconds)
                return UniTask.FromResult(AdResult.Cooldown);

            return ShowInterstitialAsync(placement, cancellationToken);
        }

        public async UniTask<AdResult> ShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (_showing) return AdResult.Failed;
            if (!_provider.IsInterstitialReady(placement))
                return AdResult.NotReady;

            _showing = true;
            _bus.Publish(new AudioInterruptEvent(true));
            try
            {
                var result = await _provider.ShowInterstitialAsync(placement, cancellationToken);
                if (result == AdResult.Rewarded || result == AdResult.Dismissed)
                {
                    _lastInterstitialTime = Time.realtimeSinceStartup;
                }
                _analytics.Track("ad_interstitial", new Dictionary<string, object>
                {
                    ["placement"] = placement,
                    ["result"] = result.ToString(),
                });
                return result;
            }
            finally
            {
                _showing = false;
                _bus.Publish(new AudioInterruptEvent(false));
            }
        }

        public void ShowBanner(string placement = "default") => _provider.ShowBanner(placement);
        public void HideBanner() => _provider.HideBanner();
    }

    // ------------------------------------------------------------------ Default / Native App & Editor implementations

    [UnityEngine.Scripting.Preserve]
    public sealed class AppPlatformService : IPlatformService
    {
        private const string AnonIdKey = "hcgf.auth.anon_id";
        private readonly IKeyValueStorage _storage;
        private readonly PlatformSettings _settings;

        [UnityEngine.Scripting.Preserve]
        public AppPlatformService(IKeyValueStorage storage, PlatformSettings settings)
        {
            _storage = storage;
            _settings = settings;
        }

        public PlatformKind Kind
        {
            get
            {
#if UNITY_EDITOR
                return PlatformKind.Editor;
#elif UNITY_ANDROID
                return PlatformKind.Android;
#elif UNITY_IOS
                return PlatformKind.iOS;
#elif UNITY_WEBGL
                return PlatformKind.WebGL;
#else
                return PlatformKind.Editor;
#endif
            }
        }

        public bool IsMiniGame => false;
        public string AppVersion => Application.version;
        public string SystemLanguage => Application.systemLanguage.ToString();

        public Rect GetSafeArea() => Screen.safeArea;

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            SetTargetFrameRate(_settings.targetFrameRate);
            SetKeepScreenOn(_settings.keepScreenOnInGameplay);
            return UniTask.CompletedTask;
        }

        public UniTask<AuthUser> LoginAsync(CancellationToken cancellationToken = default)
        {
            var id = _storage.GetString(AnonIdKey);
            if (string.IsNullOrEmpty(id))
            {
                id = Guid.NewGuid().ToString("N");
                _storage.SetString(AnonIdKey, id);
                _storage.Flush();
            }
            return UniTask.FromResult(new AuthUser(id, null, "Player", null, true));
        }

        public UniTask<bool> ShareAsync(SharePayload payload, CancellationToken cancellationToken = default)
        {
            GUIUtility.systemCopyBuffer = payload.Title ?? string.Empty;
            Log.Info("Platform", $"Share fallback copied to clipboard: {payload.Title}");
            return UniTask.FromResult(true);
        }

        public void TriggerGC() => GC.Collect();

        public void SetTargetFrameRate(int fps)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = fps;
        }

        public void SetKeepScreenOn(bool keepOn)
        {
            Screen.sleepTimeout = keepOn ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MockAdProvider : IAdProvider
    {
        private readonly PlatformSettings _settings;

        [UnityEngine.Scripting.Preserve]
        public MockAdProvider(PlatformSettings settings) => _settings = settings;

        public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        public bool IsRewardedReady(string placement) => true;
        public bool IsInterstitialReady(string placement) => true;

        public async UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken)
        {
            Log.Info("Ads.Mock", $"Simulating Rewarded Ad [{placement}]...");
            if (_settings.mockAdDelaySeconds > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(_settings.mockAdDelaySeconds), DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
            return AdResult.Rewarded;
        }

        public async UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken cancellationToken)
        {
            Log.Info("Ads.Mock", $"Simulating Interstitial Ad [{placement}]...");
            if (_settings.mockAdDelaySeconds > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(_settings.mockAdDelaySeconds * 0.5f), DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
            return AdResult.Dismissed;
        }

        public void ShowBanner(string placement) => Log.Verbose("Ads.Mock", $"Banner shown [{placement}]");
        public void HideBanner() => Log.Verbose("Ads.Mock", "Banner hidden");
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MockIapService : IIapService
    {
        public bool IsSupported => true;
        public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public UniTask<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default)
        {
            Log.Info("IAP.Mock", $"Simulated purchase '{productId}'");
            return UniTask.FromResult(new PurchaseResult(true, productId, Guid.NewGuid().ToString("N")));
        }

        public UniTask RestorePurchasesAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DefaultHapticsService : IHapticsService
    {
        private const string KeyEnabled = "hcgf.haptics.enabled";
        private readonly IKeyValueStorage _storage;
        private bool _enabled;

        [UnityEngine.Scripting.Preserve]
        public DefaultHapticsService(IKeyValueStorage storage)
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
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DebugAnalyticsService : IAnalyticsService
    {
        public void Track(string eventName) => Log.Info("Analytics", eventName);

        public void Track(string eventName, IReadOnlyDictionary<string, object> properties)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || HCGF_LOG
            if (properties == null || properties.Count == 0)
            {
                Log.Info("Analytics", eventName);
                return;
            }
            var sb = new System.Text.StringBuilder(eventName).Append(" { ");
            foreach (var kv in properties) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            sb.Append('}');
            Log.Info("Analytics", sb.ToString());
#endif
        }

        public void SetUserProperty(string key, object value) => Log.Verbose("Analytics", $"User[{key}] = {value}");
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class NullGameRecorderService : IGameRecorderService
    {
        public bool IsSupported => false;
        public bool IsRecording => false;
        public bool HasRecordedClip => false;
        public void StartRecording(int maxDurationSeconds = 120) { }
        public void StopRecording() { }
        public UniTask<bool> ShareRecordingAsync(string title, string[] topics = null, CancellationToken cancellationToken = default)
            => UniTask.FromResult(false);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class NullSidebarService : ISidebarService
    {
        public bool IsSupported => false;
        public bool LaunchedFromSidebar => false;
        public UniTask<bool> NavigateToSidebarAsync(CancellationToken cancellationToken = default) => UniTask.FromResult(false);
    }
}
