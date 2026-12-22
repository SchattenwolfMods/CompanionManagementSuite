using System.Collections.Generic;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class MusterPlanCodecSharesTests
    {
        private static MusterPlan Plan(string culture, params object[] pairs)
        {
            var list = new List<KeyValuePair<string, int>>();
            for (int i = 0; i < pairs.Length; i += 2)
            {
                list.Add(new KeyValuePair<string, int>((string)pairs[i], (int)pairs[i + 1]));
            }
            return new MusterPlan(culture, list);
        }

        [Fact]
        public void WithPlan_SetsModeZero_AndKeepsSharesText()
        {
            var existing = new StoredPlanFields { Version = 1, CultureId = "empire", Targets = "a=1", Mode = 1, Shares = "Infantry=50" };

            StoredPlanFields stored = MusterPlanCodec.WithPlan(existing, Plan("vlandia", "x", 4), 1);

            Assert.Equal(0, stored.Mode);
            Assert.Equal("Infantry=50", stored.Shares);
            Assert.Equal("vlandia", stored.CultureId);
            Assert.Equal("x=4", stored.Targets);
            Assert.Equal(1, existing.Mode); // input untouched
        }

        [Fact]
        public void WithPlan_WithoutExisting_IsModeZeroAndEmptyShares()
        {
            StoredPlanFields stored = MusterPlanCodec.WithPlan(null, Plan("empire", "x", 1), 1);
            Assert.Equal(0, stored.Mode);
            Assert.Equal(string.Empty, stored.Shares);
        }

        [Fact]
        public void WithShares_SetsModeOne_SharesAndSnapshot()
        {
            var existing = new StoredPlanFields { Version = 1, CultureId = "empire", Targets = "old=9", Mode = 0, Shares = string.Empty };

            StoredPlanFields stored = MusterPlanCodec.WithShares(existing, "battania", "Infantry=40;Cavalry=60",
                Plan("battania", "b_inf_a", 20, "b_cav_a", 30), 1);

            Assert.Equal(1, stored.Mode);
            Assert.Equal("battania", stored.CultureId);
            Assert.Equal("Infantry=40;Cavalry=60", stored.Shares);
            Assert.Equal("b_cav_a=30;b_inf_a=20", stored.Targets);
            Assert.Equal(1, stored.Version);
            Assert.Equal("old=9", existing.Targets); // input untouched
        }

        [Fact]
        public void WithShares_NullArguments_GiveEmptyFields()
        {
            StoredPlanFields stored = MusterPlanCodec.WithShares(null, null, null, null, 1);
            Assert.Equal(1, stored.Mode);
            Assert.Equal(string.Empty, stored.CultureId);
            Assert.Equal(string.Empty, stored.Shares);
            Assert.Equal(string.Empty, stored.Targets);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        [InlineData(-1, false)]
        public void UnknownModeValue_ReadsAsPerTroop(int mode, bool expectedShares)
        {
            Assert.Equal(expectedShares, MusterPlanCodec.IsSharesMode(new StoredPlanFields { Mode = mode }));
        }

        [Fact]
        public void IsSharesMode_NullIsFalse()
        {
            Assert.False(MusterPlanCodec.IsSharesMode(null));
        }
    }
}
