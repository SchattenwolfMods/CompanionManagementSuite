using CompanionSuite.Core;
using Xunit;

namespace CompanionSuite.Tests
{
    public class TileGridLayoutTests
    {
        // The Alt+A body at the default 1200x860 window: about 1080 x 560 units for the tiles.
        private const float Width = 1080f;
        private const float Height = 560f;

        [Fact]
        public void Every_section_starts_a_new_row_and_headings_take_height()
        {
            TileGridLayoutResult r = TileGridLayout.ComputeSections(Width, Height, new[] { 1, 2, 3 }, 2 * TileGridLayout.SectionHeaderHeight);

            Assert.False(r.NeedsScroll);
            Assert.Equal(3, r.Rows);
            Assert.True(r.Rows * r.CellHeight + 2 * TileGridLayout.SectionHeaderHeight <= Height);
        }

        [Fact]
        public void Sections_shrink_to_the_minimum_tile_before_scrolling_under_the_pool_row()
        {
            // The grid area with the equipment pool row shown: about 1079 x 493 units.
            TileGridLayoutResult r = TileGridLayout.ComputeSections(1079f, 493f, new[] { 1, 2, 3 }, 2 * TileGridLayout.SectionHeaderHeight);

            Assert.False(r.NeedsScroll);
            Assert.Equal(TileGridLayout.MinTileWidth, r.TileWidth);
            Assert.Equal(3, r.Columns);
            Assert.Equal(3, r.Rows);
            Assert.True(r.Rows * r.CellHeight + 2 * TileGridLayout.SectionHeaderHeight <= 493f);
        }

        [Fact]
        public void Sections_that_do_not_fit_even_then_scroll_with_the_smallest_tiles()
        {
            TileGridLayoutResult r = TileGridLayout.ComputeSections(1079f, 493f, new[] { 1, 2, 3, 4 }, 3 * TileGridLayout.SectionHeaderHeight);

            Assert.True(r.NeedsScroll);
            Assert.Equal(TileGridLayout.MinTileWidth, r.TileWidth);
            Assert.Equal(6, r.Columns);
        }

        [Fact]
        public void Twenty_one_tiles_in_sections_scroll_in_the_default_window()
        {
            TileGridLayoutResult r = TileGridLayout.ComputeSections(Width, Height, new[] { 1, 5, 2, 9, 4 }, 4 * TileGridLayout.SectionHeaderHeight);

            Assert.True(r.NeedsScroll);
            Assert.Equal(6, r.Columns);
            Assert.Equal(6, r.Rows);
        }

        [Fact]
        public void One_section_equals_the_plain_grid()
        {
            TileGridLayoutResult a = TileGridLayout.ComputeSections(Width, Height, new[] { 7 }, 0);
            TileGridLayoutResult b = TileGridLayout.Compute(Width, Height, 7);

            Assert.Equal(b.Columns, a.Columns);
            Assert.Equal(b.TileWidth, a.TileWidth);
            Assert.Equal(b.Rows, a.Rows);
        }

        [Fact]
        public void One_tile_gets_the_maximum_size_and_fills_no_second_row()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, 1);

