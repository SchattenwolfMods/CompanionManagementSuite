using System.Globalization;

namespace CompanionSuite.Allowance
{
    /// <summary>Which route a pool-funded purchase took (W6): replaces the old two-way ternary in the proof line.</summary>
    public enum PoolPath
    {
        MainParty = 0,
        Governor,
        /// <summary>Idle hero in a town (ShopMode.Resident).</summary>
        Idle,
    }

    /// <summary>The numbers of one purchase step of a pool-funded hero.</summary>
    public sealed class PoolPurchase
    {
        public string Hero;
        public PoolPath Path;
        public string Town;
        public string Step;
        public string Slot;
        public string OldItem;
        public string NewItem;
        public int Price;
        public int Resale;
        public int ShareBefore;
        public int ShareAfter;
        public int PurseBefore;
        public int PurseAfter;
        /// <summary>The loadout preference that decided the pick (G3), else null.</summary>
        public string Preference;
    }

    /// <summary>Formats the one proof-log line per purchase step of the pool (T-0707 section 5). Engine-free.</summary>
    public static class PoolPurchaseLine
    {
        /// <summary>
        /// Whether a filled slot still gets the old per-slot <c>equip</c> line: always, except for a market purchase of a
        /// pool-funded hero (that one is on the <c>[pool]</c> line). Loot equips and every leader purchase keep it.
        /// </summary>
        public static bool WritesEquipLine(bool poolFunded, bool fromMarket)
        {
            return !(poolFunded && fromMarket);
        }

        /// <summary>A step is a purchase for the <c>[pool]</c> line only when at least one bought item ended up in a slot (a rolled-back step has none).</summary>
        public static bool IsPurchase(int itemsInSlots)
        {
            return itemsInSlots > 0;
        }

        /// <summary>The price of the line: the purse the step really cost plus what was sold back, so price - resale equals the balance change.</summary>
        public static int PriceFor(int purseSpent, int resale)
        {
            return System.Math.Max(0, purseSpent + System.Math.Max(0, resale));
        }

        public static string PathLabel(PoolPath path)
        {
            switch (path)
            {
                case PoolPath.Governor:
                    return "governor";
                case PoolPath.Idle:
                    return "idle";
                default:
                    return "main party";
            }
        }

        /// <summary>
        /// <c>[pool] hero | path P in town, step S, slot old -> new | price p, resale r, net n | share balance b0 -> b1, purse g0 -> g1</c>.
        /// Net = price - resale. A pick decided by a loadout preference appends <c>| preference ...</c>.
        /// </summary>
        public static string Format(PoolPurchase p)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            int net = p.Price - p.Resale;
            return "[pool] " + p.Hero
                + " | path " + PathLabel(p.Path) + " in " + p.Town + ", step " + p.Step + ", " + p.Slot + " "
                + (string.IsNullOrEmpty(p.OldItem) ? "(empty)" : p.OldItem) + " -> " + p.NewItem
                + " | price " + p.Price.ToString(c) + ", resale " + p.Resale.ToString(c) + ", net " + net.ToString(c)
                + " | share balance " + p.ShareBefore.ToString(c) + " -> " + p.ShareAfter.ToString(c)
                + ", purse " + p.PurseBefore.ToString(c) + " -> " + p.PurseAfter.ToString(c)
                + (string.IsNullOrEmpty(p.Preference) ? string.Empty : " | preference " + p.Preference);
        }
    }
}
