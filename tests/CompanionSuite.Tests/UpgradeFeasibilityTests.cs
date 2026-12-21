using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class UpgradeFeasibilityTests
    {
        // Defaults: 10 units, none wounded, plenty of xp, no xp cost, higher tier, unlimited wage, leader with plenty of gold.
        private static int Max(
            int number = 10, int wounded = 0, int xp = 1000, int xpCost = 0,
            bool higher = true, bool limited = false, long totalWage = 0, long limit = 0,
            long srcWage = 10, long tgtWage = 20,
            bool leader = true, long goldCost = 0, long gold = 100000, bool allowed = true)
        {
            return UpgradeFeasibility.MaxUpgradable(number, wounded, xp, xpCost, higher, limited, totalWage, limit,
                srcWage, tgtWage, leader, goldCost, gold, allowed);
        }

        [Fact]
        public void NoFilterActive_UpgradesAllHealthyUnits()
        {
            Assert.Equal(10, Max());
            Assert.Equal(7, Max(wounded: 3));
        }

        [Fact]
        public void AllWounded_ReturnsZero()
        {
            Assert.Equal(0, Max(number: 4, wounded: 4));
        }

        [Fact]
        public void XpCost_LimitsByExperience()
        {
            Assert.Equal(3, Max(xp: 350, xpCost: 100));
            Assert.Equal(10, Max(xp: 5000, xpCost: 100));
        }

        [Fact]
        public void XpCost_NotEnoughForOneUnit_ReturnsZero()
        {
            Assert.Equal(0, Max(xp: 99, xpCost: 100));
        }

        [Fact]
        public void XpCostZero_IgnoresExperience()
        {
            Assert.Equal(10, Max(xp: 0, xpCost: 0));
        }

        [Fact]
        public void WageLimit_ClampsToAffordableUnits()
        {
            // delta 10 per unit, headroom 35 -> 3 units
            Assert.Equal(3, Max(limited: true, totalWage: 100, limit: 135));
        }

        [Fact]
        public void WageLimit_NoHeadroom_ReturnsZero()
        {
            Assert.Equal(0, Max(limited: true, totalWage: 100, limit: 105));
            Assert.Equal(0, Max(limited: true, totalWage: 200, limit: 100));
        }

        [Fact]
        public void WageLimit_NotExceeded_KeepsAll()
        {
            Assert.Equal(10, Max(limited: true, totalWage: 100, limit: 200));
        }

        [Fact]
        public void WageLimit_UnlimitedParty_IgnoresLimit()
        {
            Assert.Equal(10, Max(limited: false, totalWage: 1000, limit: 1));
        }

        [Fact]
        public void WageLimit_TargetNotHigherTier_IgnoresLimit()
        {
            Assert.Equal(10, Max(higher: false, limited: true, totalWage: 1000, limit: 1));
        }

        [Fact]
        public void WageLimit_EqualWages_AlreadyOverLimit_ReturnsZeroWithoutDividingByZero()
        {
            Assert.Equal(0, Max(limited: true, totalWage: 500, limit: 100, srcWage: 10, tgtWage: 10));
        }

        [Fact]
        public void TradeGold_ClampsToAffordableUnits()
        {
            Assert.Equal(4, Max(goldCost: 100, gold: 450));
        }

        [Fact]
        public void TradeGold_CannotAffordOne_ReturnsZero()
        {
            Assert.Equal(0, Max(goldCost: 100, gold: 99));
        }

        [Fact]
        public void TradeGold_ExactlyEnough_KeepsAll()
        {
            Assert.Equal(10, Max(goldCost: 100, gold: 1000));
        }

        [Fact]
        public void GoldCostZero_IgnoresGold()
        {
            Assert.Equal(10, Max(goldCost: 0, gold: 0));
        }

        [Fact]
        public void NoLeader_IgnoresGold()
        {
            Assert.Equal(10, Max(leader: false, goldCost: 100, gold: 0));
        }

        [Fact]
        public void Filters_CombineByTakingTheTightest()
        {
            // xp -> 6, wage headroom 40 / 10 -> 4, gold 300 / 100 -> 3
            Assert.Equal(3, Max(xp: 600, xpCost: 100, limited: true, totalWage: 0, limit: 40, goldCost: 100, gold: 300));
        }

        [Fact]
        public void XpFilter_ShortCircuitsBeforeWageAndGold()
        {
            Assert.Equal(0, Max(xp: 0, xpCost: 50, limited: true, totalWage: 0, limit: 1000, goldCost: 1, gold: 1000));
        }

        [Fact]
        public void CandidateNotAllowed_ReturnsZeroWhateverTheOtherFilters()
        {
            Assert.Equal(0, Max(allowed: false));
            Assert.Equal(0, Max(allowed: false, xp: 5000, xpCost: 100, goldCost: 0));
        }

        [Fact]
        public void CandidateAllowed_ChangesNothing()
        {
            Assert.Equal(Max(xp: 350, xpCost: 100), Max(xp: 350, xpCost: 100, allowed: true));
        }

        [Fact]
        public void LargeValues_DoNotOverflow()
        {
            Assert.Equal(10, Max(goldCost: int.MaxValue, gold: long.MaxValue / 2));
        }
    }
}
