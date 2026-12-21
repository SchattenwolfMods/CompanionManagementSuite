using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using CompanionSuite.Suitability;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>T-0686: empty slots are filled (no margin), left alone when the kit or a lock says so, named and explained.</summary>
    public class EmptySlotTests
    {
        private static ItemView Item(string id, ItemCategory cat, float eff)
        {
            return new ItemView(id, cat, eff, 1, null, 0);
        }

        private static ShoppingPlan Plan(CombatArchetype archetype, List<MarketOffer> offers, List<WornItem> wornWeapons)
        {
            var request = new ShoppingRequest(
                archetype,
                new FakeHeroStats(),
                new Dictionary<EquipSlot, WornItem>(),
                wornWeapons,
                offers,
                1000,
                new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 },
                int.MaxValue);
            return new ShoppingPlanner().Plan(request);
        }

        private static List<string> Bought(ShoppingPlan plan)
        {
            return plan.Purchases.SelectMany(p => p.Acquired).Select(o => o.Item.ItemId).ToList();
        }

        [Fact]
        public void PartiallyEmptyLoadout_NeededShield_IsBoughtWithoutMargin()
        {
            // Worn sword 100; a shield of effectiveness 5 adds only 5 % to the total, below the 10 % margin.
            var sword = Item("sword", ItemCategory.OneHandedWeapon, 100f);
            var shield = Item("shield", ItemCategory.Shield, 5f);
            var worn = new List<WornItem> { new WornItem(sword, 10) };
            var offers = new List<MarketOffer> { new MarketOffer(shield, 50, OfferSource.TownMarket) };

            ShoppingPlan plan = Plan(CombatArchetype.Infantry, offers, worn);

            Assert.Equal(new[] { "shield" }, Bought(plan));
        }

        [Fact]
        public void SwapPlusAddedPiece_StillNeedsTheMargin()
        {
            // Kit [B, shield, A]: A2 (100) is replaced by B (105) and a shield is added; total 206 < 200 x 1.10, so the swap is no need.
            var worn = new List<WornItem>
            {
                new WornItem(Item("A", ItemCategory.OneHandedWeapon, 100f), 10),
                new WornItem(Item("A2", ItemCategory.OneHandedWeapon, 99f), 10),
            };
            var offers = new List<MarketOffer>
            {
                new MarketOffer(Item("B", ItemCategory.OneHandedWeapon, 105f), 50, OfferSource.TownMarket),
                new MarketOffer(Item("shield", ItemCategory.Shield, 1f), 5, OfferSource.TownMarket),
            };

            Assert.Empty(Plan(CombatArchetype.Infantry, offers, worn).Purchases);
        }

        [Fact]
        public void PieceAlreadyWorn_IsNotBoughtAgain()
        {
            var sword = Item("sword", ItemCategory.OneHandedWeapon, 100f);
            var shield = Item("shield", ItemCategory.Shield, 5f);
            var worn = new List<WornItem> { new WornItem(sword, 10), new WornItem(shield, 5) };
            var offers = new List<MarketOffer> { new MarketOffer(shield, 50, OfferSource.TownMarket) };

            Assert.Empty(Plan(CombatArchetype.Infantry, offers, worn).Purchases);
        }

        [Fact]
        public void Plan_ReportsRoleSlotsItLeavesEmpty_OnlyForWantedSlots()
        {
            // Infantry, nothing bought for the body (too expensive), no head offer, no mount wanted.
            var offers = new List<MarketOffer> { new MarketOffer(Item("mail", ItemCategory.BodyArmor, 50f), 5000, OfferSource.TownMarket) };

            ShoppingPlan plan = Plan(CombatArchetype.Infantry, offers, new List<WornItem>());

            var map = plan.UnfilledArmor.ToDictionary(p => p.Key, p => p.Value);
            Assert.True(map[EquipSlot.Body]);
            Assert.False(map[EquipSlot.Head]);
            Assert.False(map.ContainsKey(EquipSlot.Mount));
            Assert.False(map.ContainsKey(EquipSlot.MountHarness));
            Assert.Equal(0, plan.UnfilledWeapons);
            Assert.Equal(1000, plan.RemainingBudget);
        }

        [Fact]
        public void SlotTheKitLeavesEmpty_NothingIsBought()
        {
            // Infantry kit takes no bow or arrows: the offers fit no slot, so nothing is bought.
            var sword = Item("sword", ItemCategory.TwoHandedWeapon, 100f);
            var worn = new List<WornItem> { new WornItem(sword, 10) };
            var offers = new List<MarketOffer>
            {
                new MarketOffer(Item("bow", ItemCategory.Bow, 50f), 50, OfferSource.TownMarket),
                new MarketOffer(Item("arrows", ItemCategory.Arrows, 5f), 5, OfferSource.TownMarket),
            };

            Assert.Empty(Plan(CombatArchetype.Infantry, offers, worn).Purchases);
        }

        [Fact]
        public void LockedSlot_IsNeverAssigned_AndKeepsItsItem()
        {
            var kit = new List<ItemView> { Item("sword", ItemCategory.OneHandedWeapon, 10f), Item("shield", ItemCategory.Shield, 10f) };
            // Slot 0 holds a locked axe that is not in the kit; slots 1..3 are empty.
            ItemView[] plan = WeaponSlotPlanner.Assign(kit, new string[] { "axe", null, null, null }, new[] { true, false, false, false });

            Assert.Null(plan[0]);
            Assert.Equal("sword", plan[1].ItemId);
            Assert.Equal("shield", plan[2].ItemId);
        }

        private static readonly bool[] NoLocks = { false, false, false, false };

        private static ItemView[] Run(ItemView[] kitArr, params string[] worn)
        {
            return WeaponSlotPlanner.Assign(kitArr, worn, NoLocks);
        }

        [Fact]
        public void Upgrade_ReplacesTheWornNonKitWeapon_InsteadOfFillingAnEmptySlot()
        {
            // Sword A and shield worn, slots 2/3 empty, better sword B in the kit: B takes A's slot.
            var plan = Run(new[] { Item("swordB", ItemCategory.OneHandedWeapon, 20f), Item("shield", ItemCategory.Shield, 10f) },
                "swordA", "shield", null, null);

            Assert.Equal("swordB", plan[0].ItemId);
            Assert.Equal("shield", plan[1].ItemId);
            Assert.Null(plan[2]);
            Assert.Null(plan[3]);
        }

        [Fact]
        public void RoleChange_TheOffRoleWeaponsAreReplacedBeforeEmptySlots()
        {
            // Archer kit worn (bow, arrows); Infantry kit [sword, shield] takes the bow and arrow slots.
            var plan = Run(new[] { Item("sword", ItemCategory.OneHandedWeapon, 20f), Item("shield", ItemCategory.Shield, 10f) },
                "bow", "arrows", null, null);

            Assert.Equal("sword", plan[0].ItemId);
            Assert.Equal("shield", plan[1].ItemId);
            Assert.Null(plan[2]);
        }

        [Fact]
        public void KitLargerThanTheFreeSlots_UsesUnwantedSlotsFirstThenEmptyOnes()
        {
            var kit = new[]
            {
                Item("a", ItemCategory.OneHandedWeapon, 1f), Item("b", ItemCategory.Shield, 1f),
                Item("c", ItemCategory.Polearm, 1f), Item("d", ItemCategory.Thrown, 1f),
            };
            var plan = Run(kit, "old", null, "keep", null);

            // "keep" is not in the kit either: both worn non-kit slots go first, then the empty ones.
            Assert.Equal(new[] { "a", "b", "c", "d" }, plan.Select(p => p.ItemId).OrderBy(x => x).ToArray());
            Assert.Equal("a", plan[0].ItemId);
            Assert.Equal("b", plan[2].ItemId);
        }

        [Fact]
        public void LockedWornKitItem_StaysInItsSlot()
        {
            var kit = new[] { Item("sword", ItemCategory.OneHandedWeapon, 1f), Item("shield", ItemCategory.Shield, 1f) };
            var plan = WeaponSlotPlanner.Assign(kit, new string[] { null, "sword", null, null }, new[] { false, true, false, false });

            Assert.Equal("sword", plan[1].ItemId);
            Assert.Equal("shield", plan[0].ItemId);
        }

        [Fact]
        public void KitItemAlreadyWorn_StaysInItsSlot_AndFillsOnlyEmptySlots()
        {
            var kit = new List<ItemView> { Item("lance", ItemCategory.Polearm, 10f), Item("shield", ItemCategory.Shield, 10f), Item("sword", ItemCategory.OneHandedWeapon, 10f) };
            ItemView[] plan = WeaponSlotPlanner.Assign(kit, new string[] { null, "sword", null, null }, new[] { false, false, false, false });

            Assert.Equal("sword", plan[1].ItemId);
            Assert.Equal(3, plan.Count(p => p != null));
            Assert.Equal(3, plan.Where(p => p != null).Select(p => p.ItemId).Distinct().Count());
        }

        [Fact]
        public void InfantryKit_WithTwoOneHanders_KeepsTheWornWorseOneAsBackupAndPutsTheBetterInAnEmptySlot()
        {
            // Rig job 20261221-190419-3ed3 (companion.empty-slots, phase 2): Infantry kit = best melee + shield + next-best melee as
            // backup (WeaponSelector.BuildMeleeLoadout). With only two one-handers the worn tier-2 sword is itself a kit item, so
            // T-0686 keeps it in its slot and the tier-4 sword takes an empty slot.
            var worse = Item("empire_sword_1_t2", ItemCategory.OneHandedWeapon, 68f);
            var better = Item("empire_sword_4_t4", ItemCategory.OneHandedWeapon, 82f);
            var shield = Item("leather_round_shield", ItemCategory.Shield, 110f);
            IReadOnlyList<ItemView> kit = new WeaponSelector().SelectWeapons(
                CombatArchetype.Infantry, new List<ItemView> { worse, better, shield }, new FakeHeroStats());

            Assert.Equal(new[] { "empire_sword_4_t4", "leather_round_shield", "empire_sword_1_t2" }, kit.Select(k => k.ItemId).ToArray());

            ItemView[] plan = WeaponSlotPlanner.Assign(kit, new string[] { "empire_sword_1_t2", "leather_round_shield", null, null }, NoLocks);
            Assert.Equal("empire_sword_1_t2", plan[0].ItemId);
            Assert.Equal("leather_round_shield", plan[1].ItemId);
            Assert.Equal("empire_sword_4_t4", plan[2].ItemId);
            Assert.Null(plan[3]);
        }

        [Fact]
        public void CavalryKit_NeverPlacesTheSameOneHanderInTwoSlots()
        {
            // The selector never repeats an item id for one kit ...
            var sword = Item("vlandia_sword_1_t2", ItemCategory.OneHandedWeapon, 20f);
            var candidates = new List<ItemView> { sword, Item("shield", ItemCategory.Shield, 10f) };
            IReadOnlyList<ItemView> kit = new WeaponSelector().SelectWeapons(CombatArchetype.Cavalry, candidates, new FakeHeroStats());
            Assert.Equal(kit.Count, kit.Select(k => k.ItemId).Distinct().Count());

            // ... and the slot mapping puts a kit item that is already worn in Weapon1 nowhere else.
            ItemView[] plan = WeaponSlotPlanner.Assign(kit, new string[] { null, "vlandia_sword_1_t2", null, null }, new[] { false, false, false, false });
            Assert.Equal(1, plan.Count(p => p != null && p.ItemId == "vlandia_sword_1_t2"));
            Assert.Equal("vlandia_sword_1_t2", plan[1].ItemId);
        }

        [Fact]
        public void ReasonLine_NamesSlotAndCause()
        {
            Assert.Equal("slot Head stays empty: nothing in inventory fits Cavalry", EmptySlotReason.NothingFits("Head", "Cavalry"));
            Assert.Equal("slot Weapon3 stays empty: the Cavalry kit uses 3 weapon slot(s)", EmptySlotReason.KitLeavesEmpty("Weapon3", "Cavalry", 3));
            Assert.Equal("slot Body stays empty: none bought (budget 40 left)", EmptySlotReason.NoneBought("Body", 40));
            Assert.Equal("slot Head stays empty: nothing on offer fits Infantry", EmptySlotReason.NoneOnOffer("Head", "Infantry"));
        }

        [Fact]
        public void SlotNames_AreStable_NotEngineAliases()
        {
            Assert.Equal(new[] { "Weapon0", "Weapon1", "Weapon2", "Weapon3" }, Enumerable.Range(0, 4).Select(SlotNames.Weapon).ToArray());
            Assert.Equal(
                new[] { "Head", "Body", "Leg", "Gloves", "Cape", "Horse", "HorseHarness" },
                new[] { EquipSlot.Head, EquipSlot.Body, EquipSlot.Leg, EquipSlot.Gloves, EquipSlot.Cape, EquipSlot.Mount, EquipSlot.MountHarness }
                    .Select(SlotNames.Armor).ToArray());
        }
    }
}
