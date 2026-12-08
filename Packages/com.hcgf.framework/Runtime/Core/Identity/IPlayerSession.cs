using System;
using System.Security.Cryptography;
using System.Text;

namespace HCGF.Core.Identity
{
    /// <summary>Stable persistent ownership. Authentication codes and session generations are never owner IDs.</summary>
    public readonly struct SaveScope : IEquatable<SaveScope>
    {
        public string GameId { get; }
        public string PlatformId { get; }
        public string OwnerId { get; }
        public bool IsValid => GameId != null && PlatformId != null && OwnerId != null;
        public SaveScope(string gameId, string platformId, string ownerId)
        {
            GameId = Required(gameId, nameof(gameId));
            PlatformId = Required(platformId, nameof(platformId));
            OwnerId = Required(ownerId, nameof(ownerId));
        }
        public string StorageId
        {
            get
            {
                if (!IsValid) throw new InvalidOperationException("SaveScope is uninitialized.");
                using var sha = SHA256.Create();
                var canonical = $"{GameId.Length}:{GameId}{PlatformId.Length}:{PlatformId}{OwnerId.Length}:{OwnerId}";
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical))).Replace("-", "").ToLowerInvariant();
            }
        }
        public bool Equals(SaveScope other) => GameId == other.GameId && PlatformId == other.PlatformId && OwnerId == other.OwnerId;
        public override bool Equals(object obj) => obj is SaveScope other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(GameId, PlatformId, OwnerId);
        public static bool operator ==(SaveScope a, SaveScope b) => a.Equals(b);
        public static bool operator !=(SaveScope a, SaveScope b) => !a.Equals(b);
        private static string Required(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 256) throw new ArgumentException("Identity components must contain 1..256 nonblank characters.", name);
            return value;
        }
    }

    public enum PlayerSessionState { Uninitialized, Ready, Transitioning, RecoveryRequired, Stopped }

    public readonly struct PlayerSessionSnapshot
    {
        public SaveScope Scope { get; }
        public long Generation { get; }
        public bool IsAuthenticated { get; }
        public PlayerSessionState State { get; }
        public bool IsReady => State == PlayerSessionState.Ready && Scope.IsValid;
        public PlayerSessionSnapshot(SaveScope scope, long generation, bool authenticated, PlayerSessionState state)
        { Scope = scope; Generation = generation; IsAuthenticated = authenticated; State = state; }
    }

    /// <summary>Read-only game contract. Coordinators own identity changes, not presenters.</summary>
    public interface IPlayerSession
    {
        PlayerSessionSnapshot Current { get; }
        bool IsCurrent(PlayerSessionSnapshot captured);
    }
    /// <summary>Composition/coordinator SPI. Games consume the read-only IPlayerSession contract.</summary>
    public interface IPlayerSessionController : IPlayerSession
    {
        PlayerSessionSnapshot BeginTransition();
        void CompleteTransition(PlayerSessionSnapshot transition, SaveScope target, bool authenticated);
    }

}
