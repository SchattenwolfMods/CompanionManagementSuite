using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Suitability;

namespace CompanionSuite.Shopping
{
    /// <summary>
    /// Price-aware shopping on top of the shared selection core (<see cref="IArmorSelector"/>,
    /// <see cref="IWeaponSelector"/>, <see cref="ItemRanking"/>). Pure and deterministic.
    /// </summary>
    public sealed class ShoppingPlanner
    {
        private readonly IArmorSelector _armorSelector;
        private readonly IWeaponSelector _weaponSelector;

        public ShoppingPlanner()
            : this(new ArmorSelector(), new WeaponSelector())
        {
        }

        public ShoppingPlanner(IArmorSelector armorSelector, IWeaponSelector weaponSelector)
        {
            _armorSelector = armorSelector;
            _weaponSelector = weaponSelector;
        }

        /// <summary>
        /// Walk <see cref="ShoppingStep"/> in order; per step buy the best usable, affordable offer that
        /// beats the worn item by the improvement margin, within the per-item share and the remaining
        /// budget (net of resale). Same input always yields the same plan.
        /// </summary>
        public ShoppingPlan Plan(ShoppingRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }

            var run = new PlanRun(request);
            AddArmorStep(run, ShoppingStep.Body, EquipSlot.Body, ItemCategory.BodyArmor);
            AddWeaponStep(run);
            AddArmorStep(run, ShoppingStep.Head, EquipSlot.Head, ItemCategory.HeadArmor);
            AddArmorStep(run, ShoppingStep.Leg, EquipSlot.Leg, ItemCategory.LegArmor);
            AddArmorStep(run, ShoppingStep.Gloves, EquipSlot.Gloves, ItemCategory.HandArmor);
            AddArmorStep(run, ShoppingStep.Cape, EquipSlot.Cape, ItemCategory.Cape);
            AddHorseStep(run);
            AddHarnessStep(run);
            return Finish(run);
        }

        // ---- what the role wants but the plan leaves empty --------------------------------------

        private ShoppingPlan Finish(PlanRun run)
        {
            ShoppingRequest request = run.Request;
            bool mounted = request.Archetype == CombatArchetype.Cavalry
                || request.Archetype == CombatArchetype.HorseArcher
                || request.Archetype == CombatArchetype.MountedSkirmisher;

            var armor = new List<KeyValuePair<EquipSlot, bool>>();
            AddUnfilled(armor, run, EquipSlot.Head, ItemCategory.HeadArmor, ShoppingStep.Head, true);
            AddUnfilled(armor, run, EquipSlot.Body, ItemCategory.BodyArmor, ShoppingStep.Body, true);
            AddUnfilled(armor, run, EquipSlot.Leg, ItemCategory.LegArmor, ShoppingStep.Leg, true);
            AddUnfilled(armor, run, EquipSlot.Gloves, ItemCategory.HandArmor, ShoppingStep.Gloves, true);
            AddUnfilled(armor, run, EquipSlot.Cape, ItemCategory.Cape, ShoppingStep.Cape, true);
            AddUnfilled(armor, run, EquipSlot.Mount, ItemCategory.Mount, ShoppingStep.Horse, mounted);
            AddUnfilled(armor, run, EquipSlot.MountHarness, ItemCategory.MountHarness, ShoppingStep.Harness, mounted && run.Mount != null);

            return new ShoppingPlan(run.Purchases, armor, UnfilledWeapons(run), run.Remaining);
        }

        private static void AddUnfilled(
            List<KeyValuePair<EquipSlot, bool>> unfilled, PlanRun run, EquipSlot slot, ItemCategory category, ShoppingStep step, bool wanted)
        {
            if (!wanted || run.WornIn(slot) != null || run.Purchases.Any(p => p.Step == step))
            {
                return;
            }

            bool onOffer = run.Request.Offers.Any(o => o.Item.Category == category && ArmorSelector.IsUsable(o.Item, run.Request.Hero));
            unfilled.Add(new KeyValuePair<EquipSlot, bool>(slot, onOffer));
        }

