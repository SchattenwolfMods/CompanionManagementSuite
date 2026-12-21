using System;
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
    }

    /// <summary>
    /// Engine-free decisions of the shopping row in the hero detail (D19 view C): the next weekly amount, which buttons are
    /// enabled, the state after the toggle and the note. The view model only maps the results to texts and writes the account.
    /// </summary>
    public static class HeroShoppingRules
    {
        /// <summary>Income percent per click of minus/plus (the Clan panel slider uses the same step).</summary>
        public const int Step = 1;

        /// <summary>
        /// The income percentage after one click: <paramref name="direction"/> above 0 is plus, below 0 is minus. A value off
        /// the step grid first snaps to the grid in the clicked direction; the result stays within 0..<paramref name="maxAmount"/>,
        /// itself snapped down to the grid.
        /// </summary>
        public static int NextAmount(int current, int direction, int maxAmount)
        {
            int max = Math.Max(0, maxAmount) / Step * Step;
            int value = Math.Max(0, Math.Min(max, current));
            int floor = value / Step * Step;
            int next;
            if (direction > 0)
            {
                next = floor + Step;
            }
            else if (direction < 0)
            {
                next = value == floor ? floor - Step : floor;
            }
            else
            {
                next = value;
            }

            return Math.Max(0, Math.Min(max, next));
        }

        /// <summary>Plus works with an account that is not unlimited and below the maximum.</summary>
        public static bool PlusEnabled(bool hasAccount, bool unlimited, int weekly, int maxAmount)
        {
            return hasAccount && !unlimited && NextAmount(weekly, 1, maxAmount) != Math.Max(0, Math.Min(maxAmount, weekly));
        }

        /// <summary>Minus works with an account that is unlimited (turns it off) or has a weekly amount above 0.</summary>
        public static bool MinusEnabled(bool hasAccount, bool unlimited, int weekly)
        {
            return hasAccount && (unlimited || weekly > 0);
        }

        /// <summary>The "shops on own" state after the toggle: no account counts as Off, so the click turns it on.</summary>
        public static bool ShopsAfterToggle(bool hasAccount, bool shopsOnOwn)
        {
            return !(hasAccount && shopsOnOwn);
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
