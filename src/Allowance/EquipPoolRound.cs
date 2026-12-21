using System.Collections.Generic;
using System.Globalization;

namespace CompanionSuite.Allowance
{
    /// <summary>One hero of the weekly pool round: his facts, his stored account (null = none) and what the round did to it.</summary>
    public sealed class PoolEntry
    {
        public PoolHeroFacts Facts;

        /// <summary>The stored account; the round creates it (<see cref="EquipPoolRound.CreateForPool"/>) when a recipient has none and gets a share.</summary>
        public AllowanceAccount Account;

        public int Credited;
        public bool Created;
        public bool UnlimitedCleared;

        /// <summary>The account must be written back.</summary>
        public bool NeedsSave
        {
            get { return Created || UnlimitedCleared || Credited > 0; }
        }
    }

    /// <summary>Totals of one pool round, for the weekly summary line.</summary>
    public sealed class PoolRoundResult
    {
        public int Percent;
        public int Basis;
        public int Pool;
        public int Recipients;
        public int Share;
        public int Ceiling;
        public int Credited;

        /// <summary>Why nothing was credited, or null.</summary>
        public string Variant
        {
            get
            {
                if (Percent <= 0)
                {
                    return "P = 0 (off)";
                }

                if (Basis <= 0)
                {
                    return "income <= 0";
                }

                return Recipients == 0 ? "N = 0" : null;
            }
        }

        /// <summary><c>pool P p% | basis b | pool x | heroes N | share s | ceiling c | credited sum[ | variant]</c></summary>
        public string Summary()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            string line = "pool P " + Percent.ToString(c) + "% | basis " + Basis.ToString(c) + " | pool " + Pool.ToString(c)
                + " | heroes " + Recipients.ToString(c) + " | share " + Share.ToString(c) + " | ceiling " + Ceiling.ToString(c)
                + " | credited " + Credited.ToString(c);
            return Variant == null ? line : line + " | " + Variant;
        }
    }

    /// <summary>The weekly credit of the equipment pool (T-0707 S2), engine-free: the engine layer only collects the entries and writes them back.</summary>
    public static class EquipPoolRound
    {
        /// <summary>The account of a recipient without one: percent 0 (never the MCM default of a leader), not unlimited, balance 0, shops on its own.</summary>
        public static AllowanceAccount CreateForPool()
        {
            return new AllowanceAccount(0, false, 0, true);
        }

        /// <summary>
        /// Credits every recipient one share, up to the ceiling. Heroes that are no recipient (leaders, castle governors,
        /// other-party members, prisoners...) are not touched. Nothing is stored for a recipient while the share is 0.
        /// </summary>
        public static PoolRoundResult Run(int percent, int weeklyBasis, int allowanceCap, IList<PoolEntry> entries)
        {
            var result = new PoolRoundResult { Percent = percent, Basis = weeklyBasis };
            result.Pool = EquipPool.Pool(percent, weeklyBasis);
            var recipients = new List<PoolEntry>();
            if (entries != null)
            {
                foreach (PoolEntry entry in entries)
                {
                    if (entry != null && EquipPool.IsRecipient(entry.Facts))
                    {
                        recipients.Add(entry);
                    }
                }
            }

            result.Recipients = recipients.Count;
            result.Share = EquipPool.Share(result.Pool, recipients.Count);
            result.Ceiling = EquipPool.Ceiling(result.Share, allowanceCap);
            foreach (PoolEntry entry in recipients)
            {
                if (entry.Account == null)
                {
                    if (result.Share <= 0)
                    {
                        continue;
                    }

                    entry.Account = CreateForPool();
                    entry.Created = true;
                }

                entry.UnlimitedCleared = EquipPool.ClearsUnlimited(entry.Facts) && entry.Account.ClearUnlimited();
                entry.Credited = entry.Account.CreditShare(result.Share, result.Ceiling);
                result.Credited += entry.Credited;
            }

            return result;
        }

        /// <summary>Percent of a freshly opened default account: the MCM autonomous default for a party leader, 0 for everybody else (the pool pays them).</summary>
        public static int DefaultPercentFor(bool isOwnPartyLeader, int autonomousDefaultPercent)
        {
            return isOwnPartyLeader ? autonomousDefaultPercent : 0;
        }

        /// <summary>
        /// Percent of an existing account when its hero becomes a party leader (T-0707 W3): an account opened for the pool
        /// (percent 0, not unlimited) gets the leader default instead of silently paying 0 %; any other account keeps its
        /// percent. The balance is never touched (OPEN-1).
        /// </summary>
        public static int PercentOnBecomingLeader(int percent, bool unlimited, int autonomousDefaultPercent)
        {
            return percent == 0 && !unlimited ? autonomousDefaultPercent : percent;
        }
    }
}
