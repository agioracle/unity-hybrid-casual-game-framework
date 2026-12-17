using System;
using System.Collections.Generic;
using System.Globalization;
using HCGF.Save;
using HCGF.Core;
using R3;

namespace HCGF.Template.Monetization
{
    public interface IAdRewardHistory
    {
        ReadOnlyReactiveProperty<int> RewardedAdsWatched { get; }
        bool HasRewardedOperation(string id);
        void PrepareRewarded(SaveBatch batch, string id);
    }

    public interface IAdSuppressionPolicy
    {
        ReadOnlyReactiveProperty<bool> HasNoAds { get; }
    }

    public interface IEntitlementWriter
    {
        void PrepareEntitlement(SaveBatch batch, string id);
        void PreparePurchaseCounter(SaveBatch batch);
    }

    [Serializable]
    public sealed class EntitlementSettings { public string noAdsEntitlementId = "remove_ads"; }

    [Serializable]
    public sealed class MonetizationSaveDto
    {
        public int version = 6;
        public List<string> ownedEntitlements = new List<string>();
        public List<string> processedTransactionIds = new List<string>();
        public int totalRewardedAdsWatched;
        public int totalPurchases;
        public List<string> rewardedOperationIds = new List<string>();
        public List<RewardBlock> rewardBlocks = new List<RewardBlock>();
    }

    /// <summary>Exact membership for up to 64 numbered operations. Gaps never imply a claim.</summary>
    [Serializable]
    public sealed class RewardBlock
    {
        public string series;
        public long block;
        public long mask;

        // Only canonical positive decimal suffixes qualify. Opaque and legacy IDs stay unchanged.
        internal static bool TryLocate(string id, out string series, out long block, out long bit)
        {
            series = null;
            block = bit = 0;
            if (string.IsNullOrEmpty(id)) return false;
            var separator = id.LastIndexOf('/');
            if (separator <= 0 || separator == id.Length - 1) return false;
            var suffix = id.Substring(separator + 1);
            if (!long.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
                number <= 0 || suffix != number.ToString(CultureInfo.InvariantCulture)) return false;
            series = id.Substring(0, separator);
            block = (number - 1) >> 6;
            bit = 1L << (int)((number - 1) & 63);
            return true;
        }

