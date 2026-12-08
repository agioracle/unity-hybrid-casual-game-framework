namespace HCGF.Core
{
    public enum OperationStatus { Unavailable = 0, Completed = 1, Rejected = 2, PendingRecovery = 3, Cancelled = 4 }

    /// <summary>Business result. PendingRecovery must be resumed using its receipt, never blindly repeated.</summary>
    public readonly struct OperationResult
    {
        public OperationStatus Status { get; }
        public string Reason { get; }
        public string Receipt { get; }
        public bool Succeeded => Status == OperationStatus.Completed;
        public OperationResult(OperationStatus status, string reason = null, string receipt = null)
        { Status = status; Reason = reason; Receipt = receipt; }
    }
}
