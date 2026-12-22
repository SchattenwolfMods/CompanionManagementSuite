using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ReplacedGearRuleTests
    {
        private static ItemView Piece(ItemCategory category, int value)
        {
            return new ItemView(category + "_" + value, category, 1f, 1, null, 0, value: value);
        }

        [Theory]
        [InlineData(ItemCategory.OneHandedWeapon, ItemCategory.TwoHandedWeapon, 100)]
        [InlineData(ItemCategory.Polearm, ItemCategory.OneHandedWeapon, 100)]
        [InlineData(ItemCategory.Crossbow, ItemCategory.Bow, 100)]
        [InlineData(ItemCategory.Arrows, ItemCategory.Bolts, 100)]
        [InlineData(ItemCategory.Shield, ItemCategory.OneHandedWeapon, 0)]
        [InlineData(ItemCategory.Arrows, ItemCategory.Bow, 0)]
        [InlineData(ItemCategory.HeadArmor, ItemCategory.BodyArmor, 0)]
        [InlineData(ItemCategory.Mount, ItemCategory.MountHarness, 0)]
        public void SuccessorValue_OnlyAPieceOfTheSameKindCounts(ItemCategory replaced, ItemCategory acquired, int expected)
        {
            Assert.Equal(new[] { expected }, ReplacedGearRule.SuccessorValues(new[] { Piece(replaced, 500) }, new[] { Piece(acquired, 100) }));
        }

        [Fact]
        public void SuccessorValues_PairsOneToOneByValue()
        {
            var replaced = new[]
            {
                Piece(ItemCategory.OneHandedWeapon, 900), Piece(ItemCategory.Polearm, 100), Piece(ItemCategory.TwoHandedWeapon, 950),
            };
            var acquired = new[] { Piece(ItemCategory.TwoHandedWeapon, 1000), Piece(ItemCategory.OneHandedWeapon, 50) };

            Assert.Equal(new[] { 1000, 50, 0 }, ReplacedGearRule.SuccessorValues(replaced, acquired));
        }

        [Fact]
        public void TakenOffForLess_JudgesAReshuffledKitAsAWhole()
        {
            // A new shield lands where the old sword was, the new sword elsewhere: the old sword is compared with the new sword.
            ItemView oldSword = Piece(ItemCategory.OneHandedWeapon, 500);
            ItemView bow = Piece(ItemCategory.Bow, 50);
            ItemView shield = Piece(ItemCategory.Shield, 9000);
            ItemView sword = Piece(ItemCategory.OneHandedWeapon, 100);

            var kept = ReplacedGearRule.TakenOffForLess(
                new[] { oldSword, bow }, new[] { shield, bow, sword }, (x, y) => x == y, x => x);

            Assert.Equal(oldSword, kept.Single().Key);
            Assert.Equal(100, kept.Single().Value);
        }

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
