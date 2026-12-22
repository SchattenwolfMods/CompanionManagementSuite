using System;
using System.Collections.Generic;
using CompanionSuite.Equip;

namespace CompanionSuite.Shopping
{
    /// <summary>The fixed shopping priority; the enum order IS the priority order.</summary>
    public enum ShoppingStep
    {
        Body = 0,
        Weapons = 1,
        Head = 2,
        Leg = 3,
        Gloves = 4,
        Cape = 5,
        Horse = 6,
        Harness = 7,
    }

    /// <summary>One planned step: the acquired item(s) and the worn item(s) they replace.</summary>
    public sealed class Purchase
    {
        public Purchase(
            ShoppingStep step,
            IReadOnlyList<MarketOffer> acquired,
            IReadOnlyList<WornItem> replaced,
            int townGold = int.MaxValue,
            bool byPreference = false)
        {
            if (acquired == null)
            {
                throw new ArgumentNullException("acquired");
            }

            Step = step;
            ByPreference = byPreference;
            Acquired = acquired;
            Replaced = replaced ?? new List<WornItem>();

            int buy = 0;
            for (int i = 0; i < Acquired.Count; i++)
            {
                buy += Acquired[i].BuyPrice;
            }

            int resale = 0;
            for (int i = 0; i < Replaced.Count; i++)
            {
                // A piece that is kept for its value is never sold, so nothing is credited for it.
                if (!ReplacedGearRule.KeepsForValue(byPreference, Replaced[i].Item.Value, ReplacementValue(Acquired)))
                {
                    resale += Replaced[i].ResalePrice;
                }
            }

            BuyPrice = buy;
            ResalePrice = Math.Min(resale, Math.Max(0, townGold));
        }

        /// <summary>The value a replaced piece is compared with: that of the most valuable piece the step acquires.</summary>
        public static int ReplacementValue(IReadOnlyList<MarketOffer> acquired)
        {
            int value = 0;
            for (int i = 0; i < acquired.Count; i++)
            {
                value = Math.Max(value, acquired[i].Item.Value);
            }

            return value;
        }

        public ShoppingStep Step { get; }

        /// <summary>The loadout preference decided this pick (the proof log names it).</summary>
        public bool ByPreference { get; }

        /// <summary>Offers taken. Exactly one, except a ranged weapon step: weapon plus its ammo (both or neither).</summary>
        public IReadOnlyList<MarketOffer> Acquired { get; }

        /// <summary>Worn items that are displaced and sold back (empty if the slot was empty).</summary>
        public IReadOnlyList<WornItem> Replaced { get; }

        /// <summary>Sum of the acquired buy prices.</summary>
        public int BuyPrice { get; }

        /// <summary>Resale of the replaced items as planned: their summed price, capped at the town's gold.</summary>
        public int ResalePrice { get; }

        /// <summary>Buy price minus resale.</summary>
        public int NetCost
        {
            get { return BuyPrice - ResalePrice; }
        }
    }
}
