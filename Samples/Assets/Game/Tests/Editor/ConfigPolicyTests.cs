using System;
using Game.Core.Configs;
using Game.Features.Progression;
using NUnit.Framework;
using UnityEngine;
namespace Game.Tests
{
    public sealed class ConfigPolicyTests
    {
        [Test]
        public void ResultAdPolicyUsesLocalPlatformAndVersionedOverrides()
        {
            Assert.AreEqual(3, ResultAdPolicy.Resolve(null, null, "", 100).Multiplier);
            Assert.AreEqual(4, ResultAdPolicy.Resolve(4, null, "", 100).Multiplier);
            Assert.AreEqual(4, ResultAdPolicy.Resolve(4, 11, "", 100).Multiplier);
            Assert.AreEqual(3, ResultAdPolicy.Resolve(0, -1, "", 100).Multiplier);
            Assert.AreEqual(2, ResultAdPolicy.Resolve(4, 2, "", 100).Multiplier);
            var valid = ResultAdPolicy.Resolve(4, 2, "v1:42:10:101", 100);
            Assert.AreEqual(10, valid.Multiplier);
            Assert.AreEqual(42, valid.Revision);
            Assert.AreEqual("remote", valid.Source);
            Assert.IsNull(valid.Fallback);
            Assert.AreEqual(0, ResultAdPolicy.Resolve(4, 2, "5", 100).Revision);
            Assert.AreEqual(2, ResultAdPolicy.Resolve(4, 2, "v1:42:10:101", 0).Multiplier);
        }

        [Test]
        public void Policy_RejectsEmbeddedTerminatorsAndKeepsLegacyIntegerSyntax()
        {
            // NUnit XML cannot contain a literal NUL in a case name.
            foreach (string value in new[] { "5\0", "v1:2\0:5:120", "v1:2:5\0:120", "v1:2:5:120\0" })
                Assert.AreEqual(4, ResultAdPolicy.Resolve(3, 4, value, 100).Multiplier);
            Assert.AreEqual(5, ResultAdPolicy.Resolve(3, 4, " +5 ", 100).Multiplier);
            Assert.AreEqual(4, ResultAdPolicy.Resolve(3, 4, "v1:2: 5:120", 100).Multiplier);
        }

        [TestCase(null, "unavailable")]
        [TestCase("0", "invalid_multiplier")]
        [TestCase("11", "invalid_multiplier")]
        [TestCase("v1:1:2", "invalid_format")]
        [TestCase("v2:1:2:120", "invalid_version")]
        [TestCase("v1:0:2:120", "invalid_version")]
        [TestCase("v1:2147483648:2:120", "invalid_version")]
        [TestCase("v1:1:3.5:120", "invalid_multiplier")]
        [TestCase("v1:1:-1:120", "invalid_multiplier")]
        [TestCase("v1:1:11:120", "invalid_multiplier")]
        [TestCase("v1:1:2:253402300800", "invalid_time")]
        [TestCase("v1:1:2:100", "expired")]
        [TestCase("v1:1:2:99", "expired")]
        public void InvalidAdPolicyFallsBackToPlatform(string value, string reason)
        {
            var rule = ResultAdPolicy.Resolve(4, 6, value, 100);
            Assert.AreEqual(6, rule.Multiplier);
            Assert.AreEqual("platform", rule.Source);
            Assert.AreEqual(reason, rule.Fallback);
        }

        [TestCase(-1, false, false)] [TestCase(0, false, false)] [TestCase(0, true, true)]
        [TestCase(1, true, false)] [TestCase(1, false, true)]
        public void ShopRequiresExplicitFreePolicy(int cost, bool free, bool valid)
        {
            var row = "{\"id\":\"offer\",\"titleKey\":\"title\",\"costItemId\":\"gem\",\"costAmount\":" + cost +
                ",\"rewardItemId\":\"coin\",\"rewardAmount\":1,\"isFree\":" + (free ? "true" : "false") + "}";
            var text = new TextAsset("{\"offers\":[" + row + "]}");
            try { if (valid) Assert.AreEqual(cost, ShopConfigTable.Parse(text).FindById("offer").costAmount);
                  else Assert.Throws<ArgumentException>(() => ShopConfigTable.Parse(text)); }
            finally { UnityEngine.Object.DestroyImmediate(text); }
        }
        [Test]
        public void DuplicateOfferAndUnknownRewardAreRejected()
        {
            const string row = "{\"id\":\"offer\",\"titleKey\":\"title\",\"costItemId\":\"gem\",\"costAmount\":1,\"rewardItemId\":\"coin\",\"rewardAmount\":1}";
            foreach (var json in new[] { "{\"offers\":[" + row + "," + row + "]}", "{\"offers\":[" + row.Replace("coin", "typo") + "]}" })
            {
                var text = new TextAsset(json);
                try { Assert.Throws<ArgumentException>(() => ShopConfigTable.Parse(text)); }
                finally { UnityEngine.Object.DestroyImmediate(text); }
            }
        }
    }
}
