using System;
using UnityEngine;

namespace HCGF.Core
{
    /// <summary>
    /// Authoritative UTC clock abstraction.
    /// <para>
    /// Defaults to system UTC time offline; once <see cref="SyncServerTime"/> is called (e.g., after backend login),
    /// advances monotonically via <see cref="Time.realtimeSinceStartupAsDouble"/> so device clock tampering cannot
    /// fast-forward stamina or daily rewards, and enables deterministic unit tests without mocking <see cref="DateTimeOffset"/>.
    /// </para>
    /// </summary>
    public interface ITimeService
    {
        long UtcNowSeconds { get; }
        long UtcDayIndex { get; }
        bool IsServerSynced { get; }
        void SyncServerTime(long serverUtcSeconds);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class SystemTimeService : ITimeService
    {
        private long _serverAnchorUtcSeconds;
        private double _realtimeAtSync;

        public bool IsServerSynced { get; private set; }

        public long UtcNowSeconds => IsServerSynced
            ? _serverAnchorUtcSeconds + (long)Math.Max(0.0, Time.realtimeSinceStartupAsDouble - _realtimeAtSync)
            : DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public long UtcDayIndex => UtcNowSeconds / 86400L;

        public void SyncServerTime(long serverUtcSeconds)
        {
            if (serverUtcSeconds <= 0) return;
            _serverAnchorUtcSeconds = serverUtcSeconds;
            _realtimeAtSync = Time.realtimeSinceStartupAsDouble;
            IsServerSynced = true;
        }
    }
}
