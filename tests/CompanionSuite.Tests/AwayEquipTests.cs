using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Equip;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>E-away: who the away pass handles, when governors shop, and the merged daily summary.</summary>
    public class AwayEquipTests
    {
        private static AwayHeroFacts Base(AwayPartyKind kind)
        {
            return new AwayHeroFacts
            {
                IsAlive = true,
                IsActive = true,
                EquipAuto = true,
                PartyKind = kind,
            };
        }

        // ---- eligibility per path ----------------------------------------------------------------

        [Fact]
        public void MemberOfAnotherClanParty_IsMember()
        {
            Assert.Equal(AwayPath.Member, AwayEquipEligibility.Classify(Base(AwayPartyKind.OwnClanParty)));
        }

        [Fact]
        public void LeaderOfAClanParty_IsLeader()
        {
            AwayHeroFacts facts = Base(AwayPartyKind.OwnClanParty);
            facts.LeadsParty = true;
            Assert.Equal(AwayPath.Leader, AwayEquipEligibility.Classify(facts));
        }

        [Fact]
        public void GovernorInPlace_IsGovernor()
        {
            AwayHeroFacts facts = Base(AwayPartyKind.None);
            facts.IsGovernorInPlace = true;
            Assert.Equal(AwayPath.Governor, AwayEquipEligibility.Classify(facts));
        }

        [Fact]
        public void HeroInTheMainParty_IsNotAwayPass()
        {
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(Base(AwayPartyKind.Main)));
        }

        [Fact]
        public void PlayerHero_IsNeverTouched_OnAnyPath()
        {
            foreach (AwayPartyKind kind in new[] { AwayPartyKind.None, AwayPartyKind.Main, AwayPartyKind.OwnClanParty, AwayPartyKind.Other })
            {
                AwayHeroFacts facts = Base(kind);
                facts.IsPlayerHero = true;
                facts.LeadsParty = true;
                facts.IsGovernorInPlace = true;
                Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(facts));
            }
        }

        [Fact]
        public void NotAuto_IsSkipped_OnAnyPath()
        {
            AwayHeroFacts member = Base(AwayPartyKind.OwnClanParty);
            member.EquipAuto = false;
            AwayHeroFacts governor = Base(AwayPartyKind.None);
            governor.IsGovernorInPlace = true;
            governor.EquipAuto = false;

            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(member));
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(governor));
        }

        [Fact]
        public void PrisonerDeadInactiveChild_AreSkipped()
        {
            AwayHeroFacts prisoner = Base(AwayPartyKind.OwnClanParty);
            prisoner.IsPrisoner = true;
            AwayHeroFacts dead = Base(AwayPartyKind.OwnClanParty);
            dead.IsAlive = false;
            AwayHeroFacts inactive = Base(AwayPartyKind.OwnClanParty);
            inactive.IsActive = false;
            AwayHeroFacts child = Base(AwayPartyKind.OwnClanParty);
            child.IsChild = true;

            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(prisoner));
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(dead));
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(inactive));
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(child));
        }

        [Fact]
        public void ForeignOrCaravanParty_IsNotOurRoster()
        {
            AwayHeroFacts facts = Base(AwayPartyKind.Other);
            facts.LeadsParty = true;
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(facts));
        }

        [Fact]
        public void NoPartyAndNotGovernor_IsNone()
        {
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(Base(AwayPartyKind.None)));
        }

        // ---- map event / siege ---------------------------------------------------------------------------

        [Fact]
        public void MemberInAMapEventOrSiege_IsSkipped()
        {
            AwayHeroFacts member = Base(AwayPartyKind.OwnClanParty);
            member.InBattleOrSiege = true;
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(member));
            member.InBattleOrSiege = false;
            Assert.Equal(AwayPath.Member, AwayEquipEligibility.Classify(member));   // control
        }

        [Fact]
        public void LeaderInAMapEventOrSiege_IsSkipped()
        {
            AwayHeroFacts leader = Base(AwayPartyKind.OwnClanParty);
            leader.LeadsParty = true;
            leader.InBattleOrSiege = true;
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(leader));
        }

        [Fact]
        public void GovernorOfABesiegedTown_IsSkipped()
        {
            AwayHeroFacts governor = Base(AwayPartyKind.None);
            governor.IsGovernorInPlace = true;
            governor.InBattleOrSiege = true;
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(governor));
        }

        // ---- locked worn items ---------------------------------------------------------------------------

        [Fact]
        public void LockedWornArmor_BlocksOnlyThatCategory()
        {
            var blocked = WornLockRule.BlockedCategories(new[] { EquipSlot.Body }, false);
            Assert.Equal(new[] { ItemCategory.BodyArmor }, blocked.ToArray());
        }

        [Fact]
        public void LockedWornWeapon_BlocksEveryWeaponCategory_ButNoArmor()
        {
            var blocked = WornLockRule.BlockedCategories(new EquipSlot[0], true);
            Assert.Contains(ItemCategory.OneHandedWeapon, blocked);
            Assert.Contains(ItemCategory.Shield, blocked);
            Assert.Contains(ItemCategory.Bolts, blocked);
            Assert.DoesNotContain(ItemCategory.BodyArmor, blocked);
        }

        [Fact]
        public void NothingLocked_BlocksNothing()
        {
            Assert.Empty(WornLockRule.BlockedCategories(new EquipSlot[0], false));
        }

        // ---- governor cadence ----------------------------------------------------------------------

        [Fact]
        public void Governor_IsDueExactlyOncePerInterval()
        {
            for (int start = -3; start < 30; start++)
            {
                int due = Enumerable.Range(start, AwayCadence.GovernorIntervalDays)
                    .Count(day => AwayCadence.IsDue(day, "gov_a", AwayCadence.GovernorIntervalDays));
                Assert.Equal(1, due);
            }
        }

        [Fact]
        public void Governor_NeverShopsOnConsecutiveDays_WithIntervalAbove1()
        {
            for (int day = 0; day < 60; day++)
            {
                bool today = AwayCadence.IsDue(day, "gov_a", AwayCadence.GovernorIntervalDays);
                bool tomorrow = AwayCadence.IsDue(day + 1, "gov_a", AwayCadence.GovernorIntervalDays);
                Assert.False(today && tomorrow);
            }
        }

        [Fact]
        public void Governors_AreStaggered_NotAllOnTheSameDay()
        {
            var ids = new[] { "lord_1", "lord_2", "lord_3", "lord_4", "lord_5", "lord_6" };
            var dueDays = ids.Select(id => Enumerable.Range(0, AwayCadence.GovernorIntervalDays)
                .Single(day => AwayCadence.IsDue(day, id, AwayCadence.GovernorIntervalDays))).Distinct().Count();
            Assert.True(dueDays > 1);
        }

        [Fact]
        public void Cadence_IsStable_AndIntervalOneMeansEveryDay()
        {
            Assert.Equal(AwayCadence.IsDue(10, "x", 3), AwayCadence.IsDue(10, "x", 3));
            Assert.True(AwayCadence.IsDue(7, "x", 1));
            Assert.True(AwayCadence.IsDue(8, null, 1));
        }

        // ---- tally and merged summary -----------------------------------------------------------------

        [Fact]
        public void Tally_CountsPerPath_AndWritesOneLineOfCounts()
        {
            var tally = new AwayTally();
            tally.Add(AwayPath.Member, 2);
            tally.Add(AwayPath.Member, 0);
            tally.Add(AwayPath.Leader, 1);
            tally.Add(AwayPath.Governor, 3);
            tally.NoteGovernorNotDue();
            tally.NoteGovernorSkipped();
            tally.NoteItemsMovedToInventory(2);

            Assert.Equal(2, tally.Checked(AwayPath.Member));
            Assert.Equal(2, tally.Slots(AwayPath.Member));
            Assert.Equal(6, tally.TotalSlots);
            string line = tally.Line();
            Assert.StartsWith("members 2 checked/2 slot(s)", line);
            Assert.DoesNotContain("\n", line);
            Assert.Contains("(1 not due, 1 skipped)", line);
            Assert.Contains("2 item(s) moved to your inventory", line);
            Assert.Equal(2, tally.ItemsMovedToInventory);
            Assert.Equal(1, tally.Checked(AwayPath.Governor));   // a skipped governor is not a checked one
        }

        [Fact]
        public void AllPathsOfADay_MergeIntoOneReport_AndOnlyOnce()
        {
            var summary = new DailyEquipSummary();
            summary.Record(9, "Ana", 1);   // main party daily pass
            summary.Record(9, "Bor", 2);   // member away
            summary.Record(9, "Cia", 1);   // leader loot
            summary.Record(9, "Ana", 1);   // same hero again, merges
            summary.Record(9, "Dov", 3);   // governor

            IReadOnlyList<EquipChange> report = summary.TakeReport(9);

            Assert.Equal(new[] { "Ana", "Bor", "Cia", "Dov" }, report.Select(c => c.HeroName).ToArray());
            Assert.Equal(2, report[0].Slots);
            Assert.Empty(summary.TakeReport(9));
        }

        // ---- T-0707 S3: resident (idle in a player town) ---------------------------------------------

        [Fact]
        public void IdleInPlayerTown_IsResident()
        {
            AwayHeroFacts facts = Base(AwayPartyKind.None);
            facts.IsIdleInTown = true;
            Assert.Equal(AwayPath.Resident, AwayEquipEligibility.Classify(facts));
        }

        [Fact]
        public void IdleInCastle_IsNotClassified_AndGetsNoSkipLine()
        {
            AwayHeroFacts facts = Base(AwayPartyKind.None);   // castle: IsIdleInTown stays false, not a governor
            facts.InBattleOrSiege = true;
            Assert.Equal(AwayPath.None, AwayEquipEligibility.Classify(facts));
            Assert.False(AwayEquipEligibility.WantsSkipLine(facts));
        }

        [Fact]
        public void IdleInTownUnderSiege_GetsSkipLine_GovernorToo()
        {
            AwayHeroFacts idle = Base(AwayPartyKind.None);
            idle.IsIdleInTown = true;
            idle.InBattleOrSiege = true;
            Assert.True(AwayEquipEligibility.WantsSkipLine(idle));

            AwayHeroFacts governor = Base(AwayPartyKind.None);
            governor.IsGovernorInPlace = true;
            governor.InBattleOrSiege = true;
            Assert.True(AwayEquipEligibility.WantsSkipLine(governor));

            idle.InBattleOrSiege = false;
            Assert.False(AwayEquipEligibility.WantsSkipLine(idle));
        }

        [Fact]
        public void Tally_CountsResidents_InLineAndTotal()
        {
            var tally = new AwayTally();
            tally.Add(AwayPath.Resident, 2);
            tally.Add(AwayPath.Resident, 1);
            Assert.Equal(2, tally.Checked(AwayPath.Resident));
            Assert.Equal(3, tally.TotalSlots);
            Assert.Contains("residents 2/3", tally.Line());
        }
    }
}
