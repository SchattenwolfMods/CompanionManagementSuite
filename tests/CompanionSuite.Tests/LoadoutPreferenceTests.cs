using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Persistence;
using Xunit;

namespace CompanionSuite.Tests
{
    public class LoadoutPreferenceTests
    {
        private static readonly CombatArchetype[] Roles =
        {
            CombatArchetype.Infantry, CombatArchetype.Bow, CombatArchetype.Crossbow, CombatArchetype.Cavalry,
            CombatArchetype.HorseArcher, CombatArchetype.Skirmisher, CombatArchetype.MountedSkirmisher,
        };

        private readonly WeaponSelector _weapons = new WeaponSelector();
        private readonly ArmorSelector _armor = new ArmorSelector();

        private static ItemView Item(string id, ItemCategory category, float eff = 10f, float weight = 0f,
            string skill = null, int difficulty = 0)
        {
            return new ItemView(id, category, eff, 1, skill, difficulty, weight);
        }

        private static LoadoutPreference Pref(
            MeleeStyle melee = MeleeStyle.Auto,
            PolearmPreference polearm = PolearmPreference.Auto,
            ArmorWeight armor = ArmorWeight.Auto)
        {
            return new LoadoutPreference(melee, polearm, armor);
        }

        private static List<ItemView> Arsenal()
        {
            return new List<ItemView>
            {
                Item("sword", ItemCategory.OneHandedWeapon, 50f),
                Item("axe", ItemCategory.OneHandedWeapon, 40f),
                Item("greatsword", ItemCategory.TwoHandedWeapon, 60f),
                Item("maul", ItemCategory.TwoHandedWeapon, 30f),
                Item("lance", ItemCategory.Polearm, 55f),
                Item("shield", ItemCategory.Shield),
                Item("bow", ItemCategory.Bow),
                Item("arrows", ItemCategory.Arrows),
                Item("crossbow", ItemCategory.Crossbow),
                Item("bolts", ItemCategory.Bolts),
                Item("javelin_a", ItemCategory.Thrown, 20f),
                Item("javelin_b", ItemCategory.Thrown, 19f),
            };
        }

        private string Kit(CombatArchetype role, LoadoutPreference preference, IReadOnlyList<ItemView> pool = null)
        {
            return string.Join(",", _weapons.SelectWeapons(role, pool ?? Arsenal(), new FakeHeroStats(), preference)
                .Select(i => i.ItemId));
        }

        // ---- armor bands ------------------------------------------------------------------------

        [Theory]
        [InlineData(ItemCategory.BodyArmor, 8f, 18f)]
        [InlineData(ItemCategory.HeadArmor, 1.5f, 3f)]
        [InlineData(ItemCategory.LegArmor, 1f, 2f)]
        [InlineData(ItemCategory.HandArmor, 0.7f, 1.4f)]
        [InlineData(ItemCategory.Cape, 2f, 5f)]
        public void Bands_UpperBoundsAreInclusive(ItemCategory category, float light, float medium)
        {
            Assert.Equal(ArmorWeight.Light, LoadoutPreference.BandOf(category, light));
            Assert.Equal(ArmorWeight.Medium, LoadoutPreference.BandOf(category, light + 0.01f));
            Assert.Equal(ArmorWeight.Medium, LoadoutPreference.BandOf(category, medium));
            Assert.Equal(ArmorWeight.Heavy, LoadoutPreference.BandOf(category, medium + 0.01f));
        }

        [Fact]
        public void ArmorDistance_IsZeroForAutoMountAndHarness()
        {
            Assert.Equal(0, Pref().ArmorDistance(Item("b", ItemCategory.BodyArmor, weight: 30f)));
            Assert.Equal(0, Pref(armor: ArmorWeight.Heavy).ArmorDistance(Item("m", ItemCategory.Mount)));
            Assert.Equal(0, Pref(armor: ArmorWeight.Heavy).ArmorDistance(Item("h", ItemCategory.MountHarness)));
            Assert.Equal(2, Pref(armor: ArmorWeight.Light).ArmorDistance(Item("b", ItemCategory.BodyArmor, weight: 30f)));
        }