        /// <summary>Pieces of the role kit (built from worn items and every usable offer) that nothing in this plan provides.</summary>
        private int UnfilledWeapons(PlanRun run)
        {
            ShoppingRequest request = run.Request;
            Purchase weapons = run.Purchases.FirstOrDefault(p => p.Step == ShoppingStep.Weapons);
            var kept = request.WornWeapons
                .Where(w => weapons == null || !weapons.Replaced.Any(r => r.Item.ItemId == w.Item.ItemId))
                .Select(w => w.Item.ItemId)
                .ToList();
            if (weapons != null)
            {
                kept.AddRange(weapons.Acquired.Select(o => o.Item.ItemId));
            }

            var candidates = request.WornWeapons.Select(w => w.Item).ToList();
            candidates.AddRange(request.Offers.Where(o => IsWeapon(o.Item.Category)).Select(o => o.Item));
            IReadOnlyList<ItemView> kit = _weaponSelector.SelectWeapons(request.Archetype, candidates, request.Hero);
            return kit.Count(item => !kept.Contains(item.ItemId));
        }

        // ---- armor / mount / harness ----------------------------------------------------------

        private void AddArmorStep(PlanRun run, ShoppingStep step, EquipSlot slot, ItemCategory category)
        {
            WornItem worn = run.WornIn(slot);
            MarketOffer offer = ChooseArmorOffer(run, slot, category, worn, null);
            if (offer != null)
            {
                run.Commit(step, new[] { offer }, WornList(worn));
            }
        }

        private void AddHorseStep(PlanRun run)
        {
            WornItem worn = run.WornIn(EquipSlot.Mount);
            if (worn == null && !MayBuyFirstHorse(run.Request))
            {
                return;
            }

            MarketOffer offer = ChooseArmorOffer(run, EquipSlot.Mount, ItemCategory.Mount, worn, null);
            if (offer != null)
            {
                run.Commit(ShoppingStep.Horse, new[] { offer }, WornList(worn));
                run.Mount = offer.Item;
            }
        }

        private void AddHarnessStep(PlanRun run)
        {
            if (run.Mount == null)
            {
                return;
            }

            WornItem worn = run.WornIn(EquipSlot.MountHarness);
            MarketOffer offer = ChooseArmorOffer(run, EquipSlot.MountHarness, ItemCategory.MountHarness, worn, run.Mount);
            if (offer != null)
            {
                run.Commit(ShoppingStep.Harness, new[] { offer }, WornList(worn));
            }
        }

        private static bool MayBuyFirstHorse(ShoppingRequest request)
        {
            ShoppingSettings settings = request.Settings;
            return settings.BuyHorseIfNone
                && request.Hero.GetSkill(Skills.Riding) >= settings.MinRidingForFirstHorse;
        }

        /// <summary>Best qualifying offer for one armor-like slot; own loot pool first when enabled.</summary>
        private MarketOffer ChooseArmorOffer(
            PlanRun run, EquipSlot slot, ItemCategory category, WornItem worn, ItemView mount)
        {
            foreach (IReadOnlyList<MarketOffer> pool in run.Pools())
            {
                MarketOffer offer = ChooseFromPool(run, pool, slot, category, worn, mount);
                if (offer != null)
                {
                    return offer;
                }
            }

            return null;
        }

        private MarketOffer ChooseFromPool(
            PlanRun run,
            IReadOnlyList<MarketOffer> pool,
            EquipSlot slot,
            ItemCategory category,
            WornItem worn,
            ItemView mount)
        {
            var qualifying = pool
                .Where(o => o.Item.Category == category && run.Qualifies(o.BuyPrice, o.Item, worn))
                .ToList();
            if (qualifying.Count == 0)
            {
                return null;
            }

            var candidates = qualifying.Select(o => o.Item).ToList();
            if (mount != null)
            {
                candidates.Add(mount);
            }

            IReadOnlyDictionary<EquipSlot, ItemView> picked =
                _armorSelector.SelectArmor(run.Request.Archetype, candidates, run.Request.Hero);
            ItemView best;
            if (!picked.TryGetValue(slot, out best))
            {
                return null;
            }

            return CheapestEquallyRanked(qualifying, best);
        }

        /// <summary>
        /// The cheapest offer among those ranked exactly like <paramref name="best"/> (same effectiveness, tier,
        /// category and usability, e.g. two modifier variants of one item); lowest item id breaks a price tie.
        /// </summary>
        private static MarketOffer CheapestEquallyRanked(IReadOnlyList<MarketOffer> offers, ItemView best)
        {
            MarketOffer chosen = null;
            foreach (MarketOffer offer in offers)
            {
                if (!SameRank(offer.Item, best))
                {
                    continue;
                }

                if (chosen == null
                    || offer.BuyPrice < chosen.BuyPrice
                    || (offer.BuyPrice == chosen.BuyPrice
                        && string.CompareOrdinal(offer.Item.ItemId, chosen.Item.ItemId) < 0))
                {
                    chosen = offer;
                }
            }

            return chosen;
        }

