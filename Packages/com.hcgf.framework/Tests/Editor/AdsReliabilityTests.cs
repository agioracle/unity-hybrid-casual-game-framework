using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Modules;
using HCGF.Core.Lifecycle;
using VContainer;
using HCGF.Platform;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class AdsReliabilityTests
    {
        private class DelayedProvider : IAdProvider
        {
            public int Shows;
            public UniTaskCompletionSource<AdResult> Response;
            public int Initializes;
            public UniTask InitializeAsync(CancellationToken ct) { Initializes++; return UniTask.CompletedTask; }
            public bool Supported = true;
            public bool IsRewardedReady(string placement) => Supported;
            public virtual UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken ct)
            {
                Shows++;
                Response = new UniTaskCompletionSource<AdResult>();
                return Response.Task.AttachExternalCancellation(ct);
            }
            public virtual Action<AdResult> Callback
            {
                get { var response = Response; return result => response.TrySetResult(result); }
            }
            public Action OnInterstitialProbe;
            public bool IsInterstitialReady(string placement)
            {
                var probe = OnInterstitialProbe;
                OnInterstitialProbe = null;
                probe?.Invoke();
                return Supported;
            }
            public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken ct)
                => ShowRewardedAsync(placement, ct);
            public void ShowBanner(string placement) { }
            public void HideBanner() { }
        }

        [TestCase(false, false, false, null)]
        [TestCase(true, false, false, CapabilityState.Initializing)]
        [TestCase(true, true, false, CapabilityState.Unavailable)]
        [TestCase(true, true, true, CapabilityState.Ready)]
        public void ModuleSelectionAndLiveReadinessAreIndependent(bool install, bool boot, bool supported,
            CapabilityState? expected)
        {
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IEventBus>(new EventBus());
            var provider = new DelayedProvider { Supported = supported };
            if (install) builder.RegisterInstance<IAdProvider>(provider);
            new PlatformInstaller(new PlatformSettings(), install).Install(builder);
            var catalog = builder.ValidateModules();
            using var root = builder.Build();
            Assert.AreEqual(install ? "hcgf.ads" : null, catalog.ProviderOf(typeof(IAdsService)));
            Assert.AreEqual(install, root.TryResolve<IAdsService>(out var service));
            if (!install) return;
            Assert.AreSame(provider, root.Resolve<IAdProvider>());
            if (boot)
                foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                    if (step is AdsBootStep) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            Assert.AreEqual(expected, (service as IAdsReadiness)?.GetRewardedReadiness().State);
            if (expected != CapabilityState.Ready)
                Assert.AreEqual(AdResult.NotReady, service.ShowRewardedAsync().GetAwaiter().GetResult());
            Assert.AreEqual(0, provider.Shows);
        }

        [Test]
        public void BootInitializesTheExactProviderUsedForDisplay()
        {
            var providers = new List<DelayedProvider>();
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IEventBus>(new EventBus());
            builder.Register<IAdProvider>(_ =>
            {
                var provider = new DelayedProvider();
                providers.Add(provider);
                return provider;
            }, Lifetime.Transient);
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            using var root = builder.Build();
            var ads = root.Resolve<IAdsService>();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step is AdsBootStep) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var show = ads.ShowRewardedAsync();
            var displayed = providers.Find(p => p.Shows > 0);
            Assert.IsNotNull(displayed);
            displayed.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, show.GetAwaiter().GetResult());
            Assert.AreEqual(1, displayed.Initializes);
            Assert.AreEqual(1, providers.Count);
        }

        [Test]
        public void InterstitialCancellationKeepsSlotAndAudioUntilHostClose()
        {
            var provider = new DelayedProvider();
            var analytics = new ThrowingAnalytics();
            var bus = new ThrowingBus();
            var ads = new AdsService(provider, bus, analytics, new PlatformSettings { interstitialCooldownSeconds = 60 });
            using var source = new CancellationTokenSource();
            var show = ads.TryShowInterstitialAsync("A", source.Token);
            var close = provider.Callback;
            source.Cancel();
            Assert.Catch<OperationCanceledException>(() => show.GetAwaiter().GetResult());
            Assert.AreEqual(CapabilityState.Busy, ads.GetRewardedReadiness().State);
            Assert.AreEqual(1, bus.Notifications);
            Assert.AreEqual(AdResult.Failed, ads.ShowRewardedAsync("B").GetAwaiter().GetResult());
            close(AdResult.Dismissed);
            close(AdResult.Failed);
            Assert.AreEqual(2, bus.Notifications);
            Assert.AreEqual(1, provider.Shows);
            CollectionAssert.AreEqual(new[] { "Dismissed" }, analytics.Results);
            Assert.AreEqual(AdResult.Cooldown, ads.TryShowInterstitialAsync("B").GetAwaiter().GetResult());
            Assert.IsTrue(ads.IsRewardedReady());
        }

        [Test]
        public void Decision_FinalGuardRunsAfterAudioAndReleasesSlotWithoutImpression()
        {
            using var bus = new EventBus();
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, bus, new ThrowingAnalytics(), new PlatformSettings());
            var enabled = true;
            var notices = new List<bool>();
            using var observer = bus.Subscribe<AudioInterruptEvent>(e =>
            {
                notices.Add(e.Interrupted);
                if (e.Interrupted) enabled = false;
            });
            Assert.IsTrue(ads.GetInterstitialReadiness("A").IsReady);
            Assert.IsEmpty(notices);
            Assert.AreEqual(AdResult.NotReady, ads.ShowGuardedAsync("A", false, () => enabled).GetAwaiter().GetResult());
            Assert.Zero(provider.Shows);
            CollectionAssert.AreEqual(new[] { true, false }, notices);
            var direct = ads.TryShowInterstitialAsync("A");
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, direct.GetAwaiter().GetResult());
            Assert.AreEqual(1, provider.Shows);
        }

        [Test]
        public void FirstInterstitialHasNoSyntheticCooldown()
        {
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, new ThrowingBus(), new ThrowingAnalytics(),
                new PlatformSettings { interstitialCooldownSeconds = 86400 });
            var first = ads.TryShowInterstitialAsync();
            Assert.AreEqual(1, provider.Shows);
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, first.GetAwaiter().GetResult());
            Assert.AreEqual(AdResult.Cooldown, ads.TryShowInterstitialAsync().GetAwaiter().GetResult());
        }

        [Test]
        public void InterstitialReadinessCannotReenterTheDisplaySlot()
        {
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, new ThrowingBus(), new ThrowingAnalytics(), new PlatformSettings());
            AdResult? nested = null;
            provider.OnInterstitialProbe = () =>
            {
                var second = ads.ShowInterstitialAsync("nested");
                if (provider.Shows > 0) provider.Callback(AdResult.Dismissed);
                nested = second.GetAwaiter().GetResult();
            };
            var first = ads.TryShowInterstitialAsync("original");
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, first.GetAwaiter().GetResult());
            Assert.AreEqual(1, provider.Shows);
            Assert.AreEqual(AdResult.Failed, nested);
        }

        [Test]
        public void InterstitialProbeCanStopDispatchAndCannotLeakSlotOnException()
        {
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, new ThrowingBus(), new ThrowingAnalytics(), new PlatformSettings());
            provider.OnInterstitialProbe = () => throw new InvalidOperationException("probe");
            Assert.Throws<InvalidOperationException>(() => ads.ShowInterstitialAsync().GetAwaiter().GetResult());
            Assert.IsTrue(ads.IsRewardedReady());
            provider.OnInterstitialProbe = ads.StopAccepting;
            var attempt = ads.ShowInterstitialAsync();
            if (provider.Shows > 0) provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.NotReady, attempt.GetAwaiter().GetResult());
            Assert.Zero(provider.Shows);
        }

        [Test]
        public void DirectInterstitialBypassesOnlyPlatformCooldown()
        {
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, new ThrowingBus(), new ThrowingAnalytics(),
                new PlatformSettings { interstitialCooldownSeconds = 60 });
            var first = ads.TryShowInterstitialAsync("A");
            Assert.AreEqual(AdResult.Failed, ads.ShowInterstitialAsync("busy").GetAwaiter().GetResult());
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, first.GetAwaiter().GetResult());
            Assert.AreEqual(AdResult.Cooldown, ads.TryShowInterstitialAsync("B").GetAwaiter().GetResult());
            provider.Supported = false;
            Assert.AreEqual(AdResult.NotReady, ads.ShowInterstitialAsync("B").GetAwaiter().GetResult());
            Assert.AreEqual(1, provider.Shows);
            provider.Supported = true;
            var direct = ads.ShowInterstitialAsync("B");
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, direct.GetAwaiter().GetResult());
            Assert.AreEqual(2, provider.Shows);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InterstitialAudioObserverCanAbortBeforeDispatch(bool stop)
        {
            using var bus = new EventBus();
            using var cancel = new CancellationTokenSource();
            var provider = new DelayedProvider();
            var ads = new AdsService(provider, bus, new ThrowingAnalytics(), new PlatformSettings());
            var notices = new List<bool>();
            using var observer = bus.Subscribe<AudioInterruptEvent>(notice =>
            {
                notices.Add(notice.Interrupted);
                if (!notice.Interrupted) return;
                if (stop) ads.StopAccepting();
                else cancel.Cancel();
            });
            var request = ads.ShowInterstitialAsync("A", cancel.Token);
            Assert.Zero(provider.Shows);
            if (stop) Assert.AreEqual(AdResult.NotReady, request.GetAwaiter().GetResult());
            else Assert.Catch<OperationCanceledException>(() => request.GetAwaiter().GetResult());
            CollectionAssert.AreEqual(new[] { true, false }, notices);
            Assert.AreEqual(!stop, ads.IsRewardedReady());
        }

        [Test]
        public void CancelledInterstitialDoesNotStartAnImpression()
        {
            var provider = new DelayedProvider();
            var bus = new ThrowingBus();
            var ads = new AdsService(provider, bus, new ThrowingAnalytics(), new PlatformSettings());
            Assert.Catch<OperationCanceledException>(() =>
                ads.ShowInterstitialAsync("A", new CancellationToken(true)).GetAwaiter().GetResult());
            Assert.AreEqual(0, provider.Shows);
            Assert.AreEqual(0, bus.Notifications);
        }

        private sealed class LegacyAds : DelayedProvider, IAdsService
        {
            public UniTask<AdResult> TryShowInterstitialAsync(string placement, CancellationToken ct)
                => UniTask.FromResult(AdResult.NotReady);
        }

        [Test]
        public void DuplicateFacadeFailsBeforeMutatingTheBuilder()
        {
            var builder = new ContainerBuilder();
            builder.Register<LegacyAds>(Lifetime.Singleton).As<IAdsService>();
            var before = builder.Count;
            Assert.Throws<InvalidOperationException>(() => new AdsInstaller().Install(builder));
            Assert.AreEqual(before, builder.Count);
        }

        [Test]
        public void AdsWithoutPlatformSettingsFailsBeforeResolvingTheProvider()
        {
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IEventBus>(new EventBus());
            builder.RegisterInstance<IAnalyticsService>(new ThrowingAnalytics());
            new AdsInstaller().Install(builder);
            var error = Assert.Throws<InvalidOperationException>(() => builder.ValidateModules());
            StringAssert.Contains(nameof(PlatformSettings), error.Message);
        }

        [Test]
        public void SelectedLegacyFacadeDoesNotInheritAnotherServicesProbe()
        {
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IEventBus>(new EventBus());
            new PlatformInstaller(new PlatformSettings()).Install(builder);
            var unused = new DelayedProvider();
            builder.RegisterInstance<IAdProvider>(unused);
            var legacy = new LegacyAds();
            builder.RegisterInstance<IAdsService>(legacy);
            using var root = builder.Build();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>())
                if (step is AdsBootStep) step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            Assert.AreEqual(0, unused.Initializes);
            var probe = root.Resolve<IAdsReadiness>().GetRewardedReadiness();
            Assert.IsFalse(probe.IsReady);
            Assert.AreEqual("readiness_unknown", probe.Reason);
            var selected = root.Resolve<IAdsService>();
            Assert.AreSame(legacy, selected);
            Assert.IsNull((selected as IAdsReadiness)?.GetRewardedReadiness());
            var show = selected.ShowRewardedAsync();
            legacy.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, show.GetAwaiter().GetResult());
            Assert.AreEqual(1, legacy.Shows);
        }

        // Models an SDK that gives each show a callback, instead of returning a task.
        private sealed class CallbackProvider : DelayedProvider
        {
            private Action<AdResult> _callback;
            public override Action<AdResult> Callback => _callback;
            public override UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken ct)
            {
                var request = ++Shows;
                var pending = new UniTaskCompletionSource<AdResult>();
                _callback = result =>
                {
                    if (request != Shows || _callback == null) return;
                    _callback = null;
                    pending.TrySetResult(result);
                };
                return pending.Task.AttachExternalCancellation(ct);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LateRewardCannotCompleteAnotherImpressionAfterObserverCancellation(bool callback)
        {
            var main = Thread.CurrentThread.ManagedThreadId;
            DelayedProvider provider = callback ? new CallbackProvider() : new DelayedProvider();
            var bus = new ThrowingBus();
            var analytics = new ThrowingAnalytics();
            var ads = new AdsService(provider, bus, analytics, new PlatformSettings());
            using var cancellation = new CancellationTokenSource();
            var first = ads.ShowRewardedAsync("A", cancellation.Token);
            Assert.AreEqual(CapabilityState.Busy, ads.GetRewardedReadiness().State);
            cancellation.Cancel();
            Assert.Catch<OperationCanceledException>(() => first.GetAwaiter().GetResult());
            Assert.AreEqual(AdResult.Failed, ads.ShowRewardedAsync("B").GetAwaiter().GetResult());
            Assert.AreEqual(1, provider.Shows);
            var a = provider.Callback;
            a(AdResult.Rewarded);
            a(AdResult.Rewarded);
            var b = ads.ShowRewardedAsync("B");
            a(AdResult.Failed);
            Assert.IsFalse(b.Status.IsCompleted());
            provider.Callback(AdResult.Failed);
            Assert.AreEqual(AdResult.Failed, b.GetAwaiter().GetResult());
            var retry = ads.ShowRewardedAsync("B");
            provider.Callback(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Dismissed, retry.GetAwaiter().GetResult());
            Assert.IsTrue(ads.GetRewardedReadiness().IsReady);
            Assert.AreEqual(3, provider.Shows);
            Assert.AreEqual(6, bus.Notifications);
            CollectionAssert.AreEqual(new[] { main, main, main }, analytics.Threads);
            CollectionAssert.AreEqual(new[] { "Rewarded", "Failed", "Dismissed" }, analytics.Results);
        }

        private sealed class ThrowingBus : IEventBus
        {
            public int Notifications;
            public IDisposable Subscribe<T>(Action<T> handler) where T : struct => throw new NotSupportedException();
            public void Publish<T>(T value) where T : struct { Notifications++; throw new InvalidOperationException("observer"); }
        }
        private sealed class ThrowingAnalytics : IAnalyticsService
        {
            public void Track(string name) => throw new InvalidOperationException("telemetry");
            public readonly List<int> Threads = new List<int>();
            public readonly List<string> Results = new List<string>();
            public void Track(string name, IReadOnlyDictionary<string, object> properties)
            {
                Threads.Add(Thread.CurrentThread.ManagedThreadId);
                Results.Add((string)properties["result"]);
                Track(name);
            }
            public void SetUserProperty(string key, object value) { }
        }
        [Test]
        public void InitializationFailureAndShutdownHaveDistinctReadinessReasons()
        {
            var settings = new PlatformSettings();
            var ads = new AdsService(new MockAdProvider(settings), new ThrowingBus(), new ThrowingAnalytics(), settings, true);
            Assert.AreEqual(HCGF.Core.CapabilityState.Initializing, ads.GetRewardedReadiness().State);
            ads.CompleteInitialization(false);
            Assert.AreEqual("ad_initialization_failed", ads.GetRewardedReadiness().Reason);
            ads.CompleteInitialization(true);
            Assert.IsTrue(ads.GetRewardedReadiness().IsReady);
            ads.StopAccepting(); Assert.AreEqual("shutdown", ads.GetRewardedReadiness().Reason);
        }
        [TestCase(AdResult.Rewarded)]
        [TestCase(AdResult.Dismissed)]
        [TestCase(AdResult.NotReady)]
        [TestCase(AdResult.Failed)]
        public void DevelopmentMockReturnsConfiguredOutcome(AdResult outcome)
        {
            var settings = new PlatformSettings { mockAdDelaySeconds = 0, mockRewardedResult = outcome };
            var provider = new MockAdProvider(settings);
            Assert.AreEqual(outcome, provider.ShowRewardedAsync("test", default).GetAwaiter().GetResult());
        }

        [Test]
        public void ObserverFailuresCannotLoseRewardOrBlockNextAdAndShutdown()
        {
            var bus = new ThrowingBus(); var settings = new PlatformSettings { mockAdDelaySeconds = 0 };
            var ads = new AdsService(new MockAdProvider(settings), bus, new ThrowingAnalytics(), settings);
            Assert.AreEqual(AdResult.Rewarded, ads.ShowRewardedAsync().GetAwaiter().GetResult());
            Assert.IsTrue(ads.IsRewardedReady());
            Assert.AreEqual(AdResult.Dismissed, ads.ShowInterstitialAsync().GetAwaiter().GetResult());
            Assert.AreEqual(4, bus.Notifications);
            ads.StopAccepting(); Assert.IsTrue(ads.DrainAsync().Status.IsCompleted());
            Assert.AreEqual(AdResult.NotReady, ads.ShowRewardedAsync().GetAwaiter().GetResult());
        }
    }
}
