using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ReplacedGearRuleTests
    {
        [Fact]
        public void NormalPieceIsSold()
        {
            Assert.Equal(ReplacedGearFate.Sell, ReplacedGearRule.Decide(false, false));
        }

        [Fact]
        public void LockedPieceIsKept()
        {
            Assert.Equal(ReplacedGearFate.KeepLocked, ReplacedGearRule.Decide(true, false));
        }

        [Fact]
        public void ForgedPieceIsKeptForThePlayer()
        {
            Assert.Equal(ReplacedGearFate.KeepCrafted, ReplacedGearRule.Decide(false, true));
        }

        [Fact]
        public void ForgedWinsOverLocked()
        {
            Assert.Equal(ReplacedGearFate.KeepCrafted, ReplacedGearRule.Decide(true, true));
        }

        [Fact]
        public void ForgedPieceHasNoResaleValue()
        {
            Assert.Equal(0, ReplacedGearRule.ResaleValue(true, 1200));
            Assert.Equal(1200, ReplacedGearRule.ResaleValue(false, 1200));
        }
    }
}