        private static bool SameRank(ItemView a, ItemView b)
        {
            return a.Category == b.Category
                && a.Effectiveness == b.Effectiveness
                && a.Tier == b.Tier
                && a.RequiredSkillId == b.RequiredSkillId
                && a.Difficulty == b.Difficulty;
        }

        // ---- weapons --------------------------------------------------------------------------

        private void AddWeaponStep(PlanRun run)
        {
            foreach (IReadOnlyList<MarketOffer> pool in run.Pools())
            {
                if (TryCommitWeapons(run, pool))
                {
                    return;
                }
            }
        }

        private bool TryCommitWeapons(PlanRun run, IReadOnlyList<MarketOffer> pool)
        {
            IReadOnlyList<WornItem> worn = run.Request.WornWeapons;
            // Only offers that can be paid at all may take part in the selection; otherwise the best
            // weapon overall wins the pick, fails the budget check and blocks every cheaper improvement.
            int maxResale = worn.Sum(w => w.ResalePrice);
            var candidates = worn.Select(w => w.Item).ToList();
            candidates.AddRange(pool
                .Where(o => IsWeapon(o.Item.Category) && run.Fits(o.BuyPrice, maxResale) && !IsNoBetterVariantOfWorn(o.Item, worn, run.Request.Archetype))
                .Select(o => o.Item));

            IReadOnlyList<ItemView> target =
                _weaponSelector.SelectWeapons(run.Request.Archetype, candidates, run.Request.Hero);

            List<MarketOffer> acquired = NewWeaponOffers(pool, worn, target);
            if (acquired.Count == 0)
            {
                return false;
            }

            List<WornItem> replaced = worn.Where(w => !ContainsId(target, w.Item.ItemId)).ToList();
            if (!FillsEmptySlot(worn, target, replaced)
                && !WeaponsImprove(worn, target, run.Request.Settings.ImprovementMargin))
            {
                return false;
            }

            if (!run.Fits(acquired.Sum(o => o.BuyPrice), replaced.Sum(w => w.ResalePrice)))
            {
                return false;
            }

            run.Commit(ShoppingStep.Weapons, acquired, replaced);
            return true;
        }

        /// <summary>
        /// Another variant ("id|modifier" or plain "id") of a worn weapon that is not rated higher. The selector breaks such a tie by
        /// item id, which would swap the worn piece for a pointless purchase whenever another slot improves.
        /// </summary>
        private static bool IsNoBetterVariantOfWorn(ItemView offer, IReadOnlyList<WornItem> worn, CombatArchetype archetype)
        {
            // Only the skirmisher roles carry two thrown stacks: there another variant may be the second stack, not a swap.
            if (offer.Category == ItemCategory.Thrown
                && (archetype == CombatArchetype.Skirmisher || archetype == CombatArchetype.MountedSkirmisher))
            {
                return false;
            }

            string baseId = BaseId(offer.ItemId);
            return worn.Any(w => w.Item.ItemId != offer.ItemId
                && BaseId(w.Item.ItemId) == baseId
                && offer.Effectiveness <= w.Item.Effectiveness);
        }

        private static string BaseId(string itemId)
        {
            int bar = itemId.IndexOf('|');
            return bar < 0 ? itemId : itemId.Substring(0, bar);
        }

        private static List<MarketOffer> NewWeaponOffers(
            IReadOnlyList<MarketOffer> pool, IReadOnlyList<WornItem> worn, IReadOnlyList<ItemView> target)
        {
            var acquired = new List<MarketOffer>();
            foreach (ItemView item in target)
            {
                if (worn.Any(w => w.Item.ItemId == item.ItemId))
                {
                    continue;
                }

                MarketOffer offer = CheapestOffer(pool.Where(o => o.Item.ItemId == item.ItemId).ToList(), item);
                if (offer != null)
                {
                    acquired.Add(offer);
                }
            }

            return acquired;
        }

        /// <summary>
        /// The kit keeps every worn weapon and adds pieces for empty weapon slots (shield, second weapon, ammo): a missing
        /// piece is a need, so no improvement margin applies, like for an empty armor slot.
        /// </summary>
        private static bool FillsEmptySlot(IReadOnlyList<WornItem> worn, IReadOnlyList<ItemView> target, IReadOnlyList<WornItem> replaced)
        {
            return replaced.Count == 0 && target.Count > worn.Count;
        }

