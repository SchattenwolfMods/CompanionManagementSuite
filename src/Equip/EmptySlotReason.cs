namespace CompanionSuite.Equip
{
    /// <summary>One proof-log reason per equipment slot that is still empty after an equip or shopping pass (game-free).</summary>
    public static class EmptySlotReason
    {
        /// <summary>The slot stays empty because no candidate for it exists.</summary>
        public static string NothingFits(string slotName, string archetype)
        {
            return Line(slotName, "nothing in inventory fits " + archetype);
        }

        /// <summary>The role kit deliberately uses fewer weapon slots than the hero has.</summary>
        public static string KitLeavesEmpty(string slotName, string archetype, int kitSize)
        {
            return Line(slotName, "the " + archetype + " kit uses " + kitSize + " weapon slot(s)");
        }

        /// <summary>An item was chosen for the slot but could not be taken (taken by another slot, not in stock).</summary>
        public static string NotAvailable(string slotName, string itemId)
        {
            return Line(slotName, "chosen " + itemId + " is not available in the inventory");
        }

        /// <summary>Shopping found an offer for the role slot but bought none (affordability, share cap or margin).</summary>
        public static string NoneBought(string slotName, int budgetLeft)
        {
            return Line(slotName, "none bought (budget " + budgetLeft + " left)");
        }

        /// <summary>No usable offer for the role slot in this town.</summary>
        public static string NoneOnOffer(string slotName, string archetype)
        {
            return Line(slotName, "nothing on offer fits " + archetype);
        }

        private static string Line(string slotName, string reason)
        {
            return "slot " + slotName + " stays empty: " + reason;
        }
    }
}