        internal static RewardBlock Find(List<RewardBlock> blocks, string series, long block)
        {
            for (var i = blocks.Count - 1; i >= 0; i--)
                if (blocks[i].block == block && blocks[i].series == series) return blocks[i];
            return null;
        }
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class MonetizationModel : SaveableModel<MonetizationSaveDto>, IDisposable, IPurchaseHistoryGuard, IAdRewardHistory, IAdSuppressionPolicy
    {
        private readonly EntitlementSettings _settings;
        private readonly Dictionary<string, ReactiveProperty<bool>> _entitlements = new Dictionary<string, ReactiveProperty<bool>>(StringComparer.Ordinal);
        private readonly ReactiveProperty<int> _rewardedAdsWatched = new ReactiveProperty<int>(0);
        [UnityEngine.Scripting.Preserve]
        public MonetizationModel(EntitlementSettings settings) => _settings = settings ?? new EntitlementSettings();
        public override string SaveKey => "tpl.monetization";
        public override string ModuleId => "hcgf.template.monetization";
        public override int SchemaVersion => 6;
        // Commercial authority/legacy proofs must never be replaced by ordinary cloud progress replication.
        public override bool SyncEligible => false;
        public ReadOnlyReactiveProperty<bool> HasNoAds => ObserveEntitlement(_settings.noAdsEntitlementId);
        public ReadOnlyReactiveProperty<int> RewardedAdsWatched => _rewardedAdsWatched;
        public int TotalPurchases => Data.totalPurchases;
        public CapabilityReadiness HistoryReadiness => Data.processedTransactionIds.Count == 0
            ? new CapabilityReadiness(CapabilityState.Ready)
            : new CapabilityReadiness(CapabilityState.RecoveryRequired, "legacy_purchase_reconciliation_required");
        public ReadOnlyReactiveProperty<bool> ObserveEntitlement(string id) => GetOrCreateEntitlement(id);
        public bool HasEntitlement(string id) => Data.ownedEntitlements.Contains(id);
        public bool HasRewardedOperation(string id)
        {
            if (Data.rewardedOperationIds.Contains(id)) return true;
            if (!RewardBlock.TryLocate(id, out var series, out var block, out var bit)) return false;
            var word = RewardBlock.Find(Data.rewardBlocks, series, block);
            return word != null && (word.mask & bit) != 0;
        }
        // Legacy IDs are retained for explicit migration; verified purchase dedup belongs to HCGF.Purchases.
        public bool HasProcessedTransaction(string id) => Data.processedTransactionIds.Contains(id);
        public void PrepareEntitlement(SaveBatch batch, string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Entitlement ID is required.", nameof(id));
            var data = batch.Edit(this);
            if (!data.ownedEntitlements.Contains(id)) data.ownedEntitlements.Add(id);
        }
        /// <summary>Replace a complete verified authority projection, including revocations. Caller must commit the authority revision in this same batch.</summary>
        public void PrepareReplaceEntitlements(SaveBatch batch, IEnumerable<string> entitlementIds)
        {
            if (entitlementIds == null) throw new ArgumentNullException(nameof(entitlementIds));
            var replacement = new List<string>(entitlementIds);
            ValidateIds(replacement); // Validate all input before touching the draft.
            batch.Edit(this).ownedEntitlements = replacement;
        }
        public void PreparePurchaseCounter(SaveBatch batch) { var data = batch.Edit(this); data.totalPurchases = checked(data.totalPurchases + 1); }
        public void PrepareRewarded(SaveBatch batch, string id)
        {
            var data = batch.Edit(this);
            if (data.rewardedOperationIds.Contains(id)) throw new InvalidOperationException("Reward operation already committed.");
            if (RewardBlock.TryLocate(id, out var series, out var block, out var bit))
            {
                var word = RewardBlock.Find(data.rewardBlocks, series, block);
                if (word == null)
                {
                    word = new RewardBlock { series = series, block = block };
                    data.rewardBlocks.Add(word);
                }
                if ((word.mask & bit) != 0) throw new InvalidOperationException("Reward operation already committed.");
                word.mask |= bit;
            }
            else data.rewardedOperationIds.Add(id);
            data.totalRewardedAdsWatched = checked(data.totalRewardedAdsWatched + 1);
        }
        protected override void Migrate(MonetizationSaveDto data)
        {
            if (data.version > SchemaVersion) throw new NotSupportedException("Future monetization data must not be overwritten.");
            data.ownedEntitlements ??= new List<string>(); data.processedTransactionIds ??= new List<string>();
            data.rewardedOperationIds ??= new List<string>();
            if (data.version < 6) data.rewardBlocks ??= new List<RewardBlock>();
            data.version = SchemaVersion;
        }
        protected override void Validate(MonetizationSaveDto data)
        {
            if (data.totalPurchases < 0 || data.totalRewardedAdsWatched < 0) throw new InvalidOperationException("Negative monetization counters.");
            if (data.rewardBlocks == null) throw new InvalidOperationException("Missing reward history.");
            var blocks = new HashSet<(string, long)>();
            foreach (var word in data.rewardBlocks)
                if (word == null || string.IsNullOrEmpty(word.series) || word.block < 0 || word.block > (long.MaxValue >> 6) ||
                    word.mask == 0 || !blocks.Add((word.series, word.block)))
                    throw new InvalidOperationException("Invalid or duplicate reward block.");
            ValidateIds(data.ownedEntitlements); ValidateIds(data.processedTransactionIds); ValidateIds(data.rewardedOperationIds);
        }
        private static void ValidateIds(List<string> ids)
        {
            if (ids == null) throw new InvalidOperationException("Missing monetization IDs.");
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in ids) if (string.IsNullOrWhiteSpace(id) || !unique.Add(id)) throw new InvalidOperationException("Invalid/duplicate monetization ID.");
        }
        protected override void OnLoaded()
        {
            // Subscribers may observe a new entitlement while this projection is publishing.
            var observed = new List<KeyValuePair<string, ReactiveProperty<bool>>>(_entitlements);
            foreach (var pair in observed) pair.Value.Value = Data.ownedEntitlements.Contains(pair.Key);
            foreach (var id in Data.ownedEntitlements) GetOrCreateEntitlement(id).Value = true;
            _rewardedAdsWatched.Value = Data.totalRewardedAdsWatched;
        }
        private ReactiveProperty<bool> GetOrCreateEntitlement(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Entitlement ID is required.", nameof(id));
            if (!_entitlements.TryGetValue(id, out var value)) { value = new ReactiveProperty<bool>(Data.ownedEntitlements.Contains(id)); _entitlements.Add(id, value); }
            return value;
        }
        public void Dispose() { foreach (var value in _entitlements.Values) value.Dispose(); _entitlements.Clear(); _rewardedAdsWatched.Dispose(); }
    }

}
