using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Trips;
using Xunit;

namespace CompanionSuite.Tests
{
    public class TripPlannerTests
    {
        private static TownCandidate Town(string id, double days = 1, bool hostile = false, bool besieged = false,
            bool reachable = true, bool market = true, string culture = "empire")
        {
            return new TownCandidate(id, days, hostile, besieged, reachable, market, culture);
        }

        private static TownCandidate Shop(IEnumerable<TownCandidate> c, PartySituation s = null)
        {
            return TripPlanner.ChooseTown(s ?? PartySituation.Free, c, TripPurpose.Shopping, null);
        }

        // ---- AC4: town eligibility ----

        [Fact]
        public void ChooseTown_PicksNearest()
        {
            var r = Shop(new[] { Town("far", 5), Town("near", 2), Town("mid", 3) });
            Assert.Equal("near", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_SkipsHostile()
        {
            var r = Shop(new[] { Town("enemy", 1, hostile: true), Town("friend", 4) });
            Assert.Equal("friend", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_SkipsBesieged()
        {
            var r = Shop(new[] { Town("siege", 1, besieged: true), Town("calm", 4) });
            Assert.Equal("calm", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_SkipsUnreachable()
        {
            var r = Shop(new[] { Town("island", 1, reachable: false), Town("land", 4) });
            Assert.Equal("land", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_OnlyIneligible_ReturnsNull()
        {
            var r = Shop(new[] { Town("a", hostile: true), Town("b", besieged: true), Town("c", reachable: false) });
            Assert.Null(r);
        }

        [Fact]
        public void ChooseTown_EmptyOrNullCandidates_ReturnsNull()
        {
            Assert.Null(Shop(new TownCandidate[0]));
            Assert.Null(Shop(null));
        }

        [Fact]
        public void ChooseTown_Shopping_RequiresMarket()
        {
            var r = Shop(new[] { Town("nomarket", 1, market: false), Town("market", 3) });
            Assert.Equal("market", r.SettlementId);
        }

        // ---- AC4: no start while in army/battle/siege ----

        [Fact]
        public void ChooseTown_InArmy_ReturnsNull()
        {
            Assert.Null(Shop(new[] { Town("a") }, new PartySituation(true, false, false)));
        }

        [Fact]
        public void ChooseTown_InBattle_ReturnsNull()
        {
            Assert.Null(Shop(new[] { Town("a") }, new PartySituation(false, true, false)));
        }

        [Fact]
        public void ChooseTown_InSiege_ReturnsNull()
        {
            Assert.Null(Shop(new[] { Town("a") }, new PartySituation(false, false, true)));
        }

        // ---- recruitment culture filter ----

        [Fact]
        public void ChooseTown_Recruitment_FiltersByCulture()
        {
            var towns = new[] { Town("e", 1, culture: "empire"), Town("v", 3, culture: "vlandia") };
            var r = TripPlanner.ChooseTown(PartySituation.Free, towns, TripPurpose.Recruitment, "vlandia");
            Assert.Equal("v", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_Recruitment_NoMatchingCulture_ReturnsNull()
        {
            var r = TripPlanner.ChooseTown(PartySituation.Free, new[] { Town("e", culture: "empire") },
                TripPurpose.Recruitment, "battania");
            Assert.Null(r);
        }

        [Fact]
        public void ChooseTown_Recruitment_StillSkipsHostile()
        {
            var towns = new[] { Town("v1", 1, hostile: true, culture: "vlandia"), Town("v2", 5, culture: "vlandia") };
            var r = TripPlanner.ChooseTown(PartySituation.Free, towns, TripPurpose.Recruitment, "vlandia");
            Assert.Equal("v2", r.SettlementId);
        }

        [Fact]
        public void ChooseTown_Recruitment_DoesNotRequireMarket()
        {
            var r = TripPlanner.ChooseTown(PartySituation.Free, new[] { Town("v", market: false, culture: "vlandia") },
                TripPurpose.Recruitment, "vlandia");
            Assert.Equal("v", r.SettlementId);
        }

        // ---- determinism ----

        [Fact]
        public void ChooseTown_Tie_BrokenByOrdinalId_RegardlessOfOrder()
        {
            var a = Town("b_town", 2);
            var b = Town("a_town", 2);
            Assert.Equal("a_town", Shop(new[] { a, b }).SettlementId);
            Assert.Equal("a_town", Shop(new[] { b, a }).SettlementId);
        }

        [Fact]
        public void ChooseTown_SameInputTwice_SameResult()
        {
            var towns = new[] { Town("x", 3), Town("y", 3), Town("z", 1) };
            Assert.Equal(Shop(towns).SettlementId, Shop(towns.Reverse().ToArray()).SettlementId);
        }

        // ---- automatic trigger ----

        private static bool Auto(TripSettings s = null, int days = 14, int budget = 3000,
            PartySituation sit = null, bool active = false)
        {
            return TripPlanner.ShouldStartAutomaticTrip(s ?? new TripSettings(), days, budget,
                sit ?? PartySituation.Free, active);
        }

        // ---- V3: no automatic trip from inside a town; stable per-hero stagger ----

        [Fact]
        public void Auto_PartyInsideTown_DoesNotStart()
        {
            Assert.False(Auto(sit: new PartySituation(false, false, false, true)));
            Assert.True(Auto(sit: new PartySituation(false, false, false, false)));
        }

        [Fact]
        public void ManualTravel_InsideTown_IsStillAllowed()
        {
            Assert.True(new PartySituation(false, false, false, true).MayTravel);
            Assert.NotNull(Shop(new[] { Town("here") }, new PartySituation(false, false, false, true)));
        }

        // FNV-1a (32 bit) pinned: a different hash would reshuffle every saved clock and is not stable across runs.
        [Theory]
        [InlineData("a", 0)]
        [InlineData("Hero_1", 1)]
        [InlineData("lord_1_2", 3)]
        [InlineData("", 1)]
        public void JitterDays_IsPinnedAndInRange(string id, int expected)
        {
            Assert.Equal(expected, TripPlanner.JitterDays(id));
            Assert.InRange(TripPlanner.JitterDays(id), 0, TripPlanner.MaxJitterDays);
        }

        [Fact]
        public void JitterDays_Null_IsSameAsEmpty()
        {
            Assert.Equal(TripPlanner.JitterDays(string.Empty), TripPlanner.JitterDays(null));
        }

        [Fact]
        public void JitterDays_SpreadsAcrossAllFourValues()
        {
            var seen = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < 200; i++)
            {
                seen.Add(TripPlanner.JitterDays("Hero_" + i));
            }

            Assert.Equal(4, seen.Count);
        }

        [Fact]
        public void ClockStartDay_IsNowPlusJitter()
        {
            Assert.Equal(500 + TripPlanner.JitterDays("lord_9"), TripPlanner.ClockStartDay("lord_9", 500));
        }

        [Fact]
        public void Settings_Defaults_MatchSpec()
        {
            var s = new TripSettings();
            Assert.True(s.AutomaticShoppingTrips);
            Assert.Equal(14, s.DaysWithoutPurchaseBeforeTrip);
            Assert.Equal(3000, s.MinimumTripBudget);
            Assert.Equal(10, s.MaxTripDays);
        }

        [Fact]
        public void Auto_AtThresholds_Starts()
        {
            Assert.True(Auto(days: 14, budget: 3000));
        }

        [Fact]
        public void Auto_OneDayBelow_DoesNotStart()
        {
            Assert.False(Auto(days: 13));
        }

        [Fact]
        public void Auto_BudgetBelowMinimum_DoesNotStart()
        {
            Assert.False(Auto(budget: 2999));
        }

        [Fact]
        public void Auto_WellAboveThresholds_Starts()
        {
            Assert.True(Auto(days: 60, budget: 50000));
        }

        [Fact]
        public void Auto_SwitchOff_DoesNotStart()
        {
            Assert.False(Auto(new TripSettings { AutomaticShoppingTrips = false }, days: 99, budget: 99999));
        }

        [Fact]
        public void Auto_ActiveTrip_DoesNotStart()
        {
            Assert.False(Auto(active: true, days: 99, budget: 99999));
        }

        [Fact]
        public void Auto_CustomThresholds_AreRespected()
        {
            var s = new TripSettings { DaysWithoutPurchaseBeforeTrip = 3, MinimumTripBudget = 100 };
            Assert.True(Auto(s, days: 3, budget: 100));
            Assert.False(Auto(s, days: 2, budget: 100));
        }

        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        public void Auto_ArmyBattleOrSiege_DoesNotStart(bool army, bool battle, bool siege)
        {
            Assert.False(Auto(sit: new PartySituation(army, battle, siege), days: 99, budget: 99999));
        }

        // ---- recruitment trips (M2c) ----

        private static bool Recruit(int days = 7, bool deficit = true, PartySituation sit = null, bool active = false, TripSettings s = null)
        {
            return TripPlanner.ShouldStartRecruitmentTrip(s ?? new TripSettings(), deficit, days, sit ?? PartySituation.Free, active);
        }

        [Fact]
        public void Recruit_DefaultsAreOnAndSevenDays()
        {
            var s = new TripSettings();
            Assert.True(s.AutomaticRecruitmentTrips);
            Assert.Equal(7, s.DaysWithoutRecruitBeforeTrip);
        }

        [Theory]
        [InlineData(6, false)]
        [InlineData(7, true)]
        [InlineData(30, true)]
        public void Recruit_ThresholdIsInclusive(int days, bool expected)
        {
            Assert.Equal(expected, Recruit(days: days));
        }

        [Fact]
        public void Recruit_UsesConfiguredDays()
        {
            var s = new TripSettings { DaysWithoutRecruitBeforeTrip = 3 };
            Assert.True(Recruit(days: 3, s: s));
            Assert.False(Recruit(days: 2, s: s));
        }

        [Fact]
        public void Recruit_SwitchOff_DoesNotStart()
        {
            Assert.False(Recruit(days: 99, s: new TripSettings { AutomaticRecruitmentTrips = false }));
        }

        [Fact]
        public void Recruit_ShoppingSwitchIsIndependent()
        {
            Assert.True(Recruit(days: 99, s: new TripSettings { AutomaticShoppingTrips = false }));
        }

        [Fact]
        public void Recruit_NoDeficit_DoesNotStart()
        {
            Assert.False(Recruit(days: 99, deficit: false));
        }

        [Fact]
        public void Recruit_ActiveTrip_DoesNotStart()
        {
            Assert.False(Recruit(days: 99, active: true));
        }

        [Fact]
        public void Recruit_InsideSettlement_DoesNotStart()
        {
            Assert.False(Recruit(days: 99, sit: new PartySituation(false, false, false, inTown: true)));
        }

        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        public void Recruit_ArmyBattleOrSiege_DoesNotStart(bool army, bool battle, bool siege)
        {
            Assert.False(Recruit(days: 99, sit: new PartySituation(army, battle, siege)));
        }

        [Fact]
        public void Recruit_NullArguments_DoNotStart()
        {
            Assert.False(TripPlanner.ShouldStartRecruitmentTrip(null, true, 99, PartySituation.Free, false));
            Assert.False(TripPlanner.ShouldStartRecruitmentTrip(new TripSettings(), true, 99, null, false));
        }

        [Fact]
        public void RecruitClock_NoDeficit_StopsTheClock()
        {
            Assert.Equal(0, TripPlanner.AdvanceRecruitClock(120, false, 130));
        }

        [Fact]
        public void RecruitClock_FirstDeficitPass_StartsToday()
        {
            Assert.Equal(130, TripPlanner.AdvanceRecruitClock(0, true, 130));
        }

        [Fact]
        public void RecruitClock_RunningClock_IsKept()
        {
            Assert.Equal(120, TripPlanner.AdvanceRecruitClock(120, true, 130));
        }

        [Fact]
        public void RecruitClock_AStaleClockIsStoppedWhileNothingIsWanted_AndStartsFreshAfterwards()
        {
            // Skipped passes (no plan, switch off, no gold, full, starving) feed "not wanted": the old start day must not survive.
            double stopped = TripPlanner.AdvanceRecruitClock(100, false, 120);
            Assert.Equal(0, stopped);

            // The first pass that wants a trip again starts the clock today; it is never due on that pass.
            double restarted = TripPlanner.AdvanceRecruitClock(stopped, true, 130);
            Assert.Equal(130, restarted);
            Assert.False(TripPlanner.ShouldStartRecruitmentTrip(new TripSettings(), true, (int)(130 - restarted), new PartySituation(false, false, false), false));
        }

        [Theory]
        [InlineData(true, 10, 20, 100, false, true)]
        [InlineData(false, 10, 20, 100, false, false)] // no deficit
        [InlineData(true, 20, 20, 100, false, false)] // full
        [InlineData(true, 25, 20, 100, false, false)] // over the limit
        [InlineData(true, 10, 20, 0, false, false)] // no gold
        [InlineData(true, 10, 20, 100, true, false)] // starving
        public void RecruitTripWanted_NeedsDeficitRoomGoldAndFood(bool deficit, int size, int limit, int gold, bool starving, bool expected)
        {
            Assert.Equal(expected, TripPlanner.RecruitTripWanted(deficit, size, limit, gold, starving));
        }

        [Theory]
        [InlineData(TripPurpose.Shopping, 50, 60, 60)]
        [InlineData(TripPurpose.Recruitment, 50, 60, 50)] // a recruitment trip start is no purchase day
        [InlineData(TripPurpose.Shopping, 70, 60, 70)]
        public void ShoppingReferenceDay_CountsOnlyShoppingTripStarts(TripPurpose purpose, double last, double started, double expected)
        {
            Assert.Equal(expected, TripPlanner.ShoppingReferenceDay(last, started, purpose));
        }

        [Fact]
        public void Recruit_PicksTownOfPlanCulture()
        {
            var towns = new[] { Town("near_vlandia", 1, culture: "vlandia"), Town("far_empire", 4, culture: "empire") };
            var r = TripPlanner.ChooseTown(PartySituation.Free, towns, TripPurpose.Recruitment, "empire");
            Assert.Equal("far_empire", r.SettlementId);
        }
    }
}
