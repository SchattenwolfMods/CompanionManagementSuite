using System.Collections.Generic;
using System.Linq;

namespace CompanionSuite.Equip
{
    /// <summary>One healthy hero of a party, as far as vanilla's captain ranking cares.</summary>
    public sealed class CaptainCandidate
    {
        public CaptainCandidate(double power, bool mounted, bool isLeader)
        {
            Power = power;
            Mounted = mounted;
            IsLeader = isLeader;
        }

        /// <summary>Vanilla Character.GetPower().</summary>
        public double Power { get; }

        public bool Mounted { get; }

        /// <summary>The party leader stands for vanilla's team general, who picks first.</summary>
        public bool IsLeader { get; }
    }

    /// <summary>
    /// T-0706: will a hero captain the formation his banner is meant for? An estimate after vanilla's
    /// GeneralsAndCaptainsAssignmentLogic: the general first, then by power, each takes the largest still free
    /// formation whose mount state matches his horse. Not modelled: the bodyguard and allied heroes.
    /// </summary>
    public static class CaptainEstimate
    {
        public const string LikelyYes = "likely yes";
        public const string LikelyNo = "likely no";
        public const string UnknownOrderOfBattle = "unknown (order of battle)";

        /// <summary>From this many healthy troops on, a player-led battle uses the Order of Battle instead of the ranking.</summary>
        public const int OrderOfBattleTroops = 20;

        public static bool UsesOrderOfBattle(bool playerLeads, int healthyTroops)
        {
            return playerLeads && healthyTroops >= OrderOfBattleTroops;
        }

        /// <summary>
        /// <paramref name="troops"/> holds the healthy non-hero troops per formation class; a class without troops has no
        /// formation. <paramref name="target"/> outside the list (wounded, not in the party) captains nothing.
        /// </summary>
        public static string Estimate(
            IReadOnlyList<CaptainCandidate> heroes,
            int target,
            IReadOnlyDictionary<BannerBucket, int> troops,
            BannerBucket wanted,
            bool orderOfBattle)
        {
            if (orderOfBattle)
            {
                return UnknownOrderOfBattle;
            }

            List<BannerBucket> open = troops.Where(t => t.Key != BannerBucket.None && t.Value > 0)
                .Select(t => t.Key).OrderBy(b => (int)b).ToList();

            // OrderBy is stable, so equal heroes keep the roster order.
            foreach (int index in Enumerable.Range(0, heroes.Count)
                .OrderByDescending(i => heroes[i].IsLeader)
                .ThenByDescending(i => heroes[i].Power))
            {
                BannerBucket taken = BannerBucket.None;
                int most = 0;
                foreach (BannerBucket bucket in open)
                {
                    bool mountedFormation = bucket == BannerBucket.Cavalry || bucket == BannerBucket.HorseArcher;
                    if (mountedFormation == heroes[index].Mounted && troops[bucket] > most)
                    {
                        taken = bucket;
                        most = troops[bucket];
                    }
                }

                if (index == target)
                {
                    return taken != BannerBucket.None && taken == wanted ? LikelyYes : LikelyNo;
                }

                open.Remove(taken);
            }

            return LikelyNo;
        }
    }
}
