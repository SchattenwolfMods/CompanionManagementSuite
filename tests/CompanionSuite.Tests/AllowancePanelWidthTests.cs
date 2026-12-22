using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// The amount line of the allowance panel shares its row with the label above the treasury checkbox, which is
    /// right-aligned in the 408 wide column and reaches left into the 338 wide amount column. This is an estimate from
    /// character counts (no font metrics without the game); the rig check "no-collision" measures the real widgets.
    /// </summary>
    public class AllowancePanelWidthTests
    {
        // UI units per character of Clan.Party.Wage.Text; the rig screenshot of the collision measured up to 8.5.
        private const float UnitsPerCharacter = 8.6f;
        private const float Column = 408f;
        private const float AmountColumn = 338f;
        private const float CoinAndGap = 36f;

        // The widest values: the largest percentage of the largest weekly income.
        private const string Percent = "25";
        private const string Amount = "536870911";

        [Theory]
        [InlineData("CMS_Allowance_PanelAmount")]
        [InlineData("CMS_Allowance_PanelNoSurplus")]
        public void Amount_line_and_treasury_label_fit_side_by_side_in_both_languages(string id)
        {
            foreach (bool german in new[] { false, true })
            {
                float amount = CoinAndGap + Width(Text(id, german).Replace("{PERCENT}", Percent).Replace("{AMOUNT}", Amount));
                float label = Width(Text("CMS_Allowance_TreasuryLabel", german));

                Assert.True(amount <= AmountColumn, id + " german=" + german + ": amount line " + amount + " units");
                Assert.True(amount + label <= Column, id + " german=" + german + ": " + amount + " + label " + label + " units");
            }
        }

        private static float Width(string text)
        {
            return text.Length * UnitsPerCharacter;
        }

        private static string Text(string id, bool german)
        {
            if (german)
            {
                return XDocument.Load(Path.Combine(RepoRoot(), "ModuleData", "Languages", "DE", "CompanionSuite_strings_de.xml"))
                    .Descendants("string").Single(s => (string)s.Attribute("id") == id).Attribute("text").Value;
            }

            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "UI", "ClanPartyAllowanceMixin.cs"));
            Match match = Regex.Match(source, "\\{=" + id + "\\}([^\"]*)\"");
            Assert.True(match.Success, "inline English text of " + id);
            return Regex.Unescape(match.Groups[1].Value);
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "src", "CompanionSuite.csproj")))
                {
                    return dir;
                }

                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            Assert.Fail("Repo root not found above " + AppContext.BaseDirectory);
            return null;
        }
    }
}
