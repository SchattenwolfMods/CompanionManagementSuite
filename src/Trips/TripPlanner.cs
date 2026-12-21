using System;
using System.Collections.Generic;
using System.Linq;

namespace CompanionSuite.Trips
{
    /// <summary>Engine-free decisions about where and when a party goes on a trip.</summary>
    public static class TripPlanner
    {
        /// <summary>
        /// Nearest eligible town. Never hostile, besieged or unreachable. Shopping needs a market;
        /// Recruitment needs <paramref name="cultureId"/> to match (null/empty = any culture).
        /// Ties on travel time are broken by ordinal settlement id. Returns null when nothing is
        /// eligible, the candidates are null/empty, or the party may not travel (army, battle, siege).
        /// </summary>
        public static TownCandidate ChooseTown(PartySituation situation, IEnumerable<TownCandidate> candidates,
            TripPurpose purpose, string cultureId)
        {
            if (situation == null || candidates == null || !situation.MayTravel)
            {
                return null;
            }

            return candidates
                .Where(c => c != null && IsEligible(c, purpose, cultureId))
                .OrderBy(c => c.TravelDays)
                .ThenBy(c => c.SettlementId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private static bool IsEligible(TownCandidate c, TripPurpose purpose, string cultureId)
        {
            if (c.IsHostile || c.IsBesieged || !c.IsReachable)
            {
                return false;
            }

            if (purpose == TripPurpose.Shopping)
            {
                return c.HasMarket;
            }

            return string.IsNullOrEmpty(cultureId)
                || string.Equals(c.CultureId, cultureId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether an automatic shopping trip should start now: the switch is on, no trip is active,
        /// the party may travel and is not inside a town, days since the last purchase reach the threshold (>=) and the
        /// budget reaches the minimum (>=).
        /// </summary>
        public static bool ShouldStartAutomaticTrip(TripSettings settings, int daysSinceLastPurchase,
            int availableBudget, PartySituation situation, bool hasActiveTrip)
        {
            return settings != null
                && settings.AutomaticShoppingTrips
                && !hasActiveTrip
                && situation != null
                && situation.MayTravel
                && !situation.InTown
                && daysSinceLastPurchase >= settings.DaysWithoutPurchaseBeforeTrip
                && availableBudget >= settings.MinimumTripBudget;
        }

        /// <summary>
        /// Whether a recruitment trip should start now: the switch is on, the plan has an open deficit, no trip is active, the
        /// party may travel and is not inside a settlement (there the recruiter already works every day), and the days since the clock
        /// started (see <see cref="AdvanceRecruitClock"/>) reach the threshold (&gt;=).
        /// </summary>
        public static bool ShouldStartRecruitmentTrip(TripSettings settings, bool hasDeficit, int daysWithoutRecruit,
            PartySituation situation, bool hasActiveTrip)
        {
            return settings != null
                && settings.AutomaticRecruitmentTrips
                && hasDeficit
                && !hasActiveTrip
                && situation != null
                && situation.MayTravel
                && !situation.InTown
                && daysWithoutRecruit >= settings.DaysWithoutRecruitBeforeTrip;
        }

        /// <summary>
        /// The recruitment clock after today's pass: stopped (0) while the plan has no deficit, started (today) at the first pass
        /// that sees one, otherwise unchanged. A recruit or a started trip sets it to today elsewhere.
        /// </summary>
        public static double AdvanceRecruitClock(double clockDay, bool hasDeficit, double nowDays)
        {
            if (!hasDeficit)
            {
                return 0;
            }

            return clockDay <= 0 ? nowDays : clockDay;
        }

        /// <summary>
        /// Whether a plan deficit is something a recruitment trip could act on: there is a deficit, the party has room, its leader
        /// has gold and the party is not starving (vanilla recruits nothing for a starving party). When false the recruit clock
        /// stays stopped, so it only starts at the first pass where a trip would be possible.
        /// </summary>
        public static bool RecruitTripWanted(bool hasDeficit, int partySize, int partySizeLimit, int leaderGold, bool starving)
        {
            return hasDeficit && partySize < partySizeLimit && leaderGold > 0 && !starving;
        }

        /// <summary>
        /// The day the shopping trigger counts from: the last purchase, or the start of the last trip when that was a shopping
        /// trip (a started shopping trip counts as a purchase day). A recruitment trip's start does not count, otherwise the
        /// automatic shopping trip never fires while recruitment trips run every few days.
        /// </summary>
        public static double ShoppingReferenceDay(double lastPurchaseDay, double tripStartedAtDays, TripPurpose lastTripPurpose)
        {
            return lastTripPurpose == TripPurpose.Shopping ? Math.Max(lastPurchaseDay, tripStartedAtDays) : lastPurchaseDay;
        }

        /// <summary>Most days an automatic trip clock is staggered per hero.</summary>
        public const int MaxJitterDays = 3;

        /// <summary>
        /// Stable stagger of 0..<see cref="MaxJitterDays"/> days per hero (FNV-1a over the id, not
        /// <c>string.GetHashCode</c>, which differs between runs), so the leaders of a clan do not all set off on the same day.
        /// </summary>
        public static int JitterDays(string heroId)
        {
            uint hash = 2166136261;
            foreach (char c in heroId ?? string.Empty)
            {
                hash = (hash ^ c) * 16777619;
            }

            return (int)(hash % (MaxJitterDays + 1));
        }

        /// <summary>The day recorded as "last purchase" when a hero's automatic-trip clock starts: today plus the hero's stagger.</summary>
        public static double ClockStartDay(string heroId, double nowDays)
        {
            return nowDays + JitterDays(heroId);
        }
    }
}
