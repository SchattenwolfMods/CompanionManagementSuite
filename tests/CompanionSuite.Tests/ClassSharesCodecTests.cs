using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ClassSharesCodecTests
    {
        private static ClassShares Shares(int inf, int rng, int cav, int ha)
        {
            return new ClassShares(new[]
            {
                new KeyValuePair<TroopClass, int>(TroopClass.Infantry, inf),
                new KeyValuePair<TroopClass, int>(TroopClass.Ranged, rng),
                new KeyValuePair<TroopClass, int>(TroopClass.Cavalry, cav),
                new KeyValuePair<TroopClass, int>(TroopClass.HorseArcher, ha)
            });
        }

        [Fact]
        public void Encode_UsesFixedOrderAndOmitsZeroWeights()
        {
            Assert.Equal("Infantry=50;Cavalry=20;HorseArcher=5", ClassSharesCodec.Encode(Shares(50, 0, 20, 5)));
            Assert.Equal(string.Empty, ClassSharesCodec.Encode(Shares(0, 0, 0, 0)));
            Assert.Equal(string.Empty, ClassSharesCodec.Encode(null));
        }

        [Fact]
        public void RoundTrip_KeepsWeights()
        {
            ClassShares back = ClassSharesCodec.Decode(ClassSharesCodec.Encode(Shares(50, 30, 20, 1)));
            Assert.True(back.SameAs(Shares(50, 30, 20, 1)));
        }

        [Fact]
        public void Decode_EntryOrderInTextDoesNotMatter()
        {
            Assert.Equal("Infantry=1;Ranged=2", ClassSharesCodec.Encode(ClassSharesCodec.Decode("Ranged=2;Infantry=1")));
        }

        [Fact]
        public void Decode_EmptyOrNull_IsEmpty()
        {
            Assert.True(ClassSharesCodec.Decode(null).IsEmpty);
            Assert.True(ClassSharesCodec.Decode(string.Empty).IsEmpty);
            Assert.True(ClassSharesCodec.Decode("   ").IsEmpty);
        }

        [Fact]
        public void Decode_UnknownKeysAreIgnored()
        {
            ClassShares s = ClassSharesCodec.Decode("Infantry=50;size=80;maxtier=4;Skirmisher=9");
            Assert.Equal(50, s.Weight(TroopClass.Infantry));
            Assert.Equal("Infantry=50", ClassSharesCodec.Encode(s));
        }

        [Fact]
        public void Decode_ClassNamesAreCaseSensitive()
        {
            Assert.True(ClassSharesCodec.Decode("infantry=50").IsEmpty);
            Assert.Equal("Ranged=5", ClassSharesCodec.Encode(ClassSharesCodec.Decode("infantry=50;Ranged=5")));
        }

        [Theory]
        [InlineData("Infantry=-1")]
        [InlineData("Infantry=101")]
        [InlineData("Infantry=abc")]
        [InlineData("Infantry=")]
        [InlineData("Infantry=1.5")]
        [InlineData("Infantry")]
        [InlineData("Infantry=10;Infantry=20")]
        [InlineData("Infantry=10;Ranged")]
        [InlineData("Infantry=10;;Ranged=5")]
        [InlineData("Infantry=10;Ranged=x")]
        public void Decode_MalformedEntry_GivesEmptyForTheWholeText(string text)
        {
            Assert.True(ClassSharesCodec.Decode(text).IsEmpty);
        }

        [Fact]
        public void Decode_ZeroWeightIsAccepted()
        {
            ClassShares s = ClassSharesCodec.Decode("Infantry=0;Ranged=7");
            Assert.Equal(0, s.Weight(TroopClass.Infantry));
            Assert.Equal(7, s.Weight(TroopClass.Ranged));
        }

        [Fact]
        public void Constructor_CapsAndClampsWeights()
        {
            ClassShares s = Shares(500, -4, 0, 100);
            Assert.Equal(100, s.Weight(TroopClass.Infantry));
            Assert.Equal(0, s.Weight(TroopClass.Ranged));
            Assert.Equal(100, s.Weight(TroopClass.HorseArcher));
        }

        private static IReadOnlyDictionary<string, int> Targets(params object[] pairs)
        {
            var d = new Dictionary<string, int>();
            for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = (int)pairs[i + 1];
            return d;
        }

        [Fact]
        public void FromTargets_SumsTo100AndFollowsClassDistribution()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            ClassShares s = ClassShares.FromTargets(tree, "empire",
                Targets("e_inf_a", 10, "e_inf_b", 20, "e_rng_a", 18, "e_cav", 12));

            Assert.Equal(50, s.Weight(TroopClass.Infantry));
            Assert.Equal(30, s.Weight(TroopClass.Ranged));
            Assert.Equal(20, s.Weight(TroopClass.Cavalry));
            Assert.Equal(0, s.Weight(TroopClass.HorseArcher));
        }

        [Fact]
        public void FromTargets_RoundsByLargestRemainderToExactly100()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            // thirds: 33.33 each -> remainders equal, leftover unit goes to the first class in order
            ClassShares s = ClassShares.FromTargets(tree, "empire", Targets("e_inf_a", 1, "e_rng_a", 1, "e_cav", 1));
            Assert.Equal(34, s.Weight(TroopClass.Infantry));
            Assert.Equal(33, s.Weight(TroopClass.Ranged));
            Assert.Equal(33, s.Weight(TroopClass.Cavalry));

            // 1:2 -> 33.33 / 66.67, the larger remainder wins the unit
            ClassShares t = ClassShares.FromTargets(tree, "empire", Targets("e_inf_a", 1, "e_rng_a", 2));
            Assert.Equal(33, t.Weight(TroopClass.Infantry));
            Assert.Equal(67, t.Weight(TroopClass.Ranged));
        }

        [Fact]
        public void FromTargets_AlwaysSumsTo100()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            for (int a = 1; a <= 7; a++)
            {
                for (int b = 1; b <= 7; b++)
                {
                    ClassShares s = ClassShares.FromTargets(tree, "empire", Targets("e_inf_a", a, "e_rng_a", b, "e_cav", 3, "e_ha", 1));
                    int sum = ClassShares.ClassOrder.Sum(c => s.Weight(c));
                    Assert.Equal(100, sum);
                }
            }
        }

        [Fact]
        public void FromTargets_IgnoresUnknownIds_AndEmptyGivesEmpty()
        {
            ShareTestTree tree = ShareTestTree.Cultures();
            ClassShares s = ClassShares.FromTargets(tree, "empire", Targets("nobody", 50, "e_cav", 4));
            Assert.Equal(100, s.Weight(TroopClass.Cavalry));

            Assert.True(ClassShares.FromTargets(tree, "empire", Targets()).IsEmpty);
            Assert.True(ClassShares.FromTargets(tree, "empire", Targets("nobody", 5)).IsEmpty);
            Assert.True(ClassShares.FromTargets(tree, "empire", null).IsEmpty);
            Assert.True(ClassShares.FromTargets(null, "empire", Targets("e_cav", 5)).IsEmpty);
        }
    }
}
