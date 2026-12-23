using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using HCGF.Core;

namespace Game.Tests
{
    internal static class ResultClick
    {
        public static async UniTask<(OperationResult Result, string Action)> Claim(
            IResultRewardService service, string id, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return (new OperationResult(OperationStatus.Cancelled), "closed");
            var result = await service.ClaimAdAsync(id, ct);
            switch (result.Status)
            {
                case OperationStatus.Completed: return (result, "refresh");
                case OperationStatus.Rejected: return (result, "denied");
                case OperationStatus.Unavailable: return (result, "retry_later");
                case OperationStatus.Cancelled: return (result, "closed");
                case OperationStatus.PendingRecovery: return (result, "recover");
                default: throw new System.InvalidOperationException();
            }
        }
    }
}

namespace Game.Tests
{
    public sealed class ResultClickTests : IResultRewardService
    {
        private OperationStatus _status;
        private int _calls;
        public int AdMultiplier => 2;
        public long ShareCoins => 1;
        public bool HasAdReward(string id) => true;
        public bool HasShareReward(string id) => false;
        public UniTask<OperationResult> ShareAsync(string id, string title, CancellationToken ct)
            => throw new System.NotSupportedException();
        public UniTask<OperationResult> ClaimAdAsync(string id, CancellationToken ct)
        {
            NUnit.Framework.Assert.AreEqual("level-42", id);
            _calls++;
            return UniTask.FromResult(new OperationResult(_status, "reason", "original"));
        }

        [NUnit.Framework.Test]
        public void Cookbook_AllFiveOutcomes()
        {
            var actions = new[] { "retry_later", "refresh", "denied", "recover", "closed" };
            NUnit.Framework.Assert.AreEqual(actions.Length, System.Enum.GetValues(typeof(OperationStatus)).Length);
            for (int i = 0; i < actions.Length; i++)
            {
                _status = (OperationStatus)i;
                _calls = 0;
                var response = ResultClick.Claim(this, "level-42", default).GetAwaiter().GetResult();
                NUnit.Framework.Assert.AreEqual(actions[i], response.Action);
                NUnit.Framework.Assert.AreEqual(_status, response.Result.Status);
                NUnit.Framework.Assert.AreEqual("reason", response.Result.Reason);
                NUnit.Framework.Assert.AreEqual("original", response.Result.Receipt);
                NUnit.Framework.Assert.AreEqual(1, _calls);
            }
            _calls = 0;
            var cancelled = ResultClick.Claim(this, "level-42", new CancellationToken(true)).GetAwaiter().GetResult();
            NUnit.Framework.Assert.AreEqual(OperationStatus.Cancelled, cancelled.Result.Status);
            NUnit.Framework.Assert.AreEqual(0, _calls);
        }
    }
}
