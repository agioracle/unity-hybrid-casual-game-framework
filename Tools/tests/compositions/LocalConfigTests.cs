using System.Collections.Generic;
using HCGF.Config;
using HCGF.Core;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class LocalConfigTests
    {
        private sealed class Defaults : IKeyValueStorage
        {
            public bool HasKey(string key) => false;
            public string GetString(string key, string fallback = null) => fallback;
            public int GetInt(string key, int fallback = 0) => fallback;
            public void SetString(string key, string value) => Assert.Fail("Unexpected write");
            public void SetInt(string key, int value) => Assert.Fail("Unexpected write");
            public void Delete(string key) => Assert.Fail("Unexpected delete");
            public void Flush() { }
        }

        [Test]
        public void LocalizationRunsWithoutRemoteOrTableService()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            builder.RegisterInstance<IKeyValueStorage>(new Defaults());
            new LocalizationInstaller().Install(builder);
            using var root = builder.Build();
            var loc = root.Resolve<ILocalizationService>();
            loc.LoadLanguageTable("en", new Dictionary<string, string> { ["hello"] = "Hello" });
            Assert.AreEqual("Hello", loc.Get("hello"));
            Assert.IsFalse(root.TryResolve<IConfigService>(out _));
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
