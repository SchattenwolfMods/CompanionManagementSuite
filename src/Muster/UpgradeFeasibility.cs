using System;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// Engine-free mirror of the three filters vanilla's AI troop upgrade (<c>PartyUpgraderCampaignBehavior</c>)
    /// applies to an upgrade candidate before it enters the weighted draw: experience, wage limit and trade gold.
    /// A result of 0 means vanilla would drop the candidate, so an unplanned sibling could win by default.
    /// All arithmetic is 64-bit; vanilla's integer divisions are kept (truncation toward zero).
    /// </summary>
    public static class UpgradeFeasibility
    {
        /// <summary>
        /// How many units of a troop vanilla would upgrade to one target.
        /// </summary>
        /// <param name="number">Roster element number (wounded included).</param>
        /// <param name="wounded">Wounded number of the element.</param>
        /// <param name="xp">Accumulated experience of the element.</param>
        /// <param name="xpCost">Experience per unit; 0 or less means no experience filter.</param>
        /// <param name="targetHigherTier">Target tier is above the source tier (wage filter applies only then).</param>
        /// <param name="hasLimitedWage">The party has a payment limit.</param>
        /// <param name="totalWage">Current total wage of the party.</param>
        /// <param name="paymentLimit">Payment limit of the party (ignored unless <paramref name="hasLimitedWage"/>).</param>
        /// <param name="sourceWage">Wage of the source troop.</param>
        /// <param name="targetWage">Wage of the target troop.</param>
        /// <param name="hasLeader">The party has a leader hero (the gold filter applies only then).</param>
        /// <param name="goldCost">Gold per unit; 0 means no gold filter.</param>
        /// <param name="tradeGold">Gold the party can spend.</param>
        /// <param name="candidateAllowed">
        /// Vanilla's fourth filter, decided by the caller: false when a bandit party would upgrade into a non-bandit
        /// troop, or a bandit troop is not allowed to upgrade to the target. Such a candidate is always dropped.
        /// </param>
        public static int MaxUpgradable(
            int number,
            int wounded,
            int xp,
            int xpCost,
            bool targetHigherTier,
            bool hasLimitedWage,
            long totalWage,
            long paymentLimit,
            long sourceWage,
            long targetWage,
            bool hasLeader,
            long goldCost,
            long tradeGold,
            bool candidateAllowed = true)
        {
            if (!candidateAllowed)
            {
                return 0;
            }

            long num = (long)number - wounded;
            if (num <= 0)
            {
                return 0;
            }

            if (xpCost > 0)
            {
                num = Math.Min(num, xp / (long)xpCost);
                if (num <= 0)
                {
                    return 0;
                }
            }

            long wageDelta = targetWage - sourceWage;
            if (targetHigherTier && hasLimitedWage && totalWage + num * wageDelta > paymentLimit)
            {
                if (wageDelta == 0)
                {
                    // Vanilla would divide by zero here; nothing can be afforded either way.
                    return 0;
                }

                num = Math.Max(0, Math.Min(num, (paymentLimit - totalWage) / wageDelta));
                if (num <= 0)
                {
                    return 0;
                }
            }

            if (hasLeader && goldCost != 0 && num * goldCost > tradeGold)
            {
                num = tradeGold / goldCost;
                if (num <= 0)
                {
                    return 0;
                }
            }

            return (int)Math.Min(num, int.MaxValue);
        }
    }
}
