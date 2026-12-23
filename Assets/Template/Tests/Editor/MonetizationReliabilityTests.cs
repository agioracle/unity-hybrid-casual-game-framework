using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Config;
using HCGF.Platform;
using HCGF.Purchases;
using HCGF.Save;
using HCGF.Template.Economy;
using HCGF.Template.Monetization;
using NUnit.Framework;
using R3;
using VContainer;

namespace HCGF.Template.Tests
{
    public sealed class MonetizationReliabilityTests
    {
        private sealed class Session : IPlayerSession
        {
            public PlayerSessionSnapshot Current { get; set; } = new PlayerSessionSnapshot(new SaveScope("template", "test", "account:A"), 1, true, PlayerSessionState.Ready);
            public bool IsCurrent(PlayerSessionSnapshot s) => Current.IsReady && Current.Scope == s.Scope && Current.Generation == s.Generation;
        }
        private sealed class Store : IKeyValueStorage, ISaveSnapshotStore
        {
            private readonly Dictionary<string, string> _data = new Dictionary<string, string>();
            public SaveCommitStatus Next = SaveCommitStatus.Committed;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
            public string Read(string k) => GetString(k);
            public SaveCommitStatus Write(string k, string v) { if (Next != SaveCommitStatus.NotCommitted) _data[k] = v; return Next; }
            public bool HasKey(string k) => _data.ContainsKey(k);
            public string GetString(string k, string d = null) => _data.TryGetValue(k, out var v) ? v : d;
            public void SetString(string k, string v) => _data[k] = v;
            public int GetInt(string k, int d = 0) => d;
            public void SetInt(string k, int v) => SetString(k, v.ToString());
            public void Delete(string k) => _data.Remove(k);
            public void Flush() { }
        }
        private sealed class Ads : IAdsService
        {
            public int Shows, Interstitials, PlatformTries;
            public UniTaskCompletionSource<AdResult> Delayed;
            public Action OnProbe;
            public bool IsRewardedReady(string p = "default") { OnProbe?.Invoke(); return true; }
            public UniTask<AdResult> ShowRewardedAsync(string p = "default", CancellationToken cancellationToken = default)
            { Shows++; return Delayed?.Task.AttachExternalCancellation(cancellationToken) ?? UniTask.FromResult(AdResult.Rewarded); }
            public UniTask<AdResult> ShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default)
            {
                Interstitials++;
                return Delayed?.Task.AttachExternalCancellation(cancellationToken) ?? UniTask.FromResult(AdResult.Dismissed);
            }
            public UniTask<AdResult> TryShowInterstitialAsync(string p = "default", CancellationToken cancellationToken = default)
            { PlatformTries++; return ShowInterstitialAsync(p, cancellationToken); }
            public void ShowBanner(string p = "default") { }
            public void HideBanner() { }
        }
        private sealed class Channel : IPurchaseChannel, IPurchaseVerifier, IPurchaseCatalog
        {
            public string StoreId => "test-store";
            public string Environment => "test";
            public bool IsReady => true;
            public bool HasRecoverableOwnerBinding => true;
            public bool FailConfirmation;
            public string Receipt = "test-evidence";
            public int Confirms;
            public PurchaseObservation Observation;
            public VerifiedPurchase Proof;
            public Action BeforeConfirm;
            public PurchaseProduct FindCurrent(string id) => id == "custom_no_ads" ? new PurchaseProduct(id, "store.noads.v1", 1) : null;
            public PurchaseProduct FindHistorical(string id, int version) => version == 1 ? FindCurrent(id) : null;
            public UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken ct)
            {
                Observation = new PurchaseObservation { attemptId = intent.attemptId, transactionId = "tx-1", receipt = Receipt };
                Proof = new VerifiedPurchase { intent = intent, transactionId = "tx-1", verificationId = "proof-1" };
                return UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, Observation));
            }
            public UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken ct) => UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, Observation));
            public UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope scope, CancellationToken ct)
                => UniTask.FromResult<IReadOnlyList<PurchaseObservation>>(Observation == null ? Array.Empty<PurchaseObservation>() : new[] { Observation });
            public UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation observation, SaveScope scope, CancellationToken ct) => UniTask.FromResult(Proof);
            public UniTask ConfirmAsync(string id, CancellationToken ct) { Confirms++; BeforeConfirm?.Invoke(); if (FailConfirmation) throw new Exception("lost response"); return UniTask.CompletedTask; }
        }
        private sealed class Planner : IPurchaseFulfillmentPlanner
        {
            public MonetizationModel Model;
            public IEconomyService Economy;
            public bool CanFulfill(PurchaseProduct p) => p.ProductId == "custom_no_ads";
            public bool PrepareLocal(SaveBatch batch, PurchaseProduct p, VerifiedPurchase purchase)
            {
                Model.PrepareEntitlement(batch, "remove_ads"); Model.PreparePurchaseCounter(batch);
                Economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Gem, 20) }, "purchase"); return true;
            }
            public bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt receipt) => false;
        }
        // A non-friend consumer can delegate batches without any access to their internals.
        private class LegacySave : ISaveService
        {
            protected readonly SaveService Inner;
            public LegacySave(SaveService inner) => Inner = inner;
            public bool IsLoaded => Inner.IsLoaded;
            public bool RecoveryRequired => Inner.RecoveryRequired;
            public SaveSnapshot CommittedSnapshot => Inner.CommittedSnapshot;
            public void Register(ISaveable model) => Inner.Register(model);
            public void LoadAll() => Inner.LoadAll();
            public void SaveAll() => Inner.SaveAll();
            public void SaveDirty() => Inner.SaveDirty();
            public SaveBatch BeginBatch() => Inner.BeginBatch();
            public SaveCommitResult Commit(SaveBatch batch) => Inner.Commit(batch);
            public SaveCommitResult RecoverPending() => Inner.RecoverPending();
            public SaveCommitResult ResetProgress(SaveScope scope, long epoch) => Inner.ResetProgress(scope, epoch);
            public void DeleteAll() => throw new NotSupportedException();
        }

        private sealed class CapableSave : LegacySave, IDeferredLocalCommit, ISaveCapacity
        {
            public CapableSave(SaveService inner) : base(inner) { }
            public int Captures;
            public int RemainingBytes => ((ISaveCapacity)Inner).RemainingBytes;
            public Func<OperationResult> DeferLocalCommit(Func<SaveBatch, bool> prepare)
            {
                Captures++;
                return Inner.DeferLocalCommit(prepare);
            }
        }

        private sealed class Clock : ITimeService
        {
            public long UtcNowSeconds { get; set; } = 1000;
            public long UtcDayIndex => UtcNowSeconds / 86400;
            public bool IsServerSynced => true;
            public void SyncServerTime(long seconds) => UtcNowSeconds = seconds;
        }

        private sealed class Fixture : IDisposable
        {
            public readonly Store Storage;
            public readonly Session Session = new Session();
            public readonly Ads Ads = new Ads();
            public readonly IObjectResolver Container;
            public readonly ISaveService Save;
            public readonly MonetizationModel Model;
            public readonly IEconomyService Economy;
            public readonly InventoryModel Inventory;
            public readonly IMonetizationService Service;
            public Fixture(Store store = null, Channel channel = null, bool remote = true, Func<SaveService, ISaveService> decorate = null, ITimeService clock = null)
            {
                Storage = store ?? new Store(); var b = new ContainerBuilder(); new CoreInstaller().Install(b);
                if (clock != null) b.RegisterInstance<ITimeService>(clock);
                new PlatformInstaller(new PlatformSettings { mockAdDelaySeconds = 0 }).Install(b);
                b.RegisterInstance<IPlayerSession>(Session); b.RegisterInstance<IKeyValueStorage>(Storage); b.RegisterInstance<ISaveSnapshotStore>(Storage);
                b.RegisterInstance<IAdsService>(Ads); new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(b);
                if (decorate != null) b.Register<ISaveService>(r => decorate(r.Resolve<SaveService>()), Lifetime.Singleton);
                new EconomyInstaller(new EconomySettings { initialItems = Array.Empty<ItemStack>(), regenRules = Array.Empty<RegenRule>() }).Install(b);
                if (remote) new RemoteConfigInstaller().Install(b);
                var planner = new Planner();
                if (channel != null) { b.RegisterInstance<IPurchaseFulfillmentPlanner>(planner); new PurchaseInstaller(channel, channel, channel).Install(b); }
                new MonetizationInstaller().Install(b);
                Container = b.Build(); Save = Container.Resolve<ISaveService>(); Save.LoadAll();
                Model = Container.Resolve<MonetizationModel>(); Economy = Container.Resolve<IEconomyService>(); Inventory = Container.Resolve<InventoryModel>();
                planner.Model = Model; planner.Economy = Economy; Service = Container.Resolve<IMonetizationService>();
            }
            public bool Reward(SaveBatch batch) { Economy.PrepareGrant(batch, new[] { new ItemStack(ItemIds.Coin, 10) }); return true; }
            public void Dispose() => Container.Dispose();
        }
        [TestCase(true)]
        [TestCase(false)]
        public void InterstitialRewardAndRollbackUseOnlyKitCooldown(bool resetOnReward)
        {
            var clock = new Clock();
            using var f = new Fixture(remote: false, clock: clock);
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.interstitialMinIntervalSeconds = 45;
            settings.resetInterstitialCooldownOnRewarded = resetOnReward;
            AdResult Show() => f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult();
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "claim", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(resetOnReward ? AdResult.Cooldown : AdResult.Dismissed, Show());
            int before = resetOnReward ? 0 : 1;
            Assert.AreEqual(before, f.Ads.Interstitials);
            clock.UtcNowSeconds = 900;
            Assert.AreEqual(AdResult.Cooldown, Show());
            clock.UtcNowSeconds = 944;
            Assert.AreEqual(AdResult.Cooldown, Show());
            Assert.AreEqual(before, f.Ads.Interstitials);
            clock.UtcNowSeconds = 945;
            Assert.AreEqual(AdResult.Dismissed, Show());
            Assert.AreEqual(before + 1, f.Ads.Interstitials);
            Assert.Zero(f.Ads.PlatformTries);
        }

        [Test]
        public void Decision_PreviousSettlementCannotReplaceNewRewardEligibility()
        {
            using var f = new Fixture();
            var outcome = 1;
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.captureAdGuard = _ =>
            {
                var captured = outcome;
                return () => captured == outcome;
            };
            bool First(SaveBatch batch)
            {
                batch.NotifyAfterCommit(() => outcome++);
                return f.Reward(batch);
            }
            f.Storage.Next = SaveCommitStatus.NotCommitted;
            var first = f.Service.ShowRewardedAsync("bonus", "a", First).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, first.Status);
            f.Storage.Next = SaveCommitStatus.Committed;
            var second = f.Service.ShowRewardedAsync("bonus", "b", f.Reward).GetAwaiter().GetResult();
            Assert.AreEqual(2, outcome);
            Assert.AreEqual(1, f.Ads.Shows);
            Assert.IsFalse(second.Succeeded);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
            Assert.IsTrue(f.Model.HasRewardedOperation("a"));
            Assert.IsFalse(f.Model.HasRewardedOperation("b"));
        }

        [Test]
        public void Decision_ReadinessCannotDisplayOnAnUnguardedFacade()
        {
            using var f = new Fixture();
            var probe = (IInterstitialReadiness)f.Service;
            f.Ads.OnProbe = () => f.Service.TryShowInterstitialAsync("nested").GetAwaiter().GetResult();
            Assert.IsTrue(f.Service.IsRewardedReady());
            Assert.Zero(f.Ads.Interstitials);
            var result = probe.GetInterstitialReadiness("entry");
            Assert.AreEqual("readiness_unknown", result.Reason);
        }

        [Test]
        public void Decision_StopDuringGuardCaptureCannotStartALegacyAd()
        {
            using var f = new Fixture();
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.captureAdGuard = _ =>
            {
                f.Container.Resolve<MonetizationService>().StopAccepting();
                return null;
            };
            var request = f.Service.ShowRewardedAsync("bonus", "id", f.Reward).GetAwaiter().GetResult();
            Assert.Zero(f.Ads.Shows);
            Assert.IsFalse(request.Succeeded);
            Assert.Zero(f.Inventory.Get(ItemIds.Coin));
        }

        [Test]
        public void Decision_OverflowDoesNotMaskExplicitPlanRejection()
        {
            using var f = new Fixture();
            var attempts = 0;
            bool Prepare(SaveBatch batch)
            {
                f.Reward(batch);
                if (++attempts == 1) throw new OverflowException();
                return false;
            }
            var pending = f.Service.ShowRewardedAsync("bonus", "id", Prepare).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, pending.Status);
            var retry = f.Service.ShowRewardedAsync("bonus", "id", f.Reward).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.Rejected, retry.Status);
            Assert.AreEqual("reward_plan_rejected", retry.Reason);
            Assert.AreEqual(2, attempts);
            Assert.AreEqual(1, f.Ads.Shows);
            Assert.Zero(f.Inventory.Get(ItemIds.Coin));
            Assert.IsFalse(f.Model.HasRewardedOperation("id"));
        }

        [Test]
        public void Decision_BusyRewardCannotAdvertiseAnotherClaim()
        {
            using var f = new Fixture();
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var wait = f.Service.ShowRewardedAsync("bonus", "a", f.Reward);
            var ready = f.Service.IsRewardedReady();
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.IsTrue(wait.GetAwaiter().GetResult().Succeeded);
            Assert.IsFalse(ready);
            Assert.IsTrue(f.Service.IsRewardedReady());
        }

        [Test]
        public void Decision_LegacyFacadeHonorsGuardWithoutBlockingEarnedSettlement()
        {
            using var f = new Fixture();
            var settings = f.Container.Resolve<MonetizationSettings>();
            bool enabled = true;
            settings.captureAdGuard = _ => () => enabled;
            settings.interstitialGate = _ => { enabled = false; return true; };
            Assert.AreEqual(AdResult.NotReady, f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult());
            Assert.Zero(f.Ads.Interstitials);
            Assert.IsFalse(f.Service.ShowRewardedAsync("bonus", "one", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.Zero(f.Ads.Shows);
            enabled = true;
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var earned = f.Service.ShowRewardedAsync("bonus", "one", f.Reward);
            enabled = false;
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.IsTrue(earned.GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "one", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
            Assert.AreEqual(1, f.Ads.Shows);
        }

        [Test]
        public void Decision_ProbingAfterRollbackDoesNotExtendCooldownOrConsumeGameGate()
        {
            var clock = new Clock();
            using var f = new Fixture(clock: clock);
            var settings = f.Container.Resolve<MonetizationSettings>();
            var gates = 0;
            settings.interstitialGate = _ => { gates++; return true; };
            var probe = (IInterstitialReadiness)f.Service;
            f.Service.ResetInterstitialCooldown();
            clock.UtcNowSeconds = 900;
            Assert.AreEqual("cooldown", probe.GetInterstitialReadiness("A").Reason);
            clock.UtcNowSeconds = 944;
            Assert.AreEqual("cooldown", probe.GetInterstitialReadiness("A").Reason);
            clock.UtcNowSeconds = 945;
            Assert.AreEqual("readiness_unknown", probe.GetInterstitialReadiness("A").Reason);
            Assert.Zero(gates);
            Assert.Zero(f.Ads.Interstitials);
            Assert.AreEqual(AdResult.Dismissed, f.Service.TryShowInterstitialAsync("A").GetAwaiter().GetResult());
            Assert.AreEqual(1, gates);
            Assert.AreEqual(1, f.Ads.Interstitials);
        }

        [Test]
        public void InterstitialCancellationPreservesPolicyAndCooldownResults()
        {
            using var f = new Fixture();
            var settings = f.Container.Resolve<MonetizationSettings>();
            AdResult Show() => f.Service.TryShowInterstitialAsync("A", new CancellationToken(true)).GetAwaiter().GetResult();
            settings.interstitialGate = _ => false;
            Assert.AreEqual(AdResult.Dismissed, Show());
            settings.interstitialGate = null;
            Assert.Catch<OperationCanceledException>(() => Show());
            f.Service.ResetInterstitialCooldown();
            Assert.AreEqual(AdResult.Cooldown, Show());
            Assert.Zero(f.Ads.Interstitials);
        }

        [Test]
        public void InterstitialGateCannotReenterWithAnotherPlacement()
        {
            using var f = new Fixture();
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.interstitialMinIntervalSeconds = 0;
            AdResult? nested = null;
            settings.interstitialGate = placement =>
            {
                if (placement == "outer") nested = f.Service.TryShowInterstitialAsync("nested").GetAwaiter().GetResult();
                return true;
            };
            Assert.AreEqual(AdResult.Dismissed, f.Service.TryShowInterstitialAsync("outer").GetAwaiter().GetResult());
            Assert.AreEqual(1, f.Ads.Interstitials);
            Assert.AreEqual(AdResult.Failed, nested);
            Assert.AreEqual(AdResult.Dismissed, f.Service.TryShowInterstitialAsync("later").GetAwaiter().GetResult());
            Assert.AreEqual(2, f.Ads.Interstitials);
        }

        [TestCase("shutdown")]
        [TestCase("remote")]
        [TestCase("entitlement")]
        public void InterstitialGateCannotOverrideNewDenial(string reason)
        {
            using var f = new Fixture();
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.interstitialGate = _ =>
            {
                if (reason == "shutdown") f.Container.Resolve<MonetizationService>().StopAccepting();
                else if (reason == "remote")
                    f.Container.Resolve<IRemoteConfigService>().ApplyOverrides(new Dictionary<string, string>
                        { [settings.interstitialRemoteConfigKey] = "false" });
                else
                {
                    var batch = f.Save.BeginBatch();
                    f.Model.PrepareEntitlement(batch, settings.noAdsEntitlementId);
                    Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(batch).Status);
                }
                return true;
            };
            Assert.AreEqual(AdResult.Dismissed, f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult());
            Assert.Zero(f.Ads.Interstitials);
        }

        [Test]
        public void InterstitialCancelledWaitStillOwnsCustomFacadeUntilDrain()
        {
            using var f = new Fixture();
            using var cancel = new CancellationTokenSource();
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var waiting = f.Service.TryShowInterstitialAsync("first", cancel.Token);
            cancel.Cancel();
            Assert.Catch<OperationCanceledException>(() => waiting.GetAwaiter().GetResult());
            var next = f.Service.TryShowInterstitialAsync("second");
            var service = f.Container.Resolve<MonetizationService>();
            service.StopAccepting();
            var drain = service.DrainAsync();
            var waited = !drain.Status.IsCompleted();
            f.Ads.Delayed.TrySetResult(AdResult.Dismissed);
            drain.GetAwaiter().GetResult();
            Assert.AreEqual(1, f.Ads.Interstitials);
            Assert.AreEqual(AdResult.Failed, next.GetAwaiter().GetResult());
            Assert.IsTrue(waited);
        }

        [Test]
        public void InterstitialCooldownSurvivesRewardWriteFailure()
        {
            using var f = new Fixture();
            f.Storage.Next = SaveCommitStatus.NotCommitted;
            var claim = f.Service.ShowRewardedAsync("bonus", "pending", f.Reward).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, claim.Status);
            f.Storage.Next = SaveCommitStatus.Committed;
            var result = f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult();
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "pending", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(AdResult.Cooldown, result);
            Assert.Zero(f.Ads.Interstitials);
            Assert.AreEqual(1, f.Ads.Shows);
        }

        [Test]
        public void InterstitialCloseAfterUiCancellationStillStartsLocalCooldown()
        {
            using var f = new Fixture();
            using var cancellation = new CancellationTokenSource();
            f.Container.Resolve<MonetizationSettings>().interstitialMinIntervalSeconds = 60;
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var waiting = f.Service.TryShowInterstitialAsync("result", cancellation.Token);
            cancellation.Cancel();
            Assert.Catch<OperationCanceledException>(() => waiting.GetAwaiter().GetResult());
            f.Ads.Delayed.TrySetResult(AdResult.Dismissed);
            Assert.AreEqual(AdResult.Cooldown, f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult());
            Assert.AreEqual(1, f.Ads.Interstitials);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalRemoteSwitchCanOnlyRestrictLocalInterstitialPolicy(bool remote)
        {
            using var f = new Fixture(remote: remote);
            var settings = f.Container.Resolve<MonetizationSettings>();
            settings.interstitialMinIntervalSeconds = 0;
            Assert.AreEqual(remote, f.Container.TryResolve<IRemoteConfigService>(out var config));
            void Show() => Assert.AreEqual(AdResult.Dismissed, f.Service.TryShowInterstitialAsync().GetAwaiter().GetResult());
            Show();
            Assert.AreEqual(1, f.Ads.Interstitials);
            if (remote)
            {
                config.ApplyOverrides(new Dictionary<string, string> { [settings.interstitialRemoteConfigKey] = "false" });
                Show();
                Assert.AreEqual(1, f.Ads.Interstitials);
                config.ApplyOverrides(new Dictionary<string, string> { [settings.interstitialRemoteConfigKey] = "true" });
            }
            settings.interstitialGate = placement => placement != "post_level";
            Show();
            Assert.AreEqual(1, f.Ads.Interstitials);
            settings.interstitialGate = null;
            Show();
            Assert.AreEqual(2, f.Ads.Interstitials);
            var batch = f.Save.BeginBatch();
            f.Model.PrepareEntitlement(batch, "remove_ads");
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(batch).Status);
            Show();
            Assert.AreEqual(2, f.Ads.Interstitials);
            Assert.Zero(f.Ads.PlatformTries);
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "opt-in", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Ads.Shows, "No Ads covers forced ads, not the optional reward.");
        }

        [Test]
        public void OrdinaryCloudReplayCannotRestoreRevokedEntitlement_AndSchemaFourUpgradesPolicy()
        {
            var store = new Store();
            using (var seed = new Fixture(store)) { }
            var scope = new Session().Current.Scope;
            var journal = new SnapshotJournal(store, scope, SaveSettings.DefaultIntegritySalt); journal.Load();
            var old = journal.CreateCandidate(); var entry = old.entries.Find(e => e.saveKey == "tpl.monetization");
            entry.schemaVersion = 4; entry.syncEligible = true;
            entry.payload = "{\"version\":4,\"ownedEntitlements\":[\"remove_ads\"],\"processedTransactionIds\":[],\"rewardedOperationIds\":[]}";
            Assert.AreEqual(SaveCommitStatus.Committed, journal.Commit(old).Status);
            using var f = new Fixture(store);
            var migrated = f.Save.CommittedSnapshot.entries.Find(e => e.saveKey == "tpl.monetization");
            Assert.AreEqual(6, migrated.schemaVersion); Assert.IsFalse(migrated.syncEligible); Assert.IsTrue(f.Model.HasNoAds.CurrentValue);
            var revoke = f.Save.BeginBatch(); f.Model.PrepareReplaceEntitlements(revoke, Array.Empty<string>());
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(revoke).Status);
            var commitId = f.Save.CommittedSnapshot.commitId;
            var replay = f.Save.BeginBatch(); replay.ApplyRemoteEntries(new[] { entry }, f.Save.CommittedSnapshot.epoch);
            Assert.Throws<InvalidOperationException>(() => f.Save.Commit(replay));
            Assert.IsFalse(f.Model.HasNoAds.CurrentValue); Assert.AreEqual(commitId, f.Save.CommittedSnapshot.commitId);
        }
        [Test]
        public void LegacyTransactionIdsBlockNewPurchaseAndReplayBeforeAnyChannelCall()
        {
            var channel = new Channel(); using var f = new Fixture(channel: channel);
            var old = f.Save.BeginBatch(); old.Edit(f.Model).processedTransactionIds.Add("legacy-no-owner");
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(old).Status);
            var readiness = f.Container.Resolve<IPurchaseReadiness>();
            Assert.AreEqual("legacy_purchase_reconciliation_required", readiness.RecoveryReadiness.Reason);
            Assert.AreEqual(OperationStatus.Unavailable, f.Service.PurchaseNoAdsAsync("custom_no_ads").GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Unavailable, f.Service.RecoverPendingPurchasesAsync().GetAwaiter().GetResult().Status);
            Assert.IsNull(channel.Observation); Assert.AreEqual(0, channel.Confirms); Assert.AreEqual(0, f.Inventory.Get(ItemIds.Gem));
        }
        [Test]
        public void FullEntitlementProjectionRevokesAndSurvivesRestart_WithoutObserverReentrancy()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                var grant = f.Save.BeginBatch(); f.Model.PrepareEntitlement(grant, "remove_ads");
                Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(grant).Status);
                using var observer = f.Model.HasNoAds.Subscribe(_ => f.Model.ObserveEntitlement("another"));
                var revoke = f.Save.BeginBatch(); f.Model.PrepareReplaceEntitlements(revoke, new[] { "other_entitlement" });
                Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(revoke).Status);
                Assert.IsFalse(f.Model.HasNoAds.CurrentValue); Assert.IsTrue(f.Model.HasEntitlement("other_entitlement"));
                var invalid = f.Save.BeginBatch();
                Assert.Throws<InvalidOperationException>(() => f.Model.PrepareReplaceEntitlements(invalid, new[] { "duplicate", "duplicate" }));
                Assert.IsTrue(f.Model.HasEntitlement("other_entitlement"));
            }
            using var restarted = new Fixture(store);
            Assert.IsFalse(restarted.Model.HasNoAds.CurrentValue); Assert.IsTrue(restarted.Model.HasEntitlement("other_entitlement"));
        }
        [Test]
        public void Reward_NumberedClaimsKeepExactSparseBitsAcrossRestart()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                var batch = f.Save.BeginBatch();
                for (var i = 1; i <= 20000; i++)
                    if (i != 65) f.Model.PrepareRewarded(batch, "run/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                f.Model.PrepareRewarded(batch, "run/065");
                Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(batch).Status);
                var payload = f.Save.CommittedSnapshot.entries.Find(e => e.saveKey == f.Model.SaveKey).payload;
                Assert.Less(System.Text.Encoding.UTF8.GetByteCount(payload), 32 * 1024);
            }
            using var restarted = new Fixture(store);
            Assert.AreEqual(20000, restarted.Model.RewardedAdsWatched.CurrentValue);
            foreach (var id in new[] { "run/1", "run/64", "run/065", "run/66", "run/20000" })
                Assert.IsTrue(restarted.Model.HasRewardedOperation(id), id);
            Assert.IsFalse(restarted.Model.HasRewardedOperation("run/65"));
            Assert.IsFalse(restarted.Model.HasRewardedOperation("another/1"));
            Assert.Throws<InvalidOperationException>(() => restarted.Model.PrepareRewarded(restarted.Save.BeginBatch(), "run/64"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OptionalCapacityNeverBypassesRealReservation(bool capable)
        {
            var channel = new Channel();
            using var f = new Fixture(channel: channel, decorate: s => capable ? new CapableSave(s) : new LegacySave(s));
            var seed = f.Save.BeginBatch();
            var dto = seed.Edit(f.Model);
            for (int i = 0; i < 19500; i++) dto.rewardedOperationIds.Add("result:" + i.ToString("x32"));
            dto.totalRewardedAdsWatched = 19500;
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(seed).Status);
            var probe = f.Container.Resolve<IPurchaseReadiness>();
            Assert.AreEqual(!capable, probe.NewPurchaseReadiness.IsReady);
            Assert.IsTrue(probe.RecoveryReadiness.IsReady);
            Assert.AreEqual("purchase_capacity", f.Service.PurchaseNoAdsAsync("custom_no_ads").GetAwaiter().GetResult().Reason);
            Assert.IsNull(channel.Observation);
        }

        [TestCase(0)]
        [TestCase(19500)]
        public void Purchase_RequiresSpaceForFulfillmentBeforeDispatch(int history)
        {
            var channel = new Channel { Receipt = new string('r', 8192) };
            using var f = new Fixture(channel: channel);
            var seed = f.Save.BeginBatch();
            var dto = seed.Edit(f.Model);
            for (var i = 0; i < history; i++) dto.rewardedOperationIds.Add("result:" + i.ToString("x32"));
            dto.totalRewardedAdsWatched = history;
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.Commit(seed).Status);
            var previous = f.Save.CommittedSnapshot.commitId;
            var result = f.Service.PurchaseNoAdsAsync("custom_no_ads").GetAwaiter().GetResult();
            if (history == 0)
            {
                Assert.IsTrue(result.Succeeded);
                Assert.IsTrue(f.Model.HasNoAds.CurrentValue);
                Assert.AreEqual(1, channel.Confirms);
                return;
            }
            Assert.IsNull(channel.Observation, "Insufficient capacity must stop the sale before dispatch.");
            Assert.AreEqual(OperationStatus.Unavailable, result.Status);
            Assert.AreEqual("purchase_capacity", result.Reason);
            var readiness = f.Container.Resolve<IPurchaseReadiness>();
            Assert.AreEqual("purchase_capacity", readiness.NewPurchaseReadiness.Reason);
            Assert.IsTrue(readiness.RecoveryReadiness.IsReady);
            Assert.AreEqual(previous, f.Save.CommittedSnapshot.commitId);
            Assert.AreEqual(0, channel.Confirms);
            Assert.IsTrue(f.Model.HasRewardedOperation("result:" + 0.ToString("x32")));
            Assert.IsTrue(f.Service.RecoverPendingPurchasesAsync().GetAwaiter().GetResult().Succeeded);
        }

        [Test]
        public void Purchase_CustomSkuEntitlementRewardAndReceiptCommitBeforeConfirmation_RestartOnlyConfirms()
        {
            var store = new Store(); var channel = new Channel { FailConfirmation = true };
            using (var f = new Fixture(store, channel))
            {
                channel.BeforeConfirm = () => { Assert.IsTrue(f.Model.HasNoAds.CurrentValue); Assert.AreEqual(20, f.Inventory.Get(ItemIds.Gem)); Assert.IsFalse(f.Model.IsDirty); };
                Assert.AreEqual(OperationStatus.PendingRecovery, f.Service.PurchaseNoAdsAsync("custom_no_ads").GetAwaiter().GetResult().Status);
                Assert.AreEqual(1, f.Model.TotalPurchases);
            }
            channel.BeforeConfirm = null; channel.FailConfirmation = false;
            using (var f = new Fixture(store, channel))
            {
                f.Container.Resolve<IPurchaseService>().AcceptNewPurchases = false;
                Assert.IsTrue(f.Service.RecoverPendingPurchasesAsync().GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(1, f.Model.TotalPurchases); Assert.AreEqual(20, f.Inventory.Get(ItemIds.Gem)); Assert.IsTrue(f.Model.HasNoAds.CurrentValue);
            }
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Reward_FailedCommitNeverExposesPartialReward_RecoveryDoesNotReshowAd(SaveCommitStatus fault)
        {
            using var f = new Fixture(); f.Storage.Next = fault;
            Assert.IsFalse(f.Service.ShowRewardedAsync("bonus", "reward-1", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(0, f.Inventory.Get(ItemIds.Coin)); Assert.AreEqual(0, f.Model.RewardedAdsWatched.CurrentValue);
            f.Storage.Next = SaveCommitStatus.Committed;
            if (f.Save.RecoveryRequired) f.Save.RecoverPending();
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "reward-1", _ => throw new Exception("must retain original plan")).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin)); Assert.AreEqual(1, f.Ads.Shows);
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "reward-2", f.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(20, f.Inventory.Get(ItemIds.Coin));
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Reward_OrderlyShutdownDrainsInFlightResultAndCanRetryStorage(SaveCommitStatus fault)
        {
            using var f = new Fixture();
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var showing = f.Service.ShowRewardedAsync("bonus", "last", f.Reward);
            var shutdown = f.Container.Resolve<HCGF.Core.Lifecycle.IShutdownCoordinator>();
            var stop = shutdown.ShutdownAsync();
            Assert.IsFalse(stop.Status.IsCompleted());
            Assert.Throws<InvalidOperationException>(() => f.Save.BeginBatch());
            Assert.IsFalse(f.Service.IsRewardedReady());
            f.Storage.Next = fault;
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.AreEqual(OperationStatus.PendingRecovery, showing.GetAwaiter().GetResult().Status);
            Assert.Throws<InvalidOperationException>(() => stop.GetAwaiter().GetResult());
            Assert.IsFalse(shutdown.IsComplete);
            f.Storage.Next = SaveCommitStatus.Committed;
            shutdown.ShutdownAsync().GetAwaiter().GetResult();
            Assert.IsTrue(shutdown.IsComplete);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
            Assert.AreEqual(1, f.Ads.Shows);
            Assert.AreEqual(1, f.Model.RewardedAdsWatched.CurrentValue);
        }

        [TestCase(false, SaveCommitStatus.NotCommitted)]
        [TestCase(false, SaveCommitStatus.Indeterminate)]
        [TestCase(true, SaveCommitStatus.NotCommitted)]
        [TestCase(true, SaveCommitStatus.Indeterminate)]
        public void Reward_AdaptersRecoverOriginalPlanWithoutRedispatch(bool capable, SaveCommitStatus fault)
        {
            var store = new Store();
            using (var f = new Fixture(store, decorate: s => capable ? new CapableSave(s) : new LegacySave(s)))
            {
                using var ui = new CancellationTokenSource();
                f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
                var task = f.Service.ShowRewardedAsync("bonus", "claim", f.Reward, ui.Token);
                if (capable) Assert.AreEqual(1, ((CapableSave)f.Save).Captures);
                ui.Cancel();
                store.Next = fault;
                f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
                Assert.IsFalse(f.Ads.Delayed.TrySetResult(AdResult.Rewarded));
                Assert.AreEqual(OperationStatus.PendingRecovery, task.GetAwaiter().GetResult().Status);
                Assert.Zero(f.Inventory.Get(ItemIds.Coin));
                store.Next = SaveCommitStatus.Committed;
                if (fault == SaveCommitStatus.Indeterminate)
                {
                    Assert.AreEqual(OperationStatus.PendingRecovery, f.Service.ShowRewardedAsync("bonus", "claim", f.Reward).GetAwaiter().GetResult().Status);
                    Assert.AreEqual(SaveCommitStatus.Committed, f.Save.RecoverPending().Status);
                }
                Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "claim", _ => throw new Exception("Plan replaced")).GetAwaiter().GetResult().Succeeded);
                Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
                Assert.AreEqual(1, f.Ads.Shows);
            }
            using var restarted = new Fixture(store);
            Assert.IsTrue(restarted.Service.ShowRewardedAsync("bonus", "claim", restarted.Reward).GetAwaiter().GetResult().Succeeded);
            Assert.Zero(restarted.Ads.Shows);
            Assert.AreEqual(10, restarted.Inventory.Get(ItemIds.Coin));
        }

        [Test]
        public void Reward_RecoveryOnlyCannotShowOrReplaceAnObservedPlan()
        {
            using var f = new Fixture();
            var recovery = (IObservedRewardRecovery)f.Service;
            Assert.AreEqual(OperationStatus.PendingRecovery, recovery.RetryObservedReward("lost").Status);
            Assert.Zero(f.Ads.Shows);
            f.Storage.Next = SaveCommitStatus.NotCommitted;
            Assert.AreEqual(OperationStatus.PendingRecovery,
                f.Service.ShowRewardedAsync("bonus", "earned", f.Reward).GetAwaiter().GetResult().Status);
            f.Storage.Next = SaveCommitStatus.Committed;
            Assert.AreEqual(OperationStatus.PendingRecovery, recovery.RetryObservedReward("other").Status);
            Assert.Zero(f.Inventory.Get(ItemIds.Coin));
            Assert.IsTrue(recovery.RetryObservedReward("earned").Succeeded);
            Assert.IsTrue(recovery.RetryObservedReward("earned").Succeeded);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
            Assert.AreEqual(1, f.Ads.Shows);
            f.Session.Current = new PlayerSessionSnapshot(new SaveScope("template", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            Assert.IsFalse(recovery.RetryObservedReward("earned").Succeeded);
        }

        [Test]
        public void Reward_StaleSaveCannotAuthorizePlaybackOrExposePreviousClaims()
        {
            using var f = new Fixture(decorate: s => new LegacySave(s));
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "owned", f.Reward).GetAwaiter().GetResult().Succeeded);
            f.Session.Current = new PlayerSessionSnapshot(new SaveScope("template", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            Assert.AreEqual(OperationStatus.Unavailable, f.Service.ShowRewardedAsync("bonus", "owned", f.Reward).GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Unavailable, f.Service.ShowRewardedAsync("bonus", "other", f.Reward).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, f.Ads.Shows);
        }

        [Test]
        public void Reward_UnpersistedObservationIsNotProofAfterProcessLoss()
        {
            var store = new Store();
            using (var f = new Fixture(store))
            {
                store.Next = SaveCommitStatus.NotCommitted;
                var result = f.Service.ShowRewardedAsync("bonus", "lost", f.Reward).GetAwaiter().GetResult();
                Assert.AreEqual(OperationStatus.PendingRecovery, result.Status);
                Assert.AreEqual(1, f.Ads.Shows);
                // Discard the process-local observation without an orderly drain.
            }
            store.Next = SaveCommitStatus.Committed;
            using var restarted = new Fixture(store);
            Assert.IsFalse(restarted.Model.HasRewardedOperation("lost"));
            Assert.Zero(restarted.Inventory.Get(ItemIds.Coin));
            Assert.Zero(restarted.Ads.Shows);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Reward_ResetDuringPlaybackDiscardsOldEpoch(bool capable)
        {
            using var f = new Fixture(decorate: s => capable ? new CapableSave(s) : new LegacySave(s));
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var task = f.Service.ShowRewardedAsync("bonus", "old", f.Reward);
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.ResetProgress(f.Session.Current.Scope, f.Save.CommittedSnapshot.epoch).Status);
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.AreEqual(OperationStatus.Cancelled, task.GetAwaiter().GetResult().Status);
            Assert.Zero(f.Inventory.Get(ItemIds.Coin));
            Assert.IsFalse(f.Model.HasRewardedOperation("old"));
        }

        [Test]
        public void Reward_PreparationThrows_DraftIsNotInstalled_AndRepeatedIdDoesNotGrantTwice()
        {
            using var f = new Fixture(); var fail = true;
            Func<SaveBatch, bool> plan = batch => { f.Reward(batch); if (fail) throw new InvalidOperationException("bad plan"); return true; };
            Assert.Throws<InvalidOperationException>(() => f.Service.ShowRewardedAsync("bonus", "reward-1", plan).GetAwaiter().GetResult());
            Assert.AreEqual(0, f.Inventory.Get(ItemIds.Coin)); fail = false;
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "reward-1", plan).GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(f.Service.ShowRewardedAsync("bonus", "reward-1", plan).GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin)); Assert.AreEqual(1, f.Ads.Shows);
        }
        [Test]
        public void Reward_AnotherCommitBecomesAmbiguousDuringAd_RetainsObservedPlan()
        {
            using var f = new Fixture();
            f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var showing = f.Service.ShowRewardedAsync("bonus", "reward-1", f.Reward);
            f.Storage.Next = SaveCommitStatus.Indeterminate;
            var other = f.Economy.GrantAsync(new[] { new ItemStack(ItemIds.Gem, 1) }).GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, other.Status);
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.AreEqual(OperationStatus.PendingRecovery, showing.GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Inventory.Get(ItemIds.Coin));
            f.Storage.Next = SaveCommitStatus.Committed;
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.RecoverPending().Status);
            var retry = f.Service.ShowRewardedAsync("bonus", "reward-1", _ => throw new Exception("Lost original plan"));
            Assert.IsTrue(retry.GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Ads.Shows);
            Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
            Assert.AreEqual(1, f.Inventory.Get(ItemIds.Gem));
        }

        [Test]
        public void Reward_OldOwnerCompletionCannotGrantOrPublish()
        {
            using var f = new Fixture(); f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var task = f.Service.ShowRewardedAsync("bonus", "reward-1", f.Reward);
            f.Session.Current = new PlayerSessionSnapshot(new SaveScope("template", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.AreEqual(OperationStatus.Cancelled, task.GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Inventory.Get(ItemIds.Coin)); Assert.AreEqual(0, f.Model.RewardedAdsWatched.CurrentValue);
        }
        [Test]
        public void Reward_UiCancelledAfterStoreRewardStillCommits_WithoutTouchingUi()
        {
            using var f = new Fixture(); using var ct = new CancellationTokenSource(); f.Ads.Delayed = new UniTaskCompletionSource<AdResult>();
            var task = f.Service.ShowRewardedAsync("bonus", "reward-1", f.Reward, ct.Token); ct.Cancel(); f.Ads.Delayed.TrySetResult(AdResult.Rewarded);
            Assert.IsTrue(task.GetAwaiter().GetResult().Succeeded); Assert.AreEqual(10, f.Inventory.Get(ItemIds.Coin));
        }
        [Test]
        public void Iaa_DoesNotRegisterLegacyPurchaseAdapter_AndHostCanOmitAds()
        {
            using var f = new Fixture(); Assert.IsFalse(f.Container.TryResolve<IIapService>(out _)); Assert.IsFalse(f.Container.TryResolve<IPurchaseService>(out _));
            Assert.AreEqual(OperationStatus.Unavailable, f.Service.PurchaseNoAdsAsync().GetAwaiter().GetResult().Status);
            var b = new ContainerBuilder(); new CoreInstaller().Install(b); new PlatformInstaller(new PlatformSettings(), installAds: false).Install(b);
            using var root = b.Build(); Assert.IsFalse(root.TryResolve<IAdsService>(out _)); Assert.IsFalse(root.TryResolve<IIapService>(out _));
        }
    }
}
