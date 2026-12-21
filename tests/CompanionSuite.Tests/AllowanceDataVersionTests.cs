using CompanionSuite.Persistence;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// Trip-field setters must never lift an entry to the percentage format: a version 2 entry still holds a fixed
    /// gold amount in field 2 and has to be migrated on load.
    /// </summary>
    public class AllowanceDataVersionTests
    {
        private const int OldGoldAmount = 500;

        private static AllowanceData VersionTwoEntry()
        {
            return new AllowanceData { Version = AllowanceData.TripFieldsVersion, Percent = OldGoldAmount };
        }

        [Fact]
        public void SetRecruitClockDay_KeepsAnOldEntryMigratable()
        {
            AllowanceData data = VersionTwoEntry();

            data.SetRecruitClockDay(12.0);

            Assert.Equal(AllowanceData.TripFieldsVersion, data.Version);
            int oldGold;
            Assert.True(data.MigrateToPercent(10000, out oldGold));
            Assert.Equal(OldGoldAmount, oldGold);
        }

        [Fact]
        public void SetLastPurchaseDay_KeepsAnOldEntryMigratable()
        {
            AllowanceData data = VersionTwoEntry();

            data.SetLastPurchaseDay(12.0);

            Assert.Equal(AllowanceData.TripFieldsVersion, data.Version);
        }

        [Fact]
        public void SetRecruitClockDay_LeavesAPercentEntryAtThePercentVersion()
        {
            var data = new AllowanceData { Percent = 10 };

            data.SetRecruitClockDay(12.0);

            Assert.Equal(AllowanceData.CurrentVersion, data.Version);
        }
    }
}
