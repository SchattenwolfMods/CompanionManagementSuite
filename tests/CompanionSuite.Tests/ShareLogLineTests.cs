using System.Collections.Generic;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ShareLogLineTests
    {
        private static IReadOnlyList<string> Lines(string culture, string sharesText, int limit, int heroes)
        {
            ShareResolution r = ShareResolver.Resolve(ShareTestTree.Cultures(), culture,
                ClassSharesCodec.Decode(sharesText), ShareResolver.PlanSize(limit, heroes));
            return ShareLogLine.ForResolution("Ira", sharesText, limit, heroes, ShareResolveChange.First, r);
        }

        [Fact]
        public void Resolved_LineCarriesInputsAndResult()
        {
            IReadOnlyList<string> lines = Lines("solo", "Cavalry=1", 12, 2);

            Assert.Equal(new[]
            {
                "muster shares resolved: Ira culture=solo shares=Cavalry=1 size=10 (limit 12 - heroes 2) reason=first"
                    + " classes=Infantry:0,Ranged:0,Cavalry:10,HorseArcher:0 targets=solo_cav=10"
            }, lines);
        }

        [Fact]
        public void DroppedClass_AndEmptyResult_AreLogged()
        {
            IReadOnlyList<string> lines = Lines("battania", "HorseArcher=60", 40, 1);

            Assert.Equal(3, lines.Count);
            Assert.EndsWith("targets=none", lines[0]);
            Assert.Equal("muster shares: dropped HorseArcher weight 60: culture battania has no HorseArcher troop", lines[1]);
            Assert.Equal("muster shares: nothing to plan for Ira (no usable class), party stays vanilla", lines[2]);
        }

        [Fact]
        public void NoResolution_NoLines()
        {
            Assert.Empty(ShareLogLine.ForResolution("Ira", "", 1, 0, ShareResolveChange.First, null));
        }
    }
}
