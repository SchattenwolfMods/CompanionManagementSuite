using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using Xunit;

namespace CompanionSuite.Tests
{
    public class RoleMountRuleTests
    {
        private static RoleMountWornFacts Worn(bool quest = false, bool locked = false, bool questTwin = false, int family = 0)
        {
            return new RoleMountWornFacts { Present = true, QuestItem = quest, Locked = locked, QuestTwinInRoster = questTwin, Family = family };
        }

        private static RoleMountCandidate Horse(string id, float value, bool usable = true, bool locked = false, bool quest = false, int amount = 1, int family = 0)
        {
            return new RoleMountCandidate(new ItemView(id, ItemCategory.Mount, value, 2, null, 0), usable, locked, quest, amount, family);
        }

        private static RoleMountCandidate Harness(string id, float value, bool usable = true, bool locked = false, int family = 0)
        {
            return new RoleMountCandidate(new ItemView(id, ItemCategory.MountHarness, value, 2, null, 0), usable, locked, false, 1, family);
        }

        private static RoleMountFacts Facts(CombatArchetype role, params RoleMountCandidate[] candidates)
        {
            return new RoleMountFacts
            {
                OldRole = CombatArchetype.Cavalry,
                NewRole = role,
                Trigger = RoleMountTrigger.PlayerDetail,
                McmOn = true,
                PartyKind = AwayPartyKind.Main,
                Candidates = candidates,
            };
        }

        public static IEnumerable<object[]> FootRoles()
        {
            yield return new object[] { CombatArchetype.Infantry };
            yield return new object[] { CombatArchetype.Bow };
            yield return new object[] { CombatArchetype.Crossbow };
            yield return new object[] { CombatArchetype.Skirmisher };
        }

