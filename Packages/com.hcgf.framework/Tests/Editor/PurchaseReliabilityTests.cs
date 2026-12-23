using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Events;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Purchases;
using HCGF.Save;
using NUnit.Framework;
using UnityEngine;

namespace HCGF.Tests
{
    public sealed class PurchaseReliabilityTests
    {
        [Serializable] private sealed class WalletData { public int coins; }
        private sealed class Wallet : SaveableModel<WalletData>
        {
            public override string SaveKey => "purchase-wallet";
            public int Coins => Data.coins;
        }
        private sealed class Session : IPlayerSession
        {
            public PlayerSessionSnapshot Current { get; set; } = new PlayerSessionSnapshot(new SaveScope("purchase-game", "test", "account:A"), 1, true, PlayerSessionState.Ready);
            public bool IsCurrent(PlayerSessionSnapshot captured) => Current.IsReady && Current.Scope == captured.Scope && Current.Generation == captured.Generation;
        }
        private sealed class Store : ISaveSnapshotStore, IKeyValueStorage
        {
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
            public SaveCommitStatus Next = SaveCommitStatus.Committed;
            public int Writes;
            public int Limit = 850 * 1024;
            public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(Limit, true, true);
            public string Read(string key) => GetString(key);
            public SaveCommitStatus Write(string key, string value) { Writes++; if (Next != SaveCommitStatus.NotCommitted) _values[key] = value; return Next; }
            public bool HasKey(string key) => _values.ContainsKey(key);
            public string GetString(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
            public void SetString(string key, string value) => _values[key] = value;
            public int GetInt(string key, int fallback = 0) => fallback;
            public void SetInt(string key, int value) => SetString(key, value.ToString());
            public void Delete(string key) => _values.Remove(key);
            public void Flush() { }
        }
        private class Catalog : IPurchaseCatalog
        {
            public PurchaseProduct Product = new PurchaseProduct("coins", "sku.coins", 1);
            public PurchaseProduct FindCurrent(string id) => id == Product.ProductId ? Product : null;
            public Action OnLookup;
            public PurchaseProduct FindHistorical(string id, int version)
            {
                OnLookup?.Invoke();
                return version == 1 ? FindCurrent(id) : null;
            }
        }
        private sealed class BudgetCatalog : Catalog, IPurchaseStorageBudget
        {
            public int Budget;
            public Action OnBudget;
            public int GetReservationBytes(PurchaseProduct product)
            {
                Assert.AreSame(Product, product);
                OnBudget?.Invoke();
                return Budget;
            }
        }
        private sealed class Channel : IPurchaseChannel, IPurchaseVerifier
        {
            public string StoreId => "test-store";
            public string Environment { get; set; } = "test";
            public Action OnReadiness;
            public bool IsReady
            {
                get { var callback = OnReadiness; OnReadiness = null; callback?.Invoke(); return true; }
            }
            public bool HasRecoverableOwnerBinding { get; set; } = true;
            public int Dispatches, Confirms, PendingQueries, AttemptQueries;
            public bool RejectAttempt;
            public bool FailConfirm, Unverified;
            public Action<PurchaseIntent> BeforeDispatch;
            public Action BeforeConfirm;
            public UniTaskCompletionSource<PurchaseDispatchResult> Delayed;
            public readonly List<PurchaseObservation> Pending = new List<PurchaseObservation>();
            public readonly Dictionary<string, VerifiedPurchase> Proofs = new Dictionary<string, VerifiedPurchase>();
            public string ReuseTransaction;
            public UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken cancellationToken)
            {
                Dispatches++; BeforeDispatch?.Invoke(intent);
                var tx = ReuseTransaction ?? Guid.NewGuid().ToString("N");
                var observation = new PurchaseObservation { attemptId = intent.attemptId, transactionId = tx, receipt = "test-proof" };
                Pending.Add(observation); Proofs[tx] = new VerifiedPurchase { intent = intent, transactionId = tx, verificationId = "verified-" + tx };
                return Delayed != null ? Delayed.Task : UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, observation));
            }
            public UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken cancellationToken)
            {
                AttemptQueries++;
                if (RejectAttempt) return UniTask.FromResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Rejected));
                var observation = Pending.Find(o => o.attemptId == intent.attemptId);
                return UniTask.FromResult(new PurchaseDispatchResult(observation == null ? PurchaseDispatchStatus.Pending : PurchaseDispatchStatus.Observed, observation));
            }
            public UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope owner, CancellationToken cancellationToken)
            {
                PendingQueries++;
                return UniTask.FromResult<IReadOnlyList<PurchaseObservation>>(Pending.ToArray());
            }
            public UniTask ConfirmAsync(string transactionId, CancellationToken cancellationToken)
            { Confirms++; BeforeConfirm?.Invoke(); if (FailConfirm) throw new InvalidOperationException("confirmation lost"); return UniTask.CompletedTask; }
            public UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation observation, SaveScope owner, CancellationToken cancellationToken)
                => UniTask.FromResult(!Unverified && Proofs.TryGetValue(observation.transactionId, out var proof) ? proof : null);
        }
        private sealed class Planner : IPurchaseFulfillmentPlanner
        {
            public Wallet Wallet; public Store Store; public int Grants; public bool Available = true;
            public Action AfterGrant;
            public SaveCommitStatus OnGrant = SaveCommitStatus.Committed;
            public bool CanFulfill(PurchaseProduct product) => Available;
            public bool PrepareLocal(SaveBatch batch, PurchaseProduct product, VerifiedPurchase purchase)
            { Grants++; if (AfterGrant != null) batch.NotifyAfterCommit(AfterGrant); batch.Edit(Wallet).coins += 10; Store.Next = OnGrant; return true; }
            public bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt receipt) => throw new NotSupportedException();
        }
        private sealed class Fixture : IDisposable
        {
            public readonly Store Store; public readonly Session Session;
            public readonly SaveService Save; public readonly Wallet Wallet = new Wallet();
            public readonly Channel Channel; public readonly Catalog Catalog;
            public readonly Planner Planner; public readonly PurchaseService Purchases;
            public Fixture(Store store = null, Channel channel = null, Session session = null, Catalog catalog = null)
            {
                Catalog = catalog ?? new Catalog();
                Store = store ?? new Store(); Session = session ?? new Session(); Channel = channel ?? new Channel();
                var settings = new SaveSettings { autoSaveInterval = 0 };
                Save = new SaveService(Store, new JsonUtilitySerializer(), new EventBus(), settings, Store, Session); Save.Register(Wallet); Save.LoadAll();
                Planner = new Planner { Wallet = Wallet, Store = Store };
                Purchases = new PurchaseService(Save, Session, Store, Catalog, Channel, Channel, Planner, settings);
            }
            public void Dispose() { if (!Save.RecoveryRequired) Save.Dispose(); }
        }
        [TestCase(-1, "invalid_purchase_budget")]
        [TestCase(0, "invalid_purchase_budget")]
        [TestCase(65536, "purchase_capacity")]
        [TestCase(8192, null)]
        public void ProductBudgetIsReservedBeforeDispatch(int budget, string rejection)
        {
            using var f = new Fixture(new Store { Limit = 32768 }, catalog: new BudgetCatalog { Budget = budget });
            var original = f.Save.CommittedSnapshot.commitId;
            Assert.IsTrue(f.Purchases.NewPurchaseReadiness.IsReady, "No product selected yet");
            f.Channel.BeforeDispatch = intent => Assert.IsTrue(f.Save.CommittedSnapshot.recovery.Exists(
                r => r.id == intent.attemptId && r.blocksReset && r.reservationBytes == budget));
            var result = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.AreEqual(rejection == null, result.Succeeded);
            Assert.AreEqual(rejection == null ? 1 : 0, f.Channel.Dispatches);
            if (rejection == null) return;
            Assert.AreEqual(rejection, result.Reason);
            Assert.AreEqual(original, f.Save.CommittedSnapshot.commitId);
        }

        [Test]
        public void Decision_ResetInsideCatalogCannotAuthorizeANewOrder()
        {
            var catalog = new BudgetCatalog { Budget = 65536 };
            using var f = new Fixture(catalog: catalog);
            catalog.OnBudget = () =>
            {
                catalog.OnBudget = null;
                var commit = f.Save.ResetProgress(f.Session.Current.Scope, f.Save.CommittedSnapshot.epoch);
                Assert.AreEqual(SaveCommitStatus.Committed, commit.Status);
            };
            var stale = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.Unavailable, stale.Status);
            Assert.Zero(f.Channel.Dispatches);
            Assert.IsTrue(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Dispatches);
        }

        [Test]
        public void Decision_StoreReadinessCannotInitiateAnOrder()
        {
            using var f = new Fixture();
            OperationResult nested = default;
            f.Channel.OnReadiness = () => nested = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.IsTrue(f.Purchases.NewPurchaseReadiness.IsReady);
            Assert.Zero(f.Channel.Dispatches);
            Assert.Zero(f.Planner.Grants);
            Assert.AreEqual(OperationStatus.Unavailable, nested.Status);
        }

        [Test]
        public void Decision_OrderBudgetCannotReenterOrLeakReservation()
        {
            var catalog = new BudgetCatalog { Budget = 65536 };
            using var f = new Fixture(catalog: catalog);
            catalog.OnBudget = () => throw new InvalidOperationException("budget");
            Assert.Throws<InvalidOperationException>(() => f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult());
            OperationResult nested = default;
            catalog.OnBudget = () =>
            {
                catalog.OnBudget = null;
                nested = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            };
            Assert.IsTrue(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Dispatches);
            Assert.AreEqual(1, f.Channel.Confirms);
            Assert.AreEqual(1, f.Planner.Grants);
            Assert.AreEqual(OperationStatus.Unavailable, nested.Status);
        }

        [Test]
        public void SaleStopDuringBudgetEvaluationNeverWritesOrDispatches()
        {
            var catalog = new BudgetCatalog { Budget = 65536 };
            using var f = new Fixture(catalog: catalog);
            var before = f.Save.CommittedSnapshot.commitId;
            catalog.OnBudget = () => f.Purchases.AcceptNewPurchases = false;
            Assert.AreEqual(OperationStatus.Unavailable, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.Zero(f.Channel.Dispatches);
            Assert.AreEqual(before, f.Save.CommittedSnapshot.commitId);
        }

        [Test]
        public void Purchase_ForeignChannelCannotRejectOriginalAttempt()
        {
            using var f = new Fixture();
            f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Pending));
            var attempt = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            var original = f.Channel.Pending[0];
            f.Channel.Pending.Clear();
            f.Channel.Environment = "other";
            f.Channel.RejectAttempt = true;
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            Assert.Zero(f.Channel.AttemptQueries);
            Assert.IsTrue(f.Save.CommittedSnapshot.recovery.Exists(r => r.id == attempt.Receipt && r.blocksReset && r.reservationBytes > 0));
            f.Channel.Environment = "test";
            f.Channel.RejectAttempt = false;
            f.Channel.Pending.Add(original);
            f.Purchases.AcceptNewPurchases = false;
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Dispatches);
            Assert.AreEqual(10, f.Wallet.Coins);
        }

        [Test]
        public void Purchase_MismatchedPendingItemCannotEraseObservedTransaction()
        {
            using var f = new Fixture();
            f.Channel.Unverified = true;
            var attempt = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, attempt.Status);
            var original = f.Channel.Pending[0];
            var writes = f.Store.Writes;
            f.Channel.Pending[0] = new PurchaseObservation { attemptId = original.attemptId, transactionId = original.transactionId, receipt = "bad" };
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            Assert.AreEqual(writes, f.Store.Writes, "Unverified replay must not replace the original receipt");
            f.Channel.Pending[0] = new PurchaseObservation { attemptId = original.attemptId, transactionId = "unrelated" };
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            f.Channel.Pending.Clear();
            f.Channel.Unverified = false;
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Dispatches);
            Assert.AreEqual(10, f.Wallet.Coins);
        }

        [Test]
        public void Purchase_OwnerChangedByGrantNotificationCannotConfirm()
        {
            using var f = new Fixture();
            var owner = f.Session.Current;
            f.Planner.AfterGrant = () => f.Session.Current = new PlayerSessionSnapshot(
                new SaveScope("purchase-game", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.Zero(f.Channel.Confirms);
            f.Channel.Pending.Clear();
            f.Session.Current = owner;
            f.Purchases.AcceptNewPurchases = false;
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Confirms);
            Assert.AreEqual(1, f.Planner.Grants);
        }

        [Test]
        public void CapacityHintCannotAuthorizeAnOversizedIntent()
        {
            using var f = new Fixture();
            Assert.IsTrue(f.Purchases.NewPurchaseReadiness.IsReady);
            f.Store.Limit = 32768; // Capacity changed since the last committed snapshot.
            Assert.AreEqual("purchase_capacity", f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Reason);
            Assert.Zero(f.Channel.Dispatches);
            Assert.IsTrue(f.Purchases.RecoveryReadiness.IsReady);
        }

        [TestCase(false, CapabilityState.RecoveryRequired)]
        [TestCase(true, CapabilityState.Disabled)]
        public void NewSalesAndRecoveryHaveSeparateReadiness(bool suspend, CapabilityState expected)
        {
            using var f = new Fixture();
            IPurchaseReadiness probe = f.Purchases;
            Assert.IsTrue(probe.NewPurchaseReadiness.IsReady);
            f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            var attempt = f.Purchases.PurchaseAsync("coins");
            Assert.AreEqual(CapabilityState.Busy, probe.NewPurchaseReadiness.State);
            Assert.AreEqual(CapabilityState.Busy, probe.RecoveryReadiness.State);
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Pending));
            Assert.AreEqual(OperationStatus.PendingRecovery, attempt.GetAwaiter().GetResult().Status);
            f.Purchases.AcceptNewPurchases = !suspend;
            Assert.AreEqual(expected, probe.NewPurchaseReadiness.State);
            Assert.IsTrue(probe.RecoveryReadiness.IsReady);
            Assert.IsFalse(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Channel.Dispatches);
            Assert.AreEqual(10, f.Wallet.Coins);
            Assert.AreEqual(!suspend, probe.NewPurchaseReadiness.IsReady);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Purchase_RejectedAttemptCannotMaskPendingOrderOrBypassWriteFailure(bool rejectWrite)
        {
            using var f = new Fixture();
            f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Pending));
            var initial = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, initial.Status);
            f.Channel.Pending.Clear();
            f.Channel.RejectAttempt = true;
            var other = new PurchaseObservation { attemptId = Guid.NewGuid().ToString("N"), transactionId = "other" };
            f.Channel.Pending.Add(other);
            if (rejectWrite) f.Store.Next = SaveCommitStatus.NotCommitted;

            var result = f.Purchases.RecoverAsync().GetAwaiter().GetResult();
            Assert.AreEqual(rejectWrite ? 0 : 1, f.Channel.PendingQueries);
            Assert.AreEqual(OperationStatus.PendingRecovery, result.Status);
            Assert.AreEqual(rejectWrite ? initial.Receipt : other.attemptId, result.Receipt);
            Assert.AreEqual(0, f.Planner.Grants);
            f.Store.Next = SaveCommitStatus.Committed;
            f.Channel.Pending.Clear();
            if (rejectWrite)
                Assert.AreEqual("store_rejected", f.Purchases.RecoverAsync().GetAwaiter().GetResult().Reason);
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Purchase_PendingListOrderCannotStarveVerifiedOrder(bool firstConfirmationLost)
        {
            using var f = new Fixture();
            if (firstConfirmationLost)
            {
                f.Channel.FailConfirm = true;
                Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
                Assert.AreEqual(10, f.Wallet.Coins);
            }
            var scope = f.Session.Current.Scope;
            var bad = new PurchaseObservation { attemptId = "a0000000000000000000000000000001", transactionId = "tx-a", receipt = "unverified" };
            var good = new PurchaseObservation { attemptId = "b0000000000000000000000000000002", transactionId = "tx-b", receipt = "test-proof" };
            var proof = new VerifiedPurchase
            {
                transactionId = good.transactionId, verificationId = "proof-b",
                intent = new PurchaseIntent
                {
                    attemptId = good.attemptId, ownerScope = scope.StorageId, gameId = scope.GameId, platformId = scope.PlatformId,
                    storeId = f.Channel.StoreId, environment = f.Channel.Environment, productId = f.Catalog.Product.ProductId,
                    storeSku = f.Catalog.Product.StoreSku, catalogVersion = f.Catalog.Product.CatalogVersion
                }
            };
            f.Channel.Proofs.Add(good.transactionId, proof);
            if (!firstConfirmationLost) f.Channel.Pending.Add(bad);
            f.Channel.Pending.Add(good);
            for (var i = 0; i < 3; i++)
                Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            var before = f.Wallet.Coins;
            var confirmsBefore = f.Channel.Confirms;
            f.Channel.Pending.Reverse();
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            int expected = firstConfirmationLost ? 20 : 10;
            Assert.AreEqual(expected, f.Wallet.Coins, "Control with B first must pay B exactly once.");
            Assert.AreEqual(firstConfirmationLost ? 2 : 1, f.Planner.Grants);
            Assert.AreEqual(firstConfirmationLost ? 1 : 0, f.Channel.Dispatches);
            Assert.IsTrue(f.Save.CommittedSnapshot.recovery.Exists(r => r.kind == "hcgf.purchase.transaction" && r.id == PurchaseService.TransactionKey(proof)));
            Assert.AreEqual(expected, before, $"After three [A,B] recoveries: coins={before}, confirms={confirmsBefore}. After [B,A]: coins={f.Wallet.Coins}, confirms={f.Channel.Confirms}.");
        }

        [Test]
        public void Purchase_IntentPrecedesDispatchAndGrantPrecedesConfirmation()
        {
            using var f = new Fixture();
            f.Channel.BeforeDispatch = intent => Assert.IsTrue(f.Save.CommittedSnapshot.recovery.Exists(r => r.id == intent.attemptId && r.blocksReset));
            f.Channel.BeforeConfirm = () => { Assert.AreEqual(10, f.Wallet.Coins); Assert.IsTrue(f.Save.CommittedSnapshot.recovery.Exists(r => r.kind == "hcgf.purchase.transaction")); };
            Assert.IsTrue(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Planner.Grants); Assert.AreEqual(1, f.Channel.Confirms);
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Purchase_UnconfirmedIntentNeverDispatches(SaveCommitStatus status)
        {
            using var f = new Fixture(); f.Store.Next = status;
            Assert.IsFalse(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(0, f.Channel.Dispatches); Assert.AreEqual(0, f.Channel.Confirms); Assert.AreEqual(0, f.Wallet.Coins);
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Purchase_FailedFulfillmentDoesNotConfirmOrExposeReward(SaveCommitStatus status)
        {
            using var f = new Fixture(); f.Planner.OnGrant = status;
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Channel.Confirms); Assert.AreEqual(0, f.Wallet.Coins);
            f.Store.Next = f.Planner.OnGrant = SaveCommitStatus.Committed;
            if (f.Save.RecoveryRequired) f.Save.RecoverPending();
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Wallet.Coins);
        }
        [Test]
        public void Purchase_RecoveryOwnsOnlyItsAmbiguousWrite()
        {
            using var f = new Fixture();
            f.Planner.OnGrant = SaveCommitStatus.Indeterminate;
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Channel.Confirms);
            f.Store.Next = f.Planner.OnGrant = SaveCommitStatus.Committed;
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Planner.Grants);
            Assert.AreEqual(10, f.Wallet.Coins);
            Assert.AreEqual(1, f.Channel.Dispatches);
            var other = f.Save.BeginBatch();
            other.Edit(f.Wallet).coins++;
            f.Store.Next = SaveCommitStatus.Indeterminate;
            Assert.AreEqual(SaveCommitStatus.Indeterminate, f.Save.Commit(other).Status);
            f.Store.Next = SaveCommitStatus.Committed;
            Assert.AreEqual(OperationStatus.Unavailable, f.Purchases.RecoverAsync().GetAwaiter().GetResult().Status);
            Assert.IsTrue(f.Save.RecoveryRequired);
            Assert.AreEqual(10, f.Wallet.Coins);
            Assert.AreEqual(SaveCommitStatus.Committed, f.Save.RecoverPending().Status);
        }

        [Test]
        public void Purchase_HistoricalLookupCannotGrantToReboundAccount()
        {
            using var f = new Fixture();
            var original = f.Session.Current;
            f.Catalog.OnLookup = () =>
            {
                f.Session.Current = new PlayerSessionSnapshot(new SaveScope("purchase-game", "test", "account:B"),
                    2, true, PlayerSessionState.Ready);
                ((IAccountSaveService)f.Save).RebindCurrentSession();
            };
            var result = f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult();
            Assert.AreEqual(OperationStatus.PendingRecovery, result.Status);
            Assert.AreEqual("account:B", f.Session.Current.Scope.OwnerId);
            Assert.Zero(f.Wallet.Coins);
            Assert.Zero(f.Planner.Grants);
            Assert.Zero(f.Channel.Confirms);
            Assert.IsEmpty(f.Save.CommittedSnapshot.recovery);
            f.Catalog.OnLookup = null;
            f.Session.Current = new PlayerSessionSnapshot(original.Scope, 3, true, PlayerSessionState.Ready);
            ((IAccountSaveService)f.Save).RebindCurrentSession();
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Wallet.Coins);
            Assert.AreEqual(1, f.Channel.Dispatches);
            Assert.AreEqual(1, f.Channel.Confirms);
        }

        [Test]
        public void Purchase_ConfirmationLossAndRestartNeverRepeatGrant()
        {
            var store = new Store(); var channel = new Channel { FailConfirm = true };
            using (var f = new Fixture(store, channel))
            {
                Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
                Assert.AreEqual(10, f.Wallet.Coins);
            }
            channel.Pending.Add(channel.Pending[0]); // The store list may lag behind a successful confirmation.
            channel.FailConfirm = false;
            using var restarted = new Fixture(store, channel);
            restarted.Purchases.AcceptNewPurchases = false;
            Assert.IsTrue(restarted.Purchases.RecoveryReadiness.IsReady);
            Assert.AreEqual(CapabilityState.Disabled, restarted.Purchases.NewPurchaseReadiness.State);
            Assert.IsTrue(restarted.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, restarted.Wallet.Coins); Assert.AreEqual(0, restarted.Planner.Grants);
            Assert.AreEqual(2, channel.Confirms, "One lost confirmation and one restart retry");
            Assert.AreEqual(OperationStatus.Unavailable, restarted.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
        }
        [Test]
        public void Purchase_ConcurrentRecoveryJoinsOriginalOwnerWithoutDuplicateGrant()
        {
            using var f = new Fixture(); f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            UniTask<OperationResult> reentrant = default;
            f.Channel.BeforeDispatch = _ => reentrant = f.Purchases.RecoverAsync();
            var purchase = f.Purchases.PurchaseAsync("coins");
            var first = f.Purchases.RecoverAsync(); var second = f.Purchases.RecoverAsync();
            Assert.AreEqual(1, f.Channel.Dispatches);
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, f.Channel.Pending[0]));
            Assert.IsTrue(purchase.GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(first.GetAwaiter().GetResult().Succeeded); Assert.IsTrue(second.GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(reentrant.GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1, f.Planner.Grants); Assert.AreEqual(1, f.Channel.Confirms);
        }
        [Test]
        public void Purchase_CancellingUiWaitDoesNotCancelOwnedFulfillment()
        {
            using var f = new Fixture(); using var cts = new CancellationTokenSource();
            f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            var waiting = f.Purchases.PurchaseAsync("coins", cts.Token); cts.Cancel();
            Assert.AreEqual(OperationStatus.PendingRecovery, waiting.GetAwaiter().GetResult().Status);
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, f.Channel.Pending[0]));
            Assert.AreEqual(10, f.Wallet.Coins); Assert.AreEqual(1, f.Channel.Confirms);
        }
        [Test]
        public void Purchase_OldAccountCallbackCannotWriteOrConfirmForNewAccount()
        {
            using var f = new Fixture(); f.Channel.Delayed = new UniTaskCompletionSource<PurchaseDispatchResult>();
            var waiting = f.Purchases.PurchaseAsync("coins");
            f.Session.Current = new PlayerSessionSnapshot(new SaveScope("purchase-game", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            f.Channel.Delayed.TrySetResult(new PurchaseDispatchResult(PurchaseDispatchStatus.Observed, f.Channel.Pending[0]));
            Assert.AreEqual(OperationStatus.PendingRecovery, waiting.GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Wallet.Coins); Assert.AreEqual(0, f.Channel.Confirms);
        }
        [Test]
        public void Purchase_GlobalLocalBindingRejectsSecondOwnerEvenWithChangedVerifierMapping()
        {
            var store = new Store();
            using (var first = new Fixture(store, new Channel { ReuseTransaction = "same-transaction" })) Assert.IsTrue(first.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            var session = new Session { Current = new PlayerSessionSnapshot(new SaveScope("purchase-game", "test", "account:B"), 1, true, PlayerSessionState.Ready) };
            using var second = new Fixture(store, new Channel { ReuseTransaction = "same-transaction" }, session);
            Assert.AreEqual(OperationStatus.PendingRecovery, second.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, second.Wallet.Coins); Assert.AreEqual(0, second.Channel.Confirms);
        }
        [Test]
        public void Purchase_UnverifiedResultStaysPendingAndDoesNotAllowAnotherCharge()
        {
            using var f = new Fixture(); f.Channel.Unverified = true;
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.PendingRecovery, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, f.Channel.Dispatches); Assert.AreEqual(0, f.Wallet.Coins); Assert.AreEqual(0, f.Channel.Confirms);
            Assert.Throws<InvalidOperationException>(() => f.Save.ResetProgress(f.Session.Current.Scope, f.Save.CommittedSnapshot.epoch));
        }
        [Test]
        public void Purchase_PreflightRejectsMissingPlannerBindingOrAuthority()
        {
            using var f = new Fixture(); f.Planner.Available = false;
            Assert.AreEqual(OperationStatus.Unavailable, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            f.Planner.Available = true; f.Channel.HasRecoverableOwnerBinding = false;
            Assert.AreEqual(OperationStatus.Unavailable, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            f.Channel.HasRecoverableOwnerBinding = true; f.Catalog.Product = new PurchaseProduct("coins", "sku.coins", 1, PurchaseFulfillmentMode.Authoritative);
            Assert.AreEqual(OperationStatus.Unavailable, f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Channel.Dispatches);
        }
        [Test]
        public void Purchase_DedupSurvivesMoreThanOneHundredOrdersAndProgressReset()
        {
            using var f = new Fixture();
            for (var i = 0; i < 101; i++) Assert.IsTrue(f.Purchases.PurchaseAsync("coins").GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1010, f.Wallet.Coins); f.Save.ResetProgress(f.Session.Current.Scope, f.Save.CommittedSnapshot.epoch);
            Assert.IsTrue(f.Purchases.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(1010, f.Wallet.Coins); Assert.AreEqual(101, f.Planner.Grants);
            Assert.AreEqual(101, f.Save.CommittedSnapshot.recovery.FindAll(r => r.kind == "hcgf.purchase.transaction").Count);
        }
        private sealed class AuthorityPlanner : IPurchaseFulfillmentPlanner
        {
            public Wallet Wallet;
            public bool Fail;
            public bool CanFulfill(PurchaseProduct p) => true;
            public bool PrepareLocal(SaveBatch b, PurchaseProduct p, VerifiedPurchase v) => throw new InvalidOperationException("no local delta");
            public bool PrepareAuthoritativeMirror(SaveBatch b, PurchaseAuthorityReceipt r)
            { b.Edit(Wallet).coins = JsonUtility.FromJson<WalletData>(r.snapshot).coins; return !Fail; }
        }
        private sealed class AuthorityTransport : IAuthoritativeTransport
        {
            public readonly Dictionary<string, AuthoritativeReceipt> Receipts = new Dictionary<string, AuthoritativeReceipt>();
            public int Calls, Effects;
            public Action AfterRemote;
            public UniTaskCompletionSource<AuthoritativeReceipt> Delayed;
            public AuthoritativeReceipt Last;
            public UniTask<AuthoritativeReceipt> ExecuteAsync(PlayerSessionSnapshot owner, AuthoritativeRequest request, CancellationToken ct)
            {
                Calls++;
                if (!Receipts.TryGetValue(request.operationId, out var receipt))
                {
                    Effects++;
                    receipt = new AuthoritativeReceipt { status = "Applied", operationId = request.operationId, ownerScope = owner.Scope.StorageId, revision = Effects, snapshot = "{\"coins\":" + (Effects * 10) + "}" };
                    Receipts.Add(request.operationId, receipt);
                }
                Last = receipt; AfterRemote?.Invoke(); return Delayed == null ? UniTask.FromResult(receipt) : Delayed.Task;
            }
            public UniTask<AuthoritativeReceipt> ReadAsync(PlayerSessionSnapshot owner, CancellationToken ct) => UniTask.FromResult(Last);
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Authority_IntentMustPersistBeforeRemoteAction(SaveCommitStatus fault)
        {
            using var f = new Fixture(); var transport = new AuthorityTransport(); var planner = new AuthorityPlanner { Wallet = f.Wallet };
            var service = new AuthoritativeOperations(f.Save, f.Session, transport, planner); f.Store.Next = fault;
            var result = service.ExecuteAsync("spend").GetAwaiter().GetResult();
            Assert.IsFalse(result.Succeeded);
            Assert.AreEqual(0, transport.Calls); Assert.AreEqual(0, f.Wallet.Coins);
            if (fault != SaveCommitStatus.Indeterminate) return;
            f.Store.Next = SaveCommitStatus.Committed;
            Assert.IsTrue(service.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(service.GetResult(result.Receipt).Succeeded);
            Assert.AreEqual(1, transport.Calls);
        }
        [TestCase(SaveCommitStatus.NotCommitted)]
        [TestCase(SaveCommitStatus.Indeterminate)]
        public void Authority_ReceiptWriteFailureHasNoPartialMirror_AndRecoversSameRemoteOperation(SaveCommitStatus fault)
        {
            using var f = new Fixture(); var transport = new AuthorityTransport { AfterRemote = () => f.Store.Next = fault };
            var planner = new AuthorityPlanner { Wallet = f.Wallet }; var service = new AuthoritativeOperations(f.Save, f.Session, transport, planner);
            Assert.AreEqual(OperationStatus.PendingRecovery, service.ExecuteAsync("spend").GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Wallet.Coins); Assert.AreEqual(1, transport.Effects);
            f.Store.Next = SaveCommitStatus.Committed; transport.AfterRemote = null;
            Assert.IsTrue(service.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Wallet.Coins); Assert.AreEqual(1, transport.Effects);
        }
        [Test]
        public void Authority_UnknownReceiptBlocksFreshCommandAndReset_WhileUiWaitMayCancel()
        {
            using var f = new Fixture(); var transport = new AuthorityTransport { Delayed = new UniTaskCompletionSource<AuthoritativeReceipt>() };
            var service = new AuthoritativeOperations(f.Save, f.Session, transport, new AuthorityPlanner { Wallet = f.Wallet });
            using var cts = new CancellationTokenSource(); var wait = service.ExecuteAsync("spend", cancellationToken: cts.Token); cts.Cancel();
            Assert.AreEqual(OperationStatus.PendingRecovery, wait.GetAwaiter().GetResult().Status);
            Assert.AreEqual(OperationStatus.Unavailable, service.ExecuteAsync("spend").GetAwaiter().GetResult().Status);
            Assert.Throws<InvalidOperationException>(() => f.Save.ResetProgress(f.Session.Current.Scope, f.Save.CommittedSnapshot.epoch));
            transport.Delayed.TrySetResult(transport.Last); service.DrainAsync().GetAwaiter().GetResult();
            Assert.AreEqual(10, f.Wallet.Coins); Assert.AreEqual(1, transport.Calls);
        }
        [Test]
        public void Authority_OldOwnerReceiptDoesNotMutateNewSession()
        {
            using var f = new Fixture(); var transport = new AuthorityTransport { Delayed = new UniTaskCompletionSource<AuthoritativeReceipt>() };
            var service = new AuthoritativeOperations(f.Save, f.Session, transport, new AuthorityPlanner { Wallet = f.Wallet });
            var wait = service.ExecuteAsync("spend");
            f.Session.Current = new PlayerSessionSnapshot(new SaveScope("purchase-game", "test", "account:B"), 2, true, PlayerSessionState.Ready);
            transport.Delayed.TrySetResult(transport.Last);
            Assert.AreEqual(OperationStatus.PendingRecovery, wait.GetAwaiter().GetResult().Status); Assert.AreEqual(0, f.Wallet.Coins);
        }
        [Test]
        public void Authority_UnavailableMirrorRemainsRecoverableWithoutAnotherBusinessEffect()
        {
            using var f = new Fixture(); var transport = new AuthorityTransport(); var planner = new AuthorityPlanner { Wallet = f.Wallet, Fail = true };
            var service = new AuthoritativeOperations(f.Save, f.Session, transport, planner);
            Assert.AreEqual(OperationStatus.PendingRecovery, service.ExecuteAsync("spend").GetAwaiter().GetResult().Status);
            Assert.AreEqual(0, f.Wallet.Coins); planner.Fail = false;
            Assert.IsTrue(service.RecoverAsync().GetAwaiter().GetResult().Succeeded);
            Assert.AreEqual(10, f.Wallet.Coins); Assert.AreEqual(1, transport.Effects);
        }

    }
}
