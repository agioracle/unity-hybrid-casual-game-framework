using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Save;

namespace HCGF.Purchases
{
    public enum PurchaseFulfillmentMode { Local = 0, Authoritative = 1 }
    public enum PurchaseDispatchStatus { Pending = 0, Observed = 1, Cancelled = 2, Rejected = 3 }
    public sealed class PurchaseProduct
    {
        public string ProductId { get; }
        public string StoreSku { get; }
        public int CatalogVersion { get; }
        public PurchaseFulfillmentMode Mode { get; }
        public PurchaseProduct(string productId, string storeSku, int catalogVersion, PurchaseFulfillmentMode mode = PurchaseFulfillmentMode.Local)
        {
            if (string.IsNullOrWhiteSpace(productId) || string.IsNullOrWhiteSpace(storeSku) || catalogVersion < 1 || !Enum.IsDefined(typeof(PurchaseFulfillmentMode), mode))
                throw new ArgumentException("Product/SKU, catalog version and fulfillment mode must be valid.");
            ProductId = productId; StoreSku = storeSku; CatalogVersion = catalogVersion; Mode = mode;
        }
    }
    /// <summary>Optional catalog policy. Bound the largest signed UTF-8 snapshot growth per order,
    /// including escaped evidence, fulfillment, model growth and confirmation. Default is 64 KiB.</summary>
    public interface IPurchaseStorageBudget
    {
        int GetReservationBytes(PurchaseProduct product);
    }

    /// <summary>Historical catalog mappings remain available while channel transactions can be replayed.</summary>
    public interface IPurchaseCatalog
    {
        PurchaseProduct FindCurrent(string productId);
        PurchaseProduct FindHistorical(string productId, int catalogVersion);
    }
    [Serializable]
    public sealed class PurchaseIntent
    {
        public string attemptId;
        public string ownerScope;
        public string gameId;
        public string platformId;
        public string storeId;
        public string environment;
        public string productId;
        public string storeSku;
        public int catalogVersion;
    }
    [Serializable]
    public sealed class PurchaseObservation
    {
        public string attemptId;
        public string transactionId;
        public string receipt;
    }
    public readonly struct PurchaseDispatchResult
    {
        public PurchaseDispatchStatus Status { get; }
        public PurchaseObservation Observation { get; }
        public PurchaseDispatchResult(PurchaseDispatchStatus status, PurchaseObservation observation = null) { Status = status; Observation = observation; }
    }
    /// <summary>Identity association must survive process death and account changes. Never infer owner from current login or product ID.</summary>
    public interface IPurchaseChannel
    {
        string StoreId { get; }
        string Environment { get; }
        bool IsReady { get; }
        bool HasRecoverableOwnerBinding { get; }
        UniTask<PurchaseDispatchResult> DispatchAsync(PurchaseIntent intent, CancellationToken cancellationToken);
        UniTask<PurchaseDispatchResult> QueryAttemptAsync(PurchaseIntent intent, CancellationToken cancellationToken);
        UniTask<IReadOnlyList<PurchaseObservation>> QueryPendingAsync(SaveScope owner, CancellationToken cancellationToken);
        UniTask ConfirmAsync(string transactionId, CancellationToken cancellationToken);
    }
    [Serializable]
    public sealed class VerifiedPurchase
    {
        public PurchaseIntent intent;
        public string transactionId;
        public string verificationId;
    }
    /// <summary>Returns null while ownership/validity is unresolved. All fields must come from verified channel/backend evidence.</summary>
    public interface IPurchaseVerifier
    {
        UniTask<VerifiedPurchase> VerifyAsync(PurchaseObservation observation, SaveScope expectedOwner, CancellationToken cancellationToken);
    }
    public interface IPurchaseFulfillmentPlanner
    {
        bool CanFulfill(PurchaseProduct product);
        // Synchronous detached model edits only. No I/O, events, store confirmation or grants to live models.
        bool PrepareLocal(SaveBatch batch, PurchaseProduct product, VerifiedPurchase purchase);
        bool PrepareAuthoritativeMirror(SaveBatch batch, PurchaseAuthorityReceipt receipt);
    }
    [Serializable]
    public sealed class PurchaseAuthorityReceipt
    {
        public string transactionKey;
        public string ownerScope;
        public long revision;
        public string receiptId;
        public string snapshot;
    }
    /// <summary>Atomically binds owner, deduplicates and grants remotely. Revision covers the complete authoritative owner snapshot.</summary>
    public interface IPurchaseAuthority
    {
        UniTask<PurchaseAuthorityReceipt> FulfillAsync(VerifiedPurchase purchase, CancellationToken cancellationToken);
    }
}
