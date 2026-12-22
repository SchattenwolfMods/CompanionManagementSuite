using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// The allowance panel hangs below the vanilla Clan > Parties content and has no scrolling. At 1080 UI units of
    /// screen height (1920x1080 and 5120x1440) its top is at about 732 units and the vanilla content frame ends at
    /// 1005 (measured by the rig), so the block with every row visible must not be taller than the difference. Heights
    /// are summed from the prefab; a text widget counts as one line, so the one optional sentence is length-checked too.
    /// </summary>
    public class AllowancePanelHeightTests
    {
        private const float Budget = 272f;
        private const float TextLine = 27f;

        // About 7 units per character of Clan.Party.Wage.Text in the 408 wide column, with room to spare.
        private const int OneLineCharacters = 50;

        [Fact]
        public void Panel_with_every_row_visible_fits_above_the_bottom_band_at_1080_units()
        {
            XElement root = XDocument.Load(Path.Combine(RepoRoot(), "GUI", "Prefabs", "CompanionSuiteAllowancePanel.xml")).Root;

            float height = Outer(root);

            Assert.True(height <= Budget, "panel is " + height + " UI units high, budget " + Budget);
        }

        [Fact]
        public void Global_switch_sentence_fits_on_one_line_in_both_languages()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "UI", "ClanPartyAllowanceMixin.cs"));
            string english = Regex.Match(source, "\\{=CMS_Setup_GlobalOff\\}([^\"]*)\"").Groups[1].Value;
            string german = XDocument.Load(Path.Combine(RepoRoot(), "ModuleData", "Languages", "DE", "CompanionSuite_strings_de.xml"))
                .Descendants("string").Single(s => (string)s.Attribute("id") == "CMS_Setup_GlobalOff").Attribute("text").Value;

            Assert.InRange(english.Length, 1, OneLineCharacters);
            Assert.InRange(german.Length, 1, OneLineCharacters);
        }

        private static float Outer(XElement widget)
        {
            return Height(widget) + Number(widget, "MarginTop") + Number(widget, "MarginBottom");
        }

        private static float Height(XElement widget)
        {
            string policy = (string)widget.Attribute("HeightSizePolicy");
            if (widget.Name.LocalName == "HintWidget" || policy == "StretchToParent")
            {
                return 0f;
            }

            if (policy == "Fixed")
            {
                return Number(widget, "SuggestedHeight");
            }

            if (widget.Name.LocalName == "TextWidget")
            {
                return TextLine;
            }

            float[] children = widget.Elements("Children").Elements().Select(Outer).ToArray();
            if (children.Length == 0)
            {
                return 0f;
            }

            return (string)widget.Attribute("StackLayout.LayoutMethod") == "VerticalTopToBottom" ? children.Sum() : children.Max();
        }

        private static float Number(XElement widget, string attribute)
        {
            string value = (string)widget.Attribute(attribute);
            return value == null ? 0f : float.Parse(value, CultureInfo.InvariantCulture);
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
