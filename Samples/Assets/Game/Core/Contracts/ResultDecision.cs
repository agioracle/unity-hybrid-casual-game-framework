namespace Game.Core
{
    public enum ResultMoment { Victory, Defeat, Continue }
    public enum ResultAction { Skip, Interstitial, RewardEntry, OfferEntry }

    /// <summary>One opportunity, one action. No prices, ads, saves or platform calls.</summary>
    public readonly struct ResultDecision
    {
        public readonly ResultAction Action;
        public readonly string Reason;
        public readonly string PolicyVersion;

        private ResultDecision(ResultAction action, string reason)
        {
            PolicyVersion = "result-v1";
            Action = action;
            Reason = reason;
        }

        public static ResultDecision Skip(string reason) => new ResultDecision(ResultAction.Skip, reason);

        // Each moment has a single candidate. A denial never enters another branch.
        public static ResultDecision Choose(ResultMoment moment, bool tutorial, bool claimed,
            bool noAds, bool enabled, bool eligible)
        {
            if (noAds && moment != ResultMoment.Victory)
                return Skip(moment == ResultMoment.Continue ? "no_ads" : "already_owned");
            if (!enabled) return Skip("disabled");
            if (!eligible) return Skip("ineligible");
            if (claimed) return Skip("already_claimed");
            if (tutorial && moment != ResultMoment.Victory) return Skip("tutorial");
            switch (moment)
            {
                case ResultMoment.Victory: return new ResultDecision(ResultAction.RewardEntry, "bonus");
                case ResultMoment.Defeat: return new ResultDecision(ResultAction.OfferEntry, "remove_ads");
                case ResultMoment.Continue: return new ResultDecision(ResultAction.Interstitial, "continue");
                default: return Skip("unknown_moment");
            }
        }

        public ResultDecision WhenReady(HCGF.Core.CapabilityReadiness readiness) =>
            Action == ResultAction.Skip || readiness.IsReady ? this : Skip(readiness.Reason ?? "not_ready");
    }
}
