using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Suitability;
using Xunit;

namespace CompanionSuite.Tests
{
    public class ArmorSelectorTests
    {
        private readonly ArmorSelector _selector = new ArmorSelector();

        [Fact]
        public void EmptyCandidates_YieldsEmptyResult()
        {
            var result = _selector.SelectArmor(CombatArchetype.Infantry, new List<ItemView>(), new FakeHeroStats());
            Assert.Empty(result);
        }

        [Fact]
        public void NullCandidates_YieldsEmptyResultWithoutCrashing()
        {
            var result = _selector.SelectArmor(CombatArchetype.Infantry, null, new FakeHeroStats());
            Assert.Empty(result);
        }

        [Fact]
        public void BestEffectivenessWins_ForSlot()
        {
            var weak = new ItemView("head_weak", ItemCategory.HeadArmor, 10f, 1, null, 0);
            var strong = new ItemView("head_strong", ItemCategory.HeadArmor, 20f, 1, null, 0);
            var candidates = new List<ItemView> { weak, strong };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.Equal(strong, result[EquipSlot.Head]);
        }

        [Fact]
        public void WornItemInPool_IsKeptOverWorseStoredItem()
        {
            // The applier feeds the hero's current gear in as a candidate. If a stored item is worse
            // than what is worn, the worn one must win - otherwise heroes get downgraded and the
            // displaced item lands back in the roster, so repeated passes never settle.
            var worn = new ItemView("head_worn", ItemCategory.HeadArmor, 53f, 5, null, 0);
            var stored = new ItemView("head_stored", ItemCategory.HeadArmor, 47.9f, 5, null, 0);
            var candidates = new List<ItemView> { stored, worn };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.Equal(worn, result[EquipSlot.Head]);
        }

        [Fact]
        public void EqualEffectiveness_TieBreaksOnTier()
        {
            var lowTier = new ItemView("head_a", ItemCategory.HeadArmor, 15f, 1, null, 0);
            var highTier = new ItemView("head_b", ItemCategory.HeadArmor, 15f, 3, null, 0);
            var candidates = new List<ItemView> { lowTier, highTier };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.Equal(highTier, result[EquipSlot.Head]);
        }

        [Fact]
        public void EqualEffectivenessAndTier_TieBreaksOnItemIdForDeterminism()
        {
            var b = new ItemView("head_b", ItemCategory.HeadArmor, 15f, 2, null, 0);
            var a = new ItemView("head_a", ItemCategory.HeadArmor, 15f, 2, null, 0);
            var candidates = new List<ItemView> { b, a };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.Equal(a, result[EquipSlot.Head]);
        }

        [Fact]
        public void SkillGate_ExcludesItemHeroCannotUse()
        {
            var tooHard = new ItemView("body_heavy", ItemCategory.BodyArmor, 30f, 4, Skills.Athletics, 100);
            var usable = new ItemView("body_light", ItemCategory.BodyArmor, 10f, 1, Skills.Athletics, 20);
            var candidates = new List<ItemView> { tooHard, usable };
            var hero = new FakeHeroStats().With(Skills.Athletics, 50);

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, hero);

            Assert.Equal(usable, result[EquipSlot.Body]);
        }

        [Fact]
        public void SkillGate_AllowsItemAtExactlyRequiredSkill()
        {
            var item = new ItemView("body_exact", ItemCategory.BodyArmor, 10f, 1, Skills.Athletics, 50);
            var hero = new FakeHeroStats().With(Skills.Athletics, 50);

            var result = _selector.SelectArmor(CombatArchetype.Infantry, new List<ItemView> { item }, hero);

            Assert.Equal(item, result[EquipSlot.Body]);
        }

        [Fact]
        public void FootArchetype_GetsNoMountOrHarness()
        {
            var mount = new ItemView("horse", ItemCategory.Mount, 20f, 3, null, 0);
            var harness = new ItemView("barding", ItemCategory.MountHarness, 20f, 3, null, 0);
            var candidates = new List<ItemView> { mount, harness };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.False(result.ContainsKey(EquipSlot.Mount));
            Assert.False(result.ContainsKey(EquipSlot.MountHarness));
        }

