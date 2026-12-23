"""Independent desktop expectations for the four controls, never used by generation."""
import json
from pathlib import Path
import xml.etree.ElementTree as ET

PROFILES = {'no-config': ('none', []), 'standard': ('json', []), 'ads-only': ('none', ['ads']),
            'hybrid': ('json', ['ads', 'iap', 'cloud', 'entitlements'])}

# (selection, module, exposed contract, implementation). Use full names to detect same-name overrides.
EXPECTED = (
    ('core', 'hcgf.core', 'HCGF.Core.Events.IEventBus', 'HCGF.Core.Events.EventBus'),
    ('core', 'hcgf.core', 'HCGF.Core.ITimeService', 'HCGF.Core.SystemTimeService'),
    ('platform', 'hcgf.platform', 'HCGF.Platform.IPlatformService', 'HCGF.Platform.AppPlatformService'),
    ('platform', 'hcgf.platform', 'HCGF.Core.Storage.IKeyValueStorage', 'Game.Tests.PlayMode.TestMemoryStorage'),
    ('session', 'hcgf.session', 'HCGF.Core.Identity.IPlayerSession', 'HCGF.Session.PlayerSession'),
    ('save', 'hcgf.save', 'HCGF.Save.ISaveService', 'HCGF.Save.SaveService'),
    ('assets', 'hcgf.assets', 'HCGF.Assets.IAssetService', 'Game.Bootstrap.LocalAssets'),
    ('assets', 'hcgf.assets', 'HCGF.Assets.IGameObjectPool', 'HCGF.Assets.GameObjectPool'),
    ('assets', 'hcgf.assets', 'HCGF.Assets.IPreloadService', 'HCGF.Assets.PreloadService'),
    ('audio', 'hcgf.audio', 'HCGF.Audio.IAudioService', 'HCGF.Audio.AudioService'),
    ('ui', 'hcgf.ui', 'HCGF.UI.IUIService', 'HCGF.UI.UIService'),
    ('ui', 'hcgf.ui', 'HCGF.UI.IPopupQueue', 'HCGF.UI.PopupQueue'),
    ('network', 'hcgf.network', 'HCGF.Network.IHttpService', 'HCGF.Network.UnityWebRequestHttpService'),
    ('tables', 'hcgf.tables', 'HCGF.Config.IConfigService', 'HCGF.Config.ConfigService'),
    ('localization', 'hcgf.localization', 'HCGF.Config.ILocalizationService', 'HCGF.Config.LocalizationService'),
    ('ads', 'hcgf.ads', 'HCGF.Platform.IAdsService', 'HCGF.Platform.AdsService'),
    ('ads', 'hcgf.ads', 'HCGF.Platform.IAdProvider', 'HCGF.Platform.MockAdProvider'),
    ('ads', 'hcgf.template.monetization', 'HCGF.Template.Monetization.IMonetizationService', 'HCGF.Template.Monetization.MonetizationService'),
    ('ads', 'hcgf.template.entitlements', 'HCGF.Template.Monetization.MonetizationModel', 'HCGF.Template.Monetization.MonetizationModel'),
    ('ads', 'hcgf.template.entitlements', 'HCGF.Template.Monetization.IAdRewardHistory', 'HCGF.Template.Monetization.MonetizationModel'),
    ('ads', 'hcgf.template.entitlements', 'HCGF.Template.Monetization.IAdSuppressionPolicy', 'HCGF.Template.Monetization.MonetizationModel'),
    ('ads', 'hcgf.template.entitlements', 'HCGF.Core.IPurchaseHistoryGuard', 'HCGF.Template.Monetization.MonetizationModel'),
    ('entitlements', 'hcgf.template.permanent', 'HCGF.Template.Monetization.IEntitlementWriter', 'HCGF.Template.Monetization.EntitlementInstaller+Writer'),
    ('account', 'hcgf.account-session', 'HCGF.Cloud.AccountSessionCoordinator', 'HCGF.Cloud.AccountSessionCoordinator'),
    ('account', 'hcgf.account-migration', 'HCGF.Cloud.AccountMigrationCoordinator', 'HCGF.Cloud.AccountMigrationCoordinator'),
    ('iap', 'hcgf.purchases', 'HCGF.Core.IPurchaseService', 'HCGF.Purchases.PurchaseService'),
    ('cloud', 'hcgf.cloud', 'HCGF.Cloud.ICloudSaveCoordinator', 'HCGF.Cloud.CloudSaveCoordinator'),
)