        [Fact]
        public void Armor_CloserBandBeatsHigherEffectiveness()
        {
            var pool = new List<ItemView>
            {
                Item("plate", ItemCategory.BodyArmor, 90f, 25f),
                Item("tunic", ItemCategory.BodyArmor, 10f, 3f),
            };

            var picks = _armor.SelectArmor(CombatArchetype.Infantry, pool, new FakeHeroStats(), Pref(armor: ArmorWeight.Light));

            Assert.Equal("tunic", picks[EquipSlot.Body].ItemId);
            Assert.Empty(Pref(armor: ArmorWeight.Light).ArmorNotes(picks));
        }

        [Fact]
        public void Armor_NearestBandWinsAndIsLogged_SkillGateApplies()
        {
            var pool = new List<ItemView>
            {
                Item("tunic", ItemCategory.BodyArmor, 90f, 3f, "Athletics", 100),
                Item("mail", ItemCategory.BodyArmor, 20f, 15f),
                Item("plate", ItemCategory.BodyArmor, 80f, 25f),
            };
            var preference = Pref(armor: ArmorWeight.Light);

            var picks = _armor.SelectArmor(CombatArchetype.Infantry, pool, new FakeHeroStats(), preference);

            Assert.Equal("mail", picks[EquipSlot.Body].ItemId);
            Assert.Equal(new[] { "no light body armor, using medium" }, preference.ArmorNotes(picks));
        }

        // ---- weapon wants per role --------------------------------------------------------------

