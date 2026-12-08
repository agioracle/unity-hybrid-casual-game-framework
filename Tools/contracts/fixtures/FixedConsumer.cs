// Candidate v1. Keep this consumer unchanged across supported framework upgrades.
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Platform;
using HCGF.Save;
using HCGF.Cloud;
using HCGF.Assets;
using UnityEngine;

namespace CompatibilityFixtures
{
    [Serializable] public sealed class ProgressData { public int value; }
    public sealed class ExternalModel : SaveableModel<ProgressData>
    {
        public override string SaveKey => "external.progress";
        public int Value => Data.value;
        public void Advance() => Mutate(data => data.value++);
        protected override void Validate(ProgressData data) { if (data.value < 0) throw new InvalidOperationException(); }
    }
    public static class GameConsumer
    {
        public static async UniTask<OperationStatus> Purchase(IPurchaseService purchases, string product, CancellationToken token)
        {
            var result = await purchases.PurchaseAsync(product, token);
            if (result.Status == OperationStatus.PendingRecovery) return (await purchases.RecoverAsync(token)).Status;
            return result.Status;
        }
        public static SaveCommitStatus Advance(ISaveService save, ExternalModel model)
        {
            var batch = save.BeginBatch(); batch.Edit(model).value++;
            return save.Commit(batch).Status;
        }
    }
    public sealed class ExternalAds : IAdProvider
    {
        public UniTask InitializeAsync(CancellationToken token) => UniTask.CompletedTask;
        public bool IsRewardedReady(string placement) => false;
        public bool IsInterstitialReady(string placement) => false;
        public UniTask<AdResult> ShowRewardedAsync(string placement, CancellationToken token) => UniTask.FromResult(AdResult.NotReady);
        public UniTask<AdResult> ShowInterstitialAsync(string placement, CancellationToken token) => UniTask.FromResult(AdResult.NotReady);
        public void ShowBanner(string placement) { }
        public void HideBanner() { }
    }
    public sealed class ExternalIdentity : IAccountAuthenticator
    {
        public UniTask<AuthenticatedAccount> AuthenticateAsync(CancellationToken token = default)
            => UniTask.FromResult(new AuthenticatedAccount(new SaveScope("fixture", "test", "account:A"), "test-only"));
        public void ClearCredentials() { }
    }
    public sealed class ExternalCloud : ICloudSaveTransport
    {
        public UniTask<RemoteCloudDocument> ReadAsync(CloudRequestContext context, CancellationToken token = default) => UniTask.FromResult<RemoteCloudDocument>(null);
        public UniTask<CloudPushReceipt> PushAsync(CloudRequestContext context, CloudPushRequest request, CancellationToken token = default) => UniTask.FromResult<CloudPushReceipt>(null);
    }
    // External pools can issue generation-bound rentals without subclassing the built-in implementation.
    public sealed class ExternalRentalOwner : IGameObjectRentalOwner
    {
        private GameObject active;
        private ulong generation;
        public GameObjectRental Capture(GameObject instance)
        {
            if (active != null) throw new InvalidOperationException("Already rented");
            active = instance; generation = checked(generation + 1);
            return new GameObjectRental(this, active, generation);
        }
        public bool TryReturn(GameObject instance, ulong expected)
        {
            if (active == null || active != instance || generation != expected) return false;
            active = null; return true;
        }
    }

}
