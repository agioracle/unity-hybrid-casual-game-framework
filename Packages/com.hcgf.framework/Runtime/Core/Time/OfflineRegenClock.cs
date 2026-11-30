using System;
using UnityEngine;

namespace HCGF.Core
{
    /// <summary>
    /// Pure, domain-agnostic offline + online point regeneration calculator (e.g., stamina, lives, free spins, ticket regen).
    /// Handles backward clock drift (NTP adjustment / manual clock rollback) without freezing regeneration.
    /// </summary>
    public static class OfflineRegenClock
    {
        public readonly struct RegenResult
        {
            public readonly long NewAmount;
            public readonly long NewAnchorUtc;
            public readonly int SecondsToNext;
            public readonly bool Changed;

            public RegenResult(long newAmount, long newAnchorUtc, int secondsToNext, bool changed)
            {
                NewAmount = newAmount;
                NewAnchorUtc = newAnchorUtc;
                SecondsToNext = secondsToNext;
                Changed = changed;
            }
        }

        public static RegenResult Evaluate(long currentAmount, long maxAmount, int regenSeconds, long anchorUtc, long nowUtc)
        {
            if (regenSeconds <= 0 || currentAmount >= maxAmount)
            {
                var anchorCleared = anchorUtc != 0;
                return new RegenResult(currentAmount, 0, 0, anchorCleared);
            }

            var changed = false;
            // Guard both uninitialized anchor and backward clock rollback.
            if (anchorUtc <= 0 || nowUtc < anchorUtc)
            {
                anchorUtc = nowUtc;
                changed = true;
            }

            var elapsed = nowUtc - anchorUtc;
            var amount = currentAmount;
            if (elapsed >= regenSeconds)
            {
                var gained = Math.Min(maxAmount - amount, elapsed / regenSeconds);
                if (gained > 0)
                {
                    amount += gained;
                    anchorUtc = amount >= maxAmount ? 0 : anchorUtc + gained * regenSeconds;
                    changed = true;
                }
            }

            var secondsToNext = amount >= maxAmount
                ? 0
                : Mathf.Clamp((int)(regenSeconds - (nowUtc - anchorUtc)), 0, regenSeconds);

            return new RegenResult(amount, anchorUtc, secondsToNext, changed);
        }
    }
}