        [Theory]
        [InlineData(CombatArchetype.Infantry, "sword,shield,lance")]
        [InlineData(CombatArchetype.Bow, "bow,arrows,sword,shield")]
        [InlineData(CombatArchetype.Crossbow, "crossbow,bolts,sword,shield")]
        [InlineData(CombatArchetype.Cavalry, "lance,shield,sword")]
        [InlineData(CombatArchetype.HorseArcher, "bow,arrows,sword,shield")]
        [InlineData(CombatArchetype.Skirmisher, "sword,shield,javelin_a,javelin_b")]
        [InlineData(CombatArchetype.MountedSkirmisher, "javelin_a,sword,javelin_b,shield")]
        public void OneHandedShield_ForEveryRole(CombatArchetype role, string expected)
        {
            Assert.Equal(expected, Kit(role, Pref(MeleeStyle.OneHandedShield)));
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry, "greatsword,sword")]
        [InlineData(CombatArchetype.Bow, "bow,arrows,greatsword")]
        [InlineData(CombatArchetype.Crossbow, "crossbow,bolts,greatsword")]
        [InlineData(CombatArchetype.Cavalry, "lance,greatsword")]
        [InlineData(CombatArchetype.HorseArcher, "bow,arrows,greatsword")]
        [InlineData(CombatArchetype.Skirmisher, "greatsword,javelin_a,javelin_b")]
        [InlineData(CombatArchetype.MountedSkirmisher, "javelin_a,greatsword,javelin_b")]
        public void TwoHanded_ForEveryRole(CombatArchetype role, string expected)
        {
            Assert.Equal(expected, Kit(role, Pref(MeleeStyle.TwoHanded)));
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry, "greatsword,lance")]
        [InlineData(CombatArchetype.Bow, "bow,arrows,sword,lance")]
        [InlineData(CombatArchetype.Crossbow, "crossbow,bolts,sword,lance")]
        [InlineData(CombatArchetype.Cavalry, "lance,shield,sword")]
        [InlineData(CombatArchetype.HorseArcher, "bow,arrows,sword,lance")]
        [InlineData(CombatArchetype.Skirmisher, "greatsword,javelin_a,javelin_b,lance")]
        [InlineData(CombatArchetype.MountedSkirmisher, "javelin_a,sword,shield,lance")]
        public void PolearmYes_ForEveryRole(CombatArchetype role, string expected)
        {
            Assert.Equal(expected, Kit(role, Pref(polearm: PolearmPreference.Yes)));
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry)]
        [InlineData(CombatArchetype.Bow)]
        [InlineData(CombatArchetype.Crossbow)]
        [InlineData(CombatArchetype.Cavalry)]
        [InlineData(CombatArchetype.HorseArcher)]
        [InlineData(CombatArchetype.Skirmisher)]
        [InlineData(CombatArchetype.MountedSkirmisher)]
        public void PolearmNo_ForEveryRole(CombatArchetype role)
        {
            Assert.DoesNotContain("lance", Kit(role, Pref(polearm: PolearmPreference.No)));
        }

        [Fact]
        public void PolearmNo_CavalryLeadsWithAOneHander()
        {
            Assert.StartsWith("sword,shield", Kit(CombatArchetype.Cavalry, Pref(polearm: PolearmPreference.No)));
        }

        [Fact]
        public void PolearmYes_EvictsTheExtraMeleeWeaponBeforeTheShield()
        {
            var pool = Arsenal().Where(i => i.Category != ItemCategory.Bow && i.Category != ItemCategory.Thrown).ToList();
            pool.Add(Item("javelin_a", ItemCategory.Thrown, 20f));

            Assert.Equal("javelin_a,sword,shield,lance",
                Kit(CombatArchetype.MountedSkirmisher, Pref(polearm: PolearmPreference.Yes), pool));
        }

        [Fact]
        public void PolearmYes_DroppedWhenNothingIsRemovable()
        {
            var kit = _weapons.SelectKit(CombatArchetype.Bow, Arsenal(), new FakeHeroStats(),
                Pref(MeleeStyle.OneHandedShield, PolearmPreference.Yes));

            Assert.Equal("bow,arrows,sword,shield", string.Join(",", kit.Weapons.Select(i => i.ItemId)));
            Assert.Contains("polearm dropped: no free slot", kit.Notes);
            Assert.Equal(PolearmPreference.Auto, kit.Applied.Polearm);
        }

        [Theory]
        [InlineData(MeleeStyle.OneHandedShield, ItemCategory.OneHandedWeapon, "no usable one-hander")]
        [InlineData(MeleeStyle.TwoHanded, ItemCategory.TwoHandedWeapon, "no usable two-hander")]
        public void UnmetStyle_BehavesAsAutoAndIsLogged(MeleeStyle style, ItemCategory missing, string note)
        {
            var pool = Arsenal().Where(i => i.Category != missing).ToList();
            foreach (CombatArchetype role in Roles)
            {
                Assert.Equal(Kit(role, null, pool), Kit(role, Pref(style), pool));
                Assert.Contains(note, _weapons.SelectKit(role, pool, new FakeHeroStats(), Pref(style)).Notes);
            }
        }

        [Fact]
        public void UnmetPolearmWants_BehaveAsAuto()
        {
            var noPolearm = Arsenal().Where(i => i.Category != ItemCategory.Polearm).ToList();
            var onlyPolearm = new List<ItemView> { Item("lance", ItemCategory.Polearm) };
            foreach (CombatArchetype role in Roles)
            {
                Assert.Equal(Kit(role, null, noPolearm), Kit(role, Pref(polearm: PolearmPreference.Yes), noPolearm));
                Assert.Equal("lance", Kit(role, Pref(polearm: PolearmPreference.No), onlyPolearm));
            }
        }

        [Fact]
        public void EveryCombination_HoldsAtMostFourAndKeepsRangedAmmunitionAndFirstThrown()
        {
            foreach (CombatArchetype role in Roles)
            {
                var auto = _weapons.SelectWeapons(role, Arsenal(), new FakeHeroStats());
                foreach (MeleeStyle melee in new[] { MeleeStyle.Auto, MeleeStyle.OneHandedShield, MeleeStyle.TwoHanded })
                {
                    foreach (PolearmPreference polearm in new[] { PolearmPreference.Auto, PolearmPreference.Yes, PolearmPreference.No })
                    {
                        var kit = _weapons.SelectWeapons(role, Arsenal(), new FakeHeroStats(), Pref(melee, polearm));
                        Assert.True(kit.Count <= 4);
                        foreach (ItemView kept in auto.Where(i => i.Category >= ItemCategory.Bow && i.ItemId != "javelin_b"
                            && i.Category != ItemCategory.Shield))
                        {
                            Assert.True(kit.Any(i => i.ItemId == kept.ItemId), role + " " + melee + " " + polearm + " lost " + kept.ItemId + ": " + string.Join(",", kit.Select(i => i.ItemId)));
                        }
                    }
                }
            }
        }

        // ---- unequip rule -----------------------------------------------------------------------

        private WeaponKit InfantryKit(LoadoutPreference preference)
        {
            return _weapons.SelectKit(CombatArchetype.Infantry, Arsenal(), new FakeHeroStats(), preference);
        }

        private static ItemView Named(string id)
        {
            return Arsenal().Single(i => i.ItemId == id);
        }

        [Fact]
        public void Unequip_ReturnsViolatingWornWeaponsOnce_TheWantedThingIsWorn()
        {
            var free = new[] { false, false, false, false };

            var twoHanded = InfantryKit(Pref(MeleeStyle.TwoHanded))
                .Unequip(new[] { Named("greatsword"), Named("shield"), Named("sword"), null }, free);
            var oneHanded = InfantryKit(Pref(MeleeStyle.OneHandedShield))
                .Unequip(new[] { Named("sword"), Named("shield"), Named("maul"), null }, free);
            var noPolearm = InfantryKit(Pref(polearm: PolearmPreference.No))
                .Unequip(new[] { Named("greatsword"), Named("lance"), null, null }, free);

            Assert.Equal(new[] { 1 }, twoHanded.Slots);
            Assert.Equal(new[] { 2 }, oneHanded.Slots);
            Assert.Equal(new[] { 1 }, noPolearm.Slots);
        }

        [Fact]
        public void Unequip_LockedItemStaysAndIsLogged()
        {
            var decision = InfantryKit(Pref(MeleeStyle.TwoHanded))
                .Unequip(new[] { Named("greatsword"), Named("shield") }, new[] { false, true });

            Assert.Empty(decision.Slots);
            Assert.Equal(new[] { "shield locked" }, decision.Notes);
        }

        [Fact]
        public void Unequip_NothingWhenTheWantedThingIsNotWornOrNothingIsAsked()
        {
            var free = new[] { false, false };

            Assert.Empty(InfantryKit(Pref(MeleeStyle.TwoHanded)).Unequip(new[] { Named("sword"), Named("shield") }, free).Slots);
            Assert.Empty(InfantryKit(null).Unequip(new[] { Named("maul"), Named("shield") }, free).Slots);
        }

        // ---- persistence ------------------------------------------------------------------------

        [Fact]
        public void Persistence_RoundTripsAndSurvivesAnUnrelatedWrite()
        {
            var profile = new CompanionProfile
            {
                Loadout = Pref(MeleeStyle.TwoHanded, PolearmPreference.No, ArmorWeight.Heavy),
            };

            CompanionProfile loaded = CompanionProfileData.FromDomain(profile).ToDomain();
            loaded.EquipAutomation = AutomationLevel.Auto;
            CompanionProfile back = CompanionProfileData.FromDomain(loaded).ToDomain();

            Assert.Equal(MeleeStyle.TwoHanded, back.Loadout.Melee);
            Assert.Equal(PolearmPreference.No, back.Loadout.Polearm);
            Assert.Equal(ArmorWeight.Heavy, back.Loadout.Armor);
        }

        [Fact]
        public void Persistence_OldAndUnknownValuesReadAsAuto()
        {
            Assert.True(new CompanionProfileData().ToDomain().Loadout.IsDefault);
            Assert.True(new CompanionProfileData { MeleeStyle = 9, Polearm = -1, ArmorWeight = 4 }.ToDomain().Loadout.IsDefault);
        }
    }
}
