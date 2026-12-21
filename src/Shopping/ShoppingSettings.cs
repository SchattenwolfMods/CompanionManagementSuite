namespace CompanionSuite.Shopping
{
    /// <summary>Tunables for market shopping (MCM group "7. Shopping"). Defaults are the shipped behaviour.</summary>
    public sealed class ShoppingSettings
    {
        /// <summary>
        /// Highest share of the available budget one purchase step (one slot, or a ranged weapon plus its
        /// ammo as one step) may cost in buy price, measured against the budget at the start of the plan.
        /// </summary>
        public double MaxShareOfBudgetPerItem { get; set; } = 0.40;

        /// <summary>
        /// A candidate only replaces a worn item if candidate.Effectiveness &gt;= worn.Effectiveness x (1 + margin).
        /// An empty slot needs no margin.
        /// </summary>
        public double ImprovementMargin { get; set; } = 0.10;

        /// <summary>Buy a first mount if the hero has none (mounted archetypes only).</summary>
        public bool BuyHorseIfNone { get; set; } = true;

        /// <summary>Minimum Riding skill for buying a first horse.</summary>
        public int MinRidingForFirstHorse { get; set; } = 30;

        /// <summary>Prefer qualifying own party loot (price 0) over market offers.</summary>
        public bool UseOwnLootFirst { get; set; } = true;

        /// <summary>
        /// A copy for one request with only <see cref="MaxShareOfBudgetPerItem"/> changed. The shared settings object is
        /// never mutated (the pool path must not leak its cap to leaders).
        /// </summary>
        public ShoppingSettings WithMaxShareOfBudgetPerItem(double share)
        {
            var copy = (ShoppingSettings)MemberwiseClone();
            copy.MaxShareOfBudgetPerItem = share;
            return copy;
        }
    }
}
