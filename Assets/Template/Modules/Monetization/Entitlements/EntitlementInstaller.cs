using HCGF.Core.Modules;
using System;
using HCGF.Save;
using VContainer;
using VContainer.Unity;

namespace HCGF.Template.Monetization
{
    /// <summary>Persistent read-only entitlement state, independently installable without ads or purchases.</summary>
    public sealed class EntitlementInstaller : IInstaller
    {
        private readonly EntitlementSettings _settings;
        public EntitlementInstaller(EntitlementSettings settings = null) => _settings = settings ?? new EntitlementSettings();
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
            builder.RegisterModule("hcgf.template.entitlements", new[] { typeof(MonetizationModel), typeof(HCGF.Core.IPurchaseHistoryGuard) }, new[] { typeof(ISaveService) });
            builder.RegisterInstance(_settings);
            builder.RegisterSaveable<MonetizationModel>();
        }
    }
}
