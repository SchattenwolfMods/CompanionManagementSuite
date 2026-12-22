using System.Collections.Generic;
using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class MusterPresetSharesTests
    {
        private const string Header = MusterPresetFormat.HeaderLine + "\n";

        private static MusterPreset SharesPreset(string name, string culture, string sharesText)
        {
            return new MusterPreset(name, culture, ClassSharesCodec.Decode(sharesText));
        }

        private static MusterPreset TroopPreset(string name, string culture, string id, int count)
        {
            return new MusterPreset(name, new MusterPlan(culture,
                new[] { new KeyValuePair<string, int>(id, count) }));
        }

        [Fact]
        public void PerTroopLine_SerializesAsBefore()
        {
            Assert.Equal("A|empire|t1=3", MusterPresetFormat.SerializeLine(TroopPreset("A", "empire", "t1", 3)));
            Assert.Equal(Header + "A|empire|t1=3\n", MusterPresetFormat.Serialize(new[] { TroopPreset("A", "empire", "t1", 3) }));
            Assert.Null(TroopPreset("A", "empire", "t1", 3).Shares);
        }

        [Fact]
        public void SharesLine_HasEmptyThirdFieldAndSharesPrefix()
        {
            MusterPreset p = SharesPreset("Mix", "empire", "Ranged=30;Infantry=50");
            Assert.Equal("Mix|empire||shares:Infantry=50;Ranged=30", MusterPresetFormat.SerializeLine(p));
        }

        [Fact]
        public void SharesLine_RoundTrips()
        {
            string text = MusterPresetFormat.Serialize(new[]
            {
                TroopPreset("Old", "vlandia", "v1", 2),
                SharesPreset("Mix", "empire", "Infantry=50;Ranged=30;Cavalry=20")
            });

            MusterPresetParseResult parsed = MusterPresetFormat.Parse(text, null);

            Assert.Equal(0, parsed.RejectedLines);
            Assert.Equal(2, parsed.Presets.Count);
            Assert.Null(parsed.Presets[0].Shares);
            Assert.Equal(2, parsed.Presets[0].Plan.GetTarget("v1"));
            MusterPreset mix = parsed.Presets[1];
            Assert.Equal("Mix", mix.Name);
            Assert.Equal("empire", mix.Plan.CultureId);
            Assert.True(mix.Plan.IsEmpty);
            Assert.NotNull(mix.Shares);
            Assert.Equal("Infantry=50;Ranged=30;Cavalry=20", ClassSharesCodec.Encode(mix.Shares));
            Assert.Equal(text, MusterPresetFormat.Serialize(parsed.Presets));
        }

        [Theory]
        [InlineData("M|empire|t1=2|shares:Infantry=5")]   // third field not empty
        [InlineData("M|empire||Infantry=5")]               // fourth without prefix
        [InlineData("M|empire||shares:Infantry=-5")]       // undecodable
        [InlineData("M|empire||shares:Infantry=1;Infantry=2")]
        [InlineData("M|empire||shares:")]                  // empty shares
        [InlineData("M|empire||shares:Skirmisher=5")]      // decodes to nothing
        [InlineData("M|empire||shares:Infantry=5|extra")]  // five fields
        [InlineData("||shares:Infantry=5")]                // too few fields / empty name
        public void MalformedSharesLines_AreRejectedAndCounted(string line)
        {
            MusterPresetParseResult parsed = MusterPresetFormat.Parse(Header + line + "\nOk|empire|t1=1\n", null);

            Assert.Equal(1, parsed.RejectedLines);
            Assert.Single(parsed.Presets);
            Assert.Equal("Ok", parsed.Presets[0].Name);
        }

        [Fact]
        public void Upsert_ReplacesPerTroopLineBySharesLine_AndBack()
        {
            string original = Header + "A|empire|t1=3\nB|vlandia|v1=1\n";

            string toShares = MusterPresetFile.Upsert(original, SharesPreset("A", "empire", "Infantry=10"));
            Assert.Equal(Header + "A|empire||shares:Infantry=10\nB|vlandia|v1=1\n", toShares);

            string back = MusterPresetFile.Upsert(toShares, TroopPreset("A", "empire", "t1", 3));
            Assert.Equal(original, back);
        }

        [Fact]
        public void Upsert_AppendsSharesLine_AndKeepsUnknownAndMalformedLines()
        {
            string original = Header + "A|empire|t1=3\n# note\ngarbage line\nBad|empire||shares:Infantry=999\n";

            string result = MusterPresetFile.Upsert(original, SharesPreset("New", "empire", "Cavalry=1"));

            Assert.Equal(original + "New|empire||shares:Cavalry=1\n", result);
        }

        [Fact]
        public void Delete_RemovesASharesLine_KeepsTheRest()
        {
            string original = Header + "A|empire|t1=3\nMix|empire||shares:Infantry=10\nB|vlandia|v1=1\n";

            string result;
            bool removed = MusterPresetFile.Delete(original, "Mix", out result);

            Assert.True(removed);
            Assert.Equal(Header + "A|empire|t1=3\nB|vlandia|v1=1\n", result);
        }

        [Fact]
        public void Delete_MissingName_ReportsFalse()
        {
            string result;
            Assert.False(MusterPresetFile.Delete(Header + "Mix|empire||shares:Infantry=10\n", "Other", out result));
        }
    }
}
