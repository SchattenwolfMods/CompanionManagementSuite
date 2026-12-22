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
