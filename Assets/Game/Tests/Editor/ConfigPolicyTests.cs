using System;
using Game.Core.Configs;
using NUnit.Framework;
using UnityEngine;
namespace Game.Tests
{
    public sealed class ConfigPolicyTests
    {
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
