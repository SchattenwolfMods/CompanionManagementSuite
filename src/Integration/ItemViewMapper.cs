using System;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using CompanionSuite.Suitability;
using TaleWorlds.Core;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Translates vanilla <see cref="ItemObject"/>s into the game-free <see cref="ItemView"/> the
    /// selectors reason over, and maps the mod's slots back onto vanilla <see cref="EquipmentIndex"/>.
    /// </summary>
    public static class ItemViewMapper
    {
        public static ItemCategory CategoryOf(ItemObject item)
        {
            if (item == null)
            {
                return ItemCategory.Other;
            }

            switch (item.ItemType)
            {
                case ItemObject.ItemTypeEnum.HeadArmor: return ItemCategory.HeadArmor;
                case ItemObject.ItemTypeEnum.BodyArmor:
                case ItemObject.ItemTypeEnum.ChestArmor: return ItemCategory.BodyArmor;
                case ItemObject.ItemTypeEnum.LegArmor: return ItemCategory.LegArmor;
                case ItemObject.ItemTypeEnum.HandArmor: return ItemCategory.HandArmor;
                case ItemObject.ItemTypeEnum.Cape: return ItemCategory.Cape;
                case ItemObject.ItemTypeEnum.Horse: return ItemCategory.Mount;
                case ItemObject.ItemTypeEnum.HorseHarness: return ItemCategory.MountHarness;
                case ItemObject.ItemTypeEnum.OneHandedWeapon: return ItemCategory.OneHandedWeapon;
                case ItemObject.ItemTypeEnum.TwoHandedWeapon: return ItemCategory.TwoHandedWeapon;
                case ItemObject.ItemTypeEnum.Polearm: return ItemCategory.Polearm;
                case ItemObject.ItemTypeEnum.Bow: return ItemCategory.Bow;
                case ItemObject.ItemTypeEnum.Crossbow: return ItemCategory.Crossbow;
                case ItemObject.ItemTypeEnum.Thrown: return ItemCategory.Thrown;
                case ItemObject.ItemTypeEnum.Shield: return ItemCategory.Shield;
                case ItemObject.ItemTypeEnum.Arrows: return ItemCategory.Arrows;
                case ItemObject.ItemTypeEnum.Bolts: return ItemCategory.Bolts;
                default: return ItemCategory.Other;
            }
        }

        /// <summary>
        /// Build the game-free view of an item. Pack animals and trade goods map to
        /// <see cref="ItemCategory.Other"/> and are filtered out by the caller.
        /// </summary>
        public static ItemView ToView(ItemObject item)
        {
            return new ItemView(
                item.StringId,
                CategoryOf(item),
                item.Effectiveness,
                (int)item.Tier,
                SkillIdOf(item),
                item.Difficulty,
                item.Weight,
                item.Value);
        }

        /// <summary>
        /// Game-free view of a banner item (effect id, level, signed bonus at its level and at level 3), or null when the item
        /// carries no <see cref="BannerComponent"/> with an effect. Banners deliberately stay out of <see cref="ToView(ItemObject)"/>:
        /// all banners share the same weapon stats, so the generic ranking cannot tell them apart.
        /// </summary>
        public static BannerView ToBannerView(ItemObject item)
        {
            BannerComponent component = item?.BannerComponent;
            if (component == null || component.BannerEffect == null)
            {
                return null;
            }

            return new BannerView(
                item.StringId,
                component.BannerEffect.StringId,
                component.BannerLevel,
                component.BannerEffect.GetBonusAtLevel(component.BannerLevel),
                component.BannerEffect.GetBonusAtLevel(3),
                (int)item.Tier);
        }

        /// <summary>
        /// Modifier-aware view, used by market shopping only (Auto-Equip keeps <see cref="ToView(ItemObject)"/>). The market
        /// snapshot of a main-party companion rates the modifier factor through <see cref="ToView(EquipmentElement, System.Func{double, double})"/> instead.
        /// Without a modifier it equals the base view. With one, the item id becomes "id|modifier" (so two
        /// variants of one item stay distinct for the planner) and the effectiveness is the base value times
        /// the modifier's <see cref="ModifierFactor"/>, derived from the engine's modified stats against the
        /// base stats: armor = weighted armor sum, melee = better of swing/thrust speed x damage, ranged and
        /// ammo = missile damage x speed, shield = hit points, mount = (charge, speed, maneuver) x hit points.
        /// </summary>
        public static ItemView ToView(EquipmentElement element)
        {
            return ToView(element, null);
        }

        /// <summary>
        /// Like <see cref="ToView(EquipmentElement)"/>, with <paramref name="factorRule"/> applied to the modifier factor before
        /// it scales the effectiveness (null = unchanged). The id stays "id|modifier" whatever the rule.
        /// </summary>
        public static ItemView ToView(EquipmentElement element, Func<double, double> factorRule)
        {
            ItemView view = ToView(element.Item);
            ItemModifier modifier = element.ItemModifier;
            if (modifier == null)
            {
                return view;
            }

            double factor = FactorOf(element);
            if (factorRule != null)
            {
                factor = factorRule(factor);
            }

            return new ItemView(
                element.Item.StringId + "|" + modifier.StringId,
                view.Category,
                (float)(view.Effectiveness * factor),
                view.Tier,
                view.RequiredSkillId,
                view.Difficulty,
                view.Weight,
                element.ItemValue);
        }

        private static double FactorOf(EquipmentElement element)
        {
            ItemObject item = element.Item;
            var plain = new EquipmentElement(item);

            if (item.ArmorComponent != null)
            {
                ArmorComponent armor = item.ArmorComponent;
                if (item.ItemType == ItemObject.ItemTypeEnum.HorseHarness)
                {
                    return ModifierFactor.Ratio(element.GetModifiedMountBodyArmor(), armor.BodyArmor);
                }

                return ModifierFactor.Armor(
                    element.GetModifiedHeadArmor(), element.GetModifiedBodyArmor(),
                    element.GetModifiedLegArmor(), element.GetModifiedArmArmor(),
                    armor.HeadArmor, armor.BodyArmor, armor.LegArmor, armor.ArmArmor);
            }

            if (item.WeaponComponent != null)
            {
                WeaponComponentData weapon = item.WeaponComponent.PrimaryWeapon;
                if (weapon.IsRangedWeapon || (weapon.IsConsumable && !weapon.IsMeleeWeapon))
                {
                    return ModifierFactor.Product(
                        element.GetModifiedMissileDamageForUsage(0), element.GetModifiedMissileSpeedForUsage(0),
                        plain.GetModifiedMissileDamageForUsage(0), plain.GetModifiedMissileSpeedForUsage(0));
                }

                if (weapon.IsMeleeWeapon)
                {
                    return ModifierFactor.Melee(
                        element.GetModifiedSwingSpeedForUsage(0) * (double)element.GetModifiedSwingDamageForUsage(0),
                        element.GetModifiedThrustSpeedForUsage(0) * (double)element.GetModifiedThrustDamageForUsage(0),
                        plain.GetModifiedSwingSpeedForUsage(0) * (double)plain.GetModifiedSwingDamageForUsage(0),
                        plain.GetModifiedThrustSpeedForUsage(0) * (double)plain.GetModifiedThrustDamageForUsage(0));
                }

                if (weapon.IsShield)
                {
                    return ModifierFactor.Ratio(
                        element.GetModifiedMaximumHitPointsForUsage(0), plain.GetModifiedMaximumHitPointsForUsage(0));
                }

                return 1.0;
            }

            if (item.HorseComponent != null)
            {
                return ModifierFactor.Mount(
                    element.GetModifiedMountCharge(EquipmentElement.Invalid),
                    element.GetModifiedMountSpeed(EquipmentElement.Invalid),
                    element.GetModifiedMountManeuver(EquipmentElement.Invalid),
                    element.GetModifiedMountHitPoints(),
                    plain.GetModifiedMountCharge(EquipmentElement.Invalid),
                    plain.GetModifiedMountSpeed(EquipmentElement.Invalid),
                    plain.GetModifiedMountManeuver(EquipmentElement.Invalid),
                    plain.GetModifiedMountHitPoints(),
                    item.HorseComponent.BodyLength * (double)item.Weight * 0.025);
            }

            return 1.0;
        }

        /// <summary>
        /// Log name of a vanilla slot. EquipmentIndex.ToString() prints aliases ("WeaponItemBeginSlot" for Weapon0,
        /// "NumAllWeaponSlots" for Head), so every equip/shopping log line goes through here.
        /// </summary>
        public static string SlotName(EquipmentIndex index)
        {
            switch (index)
            {
                case EquipmentIndex.Weapon0: return SlotNames.Weapon(0);
                case EquipmentIndex.Weapon1: return SlotNames.Weapon(1);
                case EquipmentIndex.Weapon2: return SlotNames.Weapon(2);
                case EquipmentIndex.Weapon3: return SlotNames.Weapon(3);
                case EquipmentIndex.Head: return SlotNames.Armor(EquipSlot.Head);
                case EquipmentIndex.Body: return SlotNames.Armor(EquipSlot.Body);
                case EquipmentIndex.Leg: return SlotNames.Armor(EquipSlot.Leg);
                case EquipmentIndex.Gloves: return SlotNames.Armor(EquipSlot.Gloves);
                case EquipmentIndex.Cape: return SlotNames.Armor(EquipSlot.Cape);
                case EquipmentIndex.Horse: return SlotNames.Armor(EquipSlot.Mount);
                case EquipmentIndex.HorseHarness: return SlotNames.Armor(EquipSlot.MountHarness);
                default: return index.ToString();
            }
        }

        /// <summary>Vanilla slot index for an armor/mount slot.</summary>
        public static EquipmentIndex ToEquipmentIndex(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Head: return EquipmentIndex.Head;
                case EquipSlot.Body: return EquipmentIndex.Body;
                case EquipSlot.Leg: return EquipmentIndex.Leg;
                case EquipSlot.Gloves: return EquipmentIndex.Gloves;
                case EquipSlot.Cape: return EquipmentIndex.Cape;
                case EquipSlot.Mount: return EquipmentIndex.Horse;
                case EquipSlot.MountHarness: return EquipmentIndex.HorseHarness;
                default: return EquipmentIndex.None;
            }
        }

        /// <summary>
        /// Maps the item's relevant skill onto the mod's skill ids so the selectors can apply the
        /// skill gate without touching game types. Returns null when the item has no requirement.
        /// </summary>
        private static string SkillIdOf(ItemObject item)
        {
            SkillObject skill = item.RelevantSkill;
            if (skill == null)
            {
                return null;
            }

            if (skill == DefaultSkills.OneHanded) return Skills.OneHanded;
            if (skill == DefaultSkills.TwoHanded) return Skills.TwoHanded;
            if (skill == DefaultSkills.Polearm) return Skills.Polearm;
            if (skill == DefaultSkills.Bow) return Skills.Bow;
            if (skill == DefaultSkills.Crossbow) return Skills.Crossbow;
            if (skill == DefaultSkills.Throwing) return Skills.Throwing;
            if (skill == DefaultSkills.Riding) return Skills.Riding;
            if (skill == DefaultSkills.Athletics) return Skills.Athletics;
            return null;
        }
    }
}
