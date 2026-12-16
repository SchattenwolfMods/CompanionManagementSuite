namespace CompanionSuite.Shopping
{
    /// <summary>Where a piece of gear goes once a purchase has replaced it.</summary>
    public enum ReplacedGearFate
    {
        /// <summary>Sold back to the town.</summary>
        Sell,

        /// <summary>Kept because the player locked it.</summary>
        KeepLocked,

        /// <summary>Kept because the player forged it; it goes to the player's inventory.</summary>
        KeepCrafted
    }

    /// <summary>
    /// What happens to a replaced piece (D19). A forged piece is never sold: vanilla deletes player-crafted items
    /// from the town's stock daily, so a sale would be final. It wins over a lock as the reason, because it must
    /// end up in the player's inventory either way.
    /// </summary>
    public static class ReplacedGearRule
    {
        public static ReplacedGearFate Decide(bool locked, bool playerCrafted)
        {
            if (playerCrafted)
            {
                return ReplacedGearFate.KeepCrafted;
            }

            return locked ? ReplacedGearFate.KeepLocked : ReplacedGearFate.Sell;
        }

        /// <summary>Gold counted for a worn piece when planning: nothing for a forged piece, which is never sold.</summary>
        public static int ResaleValue(bool playerCrafted, int price)
        {
            return playerCrafted ? 0 : price;
        }
    }
}
