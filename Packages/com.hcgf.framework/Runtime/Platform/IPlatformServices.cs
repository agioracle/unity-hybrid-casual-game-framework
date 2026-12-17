using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace HCGF.Platform
{
    public enum PlatformKind
    {
        Editor,
        Android,
        iOS,
        WebGL,
        WeChatMiniGame,
        DouyinMiniGame,
    }

    public enum HapticStyle
    {
        Light,
        Medium,
        Heavy,
        Success,
        Warning,
        Failure,
    }

    public enum AdResult
    {
        Rewarded,
        Dismissed,
        NotReady,
        Cooldown,
        Failed,
    }

    public readonly struct AuthUser
    {
        public readonly string UserId;
        public readonly string AuthCode;
        public readonly string Nickname;
        public readonly string AvatarUrl;
        public readonly bool IsAnonymous;

        public AuthUser(string userId, string authCode, string nickname = null, string avatarUrl = null, bool isAnonymous = false)
        {
            UserId = userId;
            AuthCode = authCode;
            Nickname = nickname;
            AvatarUrl = avatarUrl;
            IsAnonymous = isAnonymous;
        }
    }

    public readonly struct SharePayload
    {
        public readonly string Title;
        public readonly string ImageUrl;
        public readonly string Query;

        public SharePayload(string title, string imageUrl = null, string query = null)
        {
            Title = title;
            ImageUrl = imageUrl;
            Query = query;
        }
    }

    /// <summary>Core host environment capabilities (App, Browser WebGL, WeChat Mini Game, Douyin Mini Game).</summary>
    public interface IPlatformService
    {
        PlatformKind Kind { get; }
        bool IsMiniGame { get; }
        string AppVersion { get; }
        string SystemLanguage { get; }

        /// <summary>Safe area in Unity screen coordinates (accounts for mini-game top-right menu capsule button).</summary>
        Rect GetSafeArea();

        UniTask InitializeAsync(CancellationToken cancellationToken);
        UniTask<AuthUser> LoginAsync(CancellationToken cancellationToken = default);
        UniTask<bool> ShareAsync(SharePayload payload, CancellationToken cancellationToken = default);

        /// <summary>Triggers garbage collection (on WeChat/Douyin, also invokes JS VM <c>triggerGC</c>).</summary>
        void TriggerGC();

        void SetTargetFrameRate(int fps);
        void SetKeepScreenOn(bool keepOn);
    }

    /// <summary>Platform-specific ad adapter (AppLovin MAX / IronSource / AdMob / WX VideoAd / TT VideoAd).</summary>
    public interface IAdProvider
    {
        UniTask InitializeAsync(CancellationToken cancellationToken);
        bool IsRewardedReady(string placement);
        UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken);
        bool IsInterstitialReady(string placement);
        UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken cancellationToken);
        void ShowBanner(string placement);
        void HideBanner();
    }

    /// <summary>Game-facing ad facade: handles audio interruption, frequency caps, and analytics automatically.</summary>
    public interface IAdsService
    {
        bool IsRewardedReady(string placement = "default");
        UniTask<AdResult> ShowRewardedAsync(string placement = "default", CancellationToken cancellationToken = default);
        UniTask<AdResult> ShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default);
        UniTask<AdResult> TryShowInterstitialAsync(string placement = "default", CancellationToken cancellationToken = default);
        void ShowBanner(string placement = "default");
        void HideBanner();
    }

    /// <summary>In-App Purchase adapter (Apple StoreKit, Google Play Billing, WeChat Midas, Douyin Pay).</summary>
    public interface IIapService
    {
        bool IsSupported { get; }
        UniTask InitializeAsync(CancellationToken cancellationToken);
        UniTask<PurchaseResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default);
        UniTask RestorePurchasesAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Acknowledges / finishes a transaction with the store ONLY AFTER the client has granted rewards and persisted state.
        /// </summary>
        UniTask ConfirmPurchaseAsync(string transactionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Queries unfinished / pending transactions from the store (e.g. crash between payment success and local save).
        /// </summary>
        UniTask<IReadOnlyList<PendingPurchase>> QueryPendingPurchasesAsync(CancellationToken cancellationToken = default);
    }

    public readonly struct PendingPurchase
    {
        public readonly string ProductId;
        public readonly string TransactionId;
        public readonly bool IsEntitlement;

        public PendingPurchase(string productId, string transactionId, bool isEntitlement = false)
        {
            ProductId = productId;
            TransactionId = transactionId;
            IsEntitlement = isEntitlement;
        }
    }

    public readonly struct PurchaseResult
    {
        public readonly bool Success;
        public readonly string ProductId;
        public readonly string TransactionId;
        public readonly string Error;

        public PurchaseResult(bool success, string productId, string transactionId = null, string error = null)
        {
            Success = success;
            ProductId = productId;
            TransactionId = transactionId;
            Error = error;
        }
    }

    /// <summary>Tactile feedback (iOS CoreHaptics / Android Vibrator / wx.vibrateShort / tt.vibrateShort).</summary>
    public interface IHapticsService
    {
        bool Enabled { get; set; }
        void Play(HapticStyle style);
    }

    /// <summary>Telemetry sink (Firebase, AppsFlyer, ThinkingData, ByteDance Rangers, WeChat WeData).</summary>
    public interface IAnalyticsService
    {
        void Track(string eventName);
        void Track(string eventName, IReadOnlyDictionary<string, object> properties);
        void SetUserProperty(string key, object value);
    }

    /// <summary>Douyin / TikTok gameplay screen recorder (essential for Douyin Mini Game viral sharing rewards).</summary>
    public interface IGameRecorderService
    {
        bool IsSupported { get; }
        bool IsRecording { get; }
        bool HasRecordedClip { get; }
        void StartRecording(int maxDurationSeconds = 120);
        void StopRecording();
        UniTask<bool> ShareRecordingAsync(string title, string[] topics = null, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Mini-game retention entry points: Douyin sidebar revisit and WeChat desktop/mini-program shortcut.
    /// </summary>
    public interface ISidebarService
    {
        bool IsSupported { get; }
        bool LaunchedFromSidebar { get; }
        UniTask<bool> NavigateToSidebarAsync(CancellationToken cancellationToken = default);
    }

    [Serializable]
    public struct AdPlacementEntry
    {
        public string placement;
        public string adUnitId;
    }

    /// <summary>
    /// Controls how default <see cref="MockAdProvider"/> / <see cref="MockIapService"/> behave in Release builds.
    /// Allows ad-only gameplay validation builds to ship without IAP SDKs while guaranteeing Mock IAP never grants free items in Release.
    /// </summary>
    public enum ReleaseMockPolicy
    {
        /// <summary>
        /// Safe default: Mock works in Editor &amp; Development builds, but fails closed (returns NotReady / failure) in Release builds.
        /// Does not block Release builds so teams testing ad-only gameplay can ship before integrating IAP.
        /// </summary>
        FailClosedInRelease = 0,

        /// <summary>
        /// Commercial release gate: <c>HcgfBuildPreprocessor</c> aborts Release builds if no production adapter replaces the default Mock.
        /// </summary>
        RequireProductionAdapter = 1,

        /// <summary>
        /// Explicit opt-in for internal QA Release builds that intentionally test with Mock adapters (emits a build warning).
        /// </summary>
        AllowMockInRelease = 2,
    }

    [Serializable]
    public sealed class PlatformSettings
    {
        [Range(30, 120)] public int targetFrameRate = 60;
        public bool keepScreenOnInGameplay = true;

        [Header("Release Safety Policy")]
        [Tooltip("FailClosedInRelease lets ad-only builds pass while preventing free Mock IAP grants; switch to RequireProductionAdapter before commercial launch.")]
        public ReleaseMockPolicy releaseAdsPolicy = ReleaseMockPolicy.FailClosedInRelease;
        public ReleaseMockPolicy releaseIapPolicy = ReleaseMockPolicy.FailClosedInRelease;

        [Header("Ads Policy")]
        [Min(0f)] public float interstitialCooldownSeconds = 45f;
        [Tooltip("Editor / mock ad simulation delay in seconds.")]
        [Range(0f, 3f)] public float mockAdDelaySeconds = 0.4f;

        [Tooltip("Mock rewarded outcome in Editor and development players. Dismissed simulates a skip, NotReady simulates no fill.")]
        public AdResult mockRewardedResult = AdResult.Rewarded;

        [Header("Default Ad Unit IDs")]
        public string rewardedAdUnitId = "";
        public string interstitialAdUnitId = "";
        [HideInInspector] public string bannerAdUnitId = "";

        [Header("Per-Placement Ad Unit Overrides")]
        public AdPlacementEntry[] rewardedPlacements = Array.Empty<AdPlacementEntry>();
        public AdPlacementEntry[] interstitialPlacements = Array.Empty<AdPlacementEntry>();

        [Tooltip("Business placements that must resolve to a rewarded ID in production, including via the default ID.")]
        public string[] requiredRewardedPlacements = Array.Empty<string>();
        [Tooltip("Business placements that must resolve to an interstitial ID in production.")]
        public string[] requiredInterstitialPlacements = Array.Empty<string>();

        public string ResolveRewardedUnitId(string placement) => ResolveUnitId(placement, rewardedPlacements, rewardedAdUnitId);
        public string ResolveInterstitialUnitId(string placement) => ResolveUnitId(placement, interstitialPlacements, interstitialAdUnitId);

        private static string ResolveUnitId(string placement, AdPlacementEntry[] overrides, string fallback)
        {
            if (!string.IsNullOrEmpty(placement) && overrides != null)
            {
                for (var i = 0; i < overrides.Length; i++)
                {
                    if (string.Equals(overrides[i].placement, placement, StringComparison.Ordinal) &&
                        !string.IsNullOrEmpty(overrides[i].adUnitId))
                    {
                        return overrides[i].adUnitId;
                    }
                }
            }
            return fallback;
        }
    }
}
