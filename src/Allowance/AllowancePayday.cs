using System;
using System.Collections.Generic;

namespace CompanionSuite.Allowance
{
    /// <summary>Outcome of one payday across all accounts.</summary>
    public struct PaydayResult
    {
        public int TotalCredited;
        public int Recipients;

        public PaydayResult(int totalCredited, int recipients)
        {
            TotalCredited = totalCredited;
            Recipients = recipients;
        }
    }

    public static class AllowancePayday
    {
        /// <summary>Credits every account once with its percentage of <paramref name="weeklyBasis"/>; null entries are skipped. Only accounts that actually received something count as recipients.</summary>
        public static PaydayResult CreditAll(IEnumerable<AllowanceAccount> accounts, int weeklyBasis, int cap)
        {
            if (accounts == null)
            {
                throw new ArgumentNullException(nameof(accounts));
            }

            int total = 0;
            int recipients = 0;
            foreach (AllowanceAccount account in accounts)
            {
                if (account == null)
                {
                    continue;
                }

                int credited = account.CreditWeekly(weeklyBasis, cap);
                if (credited > 0)
                {
                    total += credited;
                    recipients++;
                }
            }

            return new PaydayResult(total, recipients);
        }
    }
}
