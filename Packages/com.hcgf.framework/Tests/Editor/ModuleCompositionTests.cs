using System;
using HCGF.Core.Modules;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class ModuleCompositionTests
    {
        [Test]
        public void SettingsAuditUsesLastInstance_AndRejectsOpaqueFactoryWithoutCallingIt()
        {
            var b = new ContainerBuilder();
            b.RegisterInstance(new HCGF.Save.SaveSettings());
            var chosen = new HCGF.Save.SaveSettings { integritySalt = "project-specific" };
            b.RegisterInstance(chosen);
            var errors = new System.Collections.Generic.List<string>();
            var values = HCGF.Editor.CompositionAudit.SelectedSettings(new[] { b[0].Build(), b[1].Build() }, errors);
            Assert.AreEqual(1, values.Count); Assert.AreSame(chosen, values[0]); Assert.IsEmpty(errors);
            var calls = 0;
            b.Register<HCGF.Save.SaveSettings>(_ => { calls++; return chosen; }, Lifetime.Singleton);
            values = HCGF.Editor.CompositionAudit.SelectedSettings(new[] { b[0].Build(), b[1].Build(), b[2].Build() }, errors);
            Assert.IsEmpty(values); Assert.AreEqual(1, errors.Count); Assert.AreEqual(0, calls);
        }
        [Test]
        public void EmptyAdMappingsDoNotSatisfyReleaseConfiguration()
        {
            var settings = new HCGF.Platform.PlatformSettings { rewardedPlacements = new[] { new HCGF.Platform.AdPlacementEntry { placement = "result", adUnitId = " " } } };
            Assert.IsFalse(HCGF.Editor.MiniGameAssetValidator.HasAdConfiguration(settings));
            settings.interstitialAdUnitId = "interstitial-only";
            Assert.IsTrue(HCGF.Editor.MiniGameAssetValidator.HasAdConfiguration(settings));
        }
        [Test]
        public void UnselectedOnlineAdaptersDoNotBlockOfflineComposition()
        {
            var selected = new System.Collections.Generic.Dictionary<Type, Type>(); var errors = new System.Collections.Generic.List<string>();
            HCGF.Editor.MiniGameAssetValidator.AuditOnlineAdapters(selected, errors); Assert.IsEmpty(errors);
            selected[typeof(HCGF.Cloud.IAccountAuthenticator)] = typeof(HCGF.Cloud.IAccountAuthenticator);
            HCGF.Editor.MiniGameAssetValidator.AuditOnlineAdapters(selected, errors); Assert.AreEqual(1, errors.Count);
        }
        [Test]
        public void FixedSerializedSettingsRetainScriptAndExplicitValues()
        {
            var settings = UnityEditor.AssetDatabase.LoadAssetAtPath<HCGF.Bootstrap.FrameworkSettings>("Packages/com.hcgf.framework/Tests/Fixtures/CompatibilitySettings.asset");
            Assert.IsNotNull(settings); Assert.AreEqual("hcgf.sample", settings.gameId);
            Assert.AreEqual(60, settings.platform.targetFrameRate); Assert.AreEqual(45, settings.platform.interstitialCooldownSeconds);
            Assert.AreEqual("DefaultPackage", settings.assets.packageName); Assert.AreEqual(10, settings.save.autoSaveInterval);
            Assert.AreEqual(2, settings.maxStepRetries); Assert.AreEqual(1, settings.retryDelaySeconds);
            Assert.AreEqual(HCGF.Platform.ReleaseMockPolicy.FailClosedInRelease, settings.platform.releaseAdsPolicy);
        }
        private interface IA { }
        private interface IB { }
        private sealed class A : IA { }
        private sealed class B : IB { }
        [ProductionAdapter("iOS", "Android", "WebGL", "WeChatMiniGame", "DouyinMiniGame")]
        private sealed class ProductionA : IA { }
        [Test]
        public void ProductionAuditInspectsSelectedRegistration_NotUnselectedTypeOrOpaqueFactory()
        {
            var mock = new ContainerBuilder(); mock.RegisterInstance<IA>(new A());
            var selected = HCGF.Editor.CompositionAudit.SelectedProviders(new[] { mock[0].Build() });
            Assert.IsFalse(HCGF.Editor.CompositionAudit.Production(selected, typeof(IA)), "An unselected ProductionA type cannot satisfy the gate.");
            var production = new ContainerBuilder(); production.RegisterInstance<IA>(new ProductionA());
            Assert.IsTrue(HCGF.Editor.CompositionAudit.Production(HCGF.Editor.CompositionAudit.SelectedProviders(new[] { production[0].Build() }), typeof(IA)));
            var calls = 0; var factory = new ContainerBuilder(); factory.Register<IA>(_ => { calls++; return new ProductionA(); }, Lifetime.Singleton);
            Assert.IsFalse(HCGF.Editor.CompositionAudit.Production(HCGF.Editor.CompositionAudit.SelectedProviders(new[] { factory[0].Build() }), typeof(IA)));
            Assert.AreEqual(0, calls);
        }
        [Test]
        public void MissingCapabilityFailsBeforeAnyServiceIsResolved()
        {
            var builder = new ContainerBuilder(); builder.RegisterInstance<IA>(new A());
            builder.RegisterModule("a", new[] { typeof(IA) }, new[] { typeof(IB) });
            StringAssert.Contains(typeof(IB).FullName, Assert.Throws<InvalidOperationException>(() => builder.Build()).Message);
        }
        [Test]
        public void DuplicateModulesAndUnselectedProvidersAreRejected()
        {
            var builder = new ContainerBuilder(); builder.RegisterInstance<IA>(new A()); builder.RegisterModule("a", new[] { typeof(IA) });
            Assert.Throws<InvalidOperationException>(() => builder.RegisterModule("a", new[] { typeof(IA) }));
            Assert.Throws<InvalidOperationException>(() => builder.RegisterModule("other", new[] { typeof(IA) }));
            builder.RegisterModule("selected", new[] { typeof(IA) }, replaceProviders: true);
            using var root = builder.Build(); Assert.AreEqual("selected", root.Resolve<IModuleCatalog>().ProviderOf(typeof(IA)));
        }
        [Test]
        public void CyclesAndDeclarationsWithoutRegistrationsFailClosed()
        {
            var b = new ContainerBuilder(); b.RegisterInstance<IA>(new A()); b.RegisterInstance<IB>(new B());
            b.RegisterModule("a", new[] { typeof(IA) }, new[] { typeof(IB) }); b.RegisterModule("b", new[] { typeof(IB) }, new[] { typeof(IA) });
            StringAssert.Contains("cycle", Assert.Throws<InvalidOperationException>(() => b.Build()).Message);
            var absent = new ContainerBuilder(); absent.RegisterModule("missing", new[] { typeof(IA) });
            StringAssert.Contains("unregistered", Assert.Throws<InvalidOperationException>(() => absent.Build()).Message);
        }
        [Test]
        public void ReadOnlyInspectionDoesNotInstantiateProviders_AndSealsComposition()
        {
            var calls = 0; var b = new ContainerBuilder(); b.Register<IA>(_ => { calls++; return new A(); }, Lifetime.Singleton);
            b.RegisterModule("a", new[] { typeof(IA) }); var catalog = b.ValidateModules();
            Assert.AreEqual(0, calls); Assert.AreEqual(1, catalog.Installed.Count);
            Assert.Throws<InvalidOperationException>(() => b.RegisterModule("late", Array.Empty<Type>()));
        }
    }
}
