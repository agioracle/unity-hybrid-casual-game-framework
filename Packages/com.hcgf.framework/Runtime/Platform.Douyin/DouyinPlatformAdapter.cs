#if HCGF_DOUYIN_MINIGAME
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Storage;
using TTSDK;
using TTSDK.UNBridgeLib.LitJson;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Platform.Douyin
{
    /// <summary>Douyin Mini Game storage backed by ByteDance <c>TTStorage</c> synchronous KV storage.</summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class DouyinStorage : IKeyValueStorage
    {
        public bool HasKey(string key) => TTStorage.HasKeySync(key);
        public string GetString(string key, string defaultValue = null) => TTStorage.GetStringSync(key, defaultValue ?? string.Empty);
        public void SetString(string key, string value) => TTStorage.SetStringSync(key, value ?? string.Empty);
        public int GetInt(string key, int defaultValue = 0) => TTStorage.GetIntSync(key, defaultValue);
        public void SetInt(string key, int value) => TTStorage.SetIntSync(key, value);
        public void Delete(string key) => TTStorage.DeleteKeySync(key);
        public void Flush() { }
    }

    /// <summary>
    /// Adapter for Douyin Mini Game (<c>TTSDK.TT</c>), including lifecycle forwarding, login, rewarded ads,
    /// haptics, and Douyin's mandatory gameplay video recorder (<see cref="DouyinGameRecorderService"/>).
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class DouyinPlatformService : IPlatformService, IDisposable
    {
        private readonly IEventBus _bus;
        private readonly PlatformSettings _settings;
        private TTAppLifeCycle.OnShowEventWithDict _onShow;
        private TTAppLifeCycle.OnAppHideEvent _onHide;
        private Vector2Int _cachedSafeScreen;
        private Rect _cachedSafeRect;

        internal static bool IsSdkInitialized { get; private set; }

        [UnityEngine.Scripting.Preserve]
        public DouyinPlatformService(IEventBus bus, PlatformSettings settings)
        {
            _bus = bus;
            _settings = settings;
        }

        public PlatformKind Kind => PlatformKind.DouyinMiniGame;
        public bool IsMiniGame => true;
        public string AppVersion => Application.version;
        public string SystemLanguage => IsSdkInitialized
            ? (TT.GetSystemInfo()?.language ?? Application.systemLanguage.ToString())
            : Application.systemLanguage.ToString();

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            var tcs = new UniTaskCompletionSource();
            TT.InitSDK((code, env) =>
            {
                IsSdkInitialized = true;
                Log.Info("Douyin", $"TT.InitSDK completed ({code}, env={env?.m_HostEnum})");
                var lifeCycle = TT.GetAppLifeCycle();
                if (lifeCycle != null)
                {
                    _onShow = _ =>
                    {
                        _cachedSafeScreen = default;
                        _bus.Publish(new AppPauseEvent(false));
                    };
                    _onHide = () => _bus.Publish(new AppPauseEvent(true));
                    lifeCycle.OnShow += _onShow;
                    lifeCycle.OnHide += _onHide;
                }
                SetTargetFrameRate(_settings.targetFrameRate);
                SetKeepScreenOn(_settings.keepScreenOnInGameplay);
                tcs.TrySetResult();
            });
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public void Dispose()
        {
            if (!IsSdkInitialized || (_onShow == null && _onHide == null)) return;
            var lifeCycle = TT.GetAppLifeCycle();
            if (lifeCycle == null) return;
            if (_onShow != null) lifeCycle.OnShow -= _onShow;
            if (_onHide != null) lifeCycle.OnHide -= _onHide;
        }

        public Rect GetSafeArea()
        {
            if (!IsSdkInitialized) return Screen.safeArea;
            if (_cachedSafeScreen.x == Screen.width && _cachedSafeScreen.y == Screen.height && _cachedSafeRect.width > 0f)
                return _cachedSafeRect;

            var info = TT.GetSystemInfo();
            if (info?.safeArea == null || info.screenWidth <= 0 || info.screenHeight <= 0) return Screen.safeArea;

            var sx = (float)Screen.width / (float)info.screenWidth;
            var sy = (float)Screen.height / (float)info.screenHeight;
            var safe = info.safeArea;
            var xMin = (float)safe.left * sx;
            var xMax = (float)safe.right * sx;
            var yMin = (float)(info.screenHeight - safe.bottom) * sy;
            var yMax = (float)(info.screenHeight - Math.Max(safe.top, 40)) * sy;

            _cachedSafeScreen = new Vector2Int(Screen.width, Screen.height);
            _cachedSafeRect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            return _cachedSafeRect;
        }

        public UniTask<AuthUser> LoginAsync(CancellationToken cancellationToken = default)
        {
            var tcs = new UniTaskCompletionSource<AuthUser>();
            TT.Login(
                (code, anonymousCode, isLogin) => tcs.TrySetResult(new AuthUser(anonymousCode, code, null, null, !isLogin)),
                errMsg => tcs.TrySetException(new Exception($"TT.Login failed: {errMsg}")),
                false);
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public UniTask<bool> ShareAsync(SharePayload payload, CancellationToken cancellationToken = default)
        {
            var tcs = new UniTaskCompletionSource<bool>();
            var json = new JsonData
            {
                ["title"] = payload.Title ?? string.Empty,
                ["imageUrl"] = payload.ImageUrl ?? string.Empty,
                ["query"] = payload.Query ?? string.Empty,
            };
            TT.ShareAppMessage(json, _ => tcs.TrySetResult(true), _ => tcs.TrySetResult(false), () => tcs.TrySetResult(false));
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public void TriggerGC()
        {
            GC.Collect();
#if !UNITY_EDITOR
            if (IsSdkInitialized) TT.TriggerGC();
#endif
        }

        public void SetTargetFrameRate(int fps) => Application.targetFrameRate = fps;
        public void SetKeepScreenOn(bool keepOn) => TT.SetKeepScreenOn(keepOn, null, null);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DouyinAdProvider : IAdProvider
    {
        private readonly PlatformSettings _settings;
        private readonly System.Collections.Generic.Dictionary<string, TTRewardedVideoAd> _rewardedAds =
            new System.Collections.Generic.Dictionary<string, TTRewardedVideoAd>();

        [UnityEngine.Scripting.Preserve]
        public DouyinAdProvider(PlatformSettings settings) => _settings = settings;

        public UniTask InitializeAsync(CancellationToken cancellationToken)
        {
            if (!string.IsNullOrEmpty(_settings.rewardedAdUnitId)) GetOrCreateRewarded(_settings.rewardedAdUnitId);
            return UniTask.CompletedTask;
        }

        public bool IsRewardedReady(string placement) => !string.IsNullOrEmpty(_settings.ResolveRewardedUnitId(placement));
        public bool IsInterstitialReady(string placement) => !string.IsNullOrEmpty(_settings.ResolveInterstitialUnitId(placement));

        public UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken cancellationToken)
        {
            var unitId = _settings.ResolveRewardedUnitId(placement);
            if (string.IsNullOrEmpty(unitId)) return UniTask.FromResult(AdResult.NotReady);

            var ad = GetOrCreateRewarded(unitId);
            var tcs = new UniTaskCompletionSource<AdResult>();

            void Cleanup()
            {
                ad.OnClose -= OnClose;
                ad.OnError -= OnError;
            }

            void OnClose(bool ended, int count)
            {
                Cleanup();
                tcs.TrySetResult(ended ? AdResult.Rewarded : AdResult.Dismissed);
            }

            void OnError(int code, string msg)
            {
                Cleanup();
                Log.Warning("Douyin.Ads", $"Rewarded error {code} ({unitId}): {msg}");
                tcs.TrySetResult(AdResult.Failed);
            }

            ad.OnClose += OnClose;
            ad.OnError += OnError;
            ad.Show();
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken cancellationToken)
            => UniTask.FromResult(AdResult.NotReady);

        public void ShowBanner(string placement) { }
        public void HideBanner() { }

        private TTRewardedVideoAd GetOrCreateRewarded(string unitId)
        {
            if (!_rewardedAds.TryGetValue(unitId, out var ad))
            {
                ad = TT.CreateRewardedVideoAd(unitId, null, null);
                _rewardedAds[unitId] = ad;
            }
            return ad;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DouyinGameRecorderService : IGameRecorderService
    {
        private TTGameRecorder _recorder;
        private string _videoPath;

        public bool IsSupported => true;
        public bool IsRecording { get; private set; }
        public bool HasRecordedClip => !string.IsNullOrEmpty(_videoPath);

        public void StartRecording(int maxDurationSeconds = 120)
        {
            if (!DouyinPlatformService.IsSdkInitialized) return;
            try
            {
                _recorder ??= TT.GetGameRecorder();
                if (_recorder == null) return;
                _videoPath = null;
                IsRecording = true;
                _recorder.Start(
                    true,
                    maxDurationSeconds,
                    () => Log.Info("Douyin.Recorder", "Recording started"),
                    (code, msg) => { IsRecording = false; Log.Warning("Douyin.Recorder", $"Recorder error {code}: {msg}"); },
                    path => { IsRecording = false; _videoPath = path; });
            }
            catch (Exception e)
            {
                IsRecording = false;
                Log.Warning("Douyin.Recorder", $"StartRecording unavailable: {e.Message}");
            }
        }

        public void StopRecording()
        {
            if (!IsRecording || _recorder == null) return;
            try
            {
                _recorder.Stop(
                    path => { IsRecording = false; _videoPath = path; },
                    (code, msg) => { IsRecording = false; Log.Warning("Douyin.Recorder", $"Stop error {code}: {msg}"); });
            }
            catch (Exception e)
            {
                IsRecording = false;
                Log.Warning("Douyin.Recorder", $"StopRecording error: {e.Message}");
            }
        }

        public UniTask<bool> ShareRecordingAsync(string title, string[] topics = null, CancellationToken cancellationToken = default)
        {
            if (_recorder == null || string.IsNullOrEmpty(_videoPath)) return UniTask.FromResult(false);
            var tcs = new UniTaskCompletionSource<bool>();
            if (!string.IsNullOrEmpty(title) || (topics != null && topics.Length > 0))
            {
                var topicList = topics != null ? new List<string>(topics) : new List<string>();
                _recorder.ShareVideoWithTitleTopics(
                    _ => tcs.TrySetResult(true),
                    _ => tcs.TrySetResult(false),
                    () => tcs.TrySetResult(false),
                    title ?? string.Empty,
                    topicList);
            }
            else
            {
                _recorder.ShareVideo(
                    _ => tcs.TrySetResult(true),
                    _ => tcs.TrySetResult(false),
                    () => tcs.TrySetResult(false));
            }
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DouyinSidebarService : ISidebarService
    {
        public bool IsSupported => true;

        public bool LaunchedFromSidebar
        {
            get
            {
                if (!DouyinPlatformService.IsSdkInitialized) return false;
                var launch = TT.GetLaunchOptionsSync();
                return launch != null && launch.Scene == "021036";
            }
        }

        public UniTask<bool> NavigateToSidebarAsync(CancellationToken cancellationToken = default)
        {
            var tcs = new UniTaskCompletionSource<bool>();
            var data = new JsonData { ["scene"] = "sidebar" };
            TT.NavigateToScene(
                data,
                () => tcs.TrySetResult(true),
                () => { },
                (code, msg) =>
                {
                    Log.Warning("Douyin.Sidebar", $"NavigateToScene failed ({code}): {msg}");
                    tcs.TrySetResult(false);
                });
            return tcs.Task.AttachExternalCancellation(cancellationToken);
        }
    }

    public sealed class DouyinPlatformInstaller : IInstaller
    {
        public void Install(IContainerBuilder builder)
        {
            builder.Register<DouyinStorage>(Lifetime.Singleton).As<IKeyValueStorage>();
            builder.Register<DouyinPlatformService>(Lifetime.Singleton).As<IPlatformService>();
            builder.Register<DouyinAdProvider>(Lifetime.Singleton).As<IAdProvider>();
            builder.Register<DouyinGameRecorderService>(Lifetime.Singleton).As<IGameRecorderService>();
            builder.Register<DouyinSidebarService>(Lifetime.Singleton).As<ISidebarService>();
        }
    }
}
#endif
