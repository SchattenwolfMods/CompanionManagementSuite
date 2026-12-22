using CompanionSuite.Shopping;

namespace CompanionSuite.Core
{
    /// <summary>The note line under the shopping row of the hero detail (D19 view C). <see cref="None"/> = nothing blocks buying.</summary>
    public enum ShoppingNote
    {
        None = 0,

        /// <summary>The hero's Equip level is not Auto.</summary>
        AutoEquipOff = 1,

        /// <summary>The player's gold is at or below the reserve.</summary>
        ReserveReached = 2,

        /// <summary>The balance is empty and the weekly amount is above 0: the next allowance day fills it.</summary>
        BalanceEmpty = 3,

        /// <summary>The balance is empty and the weekly amount is 0: nothing will ever be saved.</summary>
        WeeklyZero = 4,

        /// <summary>The equipment pool is off: nothing is bought and saved gold is not spent (T-0707 OPEN-2).</summary>
        PoolOff = 5,

        /// <summary>Castle governor: never a recipient of the pool and never at a market.</summary>
        CastleExcluded = 6,
    }

    /// <summary>Where a pool-funded hero buys.</summary>
    public enum PoolShopPlace
    {
        /// <summary>Main-party companion: when the player enters a town, inventory first.</summary>
        TownEntry = 0,

        /// <summary>Governor or idle hero: every few days at the market of the town he is in.</summary>
        DailyVisit = 1,

        /// <summary>Castle governor: not at all.</summary>
        CastleExcluded = 2,
    }

    /// <summary>
    /// Engine-free decisions of the shopping row in the hero detail (D19 view C): the pool row, the state after the toggle and the note. The view model only maps the results to texts and writes the account.
    /// </summary>
    public static class HeroShoppingRules
    {
        /// <summary>
        /// The detail row of a pool-funded hero (main-party companion, governor, idle hero): only for an eligible hero who is not
        /// an own-party leader. A leader keeps his percent stepper in the Clan panel and sees no pool row here.
        /// </summary>
        public static bool ShowsPoolRow(bool isEligible, bool isOwnPartyLeader)
        {
            return isEligible && !isOwnPartyLeader;
        }

        /// <summary>A companion of the main party buys with the player, whatever post he holds; else a castle governor never buys.</summary>
        public static PoolShopPlace ShopPlaceFor(bool inMainParty, bool castleGovernor)
        {
            return inMainParty ? PoolShopPlace.TownEntry : castleGovernor ? PoolShopPlace.CastleExcluded : PoolShopPlace.DailyVisit;
        }

        /// <summary>The pool pays a hero who has no entry yet (the entry opens with shopping on) or whose entry shops on its own.</summary>
        public static bool PoolShopsOn(bool hasAccount, bool shopsOnOwn)
        {
            return !hasAccount || shopsOnOwn;
        }

        /// <summary>The "shops on own" state after the toggle: the opposite of <see cref="PoolShopsOn"/>.</summary>
        public static bool ShopsAfterToggle(bool hasAccount, bool shopsOnOwn)
        {
            return !PoolShopsOn(hasAccount, shopsOnOwn);
        }

        /// <summary>
        /// The note of a pool-funded hero: a castle governor is excluded whatever else applies; with the pool off that is the
        /// one thing that matters (nothing is spent at P = 0), otherwise <see cref="NoteFor"/> with what the next payday adds.
        /// </summary>
        public static ShoppingNote PoolNoteFor(MainPartyShoppingSkip skip, int poolPercent, int nextCredit, PoolShopPlace place)
        {
            if (place == PoolShopPlace.CastleExcluded)
            {
                return ShoppingNote.CastleExcluded;
            }

            return poolPercent <= 0 ? ShoppingNote.PoolOff : NoteFor(skip, nextCredit);
        }

        /// <summary>
        /// Maps the reason a hero does not shop to the note line. Only reasons the player can act on show a note: the hero's own
        /// switch (no account, shopping off) is already visible on the toggle.
        /// </summary>
        public static ShoppingNote NoteFor(MainPartyShoppingSkip skip, int weekly)
        {
            switch (skip)
            {
                case MainPartyShoppingSkip.AutoEquipNotAuto: return ShoppingNote.AutoEquipOff;
                case MainPartyShoppingSkip.ReserveReached: return ShoppingNote.ReserveReached;
                case MainPartyShoppingSkip.BalanceEmpty: return weekly > 0 ? ShoppingNote.BalanceEmpty : ShoppingNote.WeeklyZero;
                default: return ShoppingNote.None;
            }
        }
    }
}
