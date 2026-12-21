using System;
using System.Collections.Generic;

namespace CompanionSuite.Muster
{
    /// <summary>One volunteer a notable offers (a non-null <c>VolunteerTypes</c> slot), with the numbers vanilla's recruit pre-checks use.</summary>
    public sealed class VolunteerOffer
    {
        public VolunteerOffer(string notableId, bool notableAlive, int index, int maxIndex, string troopId, int cost, int wage)
        {
            NotableId = notableId;
            NotableAlive = notableAlive;
            Index = index;
            MaxIndex = maxIndex;
            TroopId = troopId;
            Cost = cost;
            Wage = wage;
        }

        public string NotableId { get; }

        public bool NotableAlive { get; }

        /// <summary>Slot in the notable's volunteer array.</summary>
        public int Index { get; }

        /// <summary>The base volunteer model's limit: only slots below it may be recruited by this buyer.</summary>
        public int MaxIndex { get; }

        public string TroopId { get; }

        /// <summary>Recruitment cost (vanilla <c>GetTroopRecruitmentCost</c>, rounded).</summary>
        public int Cost { get; }

        /// <summary>Daily wage of the troop (vanilla <c>GetCharacterWage</c>).</summary>
        public int Wage { get; }
    }

    /// <summary>The recruiting party's state before the first buy.</summary>
    public sealed class RecruitPartyState
    {
        public RecruitPartyState(long tradeGold, long wageBudget, int members, int sizeLimit, bool wageLimitExceeded)
        {
            TradeGold = tradeGold;
            WageBudget = wageBudget;
            Members = members;
            SizeLimit = sizeLimit;
            WageLimitExceeded = wageLimitExceeded;
        }

        /// <summary>Gold the party can spend (<c>PartyTradeGold</c>).</summary>
        public long TradeGold { get; }

        /// <summary>Wage room (<c>GetAvailableWageBudget</c>).</summary>
        public long WageBudget { get; }

        /// <summary>All members incl. heroes and wounded (<c>NumberOfAllMembers</c>).</summary>
        public int Members { get; }

        public int SizeLimit { get; }

        public bool WageLimitExceeded { get; }
    }

    /// <summary>A planned volunteer that was not bought, with the first pre-check it failed.</summary>
    public sealed class RecruitSkip
    {
        public RecruitSkip(VolunteerOffer offer, string reason)
        {
            Offer = offer;
            Reason = reason;
        }

        public VolunteerOffer Offer { get; }

        /// <summary>One of <see cref="RecruitBuyList"/>'s reason constants.</summary>
        public string Reason { get; }
    }

    public sealed class RecruitBuyResult
    {
        public RecruitBuyResult(IReadOnlyList<VolunteerOffer> buy, IReadOnlyList<RecruitSkip> skipped, int eligibleOffers, int picks)
        {
            Buy = buy;
            Skipped = skipped;
            EligibleOffers = eligibleOffers;
            Picks = picks;
        }

        /// <summary>Volunteers to buy, in the order to execute them.</summary>
        public IReadOnlyList<VolunteerOffer> Buy { get; }

        /// <summary>Planned volunteers that failed a pre-check.</summary>
        public IReadOnlyList<RecruitSkip> Skipped { get; }

        /// <summary>Offers that passed the notable and index checks (the list handed to the planner).</summary>
        public int EligibleOffers { get; }

        /// <summary>How many of them the plan picked.</summary>
        public int Picks { get; }
    }

    /// <summary>
    /// Engine-free decision of the muster recruiter (D8): which of the volunteers on offer a plan-managed party buys.
    /// The plan picks (<see cref="MusterPlanner.RecruitList"/>); each pick must then pass vanilla's AI recruit pre-checks
    /// (notable alive, slot below the base model's index limit, party size, wage limit, trade gold, wage budget) against
    /// the running state, which is updated after every buy.
    /// </summary>
    public static class RecruitBuyList
    {
        public const string ReasonSize = "party size limit reached";
        public const string ReasonWageLimit = "wage limit exceeded";
        public const string ReasonGold = "not enough gold";
        public const string ReasonWageBudget = "wage budget too small";

        /// <param name="offers">All volunteers on offer, in visit order (notables in order, slots in order).</param>
        /// <param name="current">Current non-hero troop counts of the party by troop id.</param>
        public static RecruitBuyResult Decide(
            MusterPlanner planner,
            MusterPlan plan,
            IReadOnlyDictionary<string, int> current,
            IReadOnlyList<VolunteerOffer> offers,
            RecruitPartyState state)
        {
            var buy = new List<VolunteerOffer>();
            var skipped = new List<RecruitSkip>();
            if (planner == null || plan == null || plan.IsEmpty || offers == null || state == null)
            {
                return new RecruitBuyResult(buy, skipped, 0, 0);
            }

            // Only volunteers vanilla's AI would be allowed to take are offered to the plan.
            var eligible = new List<VolunteerOffer>();
            foreach (VolunteerOffer offer in offers)
            {
                if (offer != null && offer.NotableAlive && !string.IsNullOrEmpty(offer.TroopId)
                    && offer.Index >= 0 && offer.Index < offer.MaxIndex)
                {
                    eligible.Add(offer);
                }
            }

            int eligibleCount = eligible.Count;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            if (current != null)
            {
                foreach (KeyValuePair<string, int> kv in current)
                {
                    counts[kv.Key] = kv.Value;
                }
            }

            long gold = state.TradeGold;
            long wageBudget = state.WageBudget;
            int members = state.Members;
            int picked = 0;

            // One pick at a time: the plan names the next volunteer it wants given what is already bought; a volunteer
            // the party cannot pay is dropped and the plan is asked again, so a cheaper volunteer of the same need can still be bought.
            while (eligible.Count > 0)
            {
                var ids = new List<string>(eligible.Count);
                foreach (VolunteerOffer offer in eligible)
                {
                    ids.Add(offer.TroopId);
                }

                IReadOnlyList<string> picks = planner.RecruitList(plan, counts, ids);
                if (picks.Count == 0)
                {
                    break;
                }

                // RecruitList takes the first offered occurrence of an id it wants.
                int at = ids.IndexOf(picks[0]);
                VolunteerOffer chosen = eligible[at];
                eligible.RemoveAt(at);
                picked++;

                string reason = null;
                if (members >= state.SizeLimit)
                {
                    reason = ReasonSize;
                }
                else if (state.WageLimitExceeded)
                {
                    reason = ReasonWageLimit;
                }
                else if (gold <= chosen.Cost)
                {
                    reason = ReasonGold;
                }
                else if (wageBudget < chosen.Wage)
                {
                    reason = ReasonWageBudget;
                }

                if (reason != null)
                {
                    skipped.Add(new RecruitSkip(chosen, reason));
                    if (reason == ReasonSize || reason == ReasonWageLimit)
                    {
                        break; // no volunteer can pass these
                    }

                    continue;
                }

                buy.Add(chosen);
                gold -= chosen.Cost;
                wageBudget -= chosen.Wage;
                members++;
                int old;
                counts.TryGetValue(chosen.TroopId, out old);
                counts[chosen.TroopId] = old + 1;
            }

            return new RecruitBuyResult(buy, skipped, eligibleCount, picked);
        }
    }
}
