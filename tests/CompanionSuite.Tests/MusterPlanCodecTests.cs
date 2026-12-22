using System.Collections.Generic;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class MusterPlanCodecTests
    {
        private static MusterPlan Plan(params object[] pairs)
        {
            var list = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < pairs.Length; i += 2)
            {
                list.Add(new KeyValuePair<string, int>((string)pairs[i], (int)pairs[i + 1]));
            }
            return new MusterPlan("empire", list);
        }

        [Fact]
        public void Encode_UsesOrdinalIdOrder()
        {
            Assert.Equal("a=2;b=10", MusterPlanCodec.EncodeTargets(Plan("b", 10, "a", 2)));
        }

        [Fact]
        public void Encode_NullOrEmptyPlan_IsEmpty()
        {
            Assert.Equal(string.Empty, MusterPlanCodec.EncodeTargets(null));
            Assert.Equal(string.Empty, MusterPlanCodec.EncodeTargets(Plan()));
        }

        [Fact]
        public void RoundTrip_KeepsCultureAndTargets()
        {
            var plan = MusterPlanCodec.Decode("empire", MusterPlanCodec.EncodeTargets(Plan("x", 5, "y", 7)), null);
            Assert.Equal("empire", plan.CultureId);
            Assert.Equal(5, plan.GetTarget("x"));
            Assert.Equal(7, plan.GetTarget("y"));
        }

        [Fact]
        public void Decode_DropsUnknownTroops()
        {
            var plan = MusterPlanCodec.Decode("empire", "x=5;gone=3", id => id == "x");
            Assert.Equal(5, plan.GetTarget("x"));
            Assert.Equal(0, plan.GetTarget("gone"));
        }

        [Theory]
        [InlineData("x=0")]
        [InlineData("x=-1")]
        [InlineData("x")]
        [InlineData("x=1;x=2")]
        [InlineData("=3")]
        public void Decode_MalformedTargets_GivesEmptyPlan(string text)
        {
            var plan = MusterPlanCodec.Decode("empire", text, null);
            Assert.True(plan.IsEmpty);
            Assert.Equal("empire", plan.CultureId);
        }

        [Fact]
        public void Decode_NullOrEmptyTargets_GivesEmptyPlan()
        {
            Assert.True(MusterPlanCodec.Decode("empire", null, null).IsEmpty);
            Assert.True(MusterPlanCodec.Decode("empire", "", null).IsEmpty);
        }

        [Fact]
        public void KeepUnknownTargets_SameCulture_KeepsStoredIdsTheTreeDoesNotKnow()
        {
            MusterPlan edited = Plan("a", 5);
            MusterPlan stored = Plan("a", 2, "gone", 7, "b", 3);

            MusterPlan merged = MusterPlanCodec.KeepUnknownTargets(edited, stored, id => id == "a" || id == "b");

            Assert.Equal("a=5;gone=7", MusterPlanCodec.EncodeTargets(merged));
            Assert.Equal("empire", merged.CultureId);
        }

        [Fact]
        public void KeepUnknownTargets_OtherCulture_DropsThem()
        {
            MusterPlan edited = new MusterPlan("vlandia", new[] { new KeyValuePair<string, int>("a", 5) });
            MusterPlan stored = Plan("gone", 7);

            MusterPlan merged = MusterPlanCodec.KeepUnknownTargets(edited, stored, id => id == "a");

            Assert.Equal("a=5", MusterPlanCodec.EncodeTargets(merged));
        }

        [Fact]
        public void KeepUnknownTargets_NullStored_ReturnsEditedUnchanged()
        {
            MusterPlan edited = Plan("a", 5);

            Assert.Same(edited, MusterPlanCodec.KeepUnknownTargets(edited, null, id => true));
        }

        [Fact]
        public void WithPlan_SetsPerTroopModeAndKeepsSharesOfTheExistingEntry()
        {
            var existing = new StoredPlanFields { Version = 1, CultureId = "old", Targets = "x=1", Mode = 1, Shares = "Infantry=50;Ranged=50" };

            StoredPlanFields result = MusterPlanCodec.WithPlan(existing, Plan("a", 2), 3);

            Assert.Equal(3, result.Version);
            Assert.Equal("empire", result.CultureId);
            Assert.Equal("a=2", result.Targets);
            Assert.Equal(0, result.Mode);
            Assert.Equal("Infantry=50;Ranged=50", result.Shares);
        }

        [Fact]
        public void WithPlan_NoExistingEntry_UsesPerTroopDefaults()
        {
            StoredPlanFields result = MusterPlanCodec.WithPlan(null, Plan("a", 2), 1);

            Assert.Equal(0, result.Mode);
            Assert.Equal(string.Empty, result.Shares);
            Assert.Equal("a=2", result.Targets);
        }
    }
}
