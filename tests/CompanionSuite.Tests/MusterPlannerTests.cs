using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class MusterPlannerTests
    {
        private static readonly MusterPlanner Planner = new MusterPlanner(new MusterTestTree());

        private static MusterPlan Plan(params object[] idCount)
        {
            var d = new Dictionary<string, int>();
            for (int i = 0; i < idCount.Length; i += 2) d[(string)idCount[i]] = (int)idCount[i + 1];
            return new MusterPlan("test", d);
        }

        private static Dictionary<string, int> Party(params object[] idCount)
        {
            var d = new Dictionary<string, int>();
            for (int i = 0; i < idCount.Length; i += 2) d[(string)idCount[i]] = (int)idCount[i + 1];
            return d;
        }

        private static MusterSettings Release(bool on = true, int max = 5)
        {
            return new MusterSettings { ReleaseUnwantedTroops = on, MaxReleasedPerWeek = max };
        }

        // ---- settings defaults (D9) ----

        [Fact]
        public void Settings_DefaultsAreReleaseOffAndFivePerWeek()
        {
            var s = new MusterSettings();
            Assert.False(s.ReleaseUnwantedTroops);
            Assert.Equal(5, s.MaxReleasedPerWeek);
        }

        // ---- plan data ----

        [Fact]
        public void Plan_DropsNonPositiveTargets()
        {
            var p = Plan("guard", 0, "sharp", -3, "knight", 4);
            Assert.Equal(1, p.Targets.Count);
            Assert.Equal(4, p.GetTarget("knight"));
            Assert.Equal(0, p.GetTarget("guard"));
        }

        // ---- AC3: composition shares ----

        [Fact]
        public void Shares_AreCountPerClassOverTotal()
        {
            var s = Planner.CompositionShares(Party("guard", 6, "sharp", 2, "knight", 2));
            Assert.Equal(0.6, s[TroopClass.Infantry], 6);
            Assert.Equal(0.2, s[TroopClass.Ranged], 6);
            Assert.Equal(0.2, s[TroopClass.Cavalry], 6);
            Assert.Equal(0.0, s[TroopClass.HorseArcher], 6);
        }

        [Fact]
        public void Shares_ContainAllFourClasses_AndSumToOne()
        {
            var s = Planner.CompositionShares(Party("guard", 1, "harcher", 3));
            Assert.Equal(4, s.Count);
            Assert.Equal(1.0, s.Values.Sum(), 6);
        }

        [Fact]
        public void Shares_EmptyParty_AllZero()
        {
            var s = Planner.CompositionShares(Party());
            Assert.Equal(4, s.Count);
            Assert.All(s.Values, v => Assert.Equal(0.0, v));
        }

        [Fact]
        public void Shares_IgnoreUnknownIds_AndNonPositiveCounts()
        {
            var s = Planner.CompositionShares(Party("guard", 1, "ghost", 50, "sharp", 0, "knight", -2));
            Assert.Equal(1.0, s[TroopClass.Infantry], 6);
        }

        [Fact]
        public void Shares_WorkForPlanTargets()
        {
            var s = Planner.CompositionShares(Plan("guard", 3, "sharp", 1).Targets);
            Assert.Equal(0.75, s[TroopClass.Infantry], 6);
            Assert.Equal(0.25, s[TroopClass.Ranged], 6);
        }

        // ---- AC3: deficits ----

        [Fact]
        public void Deficit_EmptyParty_EqualsTarget()
        {
            var d = Planner.Deficits(Plan("guard", 10, "sharp", 4), Party());
            Assert.Equal(10, d["guard"]);
            Assert.Equal(4, d["sharp"]);
        }

        [Fact]
        public void Deficit_CountsTroopsOfTheSameType()
        {
            var d = Planner.Deficits(Plan("guard", 10), Party("guard", 3));
            Assert.Equal(7, d["guard"]);
        }

        [Fact]
        public void Deficit_CountsLowerTierTroopsOnAPath()
        {
            // recruit(1), footman(2), legion(3) all lead to guard(4)
            var d = Planner.Deficits(Plan("guard", 10), Party("guard", 2, "legion", 2, "footman", 1, "recruit", 1));
            Assert.Equal(4, d["guard"]);
        }

        [Fact]
        public void Deficit_DoesNotCountTroopsOnOtherBranches()
        {
            // archer/sharp are not on a path to guard
            var d = Planner.Deficits(Plan("guard", 5), Party("archer", 4, "sharp", 4, "knight", 4));
            Assert.Equal(5, d["guard"]);
        }

        [Fact]
        public void Deficit_DoesNotCountHigherTierTroops()
        {
            // guard (tier 4) is not "on the way" to legion (tier 3)
            var d = Planner.Deficits(Plan("legion", 5), Party("guard", 3));
            Assert.Equal(5, d["legion"]);
        }

        [Fact]
        public void Deficit_SharedLowerTier_IsAllocatedOnceNotCountedForEachBranch()
        {
            // 10 shared recruits fill 10 of the 20 planned slots, split by the largest remaining deficit
            // (ties: ordinal id) -> 5 for guard, 5 for sharp; deficits sum to 10, not 0.
            var d = Planner.Deficits(Plan("guard", 10, "sharp", 10), Party("recruit", 10));
            Assert.Equal(5, d["guard"]);
            Assert.Equal(5, d["sharp"]);
            Assert.Equal(10, d.Values.Sum());
        }

        [Fact]
        public void Deficit_SharedLowerTier_UnevenTargetsGoToTheLargerDeficitFirst()
        {
            // footman x2: first unit ties 5/5 -> guard (ordinal); second goes to sharp (5 > 4)
            var d = Planner.Deficits(Plan("guard", 5, "sharp", 5), Party("footman", 2));
            Assert.Equal(4, d["guard"]);
            Assert.Equal(4, d["sharp"]);
        }

        [Fact]
        public void Deficit_FulfilledOrExceeded_IsOmitted()
        {
            var d = Planner.Deficits(Plan("guard", 2, "sharp", 2), Party("guard", 5, "sharp", 2));
            Assert.False(d.ContainsKey("guard"));
            Assert.False(d.ContainsKey("sharp"));
            Assert.Empty(d);
        }

        [Fact]
        public void Deficit_IsSortedByOrdinalId()
        {
            var d = Planner.Deficits(Plan("sharp", 1, "guard", 1, "knight", 1), Party());
            Assert.Equal(new[] { "guard", "knight", "sharp" }, d.Keys.ToArray());
        }

        [Fact]
        public void Deficit_EmptyPlan_IsEmpty()
        {
            Assert.Empty(Planner.Deficits(Plan(), Party("guard", 3)));
        }

        [Fact]
        public void Deficit_PlannedTroopNotInTree_StillCountsOwnCount()
        {
            var d = Planner.Deficits(Plan("ghost", 5), Party("ghost", 2, "recruit", 9));
            Assert.Equal(3, d["ghost"]);
        }

        [Fact]
        public void Deficit_CyclicTree_Terminates()
        {
            var d = Planner.Deficits(Plan("loopB", 4), Party("loopA", 1, "loopB", 1));
            Assert.Equal(2, d["loopB"]); // loopA is tier 1 < 2 and reaches loopB; loopB itself counts
        }

        // ---- AC3: upgrade choice ----

        [Fact]
        public void Upgrade_LeadsTowardTheDeficit()
        {
            var plan = Plan("sharp", 5);
            Assert.Equal("archer", Planner.ChooseUpgradeTarget(plan, Party(), "footman"));
        }

        [Fact]
        public void Upgrade_NeverTowardUnplannedBranch()
        {
            // only the infantry branch is planned: footman must not go to archer
            var plan = Plan("guard", 5);
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(plan, Party(), "footman"));
        }

        [Fact]
        public void Upgrade_NothingPlannedOnAnyBranch_ReturnsNull()
        {
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("knight", 5), Party(), "footman"));
        }

        [Fact]
        public void Upgrade_EmptyPlan_ReturnsNull()
        {
            Assert.Null(Planner.ChooseUpgradeTarget(Plan(), Party(), "footman"));
        }

        [Fact]
        public void Upgrade_NoTargets_ReturnsNull()
        {
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("guard", 5), Party(), "guard"));
        }

        [Fact]
        public void Upgrade_UnknownTroop_ReturnsNull()
        {
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("guard", 5), Party(), "ghost"));
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("guard", 5), Party(), null));
        }

        [Fact]
        public void Upgrade_BothBranchesPlanned_PicksLargerRemainingDeficit()
        {
            var plan = Plan("guard", 2, "sharp", 6);
            Assert.Equal("archer", Planner.ChooseUpgradeTarget(plan, Party(), "footman"));
        }

        [Fact]
        public void Upgrade_BothBranchesPlanned_AfterFillingOne_SwitchesToOther()
        {
            var plan = Plan("guard", 3, "sharp", 3);
            var party = Party("sharp", 3, "guard", 1);
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(plan, party, "footman"));
        }

        [Fact]
        public void Upgrade_EqualDeficits_TieBreaksByTreeOrder()
        {
            // the upgrading footman is in the party; after removing it both deficits are still 3/3 -> tree order
            var plan = Plan("guard", 3, "sharp", 3);
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(plan, Party("footman", 1), "footman"));
        }

        [Fact]
        public void Upgrade_UpgradingUnitInParty_DoesNotFillADeficitItself()
        {
            // plan guard=1, sharp=1, party footman x2: the other footman takes guard (ordinal tie), so sharp is left -> archer
            var plan = Plan("guard", 1, "sharp", 1);
            Assert.Equal("archer", Planner.ChooseUpgradeTarget(plan, Party("footman", 2), "footman"));
        }

        [Fact]
        public void Upgrade_UpgradingUnitInParty_AfterOneBranchFilled_GoesToTheOther()
        {
            // footman x1 (the upgrading one) + archer x1 already waiting for sharp -> legion
            var plan = Plan("guard", 1, "sharp", 1);
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(plan, Party("footman", 1, "archer", 1), "footman"));
        }

        [Fact]
        public void Upgrade_DoesNotMutateTheCurrentCounts()
        {
            var party = Party("footman", 2);
            Planner.ChooseUpgradeTarget(Plan("guard", 1, "sharp", 1), party, "footman");
            Assert.Equal(2, party["footman"]);
        }

        // ---- merge nodes (a troop with two parents) ----

        [Fact]
        public void Deficit_MergeNode_FillsBothDeficits()
        {
            // mergeU1 -> {A,B}, mergeU2 -> {A}: U2 (smaller reach set) must take A so U1 can take B
            var d = Planner.Deficits(Plan("mergeA", 1, "mergeB", 1), Party("mergeU1", 1, "mergeU2", 1));
            Assert.Empty(d);
        }

        [Fact]
        public void Deficit_NestedReachSets_FillsAsMuchAsPossible()
        {
            // U1 reaches A and B, U2 only A; 2xU1 + 1xU2 against A=2,B=1 -> all filled
            var d = Planner.Deficits(Plan("mergeA", 2, "mergeB", 1), Party("mergeU1", 2, "mergeU2", 1));
            Assert.Empty(d);
        }

        [Fact]
        public void Recruit_MergeNode_TakesBothUntilBothDeficitsAreFilled()
        {
            var taken = Planner.RecruitList(Plan("mergeA", 1, "mergeB", 1), Party("mergeU2", 1), new[] { "mergeU1", "mergeU2" });
            Assert.Equal(new[] { "mergeU1" }, taken.ToArray());
        }

        [Fact]
        public void Upgrade_TargetItselfPlanned_IsChosen()
        {
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(Plan("legion", 2), Party(), "footman"));
        }

        [Fact]
        public void Upgrade_PlannedButNoDeficit_StillStaysOnPlannedBranch()
        {
            var plan = Plan("guard", 2);
            var party = Party("guard", 2);
            Assert.Equal("legion", Planner.ChooseUpgradeTarget(plan, party, "footman"));
        }

        [Fact]
        public void Upgrade_SingleTargetUnplanned_ReturnsNull()
        {
            // recruit has only footman; plan only has the cavalry tree
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("knight", 3), Party(), "recruit"));
        }

        [Fact]
        public void Upgrade_HorseArcherBranch()
        {
            Assert.Equal("harcher", Planner.ChooseUpgradeTarget(Plan("harcher", 2), Party(), "rider"));
        }

        [Fact]
        public void Upgrade_CyclicTree_Terminates()
        {
            Assert.Equal("loopB", Planner.ChooseUpgradeTarget(Plan("loopB", 2), Party(), "loopA"));
            Assert.Null(Planner.ChooseUpgradeTarget(Plan("guard", 2), Party(), "loopA"));
        }

        // ---- AC3: recruit list ----

        [Fact]
        public void Recruit_OnlyTroopsOnAPathToADeficit()
        {
            var plan = Plan("guard", 5);
            var taken = Planner.RecruitList(plan, Party(), new[] { "recruit", "hrecruit", "archer", "footman" });
            Assert.Equal(new[] { "recruit", "footman" }, taken.ToArray());
        }

        [Fact]
        public void Recruit_SharedLowerTier_KeepsRecruitingAfterTenForA10Plus10Plan()
        {
            var plan = Plan("guard", 10, "sharp", 10);
            var party = Party("recruit", 10);
            var offered = Enumerable.Repeat("recruit", 15).ToArray();
            Assert.Equal(10, Planner.RecruitList(plan, party, offered).Count);
        }

        [Fact]
        public void Recruit_EmptyPlan_TakesNothing()
        {
            Assert.Empty(Planner.RecruitList(Plan(), Party(), new[] { "recruit" }));
        }

        [Fact]
        public void Recruit_NoDeficit_TakesNothing()
        {
            var plan = Plan("guard", 2);
            Assert.Empty(Planner.RecruitList(plan, Party("guard", 2), new[] { "recruit", "footman" }));
        }

        [Fact]
        public void Recruit_StopsWhenRemainingDeficitIsFilled()
        {
            var plan = Plan("guard", 3);
            var party = Party("guard", 1); // deficit 2
            var taken = Planner.RecruitList(plan, party, new[] { "recruit", "recruit", "recruit", "footman" });
            Assert.Equal(new[] { "recruit", "recruit" }, taken.ToArray());
        }

        [Fact]
        public void Recruit_LowerTierTroopsAlreadyInPartyReduceDemand()
        {
            var plan = Plan("guard", 3);
            var party = Party("footman", 2); // deficit 1
            var taken = Planner.RecruitList(plan, party, new[] { "recruit", "recruit" });
            Assert.Equal(1, taken.Count);
        }

        [Fact]
        public void Recruit_DoesNotMutateTheCurrentCounts()
        {
            var plan = Plan("guard", 3);
            var party = Party("guard", 1);
            Planner.RecruitList(plan, party, new[] { "recruit" });
            Assert.Equal(1, party["guard"]);
            Assert.Equal(1, party.Count);
        }

        [Fact]
        public void Recruit_UnknownOrNullOfferedIds_AreSkipped()
        {
            var taken = Planner.RecruitList(Plan("guard", 3), Party(), new[] { "ghost", null, "recruit" });
            Assert.Equal(new[] { "recruit" }, taken.ToArray());
        }

        [Fact]
        public void Recruit_NullOffered_ReturnsEmpty()
        {
            Assert.Empty(Planner.RecruitList(Plan("guard", 3), Party(), null));
        }

        [Fact]
        public void Recruit_IsDeterministic()
        {
            var plan = Plan("guard", 2, "sharp", 2);
            var offered = new[] { "recruit", "footman", "hrecruit", "archer", "recruit" };
            var a = Planner.RecruitList(plan, Party(), offered).ToArray();
            var b = Planner.RecruitList(plan, Party(), offered).ToArray();
            Assert.Equal(a, b);
        }

        // ---- AC3: release list ----

        [Fact]
        public void Release_SwitchOff_IsEmpty()
        {
            var list = Planner.ReleaseList(Plan("guard", 5), Party("knight", 4), 100, 100, 0, Release(false));
            Assert.Empty(list);
        }

        [Fact]
        public void Release_BelowPartySizeLimit_IsEmpty()
        {
            var list = Planner.ReleaseList(Plan("guard", 5), Party("knight", 4), 99, 100, 0, Release());
            Assert.Empty(list);
        }

        [Fact]
        public void Release_AtLimit_ReleasesOnlyTroopsOnNoPath()
        {
            var plan = Plan("guard", 5);
            var party = Party("recruit", 2, "footman", 2, "legion", 1, "archer", 1, "knight", 1);
            var list = Planner.ReleaseList(plan, party, 100, 100, 0, Release(max: 10));
            Assert.Equal(new[] { "archer", "knight" }, list.ToArray());
        }

        [Fact]
        public void Release_LowestTierFirst_ThenOrdinalId()
        {
            var plan = Plan("guard", 5);
            var party = Party("sharp", 1, "rider", 1, "harcher", 1, "hrecruit", 1);
            var list = Planner.ReleaseList(plan, party, 50, 50, 0, Release(max: 10));
            Assert.Equal(new[] { "hrecruit", "rider", "harcher", "sharp" }, list.ToArray());
        }

        [Fact]
        public void Release_AtMostNPerWeek()
        {
            var plan = Plan("guard", 5);
            var party = Party("hrecruit", 10);
            Assert.Equal(5, Planner.ReleaseList(plan, party, 50, 50, 0, Release()).Count);
            Assert.Equal(2, Planner.ReleaseList(plan, party, 50, 50, 0, Release(max: 2)).Count);
        }

        [Fact]
        public void Release_CountsAlreadyReleasedThisWeek()
        {
            var plan = Plan("guard", 5);
            var party = Party("hrecruit", 10);
            Assert.Equal(2, Planner.ReleaseList(plan, party, 50, 50, 3, Release()).Count);
            Assert.Empty(Planner.ReleaseList(plan, party, 50, 50, 5, Release()));
            Assert.Empty(Planner.ReleaseList(plan, party, 50, 50, 9, Release()));
        }

        [Fact]
        public void Release_HugeBudgetAndNegativeReleased_DoesNotOverflow()
        {
            var r = Planner.ReleaseList(Plan("guard", 1), Party("knight", 2), 10, 5, int.MinValue, Release(true, int.MaxValue));
            Assert.Equal(2, r.Count);
        }

        [Fact]
        public void Plan_CapsTargetsAt9999()
        {
            var p = Plan("guard", int.MaxValue, "sharp", 9999, "knight", 10000);
            Assert.Equal(MusterPlan.MaxTarget, p.GetTarget("guard"));
            Assert.Equal(9999, p.GetTarget("sharp"));
            Assert.Equal(9999, p.GetTarget("knight"));
        }

        [Fact]
        public void Deficit_UnknownPlannedId_CountsOwnTypeOnly()
        {
            var d = Planner.Deficits(Plan("ghost", 5), Party("ghost", 2, "recruit", 9));
            Assert.Equal(3, d["ghost"]);
        }

        [Fact]
        public void Release_ZeroMax_IsEmpty()
        {
            Assert.Empty(Planner.ReleaseList(Plan("guard", 5), Party("hrecruit", 3), 50, 50, 0, Release(max: 0)));
        }

        [Fact]
        public void Release_EmptyPlan_IsEmpty()
        {
            Assert.Empty(Planner.ReleaseList(Plan(), Party("hrecruit", 3), 50, 50, 0, Release()));
        }

        [Fact]
        public void Release_UnknownTroops_AreNeverReleased()
        {
            Assert.Empty(Planner.ReleaseList(Plan("guard", 5), Party("ghost", 3), 50, 50, 0, Release()));
        }

        [Fact]
        public void Release_PlannedTroopOverTarget_IsKept()
        {
            var list = Planner.ReleaseList(Plan("guard", 1), Party("guard", 9), 50, 50, 0, Release());
            Assert.Empty(list);
        }

        [Fact]
        public void Release_NoTroopsOffPlan_IsEmpty()
        {
            var list = Planner.ReleaseList(Plan("guard", 5), Party("recruit", 3, "guard", 2), 50, 50, 0, Release());
            Assert.Empty(list);
        }

        [Fact]
        public void Release_NullSettings_IsEmpty()
        {
            Assert.Empty(Planner.ReleaseList(Plan("guard", 5), Party("hrecruit", 3), 50, 50, 0, null));
        }

        [Fact]
        public void Release_DoesNotThrow_WithNullInputs()
        {
            Assert.Empty(Planner.ReleaseList(null, null, 50, 50, 0, Release()));
            Assert.Empty(Planner.Deficits(null, null));
            Assert.Null(Planner.ChooseUpgradeTarget(null, null, "footman"));
            Assert.Empty(Planner.RecruitList(null, null, new[] { "recruit" }));
        }

        // ---- release execution: healthy units first (M2c) ----

        [Theory]
        [InlineData(3, 10, 0, 0)]   // all healthy
        [InlineData(3, 10, 8, 1)]   // 2 healthy, 8 wounded: 3rd released unit is wounded
        [InlineData(3, 10, 7, 0)]   // 3 healthy cover it
        [InlineData(5, 5, 5, 5)]    // all wounded
        [InlineData(2, 4, 99, 2)]   // inconsistent input stays within 0..releasing
        [InlineData(2, 4, -3, 0)]
        public void WoundedPartOfRelease_HealthyUnitsGoFirst(int releasing, int number, int wounded, int expected)
        {
            Assert.Equal(expected, MusterPlanner.WoundedPartOfRelease(releasing, number, wounded));
        }
    }
}
