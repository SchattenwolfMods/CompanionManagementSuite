using System.Collections.Generic;
using System.Linq;
using CompanionSuite.UI;
using Xunit;

namespace CompanionSuite.Tests
{
    public class SkillSheetTests
    {
        private static SkillSheetSkillInput S(string id, int value = 10, int focus = 0)
        {
            return new SkillSheetSkillInput(id, value, focus);
        }

        private static List<SkillSheetAttributeInput> Game()
        {
            return new List<SkillSheetAttributeInput>
            {
                new SkillSheetAttributeInput("vigor", 3, new[] { S("OneHanded", 56, 2), S("TwoHanded"), S("Polearm") }),
                new SkillSheetAttributeInput("control", 4, new[] { S("Bow", 80, 5), S("Crossbow"), S("Throwing") }),
                new SkillSheetAttributeInput(null, 0, new[] { S("Mariner", 4), S("Boatswain"), S("Shipmaster") }),
            };
        }

        [Fact]
        public void All_skills_are_present_in_game_order_grouped_by_attribute()
        {
            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(Game(), null, null);

            Assert.Equal(new[] { "vigor", "control", null }, groups.Select(g => g.AttributeId).ToArray());
            Assert.Equal(
                new[] { "OneHanded", "TwoHanded", "Polearm", "Bow", "Crossbow", "Throwing", "Mariner", "Boatswain", "Shipmaster" },
                groups.SelectMany(g => g.Skills).Select(s => s.Id).ToArray());
            Assert.Equal(3, groups[0].AttributeValue);
            Assert.Equal(56, groups[0].Skills[0].Value);
            Assert.Equal(2, groups[0].Skills[0].Focus);
        }

        [Fact]
        public void Driver_and_development_skills_are_highlighted_and_nothing_else()
        {
            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(Game(), "Bow", new[] { "Bow", "OneHanded" });

            string[] lit = groups.SelectMany(g => g.Skills).Where(s => s.Highlight).Select(s => s.Id).OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "Bow", "OneHanded" }, lit);
        }

        [Fact]
        public void Driver_alone_is_highlighted_without_development_skills()
        {
            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(Game(), "Crossbow", null);

            Assert.Equal(new[] { "Crossbow" }, groups.SelectMany(g => g.Skills).Where(s => s.Highlight).Select(s => s.Id).ToArray());
        }

        [Fact]
        public void No_suggestion_highlights_nothing()
        {
            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(Game(), null, new string[0]);

            Assert.DoesNotContain(groups.SelectMany(g => g.Skills), s => s.Highlight);
        }

        [Fact]
        public void An_extra_dlc_skill_appears_and_the_attribute_less_group_keeps_its_null_id()
        {
            List<SkillSheetAttributeInput> game = Game();
            game.Add(new SkillSheetAttributeInput(null, 0, new[] { S("Navigation", 7) }));

            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(game, null, null);

            Assert.Contains(groups.SelectMany(g => g.Skills), s => s.Id == "Navigation" && s.Value == 7);
            Assert.Equal(10, groups.SelectMany(g => g.Skills).Count());
        }

        [Fact]
        public void A_skill_under_two_attributes_is_shown_once_and_empty_groups_are_dropped()
        {
            var game = new List<SkillSheetAttributeInput>
            {
                new SkillSheetAttributeInput("a", 1, new[] { S("X") }),
                new SkillSheetAttributeInput("b", 2, new[] { S("X") }),
                new SkillSheetAttributeInput("c", 3, new SkillSheetSkillInput[0]),
            };

            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(game, null, null);

            Assert.Single(groups);
            Assert.Equal("a", groups[0].AttributeId);
        }

        [Fact]
        public void Dlc_skills_listed_under_an_attribute_get_their_own_trailing_row()
        {
            var game = new List<SkillSheetAttributeInput>
            {
                new SkillSheetAttributeInput("vigor", 3, new[] { S("OneHanded"), S("TwoHanded"), S("Polearm"), new SkillSheetSkillInput("Shipmaster", 5, 0, true) }),
                new SkillSheetAttributeInput("control", 4, new[] { S("Bow"), S("Crossbow"), S("Throwing"), new SkillSheetSkillInput("Boatswain", 6, 0, true) }),
            };

            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(game, null, null);

            Assert.Equal(new[] { "vigor", "control", null }, groups.Select(g => g.AttributeId).ToArray());
            Assert.Equal(3, groups[0].Skills.Count);
            Assert.Equal(3, groups[1].Skills.Count);
            Assert.Equal(new[] { "Shipmaster", "Boatswain" }, groups[2].Skills.Select(x => x.Id).ToArray());
        }

        [Theory]
        [InlineData(0, new int[0])]
        [InlineData(3, new[] { 3 })]
        [InlineData(4, new[] { 3, 1 })]
        [InlineData(7, new[] { 3, 3, 1 })]
        public void Extra_skills_wrap_into_rows_of_at_most_three_in_order(int extraCount, int[] expectedRows)
        {
            var extras = Enumerable.Range(0, extraCount).Select(i => new SkillSheetSkillInput("X" + i, 1, 0, true)).ToArray();
            var game = new List<SkillSheetAttributeInput>
            {
                new SkillSheetAttributeInput("vigor", 3, new[] { S("OneHanded") }),
                new SkillSheetAttributeInput(null, 0, extras),
            };

            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(game, null, null);

            Assert.Equal(1 + expectedRows.Length, groups.Count);
            Assert.Equal(expectedRows, groups.Skip(1).Select(g => g.Skills.Count).ToArray());
            Assert.All(groups.Skip(1), g => Assert.Null(g.AttributeId));
            Assert.Equal(extras.Select(x => x.Id).ToArray(), groups.Skip(1).SelectMany(g => g.Skills).Select(s => s.Id).ToArray());
        }

        [Fact]
        public void Without_dlc_skills_there_is_no_extra_row()
        {
            IReadOnlyList<SkillSheetGroup> groups = SkillSheetBuilder.Build(
                new[] { new SkillSheetAttributeInput("vigor", 3, new[] { S("OneHanded") }), new SkillSheetAttributeInput(null, 0, new SkillSheetSkillInput[0]) }, null, null);

            Assert.Single(groups);
        }
    }
}
