using System;

namespace CompanionSuite.Allowance
{
    /// <summary>
    /// Virtual per-leader allowance ledger. No gold moves when it is credited: the balance is only the
    /// amount the leader may spend from the player's purse. Engine-free so it can be unit-tested.
    /// </summary>
    public sealed class AllowanceAccount
    {
        /// <summary>Highest share of the clan's weekly net income one allowance may take, in percent.</summary>
        public const int MaxPercent = 25;

        /// <summary>Share of the clan's weekly net income set aside each payday, 0..<see cref="MaxPercent"/> percent (see <see cref="AllowanceIncome"/>).</summary>
        public int Percent { get; private set; }

        /// <summary>Unlimited leaders spend from the player's purse without a balance.</summary>
        public bool Unlimited { get; private set; }

        public int Balance { get; private set; }

        /// <summary>Whether the leader may shop for gear on their own when entering a town.</summary>
        public bool ShopsOnOwn { get; private set; }

        public AllowanceAccount(int weeklyAmount, bool unlimited, int balance, bool shopsOnOwn)
        {
            Percent = ClampWeekly(weeklyAmount);
            Unlimited = unlimited;
            Balance = Math.Max(0, balance);
            ShopsOnOwn = shopsOnOwn;
        }

        public void SetPercent(int amount)
        {
            Percent = ClampWeekly(amount);
        }

        public void SetUnlimited(bool unlimited)
        {
            Unlimited = unlimited;
        }

        public void SetShopsOnOwn(bool shopsOnOwn)
        {
            ShopsOnOwn = shopsOnOwn;
        }

        /// <summary>
        /// Adds <see cref="Percent"/> of <paramref name="weeklyBasis"/> (the clan's weekly net income; nothing when it is 0 or
        /// less), but never lifts the balance above <paramref name="cap"/> (0 or less = no cap). A balance already above a
        /// lowered cap is left alone. Returns the amount credited.
        /// </summary>
        public int CreditWeekly(int weeklyBasis, int cap)
        {
            int credit = AllowanceIncome.AmountFor(Percent, weeklyBasis);
            if (Unlimited || credit <= 0)
            {
                return 0;
            }

            if (cap > 0)
            {
                credit = Math.Min(credit, Math.Max(0, cap - Balance));
            }

            Balance = (int)Math.Min(int.MaxValue, (long)Balance + credit);
            return credit;
        }

        /// <summary>
        /// Pool credit of a non-leader (T-0707): adds <paramref name="share"/>, but never lifts the balance above
        /// <paramref name="ceiling"/>. A balance already at or above the ceiling gets nothing and loses nothing. Ignores
        /// <see cref="Unlimited"/> and <see cref="Percent"/>. Returns the amount credited.
        /// </summary>
        public int CreditShare(int share, int ceiling)
        {
            long credit = Math.Max(0, Math.Min((long)share, (long)ceiling - Balance));
            if (credit <= 0)
            {
                return 0;
            }

            Balance = (int)Math.Min(int.MaxValue, Balance + credit);
            return (int)credit;
        }

        /// <summary>Budget of a pool-funded (non-leader) hero: the balance bounded by the purse above the reserve; <see cref="Unlimited"/> is ignored.</summary>
        public int PoolBudget(int playerGold, int minimumReserve)
        {
            int spendable = Math.Max(0, Math.Max(0, playerGold) - Math.Max(0, minimumReserve));
            return Math.Min(Balance, spendable);
        }

        /// <summary>Drops a leftover Unlimited flag of a non-leader. Returns true when it was set.</summary>
        public bool ClearUnlimited()
        {
            bool was = Unlimited;
            Unlimited = false;
            return was;
        }

        /// <summary>
        /// What the leader may spend right now: the balance (or unlimited) bounded by the player's gold
        /// above the minimum reserve.
        /// </summary>
        public int AvailableBudget(int playerGold, int minimumReserve)
        {
            int spendable = Math.Max(0, Math.Max(0, playerGold) - Math.Max(0, minimumReserve));
            return Unlimited ? spendable : Math.Min(Balance, spendable);
        }

        /// <summary>Books a purchase; a negative net cost (net sale) increases the balance. Unlimited accounts are unaffected.</summary>
        public void Spend(int netCost)
        {
            if (Unlimited)
            {
                return;
            }

            long next = (long)Balance - netCost;
            Balance = (int)Math.Max(0, Math.Min(int.MaxValue, next));
        }

        /// <summary>
        /// Releases the reservation: zeroes the balance and returns what it was. Gold never left the player's purse (rule
        /// D1), so nothing else moves. A second call returns 0, which is how callers avoid a double release.
        /// </summary>
        public int HandBack()
        {
            int previous = Balance;
            Balance = 0;
            return previous;
        }

        private static int ClampWeekly(int percent)
        {
            return Math.Max(0, Math.Min(MaxPercent, percent));
        }
    }
}