        [Theory]
        [InlineData(CombatArchetype.Infantry)]
        [InlineData(CombatArchetype.Bow)]
        [InlineData(CombatArchetype.Crossbow)]
        [InlineData(CombatArchetype.Skirmisher)]
        public void EveryFootRole_NeverSelectsMountOrHarness_EvenWithHorseInInventory(CombatArchetype archetype)
        {
            var mount = new ItemView("horse", ItemCategory.Mount, 20f, 3, null, 0);
            var harness = new ItemView("barding", ItemCategory.MountHarness, 20f, 3, null, 0);
            var body = new ItemView("body", ItemCategory.BodyArmor, 10f, 1, null, 0);

            var result = _selector.SelectArmor(archetype, new List<ItemView> { mount, harness, body }, new FakeHeroStats());

            Assert.False(result.ContainsKey(EquipSlot.Mount));
            Assert.False(result.ContainsKey(EquipSlot.MountHarness));
            Assert.Equal(body, result[EquipSlot.Body]);
        }

        [Fact]
        public void MountedSkirmisher_GetsMountAndHarness()
        {
            var mount = new ItemView("horse", ItemCategory.Mount, 20f, 3, null, 0);
            var harness = new ItemView("barding", ItemCategory.MountHarness, 20f, 3, null, 0);

            var result = _selector.SelectArmor(CombatArchetype.MountedSkirmisher, new List<ItemView> { mount, harness }, new FakeHeroStats());

            Assert.Equal(mount, result[EquipSlot.Mount]);
            Assert.Equal(harness, result[EquipSlot.MountHarness]);
        }

        [Fact]
        public void UndefinedArchetype_IsTreatedAsFoot()
        {
            var mount = new ItemView("horse", ItemCategory.Mount, 20f, 3, null, 0);
            var result = _selector.SelectArmor(CombatArchetype.Undefined, new List<ItemView> { mount }, new FakeHeroStats());

            Assert.False(result.ContainsKey(EquipSlot.Mount));
        }

        [Theory]
        [InlineData(CombatArchetype.Cavalry)]
        [InlineData(CombatArchetype.HorseArcher)]
        public void MountedArchetype_GetsMountAndHarness(CombatArchetype archetype)
        {
            var mount = new ItemView("horse", ItemCategory.Mount, 20f, 3, null, 0);
            var harness = new ItemView("barding", ItemCategory.MountHarness, 20f, 3, null, 0);
            var candidates = new List<ItemView> { mount, harness };

            var result = _selector.SelectArmor(archetype, candidates, new FakeHeroStats());

            Assert.Equal(mount, result[EquipSlot.Mount]);
            Assert.Equal(harness, result[EquipSlot.MountHarness]);
        }

        [Fact]
        public void MountedArchetype_WithoutMount_GetsNoHarnessEitherEvenIfAvailable()
        {
            var harness = new ItemView("barding", ItemCategory.MountHarness, 20f, 3, null, 0);

            var result = _selector.SelectArmor(CombatArchetype.Cavalry, new List<ItemView> { harness }, new FakeHeroStats());

            Assert.False(result.ContainsKey(EquipSlot.MountHarness));
        }

        [Fact]
        public void SlotWithoutSuitableCandidate_IsAbsentFromResult()
        {
            var head = new ItemView("head_only", ItemCategory.HeadArmor, 10f, 1, null, 0);

            var result = _selector.SelectArmor(CombatArchetype.Infantry, new List<ItemView> { head }, new FakeHeroStats());

            Assert.False(result.ContainsKey(EquipSlot.Body));
            Assert.False(result.ContainsKey(EquipSlot.Leg));
            Assert.False(result.ContainsKey(EquipSlot.Gloves));
            Assert.False(result.ContainsKey(EquipSlot.Cape));
        }

        [Fact]
        public void AllArmorSlots_AreFilledWhenCandidatesExist()
        {
            var candidates = new List<ItemView>
            {
                new ItemView("head", ItemCategory.HeadArmor, 10f, 1, null, 0),
                new ItemView("body", ItemCategory.BodyArmor, 10f, 1, null, 0),
                new ItemView("leg", ItemCategory.LegArmor, 10f, 1, null, 0),
                new ItemView("gloves", ItemCategory.HandArmor, 10f, 1, null, 0),
                new ItemView("cape", ItemCategory.Cape, 10f, 1, null, 0),
            };

            var result = _selector.SelectArmor(CombatArchetype.Infantry, candidates, new FakeHeroStats());

            Assert.Equal(5, result.Count);
        }
    }
}
