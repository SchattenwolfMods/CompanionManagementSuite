using CompanionSuite.Allowance;
using CompanionSuite.Trips;
using TaleWorlds.SaveSystem;

namespace CompanionSuite.Persistence
{
    /// <summary>
    /// Flat, save-friendly representation of an <see cref="AllowanceAccount"/>. Booleans are stored
    /// as 0/1 ints; field ids 6-10 hold the leader's trip state (slice A3), 11-12 the trip purpose and the recruitment clock (slice M2c), 13 and up are left free.
    /// Version 1 saves have no trip fields: they load as Idle with an unknown last purchase day. Below version 3 field 2
    /// holds a fixed weekly gold amount; from version 3 on it holds the income percentage (see <see cref="AllowanceIncome"/>).
    /// </summary>
    public sealed class AllowanceData
    {
        public const int CurrentVersion = AllowanceIncome.PercentVersion;

        /// <summary>The version that added the trip fields; writing trip data alone must not claim the percentage format.</summary>
        public const int TripFieldsVersion = 2;

        [SaveableField(1)] public int Version;
        /// <summary>Income percentage from version 3 on; a fixed weekly gold amount before (migrated on load).</summary>
        [SaveableField(2)] public int Percent;
        [SaveableField(3)] public int Unlimited;
        [SaveableField(4)] public int Balance;
        [SaveableField(5)] public int ShopsOnOwn;

        // Trip state (slice A3); primitives only. Days are campaign days (CampaignTime.ToDays).
        [SaveableField(6)] public int TripPhase;
        [SaveableField(7)] public int TripCancelReason;
        [SaveableField(8)] public string TripTargetId;
        [SaveableField(9)] public double TripStartedAtDays;

        /// <summary>Campaign day of the last purchase; 0 = unknown (never bought, or a version 1 save).</summary>
        [SaveableField(10)] public double LastPurchaseDay;

        /// <summary>Purpose of the trip in fields 6-9 (a <see cref="TripPurpose"/>); 0 = Shopping, also for saves without this field.</summary>
        [SaveableField(11)] public int TripPurposeId;

        /// <summary>
        /// Clock of the recruitment trip (slice M2c): the campaign day since which the leader's plan has had an open deficit
        /// without a recruit; 0 = not running (no deficit seen yet, or a save without this field).
        /// </summary>
        [SaveableField(12)] public double RecruitClockDay;

        public AllowanceData()
        {
            Version = CurrentVersion;
        }

        public static AllowanceData FromDomain(AllowanceAccount account)
        {
            return new AllowanceData
            {
                Version = CurrentVersion,
                Percent = account.Percent,
                Unlimited = account.Unlimited ? 1 : 0,
                Balance = account.Balance,
                ShopsOnOwn = account.ShopsOnOwn ? 1 : 0,
            };
        }

        /// <summary>Writes the account fields into this entry and leaves the trip fields untouched.</summary>
        public void ApplyDomain(AllowanceAccount account)
        {
            Version = CurrentVersion;
            Percent = account.Percent;
            Unlimited = account.Unlimited ? 1 : 0;
            Balance = account.Balance;
            ShopsOnOwn = account.ShopsOnOwn ? 1 : 0;
        }

        /// <summary>The trip state of this entry; never null, unreadable values fall back to Idle.</summary>
        public TripState ToTripState()
        {
            return TripState.FromFields(TripPhase, TripCancelReason, TripTargetId ?? string.Empty, TripStartedAtDays, TripPurposeId);
        }

        public void SetTripState(TripState state)
        {
            int phase;
            int reason;
            string target;
            double started;
            state.ToFields(out phase, out reason, out target, out started);
            Version = System.Math.Max(Version, TripFieldsVersion);
            TripPhase = phase;
            TripCancelReason = reason;
            TripTargetId = target ?? string.Empty;
            TripStartedAtDays = started;
            TripPurposeId = (int)state.Purpose;
        }

        /// <summary>Sets the recruitment-trip clock (0 stops it); like the other trip fields it never claims the percentage format.</summary>
        public void SetRecruitClockDay(double day)
        {
            Version = System.Math.Max(Version, TripFieldsVersion);
            RecruitClockDay = day;
        }

        /// <summary>Records the day of the leader's last purchase (a version 1 entry becomes version 2 here, never 3).</summary>
        public void SetLastPurchaseDay(double day)
        {
            Version = System.Math.Max(Version, TripFieldsVersion);
            LastPurchaseDay = day;
        }

        /// <summary>
        /// Turns an old fixed gold amount into a percentage of <paramref name="weeklyBasis"/> once (only below version 3,
        /// afterwards version 3). Returns true when it migrated; <paramref name="oldGold"/> is the amount it replaced.
        /// </summary>
        public bool MigrateToPercent(int weeklyBasis, out int oldGold)
        {
            oldGold = Percent;
            return AllowanceIncome.MigrateEntry(ref Version, ref Percent, weeklyBasis);
        }

        public AllowanceAccount ToDomain()
        {
            return new AllowanceAccount(Percent, Unlimited != 0, Balance, ShopsOnOwn != 0);
        }
    }
}
