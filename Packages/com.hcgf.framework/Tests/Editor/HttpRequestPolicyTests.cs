using System;
using System.Collections.Generic;
using HCGF.Network;
using NUnit.Framework;

namespace HCGF.Tests
{
    public sealed class HttpRequestPolicyTests
    {
        [Test]
        public void Http_CapturesCredentialsAndDestinationBeforeRetry()
        {
            var settings = new NetworkSettings { baseUrl = "https://api.example.test/game" };
            var http = new UnityWebRequestHttpService(settings);
            http.SetDefaultHeader("Authorization", "old-session");
            var headers = new Dictionary<string, string> { ["X-Request"] = "old-operation" };
            var request = http.Prepare("cloud", headers);
            http.SetDefaultHeader("Authorization", "new-session"); headers["X-Request"] = "new-operation";
            settings.baseUrl = "https://other.example.test";
            Assert.AreEqual("old-session", request.Headers["Authorization"]);
            Assert.AreEqual("old-operation", request.Headers["X-Request"]);
            Assert.AreEqual("https://api.example.test/game/cloud", request.Url);
            Assert.IsTrue(request.HasCredentials);
        }
        [TestCase("https://other.example.test/cloud")]
        [TestCase("http://api.example.test/cloud")]
        [TestCase("https://api.example.test:444/cloud")]
        public void Http_CredentialsNeverGoToForeignOrigin(string url)
        {
            var http = new UnityWebRequestHttpService(new NetworkSettings { baseUrl = "https://api.example.test" });
            http.SetDefaultHeader("authorization", "secret");
            Assert.Throws<InvalidOperationException>(() => http.Prepare(url, null));
        }
        [Test]
        public void Http_PublicExternalRequestsRemainAllowedAndCustomSecretsAreScoped()
        {
            var http = new UnityWebRequestHttpService(new NetworkSettings { baseUrl = "https://api.example.test", sensitiveHeaders = new[] { "X-Session" } });
            Assert.IsFalse(http.Prepare("https://cdn.example.test/data", null).HasCredentials);
            Assert.Throws<InvalidOperationException>(() => http.Prepare("https://cdn.example.test/data", new Dictionary<string, string> { ["X-Session"] = "secret" }));
        }
    }
}