        /// <summary>The loadout as a whole must beat the worn one: total effectiveness with the margin.</summary>
        private static bool WeaponsImprove(IReadOnlyList<WornItem> worn, IReadOnlyList<ItemView> target, double margin)
        {
            double wornTotal = worn.Sum(w => (double)w.Item.Effectiveness);
            double targetTotal = target.Sum(i => (double)i.Effectiveness);
            if (worn.Count == 0)
            {
                return true;
            }

            return targetTotal > wornTotal && targetTotal >= wornTotal * (1 + margin);
        }

        private static bool IsWeapon(ItemCategory category)
        {
            return category >= ItemCategory.OneHandedWeapon && category <= ItemCategory.Bolts;
        }

        // ---- shared helpers -------------------------------------------------------------------

        private static bool ContainsId(IReadOnlyList<ItemView> items, string id)
        {
            return items.Any(i => i.ItemId == id);
        }

        private static IReadOnlyList<WornItem> WornList(WornItem worn)
        {
            return worn == null ? new List<WornItem>() : new List<WornItem> { worn };
        }

        /// <summary>The offer for <paramref name="item"/> with the lowest price (first one on ties).</summary>
        private static MarketOffer CheapestOffer(IReadOnlyList<MarketOffer> offers, ItemView item)
        {
            MarketOffer best = null;
            foreach (MarketOffer offer in offers)
            {
                if (offer.Item.ItemId == item.ItemId && (best == null || offer.BuyPrice < best.BuyPrice))
                {
                    best = offer;
                }
            }

            return best;
        }

        /// <summary>Mutable state of one planning pass: remaining budget, mount and collected purchases.</summary>
        private sealed class PlanRun
        {
            private readonly double _shareCap;
            private int _remaining;
            private int _townGold;

            public PlanRun(ShoppingRequest request)
            {
                Request = request;
                _remaining = request.AvailableBudget;
                _townGold = request.TownGold;
                _shareCap = request.Settings.MaxShareOfBudgetPerItem * request.AvailableBudget;
                Purchases = new List<Purchase>();

                WornItem mount = WornIn(EquipSlot.Mount);
                Mount = mount == null ? null : mount.Item;
            }

            public ShoppingRequest Request { get; }

            public int Remaining
            {
                get { return _remaining; }
            }

            public List<Purchase> Purchases { get; }

            /// <summary>Mount worn or bought earlier in this plan; harness needs one.</summary>
            public ItemView Mount { get; set; }

            public WornItem WornIn(EquipSlot slot)
            {
                WornItem worn;
                return Request.WornArmor.TryGetValue(slot, out worn) ? worn : null;
            }

            /// <summary>Offer pools in preference order: own loot (if enabled and present), then everything.</summary>
            public IEnumerable<IReadOnlyList<MarketOffer>> Pools()
            {
                if (Request.Settings.UseOwnLootFirst)
                {
                    var loot = Request.Offers.Where(o => o.Source == OfferSource.PartyLoot).ToList();
                    if (loot.Count > 0)
                    {
                        yield return loot;
                    }
                }

                yield return Request.Offers;
            }

            /// <summary>Margin, share and budget check for a single-item step.</summary>
            public bool Qualifies(int buyPrice, ItemView candidate, WornItem worn)
            {
                if (worn != null && !BeatsWorn(candidate, worn.Item))
                {
                    return false;
                }

                return Fits(buyPrice, worn == null ? 0 : worn.ResalePrice);
            }

            /// <summary>Share and budget check; resale counts only as far as the town can still pay it.</summary>
            public bool Fits(int buyPrice, int resale)
            {
                return buyPrice <= _shareCap && buyPrice - Math.Min(resale, _townGold) <= _remaining;
            }

            public void Commit(ShoppingStep step, IReadOnlyList<MarketOffer> acquired, IReadOnlyList<WornItem> replaced)
            {
                var purchase = new Purchase(step, acquired, replaced, _townGold);
                _remaining -= purchase.NetCost;
                _townGold -= purchase.ResalePrice;
                Purchases.Add(purchase);
            }

            private bool BeatsWorn(ItemView candidate, ItemView worn)
            {
                double needed = worn.Effectiveness * (1 + Request.Settings.ImprovementMargin);
                return candidate.Effectiveness > worn.Effectiveness && candidate.Effectiveness >= needed;
            }
        }
    }
}