def check_selection(case, profile):
    config, modules = PROFILES[case]
    # Frozen controls are independent of the resolver they exercise.
    wanted = {'assets', 'audio', 'core', 'network', 'platform', 'rewind', 'save', 'session', 'ui', 'utility-ai'}
    wanted.update(modules)
    if config == 'json':
        wanted.update(('config', 'tables', 'localization'))
    if case == 'hybrid':
        wanted.add('account')
    if (profile['platform'] != 'Shared' or profile['configSource'] != config or
            profile['requestedModules'] != sorted(modules) or sorted(profile['resolvedModules']) != sorted(wanted)):
        raise ValueError(f"{case}: unexpected selection {profile['requestedModules']} or closure {profile['resolvedModules']}")


def compare(profile, actual):
    expected = {module + '/' + contract: (option, provider) for option, module, contract, provider in EXPECTED
                if option in profile['resolvedModules']}
    return [dict(capability=key, option=expected.get(key, (None,))[0],
                 expected=expected.get(key, (None, None))[1], actual=actual.get(key))
            for key in sorted(set(expected) | set(actual))]


def stage(project):
    path = project / 'Assets/Game/Tests/PlayMode/StarterPlayTests.cs'
    anchor = '                var shutdown = scope.ShutdownAsync();'
    text = path.read_text()
    if text.count(anchor) != 1:
        raise ValueError('Missing composition insertion point')
    path.write_text(text.replace(anchor, '''                if (pass == 0)
                {
                    var steps = scope.Container.Resolve<System.Collections.Generic.IEnumerable<HCGF.Core.Lifecycle.IBootStep>>();
                    foreach (var step in steps)
                        Debug.Log("HCGF_BOOT " + step.GetType().Name + "=" + step.Order);
                    Assert.IsTrue(scope.Container.Resolve<HCGF.Save.ISaveService>().IsLoaded);
                    var catalog = scope.Container.Resolve<HCGF.Core.Modules.IModuleCatalog>();
                    foreach (var module in catalog.Installed)
                    foreach (var capability in module.Provides)
                    {
                        var selected = catalog.ProviderOf(capability);
                        if (selected != module.Id) continue;
                        var service = scope.Container.Resolve(capability);
                        Debug.Log("HCGF_PROVIDER " + selected + "/" + capability.FullName + "=" + service.GetType().FullName);
                    }
                }
''' + anchor))


def check_boot(case, order):
    # These four desktop fixtures include the development account and purchase steps only in hybrid.
    def before(first, second):
        for name in (first, second):
            if name not in order:
                raise ValueError(f'{case}: missing boot step {name}')
        if order[first] >= order[second]:
            raise ValueError(f'{case}: {first} must precede {second}')

    before('PlatformBootStep', 'SafeAreaBootStep')
    before('PlatformBootStep', 'SessionBootStep')
    before('SessionBootStep', 'SaveBootStep')
    if case in ('ads-only', 'hybrid'):
        before('PlatformBootStep', 'AdsBootStep')
    if case in ('standard', 'hybrid'):
        before('GameConfigBootStep', 'LocalConfigBootStep')
    if case == 'hybrid':
        before('SessionBootStep', 'AccountBindingBootStep')
        before('AccountBindingBootStep', 'SaveBootStep')
        before('SaveBootStep', 'DevelopmentLogin')
        before('DevelopmentLogin', 'StoreRecovery')


def check(case, project, xml, output):
    profile = json.loads((project / 'game-profile.json').read_text())
    check_selection(case, profile)
    actual, order = {}, {}
    for node in ET.parse(xml).iter('output'):
        for line in (node.text or '').splitlines():
            if 'HCGF_BOOT ' in line:
                key, value = line.split('HCGF_BOOT ', 1)[1].strip().split('=')
                if key in order:
                    raise ValueError('Duplicate boot step: ' + key)
                order[key] = int(value)
            if 'HCGF_PROVIDER ' in line:
                key, value = line.split('HCGF_PROVIDER ', 1)[1].strip().split('=')
                if key in actual:
                    raise ValueError('Duplicate provider observation: ' + key)
                actual[key] = value
    rows = compare(profile, actual)
    output.write_text(json.dumps(dict(options=profile['requestedModules'], resolved=profile['resolvedModules'],
                                      bootOrder=order, bindings=rows), indent=2) + '\n')
    check_boot(case, order)
    errors = [row for row in rows if row['expected'] != row['actual']]
    if errors:
        raise ValueError('Unexpected desktop providers: ' + str(errors))
