using System;

namespace CompanionSuite.Allowance
{
    /// <summary>
    /// The allowance is a share of the clan's weekly net income (design A of T-0682). This turns a percentage into gold
    /// and migrates the fixed gold amounts of older saves into a percentage. Engine-free.
    /// </summary>
    public static class AllowanceIncome
    {
        /// <summary>
        /// Save entries below this version hold a fixed weekly gold amount in the amount field; from this version on the
        /// same field holds the percentage. (Version 2 already exists: it marked the trip fields, so the percentage needs 3.)
        /// </summary>
        public const int PercentVersion = 3;

        /// <summary>The percentage an old allowance gets when the clan has no surplus to convert against.</summary>
        public const int FallbackPercent = 5;

        /// <summary>Gold for one payday: <paramref name="percent"/> of <paramref name="weeklyBasis"/>, rounded; 0 when either is 0 or less.</summary>
        public static int AmountFor(int percent, int weeklyBasis)
        {
            if (percent <= 0 || weeklyBasis <= 0)
            {
                return 0;
            }

            double amount = (double)percent * weeklyBasis / 100.0;
            return (int)Math.Min(int.MaxValue, Math.Round(amount, MidpointRounding.AwayFromZero));
        }

        /// <summary>True when a stored entry of this version still holds gold instead of a percentage.</summary>
        public static bool NeedsMigration(int version)
        {
            return version < PercentVersion;
        }

        /// <summary>
        /// Converts an old fixed weekly gold amount into the nearest percentage of <paramref name="weeklyBasis"/>, clamped to
        /// 1..<see cref="AllowanceAccount.MaxPercent"/>. 0 gold stays 0 %; with a basis of 0 or less any positive amount
        /// becomes <see cref="FallbackPercent"/>. A positive amount never rounds down to 0 %, so an allowance the player had
        /// switched on stays on.
        /// </summary>
        public static int GoldToPercent(int weeklyGold, int weeklyBasis)
        {
            if (weeklyGold <= 0)
            {
                return 0;
            }

            if (weeklyBasis <= 0)
            {
                return FallbackPercent;
            }

            double percent = Math.Round((double)weeklyGold * 100.0 / weeklyBasis, MidpointRounding.AwayFromZero);
            return (int)Math.Max(1, Math.Min(AllowanceAccount.MaxPercent, percent));
        }

        /// <summary>
        /// Migrates one stored entry in place: only when <paramref name="version"/> is below <see cref="PercentVersion"/>,
        /// then the version becomes <see cref="PercentVersion"/>. Returns true when it migrated; a second call is a no-op.
        /// </summary>
        public static bool MigrateEntry(ref int version, ref int amountField, int weeklyBasis)
        {
            if (!NeedsMigration(version))
            {
                return false;
            }

            amountField = GoldToPercent(amountField, weeklyBasis);
            version = PercentVersion;
            return true;
        }
    }
}
