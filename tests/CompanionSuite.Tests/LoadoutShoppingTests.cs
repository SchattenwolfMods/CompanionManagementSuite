using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using Xunit;

namespace CompanionSuite.Tests
{
    public class LoadoutShoppingTests
    {
        private static ItemView Item(string id, ItemCategory category, float eff = 10f, float weight = 0f)
        {
            return new ItemView(id, category, eff, 1, null, 0, weight);
        }

        private static MarketOffer Offer(ItemView item, int price = 10, OfferSource source = OfferSource.TownMarket)
        {
            return new MarketOffer(item, price, source);
        }

        private static ShoppingPlan Plan(
            LoadoutPreference preference,
            IReadOnlyList<MarketOffer> offers,
            Dictionary<EquipSlot, WornItem> armor = null,
            IReadOnlyList<ItemView> weapons = null,
            int budget = 100000,
            CombatArchetype role = CombatArchetype.Infantry,
            double share = 1.0)
        {
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = share, ImprovementMargin = 0.10 };
            return new ShoppingPlanner().Plan(new ShoppingRequest(
                role, new FakeHeroStats(), armor, weapons?.Select(w => new WornItem(w, 1)).ToList(), offers, budget,
                settings, preference: preference));
        }

        private static readonly LoadoutPreference Light =
            new LoadoutPreference(MeleeStyle.Auto, PolearmPreference.Auto, ArmorWeight.Light);

        private static readonly LoadoutPreference TwoHanded =
            new LoadoutPreference(MeleeStyle.TwoHanded, PolearmPreference.Auto, ArmorWeight.Auto);

        private static readonly LoadoutPreference SwordAndShield =
            new LoadoutPreference(MeleeStyle.OneHandedShield, PolearmPreference.Auto, ArmorWeight.Auto);

        private static Dictionary<EquipSlot, WornItem> Body(ItemView item)
        {
            return new Dictionary<EquipSlot, WornItem> { { EquipSlot.Body, new WornItem(item, 1) } };
        }

        private static readonly ItemView Plate = Item("plate", ItemCategory.BodyArmor, 90f, 25f);
        private static readonly ItemView Tunic = Item("tunic", ItemCategory.BodyArmor, 10f, 3f);
        private static readonly ItemView Sword = Item("sword", ItemCategory.OneHandedWeapon, 50f);
        private static readonly ItemView Shield = Item("shield", ItemCategory.Shield);
        private static readonly ItemView Maul = Item("maul", ItemCategory.TwoHandedWeapon, 20f);

        [Fact]
        public void Armor_CloserBandNeedsNoMargin_AndReplanningBuysNothing()
        {
            var offers = new[] { Offer(Tunic) };

            ShoppingPlan plan = Plan(Light, offers, Body(Plate));
            ShoppingPlan again = Plan(Light, offers, Body(Tunic));

            Assert.Equal("tunic", plan.Purchases.Single().Acquired.Single().Item.ItemId);
            Assert.True(plan.Purchases.Single().ByPreference);
            Assert.Empty(again.Purchases);
        }

        [Fact]
        public void Armor_MoreValuablePieceReplacedByPreference_IsNotCreditedAsResale()
        {
            // T-0598: lamellar (resale 59141) replaced by a padded shirt (price 1154) with armor=Light.
            var lamellar = new ItemView("lamellar", ItemCategory.BodyArmor, 90f, 5, null, 0, 25f, value: 120000);
            var shirt = new ItemView("shirt", ItemCategory.BodyArmor, 10f, 1, null, 0, 3f, value: 1000);
            var worn = new Dictionary<EquipSlot, WornItem> { { EquipSlot.Body, new WornItem(lamellar, 59141) } };

            ShoppingPlan plan = Plan(Light, new[] { Offer(shirt, 1154) }, worn, budget: 60000);

            Purchase purchase = plan.Purchases.Single();
            Assert.Equal(0, purchase.ResalePrice);
            Assert.Equal(1154, purchase.NetCost);
            Assert.Equal(60000 - 1154, plan.RemainingBudget);
        }

