using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>T-0692: the save repair finds focus/attribute points booked on keys of an earlier game.</summary>
    public class T0692FocusRepairTests
    {
        // Stand-in for a game object: identity is the reference, the id is shared across "games".
        private sealed class Key
        {
            public Key(string id) { Id = id; }

            public string Id { get; }
        }

        private static readonly ISet<string> Own = new HashSet<string> { "Riding", "OneHanded" };

        private static OrphanKeyPlan<Key> Plan(Dictionary<Key, int> dict, params Key[] registered)
        {
            return OrphanKeyRepair.Plan(dict, k => k.Id, id => registered.FirstOrDefault(r => r.Id == id), Own);
        }

        private static void Apply(Dictionary<Key, int> dict, OrphanKeyPlan<Key> plan)
        {
            foreach (OrphanEntry<Key> orphan in plan.Orphans)
            {
                dict.Remove(orphan.Key);
            }
        }

        [Fact]
        public void StaleKeyNextToRegisteredKey_RefundsOnlyTheStaleValue()
        {
            var live = new Key("Riding");
            var stale = new Key("Riding");
            var dict = new Dictionary<Key, int> { { live, 3 }, { stale, 2 } };

            OrphanKeyPlan<Key> plan = Plan(dict, live);

            Assert.False(plan.Skipped);
            Assert.Equal(2, plan.Refund);
            Assert.Single(plan.Orphans);
            Assert.Same(stale, plan.Orphans[0].Key);
            Assert.Equal("Riding", plan.Orphans[0].Id);
        }

        [Fact]
        public void AfterApplying_PlanningAgainFindsNothing()
        {
            var live = new Key("Riding");
            var dict = new Dictionary<Key, int> { { live, 3 }, { new Key("Riding"), 2 }, { new Key("OneHanded"), 1 } };
            var liveOne = new Key("OneHanded");

            OrphanKeyPlan<Key> first = Plan(dict, live, liveOne);
            Apply(dict, first);
            OrphanKeyPlan<Key> second = Plan(dict, live, liveOne);

            Assert.Equal(3, first.Refund);
            Assert.False(second.Skipped);
            Assert.Empty(second.Orphans);
            Assert.Equal(0, second.Refund);
            Assert.Single(dict);
        }

        [Fact]
        public void OnlyRegisteredKeys_NothingToRepairAndNoSkip()
        {
            var live = new Key("Riding");
            OrphanKeyPlan<Key> plan = Plan(new Dictionary<Key, int> { { live, 2 } }, live);

            Assert.False(plan.Skipped);
            Assert.Empty(plan.Orphans);
            Assert.Equal(0, plan.Refund);
        }

        [Fact]
        public void OrphanWithoutRegisteredObject_Skips()
        {
            var stale = new Key("Riding");
            OrphanKeyPlan<Key> plan = Plan(new Dictionary<Key, int> { { stale, 2 } });

            Assert.True(plan.Skipped);
            Assert.Empty(plan.Orphans);
            Assert.Contains("Riding", plan.SkipReason);
        }

        [Fact]
        public void UnknownForeignKeyThatIsNotRegistered_Skips()
        {
            var live = new Key("Riding");
            var foreign = new Key("Sailing");
            var stale = new Key("Riding");
            OrphanKeyPlan<Key> plan = Plan(new Dictionary<Key, int> { { live, 1 }, { stale, 2 }, { foreign, 4 } }, live);

            Assert.True(plan.Skipped);
            Assert.Contains("Sailing", plan.SkipReason);
        }

        [Fact]
        public void ForeignKeyThatIsTheRegisteredObject_IsIgnored()
        {
            var live = new Key("Riding");
            var foreign = new Key("Sailing");
            var stale = new Key("Riding");
            OrphanKeyPlan<Key> plan = Plan(new Dictionary<Key, int> { { live, 1 }, { stale, 2 }, { foreign, 4 } }, live, foreign);

            Assert.False(plan.Skipped);
            Assert.Equal(2, plan.Refund);
            Assert.Same(stale, plan.Orphans.Single().Key);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void NonPositiveOrphanValue_Skips(int value)
        {
            var live = new Key("Riding");
            var stale = new Key("Riding");
            OrphanKeyPlan<Key> plan = Plan(new Dictionary<Key, int> { { live, 1 }, { stale, value } }, live);

            Assert.True(plan.Skipped);
            Assert.Empty(plan.Orphans);
        }

        [Fact]
        public void SeveralOrphansWithTheSameId_RefundsAreSummed()
        {
            var live = new Key("Riding");
            var dict = new Dictionary<Key, int> { { live, 1 }, { new Key("Riding"), 2 }, { new Key("Riding"), 3 } };

            OrphanKeyPlan<Key> plan = Plan(dict, live);

            Assert.Equal(2, plan.Orphans.Count);
            Assert.Equal(5, plan.Refund);
        }

        [Fact]
        public void NullKey_Skips_NeverRefunds()
        {
            var entries = new List<KeyValuePair<Key, int>>
            {
                new KeyValuePair<Key, int>(null, 4),
                new KeyValuePair<Key, int>(new Key("Riding"), 2),
            };

            OrphanKeyPlan<Key> plan = OrphanKeyRepair.Plan(entries, k => k.Id, id => null, Own);

            Assert.True(plan.Skipped);
            Assert.Equal("null key", plan.SkipReason);
            Assert.Equal(0, plan.Refund);
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void EmptyStringId_Skips_NeverRefunds(string id)
        {
            var live = new Key("Riding");
            var dict = new Dictionary<Key, int> { { live, 3 }, { new Key(id), 2 } };

            OrphanKeyPlan<Key> plan = Plan(dict, live);

            Assert.True(plan.Skipped);
            Assert.Empty(plan.Orphans);
            Assert.Equal(0, plan.Refund);
        }
    }
}
