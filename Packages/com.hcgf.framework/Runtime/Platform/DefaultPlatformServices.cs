using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using UnityEngine;

[assembly: InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Platform
{
    /// <summary>
    /// Orchestrates <see cref="IAdProvider"/>: pauses audio via <see cref="AudioInterruptEvent"/>,
    /// enforces interstitial cooldowns, and tracks ad impressions in <see cref="IAnalyticsService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class AdsService : IAdsService, IAdsReadiness
    {
        private readonly IAdProvider _provider;
        private readonly IEventBus _bus;
        private readonly IAnalyticsService _analytics;
        private readonly PlatformSettings _settings;
        private float _lastInterstitialTime = -999f;
        private bool _showing;
        private bool _initialized;
        private bool _initializationFailed;
        private bool _stopping;

        [UnityEngine.Scripting.Preserve]
        public AdsService(IAdProvider provider, IEventBus bus, IAnalyticsService analytics, PlatformSettings settings, bool requireInitialization = false)
        {
            _provider = provider;
            _bus = bus;
            _analytics = analytics;
            _settings = settings; _initialized = !requireInitialization;
        }

        internal void CompleteInitialization(bool succeeded) { _initialized = succeeded; _initializationFailed = !succeeded; }
        public CapabilityReadiness GetRewardedReadiness(string placement = "default")
        {
            if (_stopping) return new CapabilityReadiness(CapabilityState.Disabled, "shutdown");
            if (_initializationFailed) return new CapabilityReadiness(CapabilityState.Unavailable, "ad_initialization_failed");
            if (!_initialized) return new CapabilityReadiness(CapabilityState.Initializing, "ad_initializing");
            if (_showing) return new CapabilityReadiness(CapabilityState.Busy, "ad_showing");
            return _provider.IsRewardedReady(placement) ? new CapabilityReadiness(CapabilityState.Ready) :
                new CapabilityReadiness(CapabilityState.Unavailable, "placement_not_ready");
        }
        public void StopAccepting() => _stopping = true;
        public async UniTask DrainAsync() { while (_showing) await UniTask.Yield(); }

        public bool IsRewardedReady(string placement = "default") => _initialized && !_stopping && !_showing && _provider.IsRewardedReady(placement);

        public async UniTask<AdResult> ShowRewardedAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (!_initialized || _stopping) return AdResult.NotReady;
            if (_showing) return AdResult.Failed;
            if (!_provider.IsRewardedReady(placement)) return AdResult.NotReady;
            cancellationToken.ThrowIfCancellationRequested();
            // A cancelled observer cannot release the host slot for a second impression.
            return await ShowOwnedRewardedAsync(placement).AttachExternalCancellation(cancellationToken);
        }

        private async UniTask<AdResult> ShowOwnedRewardedAsync(string placement)
        {
            _showing = true;
            NotifyAudio(true);
            try
            {
                var result = await _provider.ShowRewardedAsync(placement, CancellationToken.None);
                TrackResult("ad_rewarded", new Dictionary<string, object>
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
                NotifyAudio(false);
            }
        }

        public UniTask<AdResult> TryShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (!_initialized || _stopping) return UniTask.FromResult(AdResult.NotReady);
            if (_showing) return UniTask.FromResult(AdResult.Failed);
            if (Time.realtimeSinceStartup - _lastInterstitialTime < _settings.interstitialCooldownSeconds)
                return UniTask.FromResult(AdResult.Cooldown);

            return ShowInterstitialAsync(placement, cancellationToken);
        }

        public async UniTask<AdResult> ShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default)
        {
            if (!_initialized || _stopping) return AdResult.NotReady;
            if (_showing) return AdResult.Failed;
            if (!_provider.IsInterstitialReady(placement))
                return AdResult.NotReady;

            _showing = true;
            NotifyAudio(true);
            try
            {
                var result = await _provider.ShowInterstitialAsync(placement, cancellationToken);
                if (result == AdResult.Rewarded || result == AdResult.Dismissed)
                {
                    _lastInterstitialTime = Time.realtimeSinceStartup;
                }
                TrackResult("ad_interstitial", new Dictionary<string, object>
                {
                    ["placement"] = placement,
                    ["result"] = result.ToString(),
                });
                return result;
            }
            finally
            {
                _showing = false;
                NotifyAudio(false);
            }
        }

        private void NotifyAudio(bool interrupted)
        {
            try { _bus.Publish(new AudioInterruptEvent(interrupted)); }
            catch (Exception e) { Log.Warning("Ads", "Audio notification failed: " + e.GetType().Name); }
        }
        private void TrackResult(string name, IReadOnlyDictionary<string, object> properties)
        {
            try { _analytics.Track(name, properties); }
            catch (Exception e) { Log.Warning("Ads", "Analytics notification failed: " + e.GetType().Name); }
        }

        public void ShowBanner(string placement = "default") { if (_initialized && !_stopping) _provider.ShowBanner(placement); }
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
        internal bool? ReleaseBuildOverride;

        [UnityEngine.Scripting.Preserve]
        public MockAdProvider(PlatformSettings settings) => _settings = settings ?? new PlatformSettings();

        private bool IsMockAllowed => !IsReleaseRuntime() || _settings.releaseAdsPolicy == ReleaseMockPolicy.AllowMockInRelease;

        private bool IsReleaseRuntime()
        {
            if (ReleaseBuildOverride.HasValue) return ReleaseBuildOverride.Value;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return false;
#else
            return true;
#endif
        }

        public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        public bool IsRewardedReady(string placement) => IsMockAllowed;
        public bool IsInterstitialReady(string placement) => IsMockAllowed;

        public async UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken)
        {
            if (!IsMockAllowed)
            {
                Log.Warning("Ads.Mock", $"Mock rewarded ad blocked in Release build [{placement}]. Register a production IAdProvider or set releaseAdsPolicy.");
                return AdResult.NotReady;
            }

            var outcome = IsReleaseRuntime() ? AdResult.Rewarded : _settings.mockRewardedResult;
            Log.Info("Ads.Mock", $"Simulating Rewarded Ad [{placement}]...");
            if (_settings.mockAdDelaySeconds > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(_settings.mockAdDelaySeconds), DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
            return outcome;
        }

        public async UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken cancellationToken)
        {
            if (!IsMockAllowed)
            {
                Log.Warning("Ads.Mock", $"Mock interstitial ad blocked in Release build [{placement}]. Register a production IAdProvider or set releaseAdsPolicy.");
                return AdResult.NotReady;
            }

            Log.Info("Ads.Mock", $"Simulating Interstitial Ad [{placement}]...");
            if (_settings.mockAdDelaySeconds > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(_settings.mockAdDelaySeconds * 0.5f), DelayType.Realtime, PlayerLoopTiming.Update, cancellationToken);
            return AdResult.Dismissed;
        }

        public void ShowBanner(string placement)
        {
            if (!IsMockAllowed) return;
            Log.Verbose("Ads.Mock", $"Banner shown [{placement}]");
        }

        public void HideBanner() => Log.Verbose("Ads.Mock", "Banner hidden");
    }

    /// <summary>
    /// Explicit disabled IAP implementation for IAA-only games or early ad-only gameplay validation builds.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class NullIapService : IIapService
    {
        public bool IsSupported => false;
        public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public UniTask<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default)
            => UniTask.FromResult(new PurchaseResult(false, productId, error: "iap_not_supported"));

        public UniTask RestorePurchasesAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
        public UniTask ConfirmPurchaseAsync(string transactionId, CancellationToken cancellationToken = default) => UniTask.CompletedTask;
        public UniTask<IReadOnlyList<PendingPurchase>> QueryPendingPurchasesAsync(CancellationToken cancellationToken = default)
            => UniTask.FromResult<IReadOnlyList<PendingPurchase>>(Array.Empty<PendingPurchase>());
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MockIapService : IIapService
    {
        private readonly PlatformSettings _settings;
        internal bool? ReleaseBuildOverride;

        [UnityEngine.Scripting.Preserve]
        public MockIapService(PlatformSettings settings) => _settings = settings ?? new PlatformSettings();

        public MockIapService() : this(null) { }

        private bool IsMockAllowed => !IsReleaseRuntime() || _settings.releaseIapPolicy == ReleaseMockPolicy.AllowMockInRelease;

        private bool IsReleaseRuntime()
        {
            if (ReleaseBuildOverride.HasValue) return ReleaseBuildOverride.Value;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return false;
#else
            return true;
#endif
        }

        public bool IsSupported => IsMockAllowed;
        public UniTask InitializeAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public UniTask<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default)
        {
            if (!IsMockAllowed)
            {
                Log.Warning("IAP.Mock", $"Mock IAP purchase '{productId}' refused in Release build. Register a production IIapService (or NullIapService for ad-only builds).");
                return UniTask.FromResult(new PurchaseResult(false, productId, error: "mock_iap_disabled_in_release"));
            }

            Log.Info("IAP.Mock", $"Simulated purchase '{productId}'");
            return UniTask.FromResult(new PurchaseResult(true, productId, Guid.NewGuid().ToString("N")));
        }

        public UniTask RestorePurchasesAsync(CancellationToken cancellationToken = default) => UniTask.CompletedTask;
        public UniTask ConfirmPurchaseAsync(string transactionId, CancellationToken cancellationToken = default) => UniTask.CompletedTask;
        public UniTask<IReadOnlyList<PendingPurchase>> QueryPendingPurchasesAsync(CancellationToken cancellationToken = default)
            => UniTask.FromResult<IReadOnlyList<PendingPurchase>>(Array.Empty<PendingPurchase>());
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
