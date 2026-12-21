using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class RecruitBuyListTests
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

        private static VolunteerOffer Offer(string troop, int index = 0, int cost = 100, int wage = 5, bool alive = true, int max = 6, string notable = "n1")
        {
            return new VolunteerOffer(notable, alive, index, max, troop, cost, wage);
        }

        private static RecruitPartyState State(long gold = 100000, long wage = 1000, int members = 10, int limit = 50, bool exceeded = false)
        {
            return new RecruitPartyState(gold, wage, members, limit, exceeded);
        }

        private static RecruitBuyResult Decide(MusterPlan plan, IReadOnlyDictionary<string, int> current, VolunteerOffer[] offers, RecruitPartyState state)
        {
            return RecruitBuyList.Decide(Planner, plan, current, offers, state);
        }

        private static string[] Ids(RecruitBuyResult r)
        {
            return r.Buy.Select(o => o.TroopId).ToArray();
        }

        [Fact]
        public void BuysOnlyPlannedPathTroops_InOfferedOrder()
        {
            var offers = new[] { Offer("hrecruit", 0), Offer("recruit", 1), Offer("mergeU1", 2), Offer("recruit", 3) };
            var r = Decide(Plan("guard", 2), Party(), offers, State());
            Assert.Equal(new[] { "recruit", "recruit" }, Ids(r));
            Assert.Equal(new[] { 1, 3 }, r.Buy.Select(o => o.Index).ToArray());
            Assert.Empty(r.Skipped);
        }

        [Fact]
        public void NoPlannedTroopOffered_BuysNothing()
        {
            var r = Decide(Plan("guard", 3), Party(), new[] { Offer("hrecruit"), Offer("rider", 1) }, State());
            Assert.Empty(r.Buy);
            Assert.Empty(r.Skipped);
            Assert.Equal(0, r.Picks);
            Assert.Equal(2, r.EligibleOffers);
        }

        [Fact]
        public void EmptyOrMissingPlan_BuysNothing()
        {
            Assert.Empty(Decide(Plan(), Party(), new[] { Offer("recruit") }, State()).Buy);
            Assert.Empty(Decide(null, Party(), new[] { Offer("recruit") }, State()).Buy);
            Assert.Empty(RecruitBuyList.Decide(null, Plan("guard", 1), Party(), new[] { Offer("recruit") }, State()).Buy);
        }

        [Fact]
        public void StopsAtDeficit()
        {
            var r = Decide(Plan("guard", 2), Party("guard", 1), new[] { Offer("recruit", 0), Offer("recruit", 1), Offer("recruit", 2) }, State());
            Assert.Single(r.Buy);
        }

        [Fact]
        public void DeadNotable_IsNotOffered()
        {
            var r = Decide(Plan("guard", 2), Party(), new[] { Offer("recruit", 0, alive: false), Offer("recruit", 1) }, State());
            Assert.Equal(new[] { 1 }, r.Buy.Select(o => o.Index).ToArray());
            Assert.Equal(1, r.EligibleOffers);
        }

        [Fact]
        public void SlotAtOrAboveBaseMaxIndex_IsNotOffered()
        {
            var r = Decide(Plan("guard", 3), Party(), new[] { Offer("recruit", 2, max: 2), Offer("recruit", 1, max: 2), Offer("recruit", 5, max: 0) }, State());
            Assert.Equal(new[] { 1 }, r.Buy.Select(o => o.Index).ToArray());
        }

        [Fact]
        public void PartyAtSizeLimit_BuysNothing_WithReason()
        {
            var r = Decide(Plan("guard", 2), Party(), new[] { Offer("recruit") }, State(members: 50, limit: 50));
            Assert.Empty(r.Buy);
            Assert.Equal(RecruitBuyList.ReasonSize, r.Skipped.Single().Reason);
        }

        [Fact]
        public void OneBelowSizeLimit_BuysExactlyOne()
        {
            var r = Decide(Plan("guard", 5), Party(), new[] { Offer("recruit", 0), Offer("recruit", 1) }, State(members: 49, limit: 50));
            Assert.Single(r.Buy);
            Assert.Equal(RecruitBuyList.ReasonSize, r.Skipped.Single().Reason);
        }

        [Fact]
        public void WageLimitExceeded_BuysNothing_WithReason()
        {
            var r = Decide(Plan("guard", 2), Party(), new[] { Offer("recruit") }, State(exceeded: true));
            Assert.Empty(r.Buy);
            Assert.Equal(RecruitBuyList.ReasonWageLimit, r.Skipped.Single().Reason);
        }

        [Fact]
        public void Gold_MustExceedCost_Strictly()
        {
            var equal = Decide(Plan("guard", 1), Party(), new[] { Offer("recruit", cost: 100) }, State(gold: 100));
            Assert.Empty(equal.Buy);
            Assert.Equal(RecruitBuyList.ReasonGold, equal.Skipped.Single().Reason);

            var more = Decide(Plan("guard", 1), Party(), new[] { Offer("recruit", cost: 100) }, State(gold: 101));
            Assert.Single(more.Buy);
        }

        [Fact]
        public void WageBudget_MayEqualWage()
        {
            var equal = Decide(Plan("guard", 1), Party(), new[] { Offer("recruit", wage: 5) }, State(wage: 5));
            Assert.Single(equal.Buy);

            var less = Decide(Plan("guard", 1), Party(), new[] { Offer("recruit", wage: 5) }, State(wage: 4));
            Assert.Empty(less.Buy);
            Assert.Equal(RecruitBuyList.ReasonWageBudget, less.Skipped.Single().Reason);
        }

        [Fact]
        public void RunningGold_IsDepletedAfterEachBuy()
        {
            // 250 gold, cost 100 each, strict: first (250>100) and second (150>100) fit, third (50) does not.
            var offers = new[] { Offer("recruit", 0, cost: 100), Offer("recruit", 1, cost: 100), Offer("recruit", 2, cost: 100) };
            var r = Decide(Plan("guard", 5), Party(), offers, State(gold: 250));
            Assert.Equal(new[] { 0, 1 }, r.Buy.Select(o => o.Index).ToArray());
            Assert.Equal(new[] { 2 }, r.Skipped.Select(s => s.Offer.Index).ToArray());
            Assert.Equal(RecruitBuyList.ReasonGold, r.Skipped[0].Reason);
        }

        [Fact]
        public void RunningWageBudget_IsDepletedAfterEachBuy()
        {
            var offers = new[] { Offer("recruit", 0, wage: 6), Offer("recruit", 1, wage: 6), Offer("recruit", 2, wage: 6) };
            var r = Decide(Plan("guard", 5), Party(), offers, State(wage: 13));
            Assert.Equal(2, r.Buy.Count);
            Assert.Equal(RecruitBuyList.ReasonWageBudget, r.Skipped.Single().Reason);
        }

        [Fact]
        public void RunningMembers_GrowAfterEachBuy()
        {
            var offers = new[] { Offer("recruit", 0), Offer("recruit", 1), Offer("recruit", 2) };
            var r = Decide(Plan("guard", 5), Party(), offers, State(members: 8, limit: 10));
            Assert.Equal(2, r.Buy.Count);
            Assert.Equal(RecruitBuyList.ReasonSize, r.Skipped.Single().Reason);
        }

        [Fact]
        public void UnaffordablePick_DoesNotBlockALaterAffordableOne()
        {
            var offers = new[] { Offer("recruit", 0, cost: 900), Offer("recruit", 1, cost: 50) };
            var r = Decide(Plan("guard", 1), Party(), offers, State(gold: 100));
            Assert.Equal(new[] { 1 }, r.Buy.Select(o => o.Index).ToArray());
            Assert.Equal(new[] { 0 }, r.Skipped.Select(s => s.Offer.Index).ToArray());
            Assert.Equal(RecruitBuyList.ReasonGold, r.Skipped[0].Reason);
        }

        [Fact]
        public void SkipReason_IsTheFirstFailedCheck()
        {
            var r = Decide(Plan("guard", 1), Party(), new[] { Offer("recruit", cost: 1000, wage: 99) }, State(gold: 1, wage: 1, members: 50, limit: 50, exceeded: true));
            Assert.Equal(RecruitBuyList.ReasonSize, r.Skipped.Single().Reason);
        }

        [Fact]
        public void PicksFromSeveralNotables_KeepNotableAndSlot()
        {
            var offers = new[] { Offer("hrecruit", 0, notable: "a"), Offer("recruit", 1, notable: "a"), Offer("recruit", 0, notable: "b") };
            var r = Decide(Plan("guard", 2), Party(), offers, State());
            Assert.Equal(new[] { "a", "b" }, r.Buy.Select(o => o.NotableId).ToArray());
            Assert.Equal(new[] { 1, 0 }, r.Buy.Select(o => o.Index).ToArray());
        }
    }
}
