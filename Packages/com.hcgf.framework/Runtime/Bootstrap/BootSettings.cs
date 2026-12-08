using System;

namespace HCGF.Bootstrap
{
    /// <summary>Boot policy independent of any optional module or serialized preset.</summary>
    public sealed class BootSettings
    {
        public int MaxStepRetries { get; }
        public float RetryDelaySeconds { get; }

        public BootSettings(int maxStepRetries = 2, float retryDelaySeconds = 1f)
        {
            if (maxStepRetries < 0) throw new ArgumentOutOfRangeException(nameof(maxStepRetries));
            if (float.IsNaN(retryDelaySeconds) || float.IsInfinity(retryDelaySeconds) || retryDelaySeconds < 0f)
                throw new ArgumentOutOfRangeException(nameof(retryDelaySeconds));
            MaxStepRetries = maxStepRetries;
            RetryDelaySeconds = retryDelaySeconds;
        }
    }
}