        [Theory]
        [InlineData(ArmorWeight.Light, 500, 700, 300)] // worth less than the replacement: sold
        [InlineData(ArmorWeight.Auto, 700, 700, 300)] // worth the same: sold
        [InlineData(ArmorWeight.Light, 9000, 0, 0)] // worth more: kept
        [InlineData(ArmorWeight.Auto, 9000, 0, 0)] // worth more: kept, also without a preference
        public void Armor_ReplacedPieceIsCreditedOnlyIfNotWorthMore(ArmorWeight wanted, int wornValue, int shirtValue, int resale)
        {
            var old = new ItemView("old", ItemCategory.BodyArmor, 10f, 1, null, 0, 25f, value: wornValue);
            var shirt = new ItemView("shirt", ItemCategory.BodyArmor, 90f, 1, null, 0, 3f, value: shirtValue);
            var worn = new Dictionary<EquipSlot, WornItem> { { EquipSlot.Body, new WornItem(old, 300) } };
            var preference = new LoadoutPreference(MeleeStyle.Auto, PolearmPreference.Auto, wanted);

            ShoppingPlan plan = Plan(preference, new[] { Offer(shirt, 1000) }, worn);

            Assert.Equal(resale, plan.Purchases.Single().ResalePrice);
        }

        [Fact]
        public void Armor_KeptPieceDoesNotPayForThePurchase()
        {
            var lamellar = new ItemView("lamellar", ItemCategory.BodyArmor, 90f, 5, null, 0, 25f, value: 120000);
            var shirt = new ItemView("shirt", ItemCategory.BodyArmor, 10f, 1, null, 0, 3f, value: 1000);
            var worn = new Dictionary<EquipSlot, WornItem> { { EquipSlot.Body, new WornItem(lamellar, 59141) } };

            Assert.Empty(Plan(Light, new[] { Offer(shirt, 1154) }, worn, budget: 1000).Purchases);
        }

