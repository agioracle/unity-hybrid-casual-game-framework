namespace HCGF.Core
{
    // Separate optional inspection contracts: existing service/provider implementations need no new members.
    public enum CapabilityState { Unavailable = 0, Ready = 1, Initializing = 2, Busy = 3, RecoveryRequired = 4, Disabled = 5 }
    public readonly struct CapabilityReadiness
    {
        public CapabilityState State { get; }
        public string Reason { get; }
        public bool IsReady => State == CapabilityState.Ready;
        public CapabilityReadiness(CapabilityState state, string reason = null) { State = state; Reason = reason; }
    }
    /// <summary>Optional model/integration guard. Unreconciled legacy commercial data must block dispatch and replay until authoritative reconciliation.</summary>
    public interface IPurchaseHistoryGuard { CapabilityReadiness HistoryReadiness { get; } }
    public interface IPurchaseReadiness
    {
        CapabilityReadiness NewPurchaseReadiness { get; }
        CapabilityReadiness RecoveryReadiness { get; }
    }
    public interface IAdsReadiness
    {
        CapabilityReadiness GetRewardedReadiness(string placement = "default");
    }
}
