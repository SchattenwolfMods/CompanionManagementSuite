using CompanionSuite.Allowance;
using Xunit;

namespace CompanionSuite.Tests
{
    public class AllowanceIncomeTests
    {
        // ---- percentage -> gold ----

        [Theory]
        [InlineData(10, 4200, 420)]
        [InlineData(25, 1000, 250)]
        [InlineData(1, 150, 2)] // 1.5 rounds away from zero
        [InlineData(0, 4200, 0)]
        [InlineData(10, 0, 0)]
        [InlineData(10, -700, 0)]
        [InlineData(-3, 4200, 0)]
        public void AmountFor_IsThePercentOfThePositiveBasis(int percent, int basis, int expected)
        {
            Assert.Equal(expected, AllowanceIncome.AmountFor(percent, basis));
        }

        [Fact]
        public void AmountFor_HugeBasis_DoesNotOverflow()
        {
            Assert.Equal(536870912, AllowanceIncome.AmountFor(25, int.MaxValue));
        }

        [Fact]
        public void CreditWeekly_NoSurplus_CreditsNothing()
        {
            var account = new AllowanceAccount(10, false, 300, true);
            Assert.Equal(0, account.CreditWeekly(0, 0));
            Assert.Equal(0, account.CreditWeekly(-500, 0));
            Assert.Equal(300, account.Balance);
        }

        [Fact]
        public void CreditWeekly_AddsThePercentOfTheBasis()
        {
            var account = new AllowanceAccount(10, false, 0, true);
            Assert.Equal(420, account.CreditWeekly(4200, 0));
            Assert.Equal(420, account.Balance);
        }

        // ---- migration gold -> percent ----

        [Theory]
        [InlineData(1000, 10000, 10)]
        [InlineData(1049, 10000, 10)]
        [InlineData(1050, 10000, 11)]
        [InlineData(50000, 10000, 25)] // clamped to the maximum
        [InlineData(10, 10000, 1)] // a positive amount never becomes 0 %
        [InlineData(0, 10000, 0)]
        [InlineData(0, -500, 0)]
        [InlineData(1000, 0, AllowanceIncome.FallbackPercent)]
        [InlineData(1000, -2000, AllowanceIncome.FallbackPercent)]
        public void GoldToPercent_NearestPercentClampedWithFallback(int gold, int basis, int expected)
        {
            Assert.Equal(expected, AllowanceIncome.GoldToPercent(gold, basis));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void MigrateEntry_OldVersions_AreMigratedToThePercentVersion(int version)
        {
            int v = version;
            int amount = 2000;
            Assert.True(AllowanceIncome.MigrateEntry(ref v, ref amount, 10000));
            Assert.Equal(AllowanceIncome.PercentVersion, v);
            Assert.Equal(20, amount);
        }

        [Fact]
        public void MigrateEntry_LoadSaveLoad_MigratesOnlyOnce()
        {
            // First load of an old save: 1000 gold at a basis of 10000 -> 10 %.
            int version = 2;
            int amount = 1000;
            Assert.True(AllowanceIncome.MigrateEntry(ref version, ref amount, 10000));
            Assert.Equal(10, amount);

            // Saved and loaded again (fields unchanged), even with a different basis: no second migration.
            Assert.False(AllowanceIncome.MigrateEntry(ref version, ref amount, 100));
            Assert.Equal(10, amount);
            Assert.Equal(AllowanceIncome.PercentVersion, version);
        }

        [Fact]
        public void MigrateEntry_TenPercent_IsNeverReadAsTenGold()
        {
            // A current entry holding 10 % must stay 10 %; read as 10 gold it would turn into 1 % (10 of 1000).
            int version = AllowanceIncome.PercentVersion;
            int amount = 10;
            Assert.False(AllowanceIncome.MigrateEntry(ref version, ref amount, 1000));
            Assert.Equal(10, amount);
            Assert.False(AllowanceIncome.NeedsMigration(AllowanceIncome.PercentVersion));
        }

        [Fact]
        public void PercentVersion_IsAboveTheTripFieldsVersion()
        {
            // Version 2 already exists in saves (trip fields) and still holds gold: the percentage needs a newer version.
            Assert.True(AllowanceIncome.NeedsMigration(2));
            Assert.Equal(3, AllowanceIncome.PercentVersion);
        }

        // ---- rolling basis ----

        [Fact]
        public void IncomeBasis_Seed_IsProjectionOnlyWithOneSample()
        {
            var basis = new IncomeBasis();
            basis.Seed(4200);
            Assert.Equal(1, basis.Count);
            Assert.Equal(4200, basis.Weekly);
            Assert.Equal("projection only, n=1 of 21", basis.Describe());
        }

        [Fact]
        public void IncomeBasis_Empty_IsZero()
        {
            var basis = new IncomeBasis();
            Assert.Equal(0, basis.Count);
            Assert.Equal(0, basis.Weekly);
        }

        [Fact]
        public void IncomeBasis_AveragesTheSamples()
        {
            var basis = new IncomeBasis();
            basis.Seed(1000);
            basis.Add(2000);
            basis.Add(-600);
            Assert.Equal(3, basis.Count);
            Assert.Equal(800, basis.Weekly);
            Assert.Equal("rolling average, n=3 of 21", basis.Describe());
        }

        [Fact]
        public void IncomeBasis_KeepsOnlyTheLast21Samples()
        {
            var basis = new IncomeBasis();
            basis.Seed(100000);
            for (int i = 0; i < IncomeBasis.Window; i++)
            {
                basis.Add(700);
            }

            Assert.Equal(21, basis.Count);
            Assert.Equal(700, basis.Weekly);
        }

        [Fact]
        public void IncomeBasis_SeedAgain_StartsOver()
        {
            var basis = new IncomeBasis();
            basis.Seed(1000);
            basis.Add(3000);
            basis.Seed(500);
            Assert.Equal(1, basis.Count);
            Assert.Equal(500, basis.Weekly);
        }

        [Theory]
        [InlineData(60f, 420)]
        [InlineData(-10.5f, -74)]
        [InlineData(0f, 0)]
        public void IncomeBasis_WeeklyFromDaily_IsSevenDays(float daily, int expected)
        {
            Assert.Equal(expected, IncomeBasis.WeeklyFromDaily(daily));
        }
    }
}
