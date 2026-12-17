using HCGF.Core.Modules;
using System;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Monetization
{
    /// <summary>Expose permanent grants only to games that opt into them.</summary>
    public sealed class EntitlementInstaller : IInstaller
    {
        private readonly EntitlementSettings _settings;
        public EntitlementInstaller(EntitlementSettings settings = null) => _settings = settings ?? new EntitlementSettings();
        public void Install(IContainerBuilder builder)
        {
            new MonetizationStateInstaller(_settings).Install(builder);
            if (builder.Exists(typeof(IEntitlementWriter))) return;
            builder.RegisterModule("hcgf.template.permanent", new[] { typeof(IEntitlementWriter) },
                new[] { typeof(MonetizationModel) });
            builder.Register(r => new Writer(r.Resolve<MonetizationModel>()), Lifetime.Singleton).As<IEntitlementWriter>();
        }

        private sealed class Writer : IEntitlementWriter
        {
            private readonly MonetizationModel _model;
            public Writer(MonetizationModel model) => _model = model;
            public void PrepareEntitlement(SaveBatch batch, string id) => _model.PrepareEntitlement(batch, id);
            public void PreparePurchaseCounter(SaveBatch batch) => _model.PreparePurchaseCounter(batch);
        }
    }

    /// <summary>One existing save key owns reward deduplication, no-ads state and historical purchase evidence.</summary>
    public sealed class MonetizationStateInstaller : IInstaller
    {
        private readonly EntitlementSettings _settings;
        public MonetizationStateInstaller(EntitlementSettings settings) => _settings = settings ?? new EntitlementSettings();
        public void Install(IContainerBuilder builder)
        {
            if (string.IsNullOrWhiteSpace(_settings.noAdsEntitlementId)) throw new ArgumentException("NoAds entitlement ID is required.");
            if (builder.Exists(typeof(MonetizationModel)))
            {
                builder.RegisterBuildCallback(r =>
                {
                    if (r.Resolve<EntitlementSettings>().noAdsEntitlementId != _settings.noAdsEntitlementId)
                        throw new InvalidOperationException("Conflicting entitlement settings; select one shared mapping.");
                });
                return;
            }
            builder.RegisterModule("hcgf.template.entitlements", new[] { typeof(MonetizationModel), typeof(IAdRewardHistory),
                typeof(IAdSuppressionPolicy), typeof(HCGF.Core.IPurchaseHistoryGuard) }, new[] { typeof(ISaveService) });
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<MonetizationModel>();
        }
    }
}
