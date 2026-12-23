using System;
using System.Globalization;
using Game.Core;
using HCGF.Config;

namespace Game.Features.Progression
{
    // This sample accepts one atomic override. Reading amount, expiry and revision from separate
    // keys could mix two publications. The revision identifies the rules, not a save schema.
    public readonly struct ResultAdPolicy
    {
        public readonly int Multiplier;
        public readonly int Revision;
        public readonly string Source;
        public readonly string Fallback;

        internal ResultAdPolicy(int multiplier, int revision, string source, string fallback = null)
        {
            Multiplier = multiplier;
            Revision = revision;
            Source = source;
            Fallback = fallback;
        }

        internal static bool Valid(int value) => value >= 2 && value <= 10;

        // A missing or cleared key uses local rules. Null records a failed provider read.
        public static string ReadOverride(IRemoteConfigService config)
        {
            try
            {
                var raw = config.GetString(GameRemoteKeys.ResultAdMultiplier, null);
                if (raw != null) return raw;
                // Some existing adapters supply a typed value only.
                var value = config.GetInt(GameRemoteKeys.ResultAdMultiplier, int.MinValue);
                return value == int.MinValue ? "" : value.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception) { return null; }
        }

        private static bool WellFormed(string raw) => raw.Length <= 64 && raw.IndexOf('\0') < 0;
        private static bool Integer(string raw, out int value) =>
            int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        public static ResultAdPolicy Resolve(int? project, int? platform, string remote, long nowUtc)
        {
            var local = new ResultAdPolicy(3, 1, "code");
            ResultAdPolicy FallbackToLocal(string reason) =>
                new ResultAdPolicy(local.Multiplier, local.Revision, local.Source, reason);
            if (project.HasValue)
                local = Valid(project.Value) ? new ResultAdPolicy(project.Value, 1, "table")
                    : FallbackToLocal("invalid_default");
            if (platform.HasValue)
                local = Valid(platform.Value) ? new ResultAdPolicy(platform.Value, 1, "platform")
                    : FallbackToLocal("invalid_platform");
            if (remote == null) return FallbackToLocal("unavailable");
            if (remote.Length == 0) return local;
            if (!WellFormed(remote)) return FallbackToLocal("invalid_format");

            // Preserve existing integer overrides. New publications use v1:revision:multiplier:expiresUtc.
            bool Number(string text, out int value) =>
                int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            if (Integer(remote, out var legacy))
                return Valid(legacy) ? new ResultAdPolicy(legacy, 0, "legacy") : FallbackToLocal("invalid_multiplier");

            var fields = remote.Split(':');
            if (fields.Length != 4) return FallbackToLocal("invalid_format");
            if (fields[0] != "v1" || !Number(fields[1], out var revision) || revision <= 0)
                return FallbackToLocal("invalid_version");
            if (!Number(fields[2], out var multiplier) || !Valid(multiplier))
                return FallbackToLocal("invalid_multiplier");
            if (!long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var expiry) ||
                expiry <= 0 || expiry > 253402300799L || nowUtc <= 0)
                return FallbackToLocal("invalid_time");
            return expiry <= nowUtc ? FallbackToLocal("expired") : new ResultAdPolicy(multiplier, revision, "remote");
        }
    }

    // Stored inside the result, and copied into the local dispatch record before leaving the game.
    // JsonUtility supplies zero for missing numbers. Only hasExtra makes zero authoritative.
    [Serializable]
    public struct ResultAdTerms
    {
        public int multiplier, revision;
        public string source, fallback, reason;
        public long extra;
        public bool hasExtra, neverDispatched;

        internal ResultAdPolicy? Policy => ResultAdPolicy.Valid(multiplier)
            ? new ResultAdPolicy(multiplier, revision, source, fallback) : (ResultAdPolicy?)null;

        internal static ResultAdTerms Quote(long coins, ResultAdPolicy policy)
        {
            var terms = new ResultAdTerms { multiplier = policy.Multiplier, revision = policy.Revision,
                source = policy.Source, fallback = policy.Fallback, neverDispatched = true };
            terms.Calculate(coins);
            return terms;
        }

        private void Calculate(long coins)
        {
            if (coins <= 0 || !ResultAdPolicy.Valid(multiplier)) { reason = "invalid_bonus"; return; }
            try
            {
                extra = checked(coins * (multiplier - 1L));
                _ = checked(coins + extra);
                hasExtra = true;
            }
            catch (OverflowException) { extra = 0; reason = "bonus_overflow"; }
        }

        // Only an imported record can supply these fields before v6. Stock v5 has none.
        internal void Migrate(long coins)
        {
            if (hasExtra)
            {
                // Prefer exact historical amounts over stale metadata. Never round to a new price.
                multiplier = coins > 0 && extra > 0 && extra % coins == 0 && extra / coins <= 9
                    ? 1 + (int)(extra / coins) : 0;
                if (extra == 0) reason = "zero_bonus";
                else if (multiplier == 0 || coins > long.MaxValue - extra) reason = "invalid_bonus";
                return;
            }
            // No immutable archive exists for tables, platform rows or remote revisions.
            if (multiplier == 0 && source == "code" && revision == 1) multiplier = 3;
            if (multiplier != 0) Calculate(coins);
            else if (neverDispatched) reason = "confirmation_required";
        }

        internal bool Payable(long coins, long balance) =>
            hasExtra && string.IsNullOrEmpty(reason) && ResultAdPolicy.Valid(multiplier) &&
            coins > 0 && coins <= long.MaxValue / multiplier && extra == coins * (multiplier - 1L) &&
            balance <= long.MaxValue - extra;
    }
}
