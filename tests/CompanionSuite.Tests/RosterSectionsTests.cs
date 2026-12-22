using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using Xunit;

namespace CompanionSuite.Tests
{
    public class RosterSectionsTests
    {
        [Theory]
        // prisoner, leads own party, governor, in player party
        [InlineData(true, true, true, true, RosterSection.Elsewhere)]
        [InlineData(false, true, true, true, RosterSection.LeadingParty)]
        [InlineData(false, true, false, false, RosterSection.LeadingParty)]
        [InlineData(false, false, true, true, RosterSection.Governor)]
        [InlineData(false, false, true, false, RosterSection.Governor)]
        [InlineData(false, false, false, true, RosterSection.InMyParty)]
        [InlineData(false, false, false, false, RosterSection.Elsewhere)]
        public void Exactly_one_section_by_priority(bool prisoner, bool leads, bool governor, bool inParty, RosterSection expected)
        {
            Assert.Equal(expected, RosterSections.Classify(prisoner, leads, governor, inParty));
        }

        [Fact]
        public void Role_rank_follows_the_icon_order_and_no_role_is_last()
        {
            Assert.Equal(0, RosterSections.RoleRank(new[] { PartySupportRole.Surgeon, PartySupportRole.Scout }));
            Assert.Equal(1, RosterSections.RoleRank(new[] { PartySupportRole.Quartermaster }));
            Assert.Equal(2, RosterSections.RoleRank(new[] { PartySupportRole.Engineer }));
            Assert.Equal(3, RosterSections.RoleRank(new[] { PartySupportRole.Surgeon }));
            Assert.Equal(4, RosterSections.RoleRank(new PartySupportRole[0]));
        }

        [Fact]
        public void Sections_in_display_order_empty_ones_left_out_sorted_by_role_then_name()
        {
            var items = new[]
            {
                (Name: "zed", Section: RosterSection.InMyParty, Rank: 4),
                (Name: "Bea", Section: RosterSection.InMyParty, Rank: 4),
                (Name: "Ann", Section: RosterSection.Elsewhere, Rank: 4),
                (Name: "Yan", Section: RosterSection.InMyParty, Rank: 0),
                (Name: "Me", Section: RosterSection.Player, Rank: 4),
                (Name: "Cid", Section: RosterSection.LeadingParty, Rank: 4),
            };

            var groups = RosterSections.Group(items, i => i.Section, i => i.Rank, i => i.Name);

            Assert.Equal(new[] { RosterSection.Player, RosterSection.LeadingParty, RosterSection.InMyParty, RosterSection.Elsewhere },
                groups.Select(g => g.Key).ToArray());
            Assert.Equal(new[] { "Yan", "Bea", "zed" }, groups[2].Value.Select(i => i.Name).ToArray());
        }

        [Fact]
        public void Equal_role_and_name_keep_their_order()
        {
            var groups = RosterSections.Group(new[] { 1, 2, 3 }, i => RosterSection.Governor, i => 4, i => "same");

            Assert.Equal(new[] { 1, 2, 3 }, groups[0].Value.ToArray());
        }

        [Fact]
        public void Proof_line_names_every_section_with_zeros()
        {
            var counts = new[]
            {
                new KeyValuePair<RosterSection, int>(RosterSection.Player, 1),
                new KeyValuePair<RosterSection, int>(RosterSection.InMyParty, 3),
            };

            Assert.Equal("roster sections: LeadingParty 0, Governor 0, InMyParty 3, Elsewhere 0", RosterSections.ProofLine(counts));
        }
    }
}
