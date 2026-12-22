using System;
using System.Collections.Generic;

namespace CompanionSuite.Allowance
{
    /// <summary>
    /// The facts one hero contributes to the equipment pool (T-0707). The engine layer collects them once per payday
    /// (and for the live line); <see cref="EquipPool.IsRecipient"/> decides on them. Only stable facts: battle, siege and
    /// a low purse are deliberately absent, so they never drop a hero from the head count.
    /// </summary>
    public sealed class PoolHeroFacts
    {
        public bool Alive;
        public bool Active;
        public bool Adult;
        public bool Prisoner;

        /// <summary>Hero.Clan is the player clan. A dismissed companion has no clan (null) and is false here.</summary>
        public bool InPlayerClan;

        public bool IsPlayerHero;
        public bool IsOwnPartyLeader;

        /// <summary>Equip automation level is Auto.</summary>
        public bool EquipAuto;

        /// <summary>The hero has an allowance entry.</summary>
        public bool HasEntry;

        /// <summary>Only meaningful with <see cref="HasEntry"/>.</summary>
        public bool EntryShopsOnOwn;

        /// <summary>Companion of the main party.</summary>
        public bool InMainParty;

        /// <summary>Hero belongs to any party (another clan party, a garrison party): such a hero is never idle.</summary>
        public bool HasOtherParty;

        public bool GovernorOfTown;

        /// <summary>The governor is governing a castle (no market).</summary>
        public bool GovernorOfCastle;

        /// <summary>The governor stands in the settlement he governs.</summary>
        public bool GovernorInPlace;

        /// <summary>Hero's current settlement is a town of the player clan (castles do not count).</summary>
        public bool InPlayerTown;
    }

    /// <summary>What the payday sweep does with one existing entry.</summary>
    public enum PoolSweepAction
    {
        /// <summary>Leave entry and balance alone (absence is never a reason to lose a balance).</summary>
        Keep = 0,

        /// <summary>Zero the balance and keep the entry.</summary>
        Clear,

        /// <summary>Zero the balance and drop the entry (ex-clan, default shape).</summary>
        Remove,
    }

    /// <summary>
    /// The global weekly equipment pool for non-leader heroes: pool = P percent of the weekly net income basis, equal share
    /// per recipient, balance ceiling of four shares. Engine-free (T-0707 S1).
    /// </summary>
    public static class EquipPool
    {
        /// <summary>Highest pool setting, in percent.</summary>
        public const int MaxPercent = 50;

        /// <summary>A balance may grow to this many weekly shares.</summary>
        public const int CeilingWeeks = 4;

        /// <summary>Per-item share of the budget for pool-funded shopping (leaders keep the configured 0.40).</summary>
        public const double PerItemShare = 1.0;

        public static int ClampPercent(int percent)
        {
            return Math.Max(0, Math.Min(MaxPercent, percent));
        }

        /// <summary>
        /// floor(percent / 100 x basis) in long arithmetic; 0 when the percent or the basis is 0 or less (income &lt;= 0
        /// means no pool).
        /// </summary>
        public static int Pool(int percent, int weeklyBasis)
        {
            if (percent <= 0 || weeklyBasis <= 0)
            {
                return 0;
            }

            long pool = (long)ClampPercent(percent) * weeklyBasis / 100;
            return (int)Math.Min(int.MaxValue, pool);
        }

        /// <summary>floor(pool / recipients); 0 without recipients (the pool is a rate, it is not carried forward).</summary>
        public static int Share(int pool, int recipients)
        {
            if (pool <= 0 || recipients <= 0)
            {
                return 0;
            }

            return pool / recipients;
        }

        /// <summary><see cref="CeilingWeeks"/> x share, further limited by <paramref name="allowanceCap"/> when that is above 0.</summary>
        public static int Ceiling(int share, int allowanceCap)
        {
            long ceiling = (long)CeilingWeeks * Math.Max(0, share);
            if (allowanceCap > 0)
            {
                ceiling = Math.Min(ceiling, allowanceCap);
            }

            return (int)Math.Min(int.MaxValue, ceiling);
        }

        /// <summary>What the next payday really adds to a balance: the share, cut off at <see cref="Ceiling"/>; 0 when the balance is full.</summary>
        public static int NextCredit(int share, int allowanceCap, int balance)
        {
            return (int)Math.Max(0, Math.Min((long)share, (long)Ceiling(share, allowanceCap) - balance));
        }

        /// <summary>Non-leader balances may only be spent while the pool is on (P above 0).</summary>
        public static bool MaySpend(int percent)
        {
            return percent > 0;
        }

        /// <summary>
        /// Recipient of this week's share: alive, active, adult, free, in the player clan, not the player and not an own-party
        /// leader, Equip level Auto, no entry or an entry that shops on its own, and one of three kinds: main-party companion,
        /// governor in place in a town (castle governors never reach a market), or idle in a town of the player clan (no
        /// party at all, not a governor).
        /// </summary>
        public static bool IsRecipient(PoolHeroFacts f)
        {
            if (f == null || !f.Alive || !f.Active || !f.Adult || f.Prisoner || !f.InPlayerClan || f.IsPlayerHero
                || f.IsOwnPartyLeader || !f.EquipAuto)
            {
                return false;
            }

            if (f.HasEntry && !f.EntryShopsOnOwn)
            {
                return false;
            }

            if (f.InMainParty)
            {
                return true;
            }

            if (f.GovernorOfTown || f.GovernorOfCastle)
            {
                return f.GovernorOfTown && !f.GovernorOfCastle && f.GovernorInPlace && !f.HasOtherParty;
            }

            return f.InPlayerTown && !f.HasOtherParty;
        }

        /// <summary>
        /// Unlimited is ignored and cleared on main-party companions and governors only. An idle hero (no party, no governor
        /// post) keeps it: it can be a leader without a party who gets a party again (T-0707 section 2.5, W4).
        /// </summary>
        public static bool ClearsUnlimited(PoolHeroFacts f)
        {
            return f != null && (f.InMainParty || f.GovernorOfTown || f.GovernorOfCastle);
        }

        /// <summary>Head count N of the recipients.</summary>
        public static int CountRecipients(IEnumerable<PoolHeroFacts> heroes)
        {
            int n = 0;
            if (heroes != null)
            {
                foreach (PoolHeroFacts h in heroes)
                {
                    if (IsRecipient(h))
                    {
                        n++;
                    }
                }
            }

            return n;
        }

        /// <summary>
        /// Sweep rule of one entry: a balance is lost only for a dead hero (cleared) or one who left the clan (removed when
        /// the entry is default-shaped, otherwise cleared). Everything else keeps it: prisoner, traveller, other-party member,
        /// castle-bound, wounded, a hero who became a leader, and an entry with ShopsOnOwn off.
        /// </summary>
        public static PoolSweepAction Sweep(bool alive, bool inPlayerClan, bool defaultShaped)
        {
            if (!alive)
            {
                return PoolSweepAction.Clear;
            }

            if (!inPlayerClan)
            {
                return defaultShaped ? PoolSweepAction.Remove : PoolSweepAction.Clear;
            }

            return PoolSweepAction.Keep;
        }

        /// <summary>Default shape of an entry (no percent, not unlimited, no trip state): nothing but a balance to lose.</summary>
        public static bool IsDefaultShaped(AllowanceAccount account, bool hasTripState)
        {
            return account != null && account.Percent == 0 && !account.Unlimited && !hasTripState;
        }
    }
}
