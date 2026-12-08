using System.Threading;
using Cysharp.Threading.Tasks;

namespace HCGF.Core
{
    public interface IPurchaseService
    {
        bool AcceptNewPurchases { get; set; }
        UniTask<OperationResult> PurchaseAsync(string productId, CancellationToken cancellationToken = default);
        UniTask<OperationResult> RecoverAsync(CancellationToken cancellationToken = default);
    }
}
