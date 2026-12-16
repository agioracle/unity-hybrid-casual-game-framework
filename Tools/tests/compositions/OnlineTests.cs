using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Cloud;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using HCGF.Core.Storage;
using HCGF.Save;
using HCGF.Session;
using NUnit.Framework;
using VContainer;

namespace HCGF.Tests
{
    public sealed class OnlineCompositionTests
    {
        private sealed class Backend : IAccountAuthenticator, ICloudSaveTransport
        {
            public int Pushes;
            public bool Cleared;
            public UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken ct = default) =>
                UniTask.FromResult(new AuthenticatedAccount(new SaveScope("composition", "test", "account:A"), "fixture"));
            public void ClearCredentials() => Cleared = true;
            public UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken ct = default)
                => throw new NotSupportedException();
            public UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken ct = default)
            {
                Pushes++;
                return UniTask.FromResult(new CloudPushReceipt
                {
                    status = "Applied", scopeId = context.Scope.StorageId, contentId = request.contentId,
                    version = request.baseVersion + 1, operationId = request.operationId
                });
            }
        }

        [Test]
        public void LoginSyncAndLogoutFenceOldCredentialsWithoutCommerceOrPlatform()
        {
            var builder = new ContainerBuilder();
            new CoreInstaller().Install(builder);
            var store = new CompositionStore();
            builder.RegisterInstance<IKeyValueStorage>(store);
            builder.RegisterInstance<ISaveSnapshotStore>(store);
            new SessionInstaller(new SessionSettings("composition", "test")).Install(builder);
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(builder);
            var backend = new Backend();
            new AccountSessionInstaller(backend).Install(builder);
            new CloudSaveInstaller(backend).Install(builder);
            using var root = builder.Build();
            foreach (var step in root.Resolve<IEnumerable<IBootStep>>().OrderBy(step => step.Order))
                step.ExecuteAsync(null, default).GetAwaiter().GetResult();
            var accounts = root.Resolve<AccountSessionCoordinator>();
            var cloud = root.Resolve<ICloudSaveCoordinator>();
            Assert.Throws<InvalidOperationException>(() => accounts.CaptureRequest());
            Assert.IsTrue(accounts.LoginAsync().GetAwaiter().GetResult().Succeeded);
            var context = accounts.CaptureRequest();
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.AreEqual(CloudSyncStatus.Synchronized, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.IsTrue(accounts.LogoutAsync().GetAwaiter().GetResult().Succeeded);
            Assert.IsTrue(backend.Cleared);
            Assert.AreEqual(CloudSyncStatus.Unavailable, cloud.SyncAsync(context).GetAwaiter().GetResult().Status);
            Assert.AreEqual(1, backend.Pushes);
            root.Resolve<IShutdownCoordinator>().ShutdownAsync().GetAwaiter().GetResult();
        }
    }
}