        [Theory]
        [InlineData(9000, 0)] // the old sword is worth more: kept
        [InlineData(50, 400)] // worth less: sold
        public void Weapons_PureUpgradeCreditsOnlyACheaperReplacedWeapon(int oldValue, int resale)
        {
            var old = new ItemView("old_shield", ItemCategory.Shield, 20f, 1, null, 0, value: oldValue);
            var shield = new ItemView("shield", ItemCategory.Shield, 90f, 1, null, 0, value: 100);
            var blade = new ItemView("blade", ItemCategory.OneHandedWeapon, 40f, 1, null, 0, value: 100);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Infantry, new FakeHeroStats(), null, new[] { new WornItem(old, 400), new WornItem(blade, 10) },
                new[] { Offer(shield, 500) }, 100000, settings));

            Purchase purchase = plan.Purchases.Single();
            Assert.Equal("old_shield", purchase.Replaced.Single().Item.ItemId);
            Assert.Equal(resale, purchase.ResalePrice);
        }

        [Fact]
        public void Weapons_KeptWeaponDoesNotPayForAPureUpgrade()
        {
            var old = new ItemView("old_shield", ItemCategory.Shield, 20f, 1, null, 0, value: 9000);
            var shield = new ItemView("shield", ItemCategory.Shield, 90f, 1, null, 0, value: 100);
            var blade = new ItemView("blade", ItemCategory.OneHandedWeapon, 40f, 1, null, 0, value: 100);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            // The body step runs first and leaves 600 of the 1000: the shield is payable only with the old one's resale.
            var mail = new ItemView("mail", ItemCategory.BodyArmor, 20f, 1, null, 0);
            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Infantry, new FakeHeroStats(), null, new[] { new WornItem(old, 4000), new WornItem(blade, 10) },
                new[] { Offer(mail, 400), Offer(shield, 900) }, 1000, settings));

            Assert.Equal(ShoppingStep.Body, plan.Purchases.Single().Step);
        }

        [Theory]
        [InlineData(9000, 0)] // the two-hander is worth more than the sword: kept
        [InlineData(50, 400)] // worth less: sold
        public void Weapons_PreferenceSwapCreditsOnlyACheaperReplacedWeapon(int maulValue, int resale)
        {
            var maul = new ItemView("maul", ItemCategory.TwoHandedWeapon, 20f, 1, null, 0, value: maulValue);
            var sword = new ItemView("sword", ItemCategory.OneHandedWeapon, 50f, 1, null, 0, value: 100);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Infantry, new FakeHeroStats(), null, new[] { new WornItem(maul, 400) },
                new[] { Offer(sword, 500) }, 100000, settings, preference: SwordAndShield));

            Purchase purchase = plan.Purchases.Single();
            Assert.Equal("maul", purchase.Replaced.Single().Item.ItemId);
            Assert.Equal(resale, purchase.ResalePrice);
        }

        [Fact]
        public void Weapons_AmmoBoughtWithItsBowIsStillComparedWithTheNewAmmo()
        {
            // Arrows 50 -> 20, bought together with a bow worth 1000: the old arrows are kept, only the old bow is sold.
            var oldBow = new ItemView("old_bow", ItemCategory.Bow, 20f, 1, null, 0, value: 100);
            var oldArrows = new ItemView("old_arrows", ItemCategory.Arrows, 10f, 1, null, 0, value: 50);
            var bow = new ItemView("bow", ItemCategory.Bow, 90f, 1, null, 0, value: 1000);
            var arrows = new ItemView("arrows", ItemCategory.Arrows, 40f, 1, null, 0, value: 20);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Bow, new FakeHeroStats(), null,
                new[] { new WornItem(oldBow, 500), new WornItem(oldArrows, 100) },
                new[] { Offer(bow, 400), Offer(arrows, 200) }, 1000, settings));

            Purchase weapons = plan.Purchases.Single(p => p.Step == ShoppingStep.Weapons);
            Assert.Equal(2, weapons.Acquired.Count);
            Assert.Equal(500, weapons.ResalePrice);
        }

        [Fact]
        public void Weapons_OneNewWeaponReplacesOnlyOneOldOne()
        {
            Func<string, ItemCategory, int, ItemView> weapon = (id, category, value) =>
                new ItemView(id, category, 10f, 1, null, 0, value: value);
            var purchase = new Purchase(
                ShoppingStep.Weapons,
                new[] { new MarketOffer(weapon("great", ItemCategory.TwoHandedWeapon, 1000), 900, OfferSource.TownMarket) },
                new[]
                {
                    new WornItem(weapon("dear", ItemCategory.OneHandedWeapon, 500), 250),
                    new WornItem(weapon("cheap", ItemCategory.OneHandedWeapon, 400), 200),
                });

            Assert.Equal(200, purchase.ResalePrice);
        }

        [Fact]
        public void Weapons_AShieldIsComparedWithTheNewShieldNotTheNewSword()
        {
            var oldSword = new ItemView("old_sword", ItemCategory.OneHandedWeapon, 20f, 1, null, 0, value: 50);
            var oldShield = new ItemView("old_shield", ItemCategory.Shield, 10f, 1, null, 0, value: 500);
            var sword = new ItemView("sword", ItemCategory.OneHandedWeapon, 90f, 1, null, 0, value: 1000);
            var shield = new ItemView("shield", ItemCategory.Shield, 40f, 1, null, 0, value: 100);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Infantry, new FakeHeroStats(), null,
                new[] { new WornItem(oldSword, 30), new WornItem(oldShield, 300) },
                new[] { Offer(sword, 500), Offer(shield, 200) }, 100000, settings));

            Purchase weapons = plan.Purchases.Single(p => p.Step == ShoppingStep.Weapons);
            Assert.Equal(2, weapons.Acquired.Count);
            Assert.Equal("old_shield", weapons.Replaced.Single().Item.ItemId);
            Assert.Equal(0, weapons.ResalePrice);
        }

        [Fact]
        public void Weapons_ResaleOfAMoreValuableWeaponDoesNotMakeAWishApply()
        {
            // The two-hander is affordable only by selling the expensive sword, which is never sold: the wish is not applied
            // and must not block the shield.
            var sword = new ItemView("sword", ItemCategory.OneHandedWeapon, 50f, 1, null, 0, value: 50000);
            var maul = new ItemView("maul", ItemCategory.TwoHandedWeapon, 60f, 1, null, 0, value: 2000);
            var shield = new ItemView("shield", ItemCategory.Shield, 40f, 1, null, 0, value: 300);
            var settings = new ShoppingSettings { MaxShareOfBudgetPerItem = 1.0, ImprovementMargin = 0.10 };

            // The body step runs first and leaves 600 of the 1000.
            var mail = new ItemView("mail", ItemCategory.BodyArmor, 20f, 1, null, 0);
            ShoppingPlan plan = new ShoppingPlanner().Plan(new ShoppingRequest(
                CombatArchetype.Infantry, new FakeHeroStats(), null, new[] { new WornItem(sword, 20000) },
                new[] { Offer(mail, 400), Offer(maul, 900), Offer(shield, 500) }, 1000, settings, preference: TwoHanded));

            Purchase weapons = plan.Purchases.Single(p => p.Step == ShoppingStep.Weapons);
            Assert.Equal("shield", weapons.Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Armor_FartherBandNeverReplaces()
        {
            var heavy = Item("plate2", ItemCategory.BodyArmor, 200f, 30f);

            Assert.Empty(Plan(Light, new[] { Offer(heavy) }, Body(Tunic)).Purchases);
        }

        [Fact]
        public void Armor_EmptySlotTakesTheClosestBandAndSaysSo()
        {
            var mail = Item("mail", ItemCategory.BodyArmor, 20f, 15f);

            ShoppingPlan plan = Plan(Light, new[] { Offer(Plate), Offer(mail) });

            Assert.Equal("mail", plan.Purchases.Single().Acquired.Single().Item.ItemId);
            Assert.True(plan.Purchases.Single().ByPreference);
            Assert.Contains("no light body armor, using medium", plan.LoadoutNotes);
        }

        [Fact]
        public void Armor_UnaffordableMatchIsNotBought()
        {
            Assert.Empty(Plan(Light, new[] { Offer(Tunic, 500) }, Body(Plate), budget: 100).Purchases);
        }

        [Fact]
        public void Armor_EqualEffectivenessDoesNotPickTheCheaperPieceOfAnotherBand()
        {
            var light = Item("a", ItemCategory.BodyArmor, 10f, 3f);
            var heavy = Item("b", ItemCategory.BodyArmor, 10f, 25f);

            ShoppingPlan plan = Plan(Light, new[] { Offer(light, 50), Offer(heavy, 5) });

            Assert.Equal("a", plan.Purchases.Single().Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Armor_WantedBandInTheMarketBeatsOtherBandFromOwnLoot()
        {
            var offers = new[] { Offer(Plate, 0, OfferSource.PartyLoot), Offer(Tunic) };

            Assert.Equal("tunic", Plan(Light, offers).Purchases.Single().Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Weapons_MeetingAWantNeedsNoMargin_AndReplanningBuysNothing()
        {
            var offers = new[] { Offer(Maul), Offer(Sword) };

            ShoppingPlan plan = Plan(TwoHanded, offers, weapons: new[] { Sword, Shield });
            ShoppingPlan again = Plan(TwoHanded, offers, weapons: new[] { Maul, Sword });

            Purchase purchase = plan.Purchases.Single();
            Assert.Equal("maul", purchase.Acquired.Single().Item.ItemId);
            Assert.Equal("shield", purchase.Replaced.Single().Item.ItemId);
            Assert.True(purchase.ByPreference);
            Assert.Empty(again.Purchases);
        }

        [Fact]
        public void Weapons_AppliedWantBlocksAViolatingOffer()
        {
            var greatsword = Item("greatsword", ItemCategory.TwoHandedWeapon, 500f);
            var offers = new[] { Offer(greatsword, 0, OfferSource.PartyLoot), Offer(Sword) };

            ShoppingPlan plan = Plan(SwordAndShield, offers, weapons: new[] { Maul });

            Assert.Equal("sword", plan.Purchases.Single().Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Weapons_UnobtainableOneHanderLetsATwoHanderBeBoughtLikeAuto()
        {
            var greatsword = Item("greatsword", ItemCategory.TwoHandedWeapon, 500f);

            ShoppingPlan plan = Plan(SwordAndShield, new[] { Offer(greatsword) }, weapons: new[] { Maul });

            Assert.Equal("greatsword", plan.Purchases.Single().Acquired.Single().Item.ItemId);
            Assert.False(plan.Purchases.Single().ByPreference);
            Assert.Contains("no usable one-hander", plan.LoadoutNotes);
        }

        [Fact]
        public void Weapons_UnobtainableTwoHanderLetsAShieldBeBoughtLikeAuto()
        {
            ShoppingPlan plan = Plan(TwoHanded, new[] { Offer(Shield) }, weapons: new[] { Sword });

            Assert.Equal("shield", plan.Purchases.Single().Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Weapons_AWantThatBecomesAffordableSwitchesOnce()
        {
            var greatsword = Item("greatsword", ItemCategory.TwoHandedWeapon, 500f);
            var offers = new[] { Offer(Sword, 500), Offer(greatsword, 50) };

            ShoppingPlan poor = Plan(SwordAndShield, offers, weapons: new[] { Maul }, budget: 100);
            ShoppingPlan rich = Plan(SwordAndShield, offers, weapons: new[] { greatsword }, budget: 1000);
            ShoppingPlan again = Plan(SwordAndShield, offers, weapons: new[] { Sword }, budget: 1000);

            Assert.Equal("greatsword", poor.Purchases.Single().Acquired.Single().Item.ItemId);
            Assert.Equal("sword", rich.Purchases.Single().Acquired.Single().Item.ItemId);
            Assert.Equal("greatsword", rich.Purchases.Single().Replaced.Single().Item.ItemId);
            Assert.Empty(again.Purchases);
        }

        [Fact]
        public void Notes_DoNotCallABoughtWeaponUnusableAfterTheBudgetIsSpent()
        {
            var armor = Item("mail", ItemCategory.BodyArmor, 20f, 15f);
            var offers = new[] { Offer(armor, 400), Offer(Maul, 400) };

            ShoppingPlan plan = Plan(TwoHanded, offers, weapons: new[] { Sword }, budget: 1000, share: 0.4);

            Assert.Equal(2, plan.Purchases.Count);
            Assert.DoesNotContain("no usable two-hander", plan.LoadoutNotes);
        }

        [Fact]
        public void Weapons_ViolatingOfferStillArmsAnUnarmedHero()
        {
            ShoppingPlan plan = Plan(SwordAndShield, new[] { Offer(Maul) });

            Assert.Equal("maul", plan.Purchases.Single().Acquired.Single().Item.ItemId);
        }

        [Fact]
        public void Weapons_UnaffordableMatchIsNotBought()
        {
            ShoppingPlan plan = Plan(TwoHanded, new[] { Offer(Maul, 500) }, weapons: new[] { Sword }, budget: 100);

            Assert.Empty(plan.Purchases);
        }

        [Fact]
        public void Weapons_LootThatMissesTheWantDoesNotBlockTheMarket()
        {
            var better = Item("better_sword", ItemCategory.OneHandedWeapon, 80f);
            var offers = new[] { Offer(better, 0, OfferSource.PartyLoot), Offer(Maul) };

            ShoppingPlan plan = Plan(TwoHanded, offers, weapons: new[] { Sword });

            Assert.Contains(plan.Purchases.Single().Acquired, o => o.Item.ItemId == "maul");
        }

        [Fact]
        public void EveryRoleAndWant_ASecondVisitBuysNothing()
        {
            var offers = new[]
            {
                Offer(Sword), Offer(Shield), Offer(Maul), Offer(Item("lance", ItemCategory.Polearm, 40f)),
                Offer(Item("bow", ItemCategory.Bow)), Offer(Item("arrows", ItemCategory.Arrows)),
                Offer(Item("javelin", ItemCategory.Thrown)),
            };

            foreach (CombatArchetype role in new[]
            {
                CombatArchetype.Infantry, CombatArchetype.Bow, CombatArchetype.Cavalry, CombatArchetype.HorseArcher,
                CombatArchetype.Skirmisher, CombatArchetype.MountedSkirmisher,
            })
            {
                foreach (MeleeStyle melee in new[] { MeleeStyle.Auto, MeleeStyle.OneHandedShield, MeleeStyle.TwoHanded })
                {
                    foreach (PolearmPreference polearm in new[] { PolearmPreference.Auto, PolearmPreference.Yes, PolearmPreference.No })
                    {
                        var preference = new LoadoutPreference(melee, polearm, ArmorWeight.Auto);
                        ShoppingPlan first = Plan(preference, offers, role: role);
                        var worn = first.Purchases.Where(p => p.Step == ShoppingStep.Weapons)
                            .SelectMany(p => p.Acquired).Select(o => o.Item).ToList();

                        ShoppingPlan second = Plan(preference, offers, weapons: worn, role: role);

                        Assert.DoesNotContain(second.Purchases, p => p.Step == ShoppingStep.Weapons);
                    }
                }
            }
        }
    }
}
