using CompanionSuite.Allowance;
using Xunit;

namespace CompanionSuite.Tests
{
    public class AllowanceReleaseTests
    {
        [Fact]
        public void Release_ZeroesTheBalanceAndReturnsIt()
        {
            var account = new AllowanceAccount(10, false, 1234, true);
            Assert.Equal(1234, AllowanceRelease.Release(account, ReleaseTrigger.Manual));
            Assert.Equal(0, account.Balance);
            Assert.Equal(10, account.Percent);
            Assert.True(account.ShopsOnOwn);
        }

        [Fact]
        public void Release_Twice_SecondReleasesNothing()
        {
            var account = new AllowanceAccount(10, false, 500, true);
            Assert.Equal(500, AllowanceRelease.Release(account, ReleaseTrigger.Disbanded));
            Assert.Equal(0, AllowanceRelease.Release(account, ReleaseTrigger.Captured));
            Assert.Equal(0, account.Balance);
        }

        [Fact]
        public void Release_WithoutTriggerOrAccount_ChangesNothing()
        {
            var account = new AllowanceAccount(10, false, 500, true);
            Assert.Equal(0, AllowanceRelease.Release(account, ReleaseTrigger.None));
            Assert.Equal(500, account.Balance);
            Assert.Equal(0, AllowanceRelease.Release(null, ReleaseTrigger.Manual));
        }

        [Theory]
        // wasLeader, isLeader, dead, prisoner, governor, inMainParty -> trigger
        [InlineData(true, true, false, false, false, false, ReleaseTrigger.None)]
        [InlineData(false, false, false, false, false, true, ReleaseTrigger.None)]
        [InlineData(false, false, false, true, false, false, ReleaseTrigger.None)]
        [InlineData(true, false, false, false, false, false, ReleaseTrigger.Disbanded)]
        [InlineData(true, false, false, false, false, true, ReleaseTrigger.RejoinedMainParty)]
        [InlineData(true, false, false, false, true, false, ReleaseTrigger.BecameGovernor)]
        [InlineData(true, false, false, true, false, false, ReleaseTrigger.Captured)]
        [InlineData(true, true, false, true, false, false, ReleaseTrigger.Captured)]
        [InlineData(true, false, true, false, false, false, ReleaseTrigger.Killed)]
        [InlineData(true, true, true, true, true, true, ReleaseTrigger.Killed)]
        [InlineData(true, false, false, true, true, true, ReleaseTrigger.Captured)]
        [InlineData(true, false, false, false, true, true, ReleaseTrigger.BecameGovernor)]
        public void TriggerFor_MapsTheEndOfTheParty(bool wasLeader, bool isLeader, bool dead, bool prisoner, bool governor, bool inMainParty, ReleaseTrigger expected)
        {
            Assert.Equal(expected, AllowanceRelease.TriggerFor(wasLeader, isLeader, dead, prisoner, governor, inMainParty));
        }

        [Theory]
        [InlineData(ReleaseTrigger.Manual)]
        [InlineData(ReleaseTrigger.Disbanded)]
        [InlineData(ReleaseTrigger.RejoinedMainParty)]
        [InlineData(ReleaseTrigger.BecameGovernor)]
        [InlineData(ReleaseTrigger.Captured)]
        [InlineData(ReleaseTrigger.Killed)]
        public void Describe_NamesEveryTrigger(ReleaseTrigger trigger)
        {
            Assert.NotEqual("none", AllowanceRelease.Describe(trigger));
        }
    }
}
