using System;
using System.Collections.Generic;
using System.Linq;

namespace CompanionSuite.Core
{
    /// <summary>Sizes and counts for one state of the roster tile grid. Units are Gauntlet layout units (not pixels).</summary>
    public sealed class TileGridLayoutResult
    {
        public int Columns { get; set; }

        public int Rows { get; set; }

        public int TileWidth { get; set; }

        public int TileHeight { get; set; }

        /// <summary>Grid cell width: the tile plus the gap. The tile is centred in its cell.</summary>
        public int CellWidth { get; set; }

        public int CellHeight { get; set; }

        public int PortraitWidth { get; set; }

        public int PortraitHeight { get; set; }

        /// <summary>True when the rows do not fit the available height even at the best columns: the panel scrolls.</summary>
        public bool NeedsScroll { get; set; }
    }

    /// <summary>
    /// Pure sizing of the roster tile grid. The columns follow the available width; the tiles are as large as fit
    /// (up to a maximum) so a few companions get big busts and many get small ones, down to a minimum tile
    /// width; only when even that does not fit the height does the panel scroll. Engine-free.
    /// </summary>
    public static class TileGridLayout
    {
        public const int MinTileWidth = 150;
        public const int MaxTileWidth = 240;
        public const int Gap = 10;

        /// <summary>Height of a section heading above its block of tiles.</summary>
        public const int SectionHeaderHeight = 34;

        /// <summary>Tile width minus portrait width: the free strip each side of the portrait that holds the corner icons.</summary>
        public const int PortraitInset = 52;

        /// <summary>Tile height minus portrait height: top padding, name line, status line and bottom padding.</summary>
        public const int ChromeHeight = 58;

        // Portrait proportions of the vanilla bust (113 x 84).
        private const float PortraitAspect = 84f / 113f;

        public static TileGridLayoutResult Compute(float availableWidth, float availableHeight, int count)
        {
            return Compute(availableWidth, availableHeight, count, MinTileWidth, MaxTileWidth, Gap);
        }

        public static TileGridLayoutResult Compute(float availableWidth, float availableHeight, int count, int minTileWidth, int maxTileWidth, int gap)
        {
            return Solve(availableWidth, availableHeight, new[] { count }, 0, minTileWidth, maxTileWidth, gap);
        }

        /// <summary>
        /// One shared tile size and column count for several blocks of tiles stacked on top of each other: every block
        /// starts a new row, and <paramref name="reservedHeight"/> (the headings) is not available to the tiles.
        /// </summary>
        public static TileGridLayoutResult ComputeSections(float availableWidth, float availableHeight, IReadOnlyList<int> sectionSizes, int reservedHeight)
        {
            return Solve(availableWidth, availableHeight, sectionSizes, reservedHeight, MinTileWidth, MaxTileWidth, Gap);
        }

        private static TileGridLayoutResult Solve(float availableWidth, float availableHeight, IReadOnlyList<int> sectionSizes,
            int reservedHeight, int minTileWidth, int maxTileWidth, int gap)
        {
            int[] sizes = sectionSizes.Where(s => s > 0).DefaultIfEmpty(1).ToArray();
            int total = sizes.Sum();
            int largest = sizes.Max();
            int maxColumns = Math.Max(1, (int)Math.Floor(availableWidth / (minTileWidth + gap)));
            int limit = Math.Min(total, maxColumns);

            int bestColumns = 0;
            int bestWidth = 0;
            for (int c = 1; c <= limit; c++)
            {
                // The width allows this much; the height may ask for smaller tiles, down to the minimum.
                int width = TileWidthFor(availableWidth, c, maxTileWidth, gap);
                int rows = RowsFor(sizes, c);
                bool fits = Fits(rows, width, gap, reservedHeight, availableHeight);
                while (!fits && width > minTileWidth)
                {
                    width--;
                    fits = Fits(rows, width, gap, reservedHeight, availableHeight);
                }

                // Largest tile wins; on a tie (clamped at the maximum) more columns, so a few tiles fill one row. Columns
                // beyond the largest block save no row, so they are taken only when the smaller tile is what fits.
                if (fits && (width > bestWidth || (width == bestWidth && c <= largest)))
                {
                    bestColumns = c;
                    bestWidth = width;
                }
            }

            bool scroll = bestColumns == 0;
            int columns = scroll ? limit : bestColumns;
            int tileWidth = scroll ? Math.Min(minTileWidth, TileWidthFor(availableWidth, columns, maxTileWidth, gap)) : bestWidth;
            return Build(columns, RowsFor(sizes, columns), tileWidth, gap, scroll);
        }

        private static bool Fits(int rows, int tileWidth, int gap, int reservedHeight, float availableHeight)
        {
            return rows * (TileHeightFor(tileWidth) + gap) + reservedHeight <= availableHeight;
        }

        private static int RowsFor(int[] sizes, int columns)
        {
            return sizes.Sum(s => (s + columns - 1) / columns);
        }

        private static int TileWidthFor(float availableWidth, int columns, int maxTileWidth, int gap)
        {
            return Math.Max(1, Math.Min(maxTileWidth, (int)Math.Floor(availableWidth / columns - gap)));
        }

        private static int PortraitWidthFor(int tileWidth)
        {
            return Math.Max(1, tileWidth - PortraitInset);
        }

        private static int PortraitHeightFor(int tileWidth)
        {
            return (int)Math.Round(PortraitWidthFor(tileWidth) * PortraitAspect);
        }

        private static int TileHeightFor(int tileWidth)
        {
            return PortraitHeightFor(tileWidth) + ChromeHeight;
        }

        private static TileGridLayoutResult Build(int columns, int rows, int tileWidth, int gap, bool scroll)
        {
            int tileHeight = TileHeightFor(tileWidth);
            return new TileGridLayoutResult
            {
                Columns = columns,
                Rows = rows,
                TileWidth = tileWidth,
                TileHeight = tileHeight,
                CellWidth = tileWidth + gap,
                CellHeight = tileHeight + gap,
                PortraitWidth = PortraitWidthFor(tileWidth),
                PortraitHeight = PortraitHeightFor(tileWidth),
                NeedsScroll = scroll,
            };
        }
    }
}
