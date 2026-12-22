using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Suitability;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// Picks the weapons an archetype should carry, in priority order, filling at most the four
    /// vanilla weapon slots. Ranged roles are only given their bow/crossbow when matching ammunition
    /// is also available; otherwise the role falls back to a melee loadout.
    /// </summary>
    public sealed class WeaponSelector : IWeaponSelector
    {
        private const int MaxWeaponSlots = 4;

        public IReadOnlyList<ItemView> SelectWeapons(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null)
        {
            return SelectKit(archetype, candidates, hero, preference).Weapons;
        }

        public WeaponKit SelectKit(
            CombatArchetype archetype,
            IReadOnlyList<ItemView> candidates,
            IHeroStats hero,
            LoadoutPreference preference = null)
        {
            preference = preference ?? LoadoutPreference.Default;
            var usable = candidates == null
                ? new List<ItemView>()
                : candidates.Where(item => ArmorSelector.IsUsable(item, hero)).ToList();
            bool shieldAvailable = usable.Any(i => i.Category == ItemCategory.Shield);

            var notes = new List<string>();
            MeleeStyle style = ApplicableStyle(preference.Melee, usable, notes);
            PolearmPreference polearm = ApplicablePolearm(preference.Polearm, usable, notes);
            if (style == MeleeStyle.OneHandedShield)
            {
                usable.RemoveAll(i => i.Category == ItemCategory.TwoHandedWeapon);
                if (!shieldAvailable)
                {
                    notes.Add("no usable shield");
                }
            }
            else if (style == MeleeStyle.TwoHanded)
            {
                usable.RemoveAll(i => i.Category == ItemCategory.Shield);
            }

            if (polearm == PolearmPreference.No)
            {
                usable.RemoveAll(i => i.Category == ItemCategory.Polearm);
            }

            var used = new HashSet<string>();
            List<ItemView> result = BuildLoadout(archetype, usable, used, style);
            if (result.Count > MaxWeaponSlots)
            {
                result = result.GetRange(0, MaxWeaponSlots);
            }

            if (polearm == PolearmPreference.Yes && !TryAddPolearm(usable, used, result, style))
            {
                notes.Add("polearm dropped: no free slot");
                polearm = PolearmPreference.Auto;
            }

            var applied = new LoadoutPreference(style, polearm, ArmorWeight.Auto);
            return new WeaponKit(result, applied, shieldAvailable, notes);
        }

        private static MeleeStyle ApplicableStyle(MeleeStyle wanted, List<ItemView> usable, List<string> notes)
        {
            if (wanted == MeleeStyle.OneHandedShield && !usable.Any(i => i.Category == ItemCategory.OneHandedWeapon))
            {
                notes.Add("no usable one-hander");
                return MeleeStyle.Auto;
            }

            if (wanted == MeleeStyle.TwoHanded && !usable.Any(i => i.Category == ItemCategory.TwoHandedWeapon))
            {
                notes.Add("no usable two-hander");
                return MeleeStyle.Auto;
            }

            return wanted;
        }

        private static PolearmPreference ApplicablePolearm(PolearmPreference wanted, List<ItemView> usable, List<string> notes)
        {
            if (wanted == PolearmPreference.Yes && !usable.Any(i => i.Category == ItemCategory.Polearm))
            {
                notes.Add("no usable polearm");
                return PolearmPreference.Auto;
            }

            if (wanted == PolearmPreference.No
                && !usable.Any(i => IsMelee(i.Category) && i.Category != ItemCategory.Polearm))
            {
                notes.Add("no usable melee weapon besides polearms");
                return PolearmPreference.Auto;
            }

            return wanted;
        }

        private static List<ItemView> BuildLoadout(
            CombatArchetype archetype, List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            switch (archetype)
            {
                case CombatArchetype.Bow:
                    return BuildRangedLoadout(usable, used, ItemCategory.Bow, ItemCategory.Arrows, style);
                case CombatArchetype.Crossbow:
                    return BuildRangedLoadout(usable, used, ItemCategory.Crossbow, ItemCategory.Bolts, style);
                case CombatArchetype.Skirmisher:
                    return BuildSkirmisherLoadout(usable, used, style);
                case CombatArchetype.MountedSkirmisher:
                    return BuildMountedSkirmisherLoadout(usable, used, style);
                case CombatArchetype.Cavalry:
                    return BuildCavalryLoadout(usable, used, style);
                case CombatArchetype.HorseArcher:
                    return BuildHorseArcherLoadout(usable, used, style);
                default:
                    // Infantry and Undefined both just want the best usable melee weapons, defensively.
                    return BuildMeleeLoadout(usable, used, style);
            }
        }

        /// <summary>
        /// Makes sure a wanted polearm is carried, evicting the second thrown stack, an extra melee weapon or an
        /// unrequested shield if the kit is full. False if nothing may be removed.
        /// </summary>
        private static bool TryAddPolearm(List<ItemView> usable, HashSet<string> used, List<ItemView> result, MeleeStyle style)
        {
            if (result.Any(i => i.Category == ItemCategory.Polearm))
            {
                return true;
            }

            if (result.Count >= MaxWeaponSlots)
            {
                int victim = RemovableIndex(result, style);
                if (victim < 0)
                {
                    return false;
                }

                used.Remove(result[victim].ItemId);
                result.RemoveAt(victim);
            }

            Take(result, used, Best(usable, ItemCategory.Polearm, used));
            return true;
        }

        private static int RemovableIndex(List<ItemView> result, MeleeStyle style)
        {
            int firstThrown = result.FindIndex(i => i.Category == ItemCategory.Thrown);
            int lastThrown = result.FindLastIndex(i => i.Category == ItemCategory.Thrown);
            if (lastThrown != firstThrown)
            {
                return lastThrown;
            }

            int primary = result.FindIndex(i => IsMelee(i.Category));
            int styled = style == MeleeStyle.Auto
                ? -1
                : result.FindIndex(i => i.Category == StyleCategory(style));
            for (int i = result.Count - 1; i >= 0; i--)
            {
                if (IsMelee(result[i].Category) && i != primary && i != styled)
                {
                    return i;
                }
            }

            return style == MeleeStyle.OneHandedShield
                ? -1
                : result.FindIndex(i => i.Category == ItemCategory.Shield);
        }

        private static ItemCategory StyleCategory(MeleeStyle style)
        {
            return style == MeleeStyle.TwoHanded ? ItemCategory.TwoHandedWeapon : ItemCategory.OneHandedWeapon;
        }

        /// <summary>
        /// Bow/Crossbow role: the ranged weapon is only worth carrying together with its ammunition.
        /// Without matching ammo it is dead weight, so the role falls back to a melee loadout instead.
        /// </summary>
        private static List<ItemView> BuildRangedLoadout(
            List<ItemView> usable,
            HashSet<string> used,
            ItemCategory rangedCategory,
            ItemCategory ammoCategory,
            MeleeStyle style)
        {
            var result = new List<ItemView>();

            ItemView ranged = Best(usable, rangedCategory, used);
            ItemView ammo = ranged != null ? Best(usable, ammoCategory, used) : null;

            if (ranged == null || ammo == null)
            {
                result.AddRange(BuildMeleeLoadout(usable, used, style));
                return result;
            }

            Take(result, used, ranged);
            Take(result, used, ammo);
            AddSidearm(usable, used, result, style);
            AddShieldIfRoom(usable, used, result);
            return result;
        }

        /// <summary>
        /// Foot skirmisher: the full infantry kit first (best melee weapon, shield next to a one-handed
        /// one - the same pick as the Infantry role), then one thrown stack, and a second one only if a
        /// weapon slot is still free. Without any thrown weapon this is exactly the infantry loadout.
        /// Never a bow or crossbow: vanilla only counts those as ranged, so throwers stay Infantry.
        /// </summary>
        private static List<ItemView> BuildSkirmisherLoadout(List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            if (Best(usable, ItemCategory.Thrown, used) == null)
            {
                return BuildMeleeLoadout(usable, used, style);
            }

            var result = new List<ItemView>();
            if (!AddPrimaryAndShield(usable, used, result, style))
            {
                // No melee weapon at all: a shield next to the thrown stacks is still worth carrying.
                AddShieldIfRoom(usable, used, result);
            }

            AddThrown(usable, used, result);
            AddThrown(usable, used, result);
            return result;
        }

        /// <summary>
        /// Mounted skirmisher (the horse and harness come from the armor selector, as for Cavalry):
        /// priority is thrown 1, one-handed weapon, then thrown 2 before the shield. With four slots
        /// that yields thrown, one-handed, thrown, shield; with fewer items it simply drops the tail.
        /// Without any thrown weapon this is exactly the Cavalry loadout.
        /// Never a bow or crossbow, so the hero is classed Cavalry rather than HorseArcher.
        /// </summary>
        private static List<ItemView> BuildMountedSkirmisherLoadout(List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            if (Best(usable, ItemCategory.Thrown, used) == null)
            {
                return BuildCavalryLoadout(usable, used, style);
            }

            var result = new List<ItemView>();
            AddThrown(usable, used, result);

            // One-handed weapon first; the cavalry sidearm fallback (two-handed, polearm) if there is none.
            AddSidearm(usable, used, result, style);
            AddThrown(usable, used, result);
            AddShieldIfRoom(usable, used, result);
            return result;
        }

        private static void AddThrown(List<ItemView> usable, HashSet<string> used, List<ItemView> result)
        {
            if (result.Count >= MaxWeaponSlots)
            {
                return;
            }

            ItemView thrown = Best(usable, ItemCategory.Thrown, used);
            if (thrown != null)
            {
                Take(result, used, thrown);
            }
        }

        /// <summary>
        /// Cavalry role: a couched lance (Polearm) is preferred over a one-handed melee weapon, plus a
        /// shield and a melee sidearm. The shield is added unconditionally here - unlike the infantry
        /// role, which only takes one alongside a one-handed weapon - because a lancer switches to
        /// sword-and-shield once the charge is over; weapon slots are alternatives, not simultaneous.
        /// </summary>
        private static List<ItemView> BuildCavalryLoadout(List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            var result = new List<ItemView>();

            ItemView primary = Best(usable, ItemCategory.Polearm, used) ?? Best(usable, StyleCategory(style), used);
            if (primary != null)
            {
                Take(result, used, primary);
            }

            AddShieldIfRoom(usable, used, result);

            // A lance is useless in a melee: keep a close-quarters weapon in a spare slot.
            AddSidearm(usable, used, result, style);
            return result;
        }

        /// <summary>
        /// Horse archer role: bow plus arrows plus a one-handed sidearm. Falls back to a melee sidearm
        /// (following the same ammo rule as the foot Bow role) if no arrows are available.
        /// </summary>
        private static List<ItemView> BuildHorseArcherLoadout(List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            var result = new List<ItemView>();

            ItemView bow = Best(usable, ItemCategory.Bow, used);
            ItemView arrows = bow != null ? Best(usable, ItemCategory.Arrows, used) : null;

            if (bow != null && arrows != null)
            {
                Take(result, used, bow);
                Take(result, used, arrows);
            }

            AddSidearm(usable, used, result, style);
            if (style == MeleeStyle.OneHandedShield)
            {
                AddShieldIfRoom(usable, used, result);
            }

            return result;
        }

        /// <summary>
        /// Melee loadout used by Infantry, Undefined, and as the fallback when a ranged role has no
        /// usable ammunition: the best melee weapon, a shield if it is one-handed, then the next-best
        /// melee weapon to fill remaining room.
        /// </summary>
        private static List<ItemView> BuildMeleeLoadout(List<ItemView> usable, HashSet<string> used, MeleeStyle style)
        {
            var result = new List<ItemView>();

            if (!AddPrimaryAndShield(usable, used, result, style))
            {
                return result;
            }

            if (result.Count < MaxWeaponSlots)
            {
                // Next to a wanted two-hander the backup is better one-handed.
                ItemView secondary = (style == MeleeStyle.TwoHanded ? Best(usable, ItemCategory.OneHandedWeapon, used) : null)
                    ?? BestMelee(usable, used);
                if (secondary != null)
                {
                    Take(result, used, secondary);
                }
            }

            return result;
        }

        /// <summary>The best melee weapon, plus a shield if that weapon is one-handed. False if there is no melee weapon.</summary>
        private static bool AddPrimaryAndShield(
            List<ItemView> usable, HashSet<string> used, List<ItemView> result, MeleeStyle style)
        {
            ItemView primary = (style == MeleeStyle.Auto ? null : Best(usable, StyleCategory(style), used))
                ?? BestMelee(usable, used);
            if (primary == null)
            {
                return false;
            }

            Take(result, used, primary);
            if (primary.Category == ItemCategory.OneHandedWeapon)
            {
                AddShieldIfRoom(usable, used, result);
            }

            return true;
        }

        private static void AddSidearm(List<ItemView> usable, HashSet<string> used, List<ItemView> result, MeleeStyle style)
        {
            if (result.Count >= MaxWeaponSlots)
            {
                return;
            }

            ItemCategory first = StyleCategory(style);
            ItemCategory second = first == ItemCategory.OneHandedWeapon
                ? ItemCategory.TwoHandedWeapon
                : ItemCategory.OneHandedWeapon;
            ItemView sidearm = Best(usable, first, used)
                ?? Best(usable, second, used)
                ?? Best(usable, ItemCategory.Polearm, used);

            if (sidearm != null)
            {
                Take(result, used, sidearm);
            }
        }

        private static void AddShieldIfRoom(List<ItemView> usable, HashSet<string> used, List<ItemView> result)
        {
            if (result.Count >= MaxWeaponSlots)
            {
                return;
            }

            ItemView shield = Best(usable, ItemCategory.Shield, used);
            if (shield != null)
            {
                Take(result, used, shield);
            }
        }

        private static void Take(List<ItemView> result, HashSet<string> used, ItemView item)
        {
            result.Add(item);
            used.Add(item.ItemId);
        }

        private static ItemView BestMelee(List<ItemView> usable, HashSet<string> used)
        {
            ItemView best = null;
            for (int i = 0; i < usable.Count; i++)
            {
                ItemView candidate = usable[i];
                if (!IsMelee(candidate.Category) || used.Contains(candidate.ItemId))
                {
                    continue;
                }

                if (best == null || ItemRanking.IsBetter(candidate, best))
                {
                    best = candidate;
                }
            }

            return best;
        }

        private static bool IsMelee(ItemCategory category)
        {
            return category == ItemCategory.OneHandedWeapon
                || category == ItemCategory.TwoHandedWeapon
                || category == ItemCategory.Polearm;
        }

        private static ItemView Best(List<ItemView> usable, ItemCategory category, HashSet<string> used)
        {
            ItemView best = null;
            for (int i = 0; i < usable.Count; i++)
            {
                ItemView candidate = usable[i];
                if (candidate.Category != category || used.Contains(candidate.ItemId))
                {
                    continue;
                }

                if (best == null || ItemRanking.IsBetter(candidate, best))
                {
                    best = candidate;
                }
            }

            return best;
        }
    }
}