            Assert.Equal(1, r.Columns);
            Assert.Equal(1, r.Rows);
            Assert.Equal(TileGridLayout.MaxTileWidth, r.TileWidth);
            Assert.False(r.NeedsScroll);
        }

        [Fact]
        public void A_few_tiles_sit_in_one_row_at_the_maximum_size()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, 2);

            Assert.Equal(2, r.Columns);
            Assert.Equal(1, r.Rows);
            Assert.Equal(TileGridLayout.MaxTileWidth, r.TileWidth);
        }

        [Fact]
        public void Seven_tiles_stay_large_and_fit_without_scrolling()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, 7);

            Assert.False(r.NeedsScroll);
            Assert.Equal(TileGridLayout.MaxTileWidth, r.TileWidth);
            Assert.True(r.Rows * r.CellHeight <= Height);
        }

        [Fact]
        public void Seventeen_tiles_shrink_to_six_columns_and_still_fit()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, 17);

            Assert.Equal(6, r.Columns);
            Assert.Equal(3, r.Rows);
            Assert.False(r.NeedsScroll);
            Assert.True(r.TileWidth < TileGridLayout.MaxTileWidth);
            Assert.True(r.TileWidth >= TileGridLayout.MinTileWidth);
        }

        [Fact]
        public void Thirty_one_tiles_reach_the_scroll_case_with_the_densest_columns()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, 31);

            Assert.True(r.NeedsScroll);
            Assert.Equal(6, r.Columns);
            Assert.Equal(6, r.Rows);
            Assert.True(r.Rows * r.CellHeight > Height);
        }

        [Fact]
        public void Tiles_never_get_larger_when_there_are_more_of_them()
        {
            int previous = int.MaxValue;
            for (int count = 1; count <= 60; count++)
            {
                TileGridLayoutResult r = TileGridLayout.Compute(Width, Height, count);
                Assert.True(r.TileWidth <= previous, "tile width grew at count " + count);
                previous = r.TileWidth;
            }
        }

        [Theory]
        [InlineData(1, 1080f, 560f)]
        [InlineData(6, 1080f, 560f)]
        [InlineData(16, 1080f, 560f)]
        [InlineData(30, 1080f, 560f)]
        [InlineData(7, 420f, 560f)]
        [InlineData(31, 420f, 560f)]
        [InlineData(7, 1700f, 900f)]
        [InlineData(31, 1700f, 900f)]
        [InlineData(31, 160f, 560f)]
        public void Grid_always_fits_the_width_and_scrolls_only_when_no_column_count_fits_the_height(int count, float width, float height)
        {
            TileGridLayoutResult r = TileGridLayout.Compute(width, height, count);

            Assert.True(r.Columns >= 1);
            Assert.True(r.Columns <= count);
            Assert.True(r.Columns * r.CellWidth <= width || r.Columns == 1);
            Assert.Equal(r.TileWidth + TileGridLayout.Gap, r.CellWidth);
            Assert.Equal(r.TileHeight + TileGridLayout.Gap, r.CellHeight);
            Assert.Equal(r.TileWidth - TileGridLayout.PortraitInset, r.PortraitWidth);
            Assert.Equal(r.PortraitHeight + TileGridLayout.ChromeHeight, r.TileHeight);
            Assert.Equal((count + r.Columns - 1) / r.Columns, r.Rows);

            if (r.NeedsScroll)
            {
                Assert.True(r.Rows * r.CellHeight > height);
                int densest = System.Math.Min(count, System.Math.Max(1, (int)(width / (TileGridLayout.MinTileWidth + TileGridLayout.Gap))));
                Assert.Equal(densest, r.Columns);
            }
            else
            {
                Assert.True(r.Rows * r.CellHeight <= height);
            }
        }

        [Fact]
        public void Wider_window_gives_more_columns_for_the_same_count()
        {
            TileGridLayoutResult narrow = TileGridLayout.Compute(560f, 560f, 17);
            TileGridLayoutResult wide = TileGridLayout.Compute(1700f, 560f, 17);

            Assert.True(wide.Columns > narrow.Columns);
        }

        [Fact]
        public void Narrow_width_shrinks_tiles_only_down_to_the_minimum_while_columns_allow()
        {
            TileGridLayoutResult r = TileGridLayout.Compute(480f, 560f, 31);

            Assert.Equal(3, r.Columns);
            Assert.True(r.TileWidth >= TileGridLayout.MinTileWidth);
            Assert.True(r.NeedsScroll);
        }

        [Fact]
        public void Zero_or_negative_count_is_treated_as_one_tile()
        {
            Assert.Equal(1, TileGridLayout.Compute(Width, Height, 0).Columns);
            Assert.Equal(1, TileGridLayout.Compute(Width, Height, -3).Rows);
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry, CombatIcon.Infantry)]
        [InlineData(CombatArchetype.Skirmisher, CombatIcon.Infantry)]
        [InlineData(CombatArchetype.Bow, CombatIcon.Bow)]
        [InlineData(CombatArchetype.Crossbow, CombatIcon.Bow)]
        [InlineData(CombatArchetype.Cavalry, CombatIcon.Cavalry)]
        [InlineData(CombatArchetype.HorseArcher, CombatIcon.HorseArcher)]
        [InlineData(CombatArchetype.MountedSkirmisher, CombatIcon.Cavalry)]
        [InlineData(CombatArchetype.Undefined, CombatIcon.None)]
        public void Combat_role_maps_to_one_vanilla_formation_icon(CombatArchetype archetype, CombatIcon expected)
        {
            Assert.Equal(expected, TileRoleIcons.CombatIconOf(archetype));
        }

        [Fact]
        public void Every_defined_role_has_a_tile_icon()
        {
            foreach (CombatArchetype archetype in System.Enum.GetValues(typeof(CombatArchetype)))
            {
                if (archetype != CombatArchetype.Undefined)
                {
                    Assert.NotEqual(CombatIcon.None, TileRoleIcons.CombatIconOf(archetype));
                }
            }
        }
    }
}
