using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CompanionSuite.Core;
using CompanionSuite.Suitability;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// T-0692: companions stopped getting their development points after a second save load in the
    /// same game process.
    /// </summary>
    public class T0692DevelopmentTests
    {
        // Game objects such as SkillObject live in Game.Current (DefaultSkills.Instance is
        // Game.Current.DefaultSkills). A static field captures the instances of the FIRST game loaded
        // in the process; after loading another save every lookup with them misses (MBObjectBase uses
        // reference equality), so skills and focus read as 0 and AddFocus/AddAttribute write to dead keys.
        // Matches static fields and static auto-properties whose declaration names a per-game type, also
        // when the declaration spans several lines. Expression-bodied (=>) and computed properties resolve
        // on every call and are not caches, so they do not match.
        private static readonly Regex StaticGameObjectField = new Regex(
            @"\bstatic\b[^;=(){}]*\b(SkillObject|CharacterAttribute|PerkObject|ItemObject|ItemCategory|ItemModifier|CultureObject|"
            + @"CharacterObject|BasicCharacterObject|TraitObject|Settlement|Town|Village|Hero|Clan|Kingdom|IFaction|MobileParty|PartyBase|"
            + @"ItemRoster|TroopRoster|Equipment|EquipmentElement|MBObjectBase)\b[^;=(){}]*?(=(?!>)|;|\{\s*get\s*;)",
            RegexOptions.Compiled);

        // Resolver containers keep only how to find the object, never the object itself.
        private static readonly Regex Resolver = new Regex(@"\b(LiveLookup|Func)<", RegexOptions.Compiled);

        // Comments are removed before scanning so prose cannot start or end a declaration.
        private static readonly Regex Comment = new Regex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Singleline);

        // Reviewed exceptions: file -> field, with the reason it cannot outlive a save.
        private static readonly Dictionary<string, string> Reviewed = new Dictionary<string, string>
        {
            // Holds a hero only while its confirmation popup is open; a leftover from an earlier save can
            // never equal a hero of the current one, so it cannot change behaviour.
            { Path.Combine("UI", "AutonomousToggle.cs"), "ConfirmPending" },
            // Transit roster for direct trades; emptied in OnSessionLaunched before every session, so it
            // never carries items of an earlier save into the next one.
            { Path.Combine("Integration", "MarketGateway.cs"), "VisitTransit" },
        };

        [Fact]
        public void No_static_field_caches_per_game_objects()
        {
            string src = Path.Combine(RepoRoot(), "src");
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(src, file);
                // Blank comments out but keep their newlines so match positions still map to source lines.
                string code = Comment.Replace(File.ReadAllText(file), m => Regex.Replace(m.Value, @"[^\n]", " "));
                foreach (Match match in StaticGameObjectField.Matches(code))
                {
                    bool reviewed = Reviewed.TryGetValue(relative, out string field)
                        && Regex.IsMatch(match.Value, @"\b" + Regex.Escape(field) + @"\b");
                    if (!Resolver.IsMatch(match.Value) && !reviewed)
                    {
                        int line = code.Take(match.Index).Count(c => c == '\n') + 1;
                        offenders.Add(relative + ":" + line + "  " + Regex.Replace(match.Value, @"\s+", " ").Trim());
                    }
                }
            }

            Assert.True(offenders.Count == 0,
                "static fields holding per-game objects go stale after the next save load:\n" + string.Join("\n", offenders));
        }

        [Theory]
        [InlineData("private static readonly Dictionary<string, SkillObject> Map = new Dictionary<string, SkillObject>();", true)]
        [InlineData("public static SkillObject Current { get; private set; }", true)]
        [InlineData("private static readonly ItemRoster Transit = new ItemRoster();", true)]
        [InlineData("private static readonly Dictionary<string,\n    SkillObject>\n    Map = Build();", true)]
        [InlineData("private static Hero _last;", true)]
        [InlineData("public static SkillObject SkillFor(string id)", false)]
        [InlineData("public static Hero Main => Hero.MainHero;", false)]
        [InlineData("public static Hero Main { get { return Hero.MainHero; } }", false)]
        [InlineData("private static readonly LiveLookup<SkillObject> Map = Create();", true)]
        public void Scan_pattern_finds_static_caches_and_ignores_live_accessors(string declaration, bool matches)
        {
            Assert.Equal(matches, StaticGameObjectField.IsMatch(declaration));
        }

        /// <summary>Stand-in for TaleWorlds' DefaultSkills: a new instance (new skill objects) per Game.</summary>
        private sealed class FakeGame
        {
            public static FakeGame Current;
            public readonly object Riding = new object();
        }

        [Fact]
        public void Lookup_resolves_the_current_games_object_after_a_second_game_in_the_same_process()
        {
            var lookup = new LiveLookup<object>();
            lookup.Add("Riding", () => FakeGame.Current.Riding);

            FakeGame.Current = new FakeGame();
            object first = lookup.Get("Riding");
            Assert.Same(FakeGame.Current.Riding, first);

            FakeGame.Current = new FakeGame();
            object second = lookup.Get("Riding");

            Assert.Same(FakeGame.Current.Riding, second);
            Assert.NotSame(first, second);
        }

        [Fact]
        public void Lookup_returns_null_for_unknown_or_null_ids()
        {
            var lookup = new LiveLookup<object>();
            lookup.Add("Riding", () => new object());

            Assert.Null(lookup.Get("Bow"));
            Assert.Null(lookup.Get(null));
            Assert.Equal(new[] { "Riding" }, lookup.Ids);
        }

        [Fact]
        public void Census_counts_heroes_with_any_skill_as_ok_and_names_all_zero_heroes()
        {
            var census = new SkillReadCensus();
            string[] ids = { Skills.Bow, Skills.Riding };
            census.Add("Hur", new FakeHeroStats().With(Skills.Bow, 165), ids);
            census.Add("Nadea", new FakeHeroStats().With(Skills.Riding, 189), ids);
            census.Add("Viria", new FakeHeroStats(), ids);

            Assert.Equal(2, census.Ok);
            Assert.Equal(1, census.AllZero);
            Assert.Equal("skills read: 2 heroes OK, 1 heroes all-zero (Viria)", census.Describe());
        }

        [Fact]
        public void Census_line_without_all_zero_heroes_has_no_name_list()
        {
            var census = new SkillReadCensus();
            census.Add("Hur", new FakeHeroStats().With(Skills.Bow, 165), new[] { Skills.Bow });

            Assert.Equal("skills read: 1 heroes OK, 0 heroes all-zero", census.Describe());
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

            throw new InvalidOperationException("repo root not found above " + AppContext.BaseDirectory);
        }
    }
}