        public static IEnumerable<object[]> MountedRoles()
        {
            yield return new object[] { CombatArchetype.Cavalry };
            yield return new object[] { CombatArchetype.HorseArcher };
            yield return new object[] { CombatArchetype.MountedSkirmisher };
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry)]
        [InlineData(CombatArchetype.Cavalry)]
        public void PlayerHero_WithGearSwitchOff_Skips(CombatArchetype role)
        {
            RoleMountFacts facts = Facts(role, Horse("h", 10));
            facts.Horse = Worn();
            facts.IsPlayerHero = true;
            facts.PlayerGearOn = false;

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.PlayerGearOff, d.Reason);
        }

        [Fact]
        public void PlayerHero_WithGearSwitchOn_Moves()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();
            facts.IsPlayerHero = true;
            facts.PlayerGearOn = true;

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);
        }

        [Fact]
        public void Companion_IgnoresGearSwitch()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();
            facts.PlayerGearOn = false;

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);
        }

        [Theory]
        [MemberData(nameof(FootRoles))]
        public void FootRole_WithHorseAndHarness_RemovesBoth(CombatArchetype role)
        {
            RoleMountFacts facts = Facts(role);
            facts.Horse = Worn();
            facts.Harness = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Remove, d.Action);
            Assert.True(d.RemoveHarness);
            Assert.True(d.RemoveHorse);
            Assert.Equal(RoleMountRoster.Main, d.Roster);
            Assert.Equal("unequip HorseHarness, Horse", RoleMountText.DecisionText(d));
        }

        [Fact]
        public void FootRole_HorseOnly_RemovesHorseOnly()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Remove, d.Action);
            Assert.False(d.RemoveHarness);
            Assert.True(d.RemoveHorse);
        }

        [Fact]
        public void FootRole_HarnessWithoutHorse_RemovesHarness()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Bow);
            facts.Harness = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Remove, d.Action);
            Assert.True(d.RemoveHarness);
            Assert.False(d.RemoveHorse);
        }

        [Fact]
        public void FootRole_NothingWorn_Skips()
        {
            RoleMountDecision d = RoleMountRule.Decide(Facts(CombatArchetype.Infantry));

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.NothingWorn, d.Reason);
        }

        [Fact]
        public void FootRole_LockedHorse_IsStillRemoved()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn(locked: true);

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);
        }

        [Fact]
        public void FootRole_QuestHorse_Skips()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn(quest: true);
            facts.Harness = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.QuestItem, d.Reason);
        }

        [Fact]
        public void FootRole_QuestHarness_SkipsSoNoHarnessIsLeftWithoutHorse()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();
            facts.Harness = Worn(quest: true);

            Assert.Equal(RoleMountSkipReason.QuestItem, RoleMountRule.Decide(facts).Reason);
        }

        [Theory]
        [MemberData(nameof(MountedRoles))]
        public void MountedRole_WithHorseWorn_DoesNotRemove(CombatArchetype role)
        {
            RoleMountFacts facts = Facts(role, Horse("horse", 10f));
            facts.Horse = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.AlreadyMounted, d.Reason);
        }

        [Theory]
        [InlineData(CombatArchetype.Undefined)]
        public void UndefinedRole_Skips(CombatArchetype role)
        {
            RoleMountFacts facts = Facts(role);
            facts.Horse = Worn();

            Assert.Equal(RoleMountSkipReason.NoRole, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void McmOff_Skips()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.McmOn = false;
            facts.Horse = Worn();

            Assert.Equal(RoleMountSkipReason.McmOff, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void InBattle_Skips()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.InBattle = true;
            facts.Horse = Worn();

            Assert.Equal(RoleMountSkipReason.InBattle, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void MissionWithoutBattle_SkipsWithItsOwnReason()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.InMission = true;
            facts.Horse = Worn();

            Assert.Equal(RoleMountSkipReason.InMission, RoleMountRule.Decide(facts).Reason);
        }

        [Theory]
        [InlineData(RoleMountTrigger.PassiveDrift)]
        [InlineData(RoleMountTrigger.DailyPass)]
        public void PassiveAndDailyTriggers_NeverMove(RoleMountTrigger trigger)
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Trigger = trigger;
            facts.Horse = Worn();

            Assert.Equal(RoleMountSkipReason.NotATrigger, RoleMountRule.Decide(facts).Reason);
        }

        [Theory]
        [InlineData(RoleMountTrigger.PlayerDetail)]
        [InlineData(RoleMountTrigger.PlayerMuster)]
        [InlineData(RoleMountTrigger.PlayerLegacy)]
        [InlineData(RoleMountTrigger.PlayerAutomatic)]
        public void PlayerTriggers_Move(RoleMountTrigger trigger)
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Trigger = trigger;
            facts.Horse = Worn();

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);
        }

        [Fact]
        public void OwnClanParty_FootRole_KeepsHorseWorn_BecauseVanillaSellsIt()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.PartyKind = AwayPartyKind.OwnClanParty;
            facts.Horse = Worn();

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.OwnPartySellsHorses, d.Reason);
            Assert.Equal(RoleMountRoster.OwnParty, d.Roster);
        }

        [Theory]
        [InlineData(AwayPartyKind.None, RoleMountSkipReason.NoParty)]
        [InlineData(AwayPartyKind.Other, RoleMountSkipReason.NoRoster)]
        public void NoHeroRoster_Skips_ForBothDirections(AwayPartyKind kind, RoleMountSkipReason expected)
        {
            RoleMountFacts foot = Facts(CombatArchetype.Infantry);
            foot.PartyKind = kind;
            foot.Horse = Worn();
            RoleMountFacts ride = Facts(CombatArchetype.Cavalry, Horse("horse", 10f));
            ride.PartyKind = kind;

            Assert.Equal(expected, RoleMountRule.Decide(foot).Reason);
            Assert.Equal(expected, RoleMountRule.Decide(ride).Reason);
        }

        [Fact]
        public void Mounted_PicksBestUsableUnlockedHorseThenBestHarness()
        {
            RoleMountCandidate best = Horse("b_horse", 30f);
            RoleMountCandidate bestHarness = Harness("barding_b", 12f);
            RoleMountFacts facts = Facts(
                CombatArchetype.Cavalry,
                Horse("a_horse", 20f),
                best,
                Horse("c_locked", 99f, locked: true),
                Horse("d_unusable", 98f, usable: false),
                Horse("e_quest", 97f, quest: true),
                Harness("barding_a", 5f),
                bestHarness,
                Harness("barding_locked", 50f, locked: true));

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Equip, d.Action);
            Assert.Same(best, d.Horse);
            Assert.Same(bestHarness, d.Harness);
            Assert.Equal(2, d.SpareHorses);
            Assert.Equal("equip Horse, HorseHarness", RoleMountText.DecisionText(d));
        }

        [Fact]
        public void SpareHorses_CountsUnitsOfUsableUnlockedHorses_NotRows()
        {
            RoleMountDecision d = RoleMountRule.Decide(Facts(
                CombatArchetype.Cavalry,
                Horse("best", 30f, amount: 3),
                Horse("other", 10f, amount: 4),
                Horse("locked", 99f, locked: true, amount: 5),
                Horse("unusable", 98f, usable: false, amount: 6),
                Harness("barding", 5f)));

            Assert.Equal(7, d.SpareHorses);
        }

        [Fact]
        public void Mounted_HarnessOfAnotherFamily_IsNotTaken()
        {
            RoleMountCandidate horse = Horse("horse", 10f, family: 1);
            RoleMountDecision d = RoleMountRule.Decide(Facts(CombatArchetype.Cavalry, horse, Harness("camel_saddle", 50f, family: 2)));

            Assert.Same(horse, d.Horse);
            Assert.Null(d.Harness);
        }

        [Fact]
        public void Mounted_HarnessOfTheHorseFamily_IsTaken_EvenWhenAnotherFamilyHasABetterOne()
        {
            RoleMountCandidate harness = Harness("barding", 5f, family: 1);
            RoleMountDecision d = RoleMountRule.Decide(Facts(
                CombatArchetype.Cavalry,
                Horse("horse", 10f, family: 1),
                Harness("camel_saddle", 50f, family: 2),
                harness));

            Assert.Same(harness, d.Harness);
        }

        [Fact]
        public void Mounted_WornHarnessWithoutHorse_PrefersAHorseOfTheHarnessFamily()
        {
            RoleMountCandidate camel = Horse("camel", 5f, family: 2);
            RoleMountFacts facts = Facts(CombatArchetype.Cavalry, Horse("horse", 30f, family: 1), camel);
            facts.Harness = Worn(family: 2);

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Same(camel, d.Horse);
            Assert.Null(d.Harness);
        }

        [Fact]
        public void Mounted_WornHarnessWithoutMatchingHorse_FallsBackToTheBestHorse()
        {
            RoleMountCandidate horse = Horse("horse", 30f, family: 1);
            RoleMountFacts facts = Facts(CombatArchetype.Cavalry, horse);
            facts.Harness = Worn(family: 2);

            Assert.Same(horse, RoleMountRule.Decide(facts).Horse);
        }

        [Fact]
        public void Foot_StoredHorseWouldMergeIntoAQuestRow_Skips()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn(questTwin: true);

            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.QuestItem, d.Reason);
        }

        [Fact]
        public void Foot_HarnessWouldMergeIntoAQuestRow_BlocksTheWholeMove()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();
            facts.Harness = Worn(questTwin: true);

            Assert.Equal(RoleMountSkipReason.QuestItem, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void Foot_PickedAgain_RemovesAHorseTheHeroWearsEvenFromAFootRole()
        {
            // By design (T-0705): re-picking a foot role is the explicit way to take a hand-placed horse off.
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.OldRole = CombatArchetype.Infantry;
            facts.Horse = Worn();

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);
        }

        [Fact]
        public void MusterStepTrigger_NeverMoves()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Cavalry, Horse("horse", 10f));
            facts.Trigger = RoleMountTrigger.PlayerMusterStep;

            Assert.Equal(RoleMountSkipReason.NotATrigger, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void MusterDone_StepsInBetweenCountNothing_OnlyFinalDiffersFromStartMoves()
        {
            CombatArchetype start = CombatArchetype.Crossbow;
            CombatArchetype[] steps = { CombatArchetype.Cavalry, CombatArchetype.HorseArcher, CombatArchetype.Skirmisher };

            // One decision for the whole sitting: start Crossbow, final Skirmisher.
            Assert.True(RoleMountRule.MovesOnMusterDone(start, steps[steps.Length - 1]));
            Assert.False(RoleMountRule.MovesOnMusterDone(start, CombatArchetype.Crossbow));
            Assert.False(RoleMountRule.MovesOnMusterDone(CombatArchetype.Cavalry, CombatArchetype.Cavalry));

            // An own-party leader: the single move for the final foot role keeps the horse worn, nothing was mounted on the way.
            RoleMountFacts done = Facts(steps[steps.Length - 1], Horse("horse", 10f));
            done.PartyKind = AwayPartyKind.OwnClanParty;
            done.Trigger = RoleMountTrigger.PlayerMuster;
            Assert.Equal(RoleMountAction.Skip, RoleMountRule.Decide(done).Action);
        }

        [Theory]
        [InlineData(CombatArchetype.Crossbow, true, CombatArchetype.Crossbow, true, false)]
        [InlineData(CombatArchetype.Crossbow, true, CombatArchetype.Skirmisher, true, true)]
        [InlineData(CombatArchetype.Infantry, false, CombatArchetype.Infantry, true, true)]
        [InlineData(CombatArchetype.Infantry, false, CombatArchetype.Cavalry, true, true)]
        public void MusterCancel_RestoresWhenRoleOrPinChanged(CombatArchetype start, bool startPinned, CombatArchetype now, bool nowPinned, bool expected)
        {
            Assert.Equal(expected, RoleMountRule.NeedsMusterRoleRestore(start, startPinned, now, nowPinned));
        }

        [Fact]
        public void WarnDecision_IsASkip_ForOwnPartyGovernorPlayerGearOffAndQuestHorse()
        {
            // The daily warning asks the rule as a player click and speaks only for Remove.
            foreach (RoleMountFacts f in new[]
            {
                WarnFacts(kind: AwayPartyKind.OwnClanParty),
                WarnFacts(kind: AwayPartyKind.None),
                WarnFacts(kind: AwayPartyKind.Other),
                WarnFacts(player: true, gearOn: false),
                WarnFacts(questHorse: true),
            })
            {
                Assert.NotEqual(RoleMountAction.Remove, RoleMountRule.Decide(f).Action);
            }

            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(WarnFacts()).Action);
            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(WarnFacts(player: true, gearOn: true)).Action);
        }

        private static RoleMountFacts WarnFacts(AwayPartyKind kind = AwayPartyKind.Main, bool player = false, bool gearOn = false, bool questHorse = false)
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.PartyKind = kind;
            facts.IsPlayerHero = player;
            facts.PlayerGearOn = gearOn;
            facts.Horse = Worn(quest: questHorse);
            return facts;
        }

        [Fact]
        public void Mounted_TieOnValue_IsBrokenByTierThenId()
        {
            RoleMountCandidate lowTier = new RoleMountCandidate(new ItemView("z", ItemCategory.Mount, 10f, 1, null, 0), true, false, false);
            RoleMountCandidate highTier = new RoleMountCandidate(new ItemView("y", ItemCategory.Mount, 10f, 3, null, 0), true, false, false);

            RoleMountDecision d = RoleMountRule.Decide(Facts(CombatArchetype.HorseArcher, lowTier, highTier));

            Assert.Same(highTier, d.Horse);
        }

        [Fact]
        public void Mounted_HorseWithoutHarnessInRoster_EquipsHorseOnly()
        {
            RoleMountDecision d = RoleMountRule.Decide(Facts(CombatArchetype.MountedSkirmisher, Horse("horse", 10f)));

            Assert.Equal(RoleMountAction.Equip, d.Action);
            Assert.Null(d.Harness);
            Assert.Equal("equip Horse", RoleMountText.DecisionText(d));
        }

        [Fact]
        public void Mounted_HarnessOnlyInRoster_NeverEquipsHarnessWithoutHorse()
        {
            RoleMountDecision d = RoleMountRule.Decide(Facts(CombatArchetype.Cavalry, Harness("barding", 10f)));

            Assert.Equal(RoleMountAction.Skip, d.Action);
            Assert.Equal(RoleMountSkipReason.NoUsableHorse, d.Reason);
        }

        [Fact]
        public void Mounted_OnlyLockedUnusableOrQuestHorses_SkipsNoUsableHorse()
        {
            RoleMountDecision d = RoleMountRule.Decide(Facts(
                CombatArchetype.Cavalry,
                Horse("a", 10f, locked: true),
                Horse("b", 10f, usable: false),
                Horse("c", 10f, quest: true)));

            Assert.Equal(RoleMountSkipReason.NoUsableHorse, d.Reason);
            Assert.Equal(0, d.SpareHorses);
        }

        [Fact]
        public void Mounted_NullOrEmptyCandidates_SkipsNoUsableHorse()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Cavalry);
            Assert.Equal(RoleMountSkipReason.NoUsableHorse, RoleMountRule.Decide(facts).Reason);

            facts.Candidates = null;
            Assert.Equal(RoleMountSkipReason.NoUsableHorse, RoleMountRule.Decide(facts).Reason);
        }

        [Fact]
        public void SecondCallAfterRemoval_IsIdempotent()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry);
            facts.Horse = Worn();
            Assert.Equal(RoleMountAction.Remove, RoleMountRule.Decide(facts).Action);

            facts.Horse = default(RoleMountWornFacts);
            Assert.Equal(RoleMountSkipReason.NothingWorn, RoleMountRule.Decide(facts).Reason);
        }

        [Theory]
        [InlineData(true, CombatArchetype.Infantry, true, true)]
        [InlineData(true, CombatArchetype.Bow, true, true)]
        [InlineData(true, CombatArchetype.Crossbow, true, true)]
        [InlineData(true, CombatArchetype.Skirmisher, true, true)]
        [InlineData(true, CombatArchetype.Cavalry, true, false)]
        [InlineData(true, CombatArchetype.Undefined, true, false)]
        [InlineData(true, CombatArchetype.Infantry, false, false)]
        [InlineData(false, CombatArchetype.Infantry, true, false)]
        public void WarnPredicate_NeedsAutoFootRoleAndWornHorse(bool auto, CombatArchetype role, bool horse, bool expected)
        {
            Assert.Equal(expected, RoleMountRule.ShouldWarnFootWithHorse(auto, role, horse));
        }

        [Fact]
        public void IsMountedRole_CoversAllEnumValuesAndNothingIsBothFootAndMounted()
        {
            var mounted = new HashSet<CombatArchetype>
            {
                CombatArchetype.Cavalry, CombatArchetype.HorseArcher, CombatArchetype.MountedSkirmisher,
            };
            var foot = new HashSet<CombatArchetype>
            {
                CombatArchetype.Infantry, CombatArchetype.Bow, CombatArchetype.Crossbow, CombatArchetype.Skirmisher,
            };

            foreach (CombatArchetype role in Enum.GetValues(typeof(CombatArchetype)))
            {
                Assert.Equal(mounted.Contains(role), CombatRoles.IsMountedRole(role));
                Assert.Equal(foot.Contains(role), CombatRoles.IsFootRole(role));
            }
        }

        [Fact]
        public void ProofText_CarriesRolesTriggerSpareHorsesAndRoster()
        {
            RoleMountFacts facts = Facts(CombatArchetype.Infantry, Horse("h1", 1f), Horse("h2", 2f));
            facts.Horse = Worn();
            facts.OldRole = CombatArchetype.Cavalry;
            RoleMountDecision d = RoleMountRule.Decide(facts);

            Assert.Equal("role Infantry (was Cavalry), trigger player-detail, spare horses 2", RoleMountText.Inputs(facts, d));

            facts.McmOn = false;
            RoleMountDecision skip = RoleMountRule.Decide(facts);
            Assert.Equal("skip role-mount Bob: MCM toggle off", RoleMountText.SkipLine("Bob", skip));

            facts.McmOn = true;
            facts.Horse = default(RoleMountWornFacts);
            Assert.Equal(
                "skip role-mount Bob: no horse worn in party inventory (main)",
                RoleMountText.SkipLine("Bob", RoleMountRule.Decide(facts)));
        }
    }
}
