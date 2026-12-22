using System;
using System.Collections.Generic;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ReplacedGearRuleTests
    {
        [Theory]
        [InlineData(false, false, true, ReplacedGearFate.KeepValuable)]
        [InlineData(true, false, true, ReplacedGearFate.KeepLocked)]
        [InlineData(false, true, true, ReplacedGearFate.KeepCrafted)]
        public void APieceKeptForItsValueIsNeverSold(bool locked, bool crafted, bool valuable, ReplacedGearFate expected)
        {
            Assert.Equal(expected, ReplacedGearRule.Decide(locked, crafted, valuable));
        }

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

        [Theory]
        [InlineData("sword", "", "sword")]
        [InlineData("sword", "sword", "")]
        [InlineData("sword,axe", "axe,sword", "")]
        [InlineData("sword,sword", "sword", "sword")]
        [InlineData("sword,sword", "", "sword,sword")]
        [InlineData("sword+fine,sword", "sword", "sword+fine")]
        [InlineData("sword", "sword+fine", "sword")]
        [InlineData("", "sword", "")]
        public void NoLongerWornCountsPerUnitAndIgnoresTheSlot(string before, string after, string expected)
        {
            List<string> missing = ReplacedGearRule.NoLongerWorn(Pieces(before), Pieces(after), (x, y) => x == y);

            Assert.Equal(Pieces(expected), missing);
        }

        private static string[] Pieces(string list)
        {
            return list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
