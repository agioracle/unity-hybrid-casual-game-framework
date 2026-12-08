using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Events;
using HCGF.Platform;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class AdsReliabilityTests
    {
        private sealed class ThrowingBus : IEventBus
        {
            public int Notifications;
            public IDisposable Subscribe<T>(Action<T> handler) where T : struct => throw new NotSupportedException();
            public void Publish<T>(T value) where T : struct { Notifications++; throw new InvalidOperationException("observer"); }
        }
        private sealed class ThrowingAnalytics : IAnalyticsService
        {
            public void Track(string name) => throw new InvalidOperationException("telemetry");
            public void Track(string name, IReadOnlyDictionary<string, object> properties) => Track(name);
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
