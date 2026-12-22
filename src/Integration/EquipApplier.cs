using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Applies a selected loadout to a hero's battle equipment, taking items out of the party
    /// inventory and returning whatever they displace. Every swap is inventory-neutral: an item
    /// leaves the roster only when the previously worn one goes back in, so the operation is
    /// reversible by simply re-running it with different choices.
    /// </summary>
    public sealed class EquipApplier
    {
        // Vanilla weapon slots Weapon0..Weapon3.
        private const int MaxWeaponSlots = 4;

        private readonly IArmorSelector _armorSelector;
        private readonly IWeaponSelector _weaponSelector;

        public EquipApplier(IArmorSelector armorSelector, IWeaponSelector weaponSelector)
        {
            _armorSelector = armorSelector;
            _weaponSelector = weaponSelector;
        }

        /// <summary>
        /// Equip one hero from an item roster according to its archetype and loadout preference (G3; ignored on the
        /// player's armor-only path): the main party inventory by
        /// default, or <paramref name="source"/> - the roster of the clan party the hero belongs to - for
        /// the away pass. Displaced items go back into that same roster. <paramref name="lockedIds"/> lets a
        /// caller that equips many heroes build the lock set once.
        /// Returns the number of slots actually changed. <paramref name="trigger"/> only labels the
        /// per-change decision line ("daily", "inventory", "manual", "away", "loot", "governor").
        /// <paramref name="equipAutomation"/> is the hero's real level: only the banner step reads it, so an explicit
        /// command never swaps the banner of an Off or Suggest hero.
        /// <para>
        /// With <paramref name="playerArmor"/> set this is the player's armor-only path (T-0630): nothing but the
        /// five armor slots is considered, a slot is only changed for a strictly better piece, and the per-slot hand
        /// lock decides whether the slot may be touched at all. It does nothing while
        /// <see cref="PlayerArmorSettings.Enabled"/> is off.
        /// </para>
        /// </summary>
        public int EquipHero(Hero hero, CombatArchetype archetype, LoadoutPreference preference, AutomationLevel equipAutomation, string trigger = "manual", ItemRoster source = null, HashSet<string> lockedIds = null, PlayerArmorLocks playerArmor = null, List<KeyValuePair<EquipmentElement, int>> valuables = null)
        {
            if (playerArmor != null && !PlayerArmorSettings.Enabled)
            {
                SuiteLog.Skip("equip", hero != null ? hero.Name.ToString() : "(null hero)", PlayerArmorRules.SwitchOff);
                return 0;
            }

            // Structural guard: the player only ever gets the armor-only path, whatever the caller.
            if (hero != null && hero == Hero.MainHero && playerArmor == null)
            {
                SuiteLog.Skip("equip", hero.Name.ToString(), "full equip refused for the player");
                return 0;
            }

            ItemRoster roster = source ?? MobileParty.MainParty?.ItemRoster;
            if (hero == null || roster == null || archetype == CombatArchetype.Undefined)
            {
                SuiteLog.Skip("equip", hero != null ? hero.Name.ToString() : "(null hero)",
                    roster == null ? "no party inventory" : "archetype undefined");
                return 0;
            }

            // The player's armor-only path never follows a loadout preference.
            preference = playerArmor != null || preference == null ? LoadoutPreference.Default : preference;

            SuiteLog.Section("Equip " + hero.Name + " as " + archetype);
            SuiteLog.Trace("inventory rows: " + roster.Count);

            Equipment equipment = hero.BattleEquipment;
            if (equipment == null)
            {
                SuiteLog.Skip("equip", hero.Name.ToString(), "no battle equipment");
                SuiteLog.EndSection("hero has no battle equipment - no changes");
                return 0;
            }

            var stats = new HeroStatsAdapter(hero);
            HashSet<string> locked = lockedIds ?? InventoryLocks.Ids();
            SuiteLog.Trace("locked item ids: " + locked.Count);
            LogHeroSkills(stats);
            LogCurrentEquipment(hero);

            int skippedLocked = 0;
            int skippedIrrelevant = 0;

            // Snapshot the inventory as candidate views, keeping the exact roster element behind each
            // one. The element (item *plus* its modifier) is what the roster indexes on: deducting via
            // the bare ItemObject would look up a different, non-existent row and silently fail to
            // remove anything - duplicating the item - while also dropping the modifier's bonuses.
            var elementsById = new Dictionary<string, EquipmentElement>();
            var candidates = new List<ItemView>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement rosterElement = roster.GetElementCopyAtIndex(i);
                EquipmentElement element = rosterElement.EquipmentElement;
                ItemObject item = element.Item;
                if (item == null || rosterElement.Amount <= 0)
                {
                    continue;
                }

                if (locked.Contains(item.StringId))
                {
                    skippedLocked++;
                    SuiteLog.Trace("locked, ignored: " + Describe(element) + " x" + rosterElement.Amount);
                    continue;
                }

                ItemView view = ItemViewMapper.ToView(item);
                if (view.Category == ItemCategory.Other)
                {
                    skippedIrrelevant++;
                    continue;
                }

                // Several roster rows can share an item id (same item, different modifiers). Keep the
                // best-scoring row so the hero gets the "Fine" variant rather than the plain one.
                if (elementsById.TryGetValue(item.StringId, out EquipmentElement known))
                {
                    if (ModifierRank(element) <= ModifierRank(known))
                    {
                        continue;
                    }

                    SuiteLog.Trace("better variant of " + item.StringId + ": " + Describe(element)
                        + " replaces " + Describe(known) + " as candidate");
                    elementsById[item.StringId] = element;
                    continue;
                }

                elementsById[item.StringId] = element;
                candidates.Add(view);
            }

            // What the hero already wears must compete with the inventory. Without this the selector
            // only ever sees stored items and will swap a better worn piece for a worse stored one -
            // and because the displaced item lands back in the roster, repeated passes never settle.
            int wornAdded = AddWornAsCandidates(equipment, elementsById, candidates);

            SuiteLog.Trace("usable candidates: " + candidates.Count
                + " (" + wornAdded + " currently worn, skipped: " + skippedLocked + " locked, "
                + skippedIrrelevant + " not equippable)");
            LogCandidates(candidates, stats);

            if (candidates.Count == 0)
            {
                // A roster may hold nothing but banners, which are no candidates for armor or weapons.
                if (playerArmor == null && EquipBanner(hero, equipment, roster, locked, archetype, equipAutomation, trigger))
                {
                    SuiteLog.EndSection("1 slot(s) changed for " + hero.Name);
                    return 1;
                }

                SuiteLog.Skip("equip", hero.Name.ToString(), playerArmor != null ? PlayerArmorRules.NothingBetter : "nothing usable in the inventory");
                SuiteLog.EndSection("nothing usable in the inventory - no changes");
                return 0;
            }

            int changed = 0;

            IReadOnlyDictionary<EquipSlot, ItemView> armor = _armorSelector.SelectArmor(archetype, candidates, stats, preference);
            SuiteLog.Trace("armor picks: " + armor.Count);
            if (playerArmor != null)
            {
                int armorChanged = EquipPlayerArmorSlots(hero, equipment, armor, elementsById, roster, locked, playerArmor, archetype, trigger);
                SuiteLog.EndSection(armorChanged + " armor slot(s) changed for " + hero.Name);
                return armorChanged;
            }

            // What all-Auto would pick: a change line names the preference only when it decided the pick.
            IReadOnlyDictionary<EquipSlot, ItemView> plainArmor = preference.Armor == ArmorWeight.Auto
                ? null
                : _armorSelector.SelectArmor(archetype, candidates, stats);

            foreach (KeyValuePair<EquipSlot, ItemView> pick in armor)
            {
                EquipmentIndex index = ItemViewMapper.ToEquipmentIndex(pick.Key);
                if (index == EquipmentIndex.None)
                {
                    SuiteLog.Trace(SlotNames.Armor(pick.Key) + ": no vanilla slot mapping - skipped");
                    continue;
                }

                ItemView plain;
                bool byPreference = plainArmor != null
                    && (!plainArmor.TryGetValue(pick.Key, out plain) || plain.ItemId != pick.Value.ItemId);
                if (TrySwapSlot(equipment, index, pick.Value, elementsById, roster, SlotNames.Armor(pick.Key), hero, archetype, trigger, locked,
                    decidedBy: byPreference ? preference : null, valuables: valuables))
                {
                    changed++;
                }
            }

            WeaponKit kit = _weaponSelector.SelectKit(archetype, candidates, stats, preference);
            IReadOnlyList<ItemView> weapons = kit.Weapons;
            IReadOnlyList<ItemView> plainWeapons = preference.Melee == MeleeStyle.Auto && preference.Polearm == PolearmPreference.Auto
                ? null
                : _weaponSelector.SelectWeapons(archetype, candidates, stats);
            SuiteLog.Trace("weapon picks: " + weapons.Count);
            bool kitByPreference = ReplacedGearRule.WeaponKitByPreference(weapons, plainWeapons);

            // Kit items the hero already wears keep their slot; the rest fills empty slots first. A kit item lands in
            // exactly one slot, so one item is never put into two weapon slots, and a locked worn item keeps its slot.
            var wornIds = new string[MaxWeaponSlots];
            var slotLocked = new bool[MaxWeaponSlots];
            for (int slot = 0; slot < MaxWeaponSlots; slot++)
            {
                EquipmentElement wornWeapon = equipment.GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot));
                wornIds[slot] = wornWeapon.Item?.StringId;
                slotLocked[slot] = wornWeapon.Item != null && locked.Contains(wornWeapon.Item.StringId);
            }

            ItemView[] weaponPlan = WeaponSlotPlanner.Assign(weapons, wornIds, slotLocked);
            for (int slot = 0; slot < MaxWeaponSlots; slot++)
            {
                if (weaponPlan[slot] == null)
                {
                    continue;
                }

                var index = (EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot);
                bool byPreference = plainWeapons != null && plainWeapons.All(w => w.ItemId != weaponPlan[slot].ItemId);
                if (TrySwapSlot(equipment, index, weaponPlan[slot], elementsById, roster, SlotNames.Weapon(slot), hero, archetype, trigger, locked,
                    decidedBy: byPreference ? preference : null, valuables: valuables, protectDisplaced: kitByPreference))
                {
                    changed++;
                }
            }

            if (!preference.IsDefault)
            {
                var notes = new List<string>(kit.Notes);
                changed += UnequipViolating(equipment, kit, roster, locked, hero, archetype, trigger, preference, notes, valuables);
                AddArmorNotes(equipment, preference, armor, locked, notes);
                LogLoadout(hero.Name.ToString(), preference, notes);
            }

            // Last, so the bucket sees the horse the armor loop above has just settled on.
            if (EquipBanner(hero, equipment, roster, locked, archetype, equipAutomation, trigger))
            {
                changed++;
            }

            LogEmptySlots(hero, equipment, archetype, armor, weaponPlan, weapons.Count);

            if (changed == 0)
            {
                SuiteLog.Skip("equip", hero.Name.ToString(), "already wearing the best available (" + archetype + ")");
            }

            SuiteLog.EndSection(changed + " slot(s) changed for " + hero.Name);
            return changed;
        }

        /// <summary>
        /// Proof log of a hero's non-default loadout preference: the axes, then one line per distinct unmet or dropped
        /// want. The reason lines are deduped like slot skips and survive a quiet pass that changes nothing.
        /// </summary>
        internal static void LogLoadout(string who, LoadoutPreference preference, IEnumerable<string> reasons)
        {
            SuiteLog.Line("loadout " + who + ": " + preference.Describe());
            LogUnmetWants(who, preference, reasons);
        }

        /// <summary>The preference is the dedupe value, so a changed preference writes its reasons again.</summary>
        private static void LogUnmetWants(string who, LoadoutPreference preference, IEnumerable<string> reasons)
        {
            foreach (string reason in reasons.Distinct())
            {
                SuiteLog.SkipReason("loadout", who + " " + reason, preference.Describe());
            }
        }

        /// <summary>
        /// For a roster with nothing to take: the only change a pass can still make is putting a violating worn weapon
        /// back (G3). False if there is none; then only the deduplicated reason lines are written, no per-hero block.
        /// </summary>
        public bool NeedsUnequip(Hero hero, CombatArchetype archetype, LoadoutPreference preference, HashSet<string> locked)
        {
            Equipment equipment = hero.BattleEquipment;
            if (equipment == null)
            {
                return false;
            }

            bool[] slotLocked;
            ItemView[] worn = WornWeaponViews(equipment, locked, out slotLocked);
            WeaponKit kit = _weaponSelector.SelectKit(
                archetype, worn.Where(w => w != null).ToList(), new HeroStatsAdapter(hero), preference);
            UnequipDecision decision = kit.Unequip(worn, slotLocked);
            if (decision.Slots.Count > 0)
            {
                return true;
            }

            LogUnmetWants(hero.Name.ToString(), preference, kit.Notes.Concat(decision.Notes));
            return false;
        }

        private static ItemView[] WornWeaponViews(Equipment equipment, HashSet<string> locked, out bool[] slotLocked)
        {
            var worn = new ItemView[MaxWeaponSlots];
            slotLocked = new bool[MaxWeaponSlots];
            for (int slot = 0; slot < MaxWeaponSlots; slot++)
            {
                ItemObject item = equipment.GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot)).Item;
                if (item != null)
                {
                    worn[slot] = ItemViewMapper.ToView(item);
                    slotLocked[slot] = locked.Contains(item.StringId);
                }
            }

            return worn;
        }

        /// <summary>
        /// After slot assignment (G3): worn weapons that violate an applied want go back to the roster they came from.
        /// Adds the reasons for those that stay to <paramref name="notes"/>; returns the changed slots.
        /// </summary>
        private static int UnequipViolating(
            Equipment equipment,
            WeaponKit kit,
            ItemRoster roster,
            HashSet<string> locked,
            Hero hero,
            CombatArchetype archetype,
            string trigger,
            LoadoutPreference preference,
            List<string> notes,
            List<KeyValuePair<EquipmentElement, int>> valuables)
        {
            bool[] slotLocked;
            ItemView[] worn = WornWeaponViews(equipment, locked, out slotLocked);
            UnequipDecision decision = kit.Unequip(worn, slotLocked);
            foreach (int slot in decision.Slots)
            {
                var index = (EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot);
                EquipmentElement current = equipment.GetEquipmentFromSlot(index);
                int before = CountOf(roster, current);

                // Roster first, then clear the slot (as in TrySwapSlot): a fault in between never loses the item.
                roster.AddToCounts(current, 1);
                equipment.AddEquipmentToSlotWithoutAgent(index, EquipmentElement.Invalid);
                worn[slot] = null;
                NoteValuable(valuables, current, 0);

                int after = CountOf(roster, current);
                SuiteLog.Decision("equip", hero.Name.ToString(),
                    trigger + ", " + archetype + ", preference " + preference.Describe(),
                    "unequip " + SlotNames.Weapon(slot),
                    Describe(current),
                    "(empty)");
                SuiteLog.Count("equip", ProofOutcome.Changed);
                SuiteLog.Trace("    inventory: " + current.Item.StringId + " " + before + " -> " + after);
                if (after != before + 1)
                {
                    SuiteLog.Warn("    unequipped item count changed by " + (after - before) + ", expected +1 - possible item loss");
                    SuiteLog.Count("equip", ProofOutcome.Failed);
                }
            }

            notes.AddRange(decision.Notes);
            if (decision.Notes.Count == 0 && kit.UnmetWants(worn) > 0)
            {
                notes.Add("weapon wish not met (locked slot or item not available)");
            }

            return decision.Slots.Count;
        }

        /// <summary>Records a piece the preference took off that must not be sold (T-0598), for a caller that asks.</summary>
        private static void NoteValuable(
            List<KeyValuePair<EquipmentElement, int>> valuables, EquipmentElement replaced, int replacementValue)
        {
            if (valuables != null && replaced.Item != null
                && ReplacedGearRule.KeepsForValue(true, replaced.ItemValue, replacementValue))
            {
                valuables.Add(new KeyValuePair<EquipmentElement, int>(replaced, replacementValue));
            }
        }

        /// <summary>Armor reasons: a pick outside the wanted band, or a locked worn piece that is farther off than the pick.</summary>
        private static void AddArmorNotes(
            Equipment equipment,
            LoadoutPreference preference,
            IReadOnlyDictionary<EquipSlot, ItemView> armor,
            HashSet<string> locked,
            List<string> notes)
        {
            var open = new Dictionary<EquipSlot, ItemView>();
            foreach (KeyValuePair<EquipSlot, ItemView> pick in armor)
            {
                ItemObject worn = equipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(pick.Key)).Item;
                if (worn == null || !locked.Contains(worn.StringId))
                {
                    open[pick.Key] = pick.Value;
                }
                else if (preference.ArmorDistance(ItemViewMapper.ToView(worn)) > 0)
                {
                    notes.Add(pick.Key.ToString().ToLowerInvariant() + " armor locked");
                }
            }

            notes.AddRange(preference.ArmorNotes(open));
        }

        /// <summary>
        /// T-0706: the banner step. A banner buffs the formation its holder captains in battle, so the pick follows the
        /// role and the horse actually worn after this pass (<see cref="BannerRule"/>). An empty slot is filled; a worn
        /// banner is replaced only by a strictly better one and returns to the roster (same recipe as
        /// <see cref="TrySwapSlot"/>). A worn banner the rule cannot score, or one the player locked, stays. Only heroes
        /// on Auto are touched, also by an explicit command. No-ops are written at trace level only.
        /// </summary>
        private static bool EquipBanner(Hero hero, Equipment equipment, ItemRoster roster, HashSet<string> locked, CombatArchetype archetype, AutomationLevel equipAutomation, string trigger)
        {
            string who = hero.Name.ToString();
            EquipmentElement current = equipment.GetEquipmentFromSlot(EquipmentIndex.ExtraWeaponSlot);
            bool occupied = current.Item != null;
            if (occupied && locked.Contains(current.Item.StringId))
            {
                SuiteLog.Trace("banner: worn " + Describe(current) + " is locked - no change");
                return false;
            }

            var elementsById = new Dictionary<string, EquipmentElement>();
            var candidates = new List<BannerView>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                ItemObject item = row.EquipmentElement.Item;
                if (item == null || row.Amount <= 0 || !item.IsBannerItem || locked.Contains(item.StringId)
                    || elementsById.ContainsKey(item.StringId) || !Equipment.IsItemFitsToSlot(EquipmentIndex.ExtraWeaponSlot, item))
                {
                    continue;
                }

                BannerView view = ItemViewMapper.ToBannerView(item);
                if (view != null)
                {
                    elementsById[item.StringId] = row.EquipmentElement;
                    candidates.Add(view);
                }
            }

            bool wearsHorse = !equipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
            BannerPlan plan = BannerRule.Decide(BannerSettings.Enabled, hero == Hero.MainHero, equipAutomation, archetype, wearsHorse,
                occupied, occupied ? ItemViewMapper.ToBannerView(current.Item) : null, candidates);
            if (!plan.TakesFromRoster)
            {
                SuiteLog.Trace("banner: " + BannerRule.SkipReason(plan.Action) + " (" + candidates.Count + " banner(s) in the inventory)");
                return false;
            }

            EquipmentElement element = elementsById[plan.Chosen.ItemId];
            int stockIndex = roster.FindIndexOfElement(element);
            if (stockIndex < 0 || roster.GetElementNumber(stockIndex) <= 0)
            {
                SuiteLog.Trace("banner: " + Describe(element) + " no longer in the inventory - skipped");
                return false;
            }

            int stockBefore = roster.GetElementNumber(stockIndex);
            int displacedBefore = occupied ? CountOf(roster, current) : 0;

            // Displaced banner back first, then take the new one (same order as TrySwapSlot).
            if (plan.DisplacedToRoster)
            {
                roster.AddToCounts(current, 1);
            }

            roster.AddToCounts(element, -1);
            equipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, element);

            int stockAfter = CountOf(roster, element);
            int displacedAfter = occupied ? CountOf(roster, current) : 0;

            SuiteLog.Decision("banner", who, BannerRule.ProofInputs(trigger, archetype, plan, EstimateCaptain(hero, wearsHorse, plan.Bucket)),
                plan.DisplacedToRoster ? "swap banner slot" : "fill banner slot",
                occupied ? Describe(current) : "(empty)", Describe(element));
            SuiteLog.Count("equip", ProofOutcome.Changed);
            SuiteLog.Trace("inventory: " + stockBefore + " -> " + stockAfter
                + (plan.DisplacedToRoster ? " | displaced " + displacedBefore + " -> " + displacedAfter : string.Empty));

            if (stockAfter != stockBefore - 1)
            {
                SuiteLog.Warn("    banner count changed by " + (stockAfter - stockBefore) + ", expected -1 - possible duplication");
                SuiteLog.Count("equip", ProofOutcome.Failed);
            }

            if (plan.DisplacedToRoster && displacedAfter != displacedBefore + 1)
            {
                SuiteLog.Warn("    displaced banner count changed by " + (displacedAfter - displacedBefore) + ", expected +1 - possible item loss");
                SuiteLog.Count("equip", ProofOutcome.Failed);
            }

            return true;
        }

        /// <summary>
        /// <see cref="CaptainEstimate"/> over the healthy heroes and troops of the hero's own party (the main party for a
        /// companion travelling with the player). A hero without a party captains nothing.
        /// </summary>
        private static string EstimateCaptain(Hero hero, bool wearsHorse, BannerBucket wanted)
        {
            MobileParty party = hero.PartyBelongedTo;
            if (party == null)
            {
                return CaptainEstimate.LikelyNo;
            }

            MobileParty main = MobileParty.MainParty;
            bool playerLeads = party.Army != null ? party.Army.LeaderParty == main : party == main;

            var heroes = new List<CaptainCandidate>();
            var troops = new Dictionary<BannerBucket, int>();
            int target = -1;
            foreach (TroopRosterElement member in party.MemberRoster.GetTroopRoster())
            {
                CharacterObject character = member.Character;
                if (character.IsHero)
                {
                    Hero other = character.HeroObject;
                    if (other.IsWounded)
                    {
                        continue;
                    }

                    if (other == hero)
                    {
                        target = heroes.Count;
                    }

                    bool mounted = other == hero ? wearsHorse : !other.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
                    heroes.Add(new CaptainCandidate(character.GetPower(), mounted, other == party.LeaderHero));
                }
                else
                {
                    BannerBucket bucket = character.IsMounted
                        ? (character.IsRanged ? BannerBucket.HorseArcher : BannerBucket.Cavalry)
                        : (character.IsRanged ? BannerBucket.Ranged : BannerBucket.Infantry);
                    troops.TryGetValue(bucket, out int count);
                    troops[bucket] = count + member.Number - member.WoundedNumber;
                }
            }

            return CaptainEstimate.Estimate(heroes, target, troops, wanted,
                CaptainEstimate.UsesOrderOfBattle(playerLeads, main.MemberRoster.TotalHealthyCount));
        }

        /// <summary>One reason line per slot that is still empty after the pass (proof log only; mount slots only for mounted roles).</summary>
        private static void LogEmptySlots(
            Hero hero,
            Equipment equipment,
            CombatArchetype archetype,
            IReadOnlyDictionary<EquipSlot, ItemView> armor,
            ItemView[] weaponPlan,
            int kitSize)
        {
            string name = hero.Name.ToString();
            string role = archetype.ToString();
            for (int slot = 0; slot < MaxWeaponSlots; slot++)
            {
                if (!equipment.GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot)).IsEmpty)
                {
                    continue;
                }

                string slotName = SlotNames.Weapon(slot);
                string reason = weaponPlan[slot] != null ? EmptySlotReason.NotAvailable(slotName, weaponPlan[slot].ItemId)
                    : kitSize == 0 ? EmptySlotReason.NothingFits(slotName, role)
                    : EmptySlotReason.KitLeavesEmpty(slotName, role, kitSize);
                SuiteLog.SkipReason("equip", name + " " + slotName, reason);
            }

            bool mounted = archetype == CombatArchetype.Cavalry || archetype == CombatArchetype.HorseArcher
                || archetype == CombatArchetype.MountedSkirmisher;
            foreach (EquipSlot slot in new[] { EquipSlot.Head, EquipSlot.Body, EquipSlot.Leg, EquipSlot.Gloves, EquipSlot.Cape, EquipSlot.Mount, EquipSlot.MountHarness })
            {
                bool mountSlot = slot == EquipSlot.Mount || slot == EquipSlot.MountHarness;
                if ((mountSlot && !mounted)
                    || (slot == EquipSlot.MountHarness && equipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty)
                    || !equipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(slot)).IsEmpty)
                {
                    continue;
                }

                string slotName = SlotNames.Armor(slot);
                ItemView pick;
                string reason = armor.TryGetValue(slot, out pick)
                    ? EmptySlotReason.NotAvailable(slotName, pick.ItemId)
                    : EmptySlotReason.NothingFits(slotName, role);
                SuiteLog.SkipReason("equip", name + " " + slotName, reason);
            }
        }

        /// <summary>
        /// The player's armor-only pass over the five armor slots: per slot the hand lock, the inventory lock
        /// of the worn piece and the no-downgrade rule decide, and every skip carries its reason. What the
        /// mod puts on is remembered in <paramref name="playerArmor"/> so a later hand change shows up as a lock.
        /// </summary>
        private static int EquipPlayerArmorSlots(
            Hero hero,
            Equipment equipment,
            IReadOnlyDictionary<EquipSlot, ItemView> armor,
            Dictionary<string, EquipmentElement> elementsById,
            ItemRoster roster,
            HashSet<string> locked,
            PlayerArmorLocks playerArmor,
            CombatArchetype archetype,
            string trigger)
        {
            int changed = 0;
            string name = hero.Name.ToString();
            foreach (EquipSlot slot in PlayerArmorLocks.Slots)
            {
                // One skip key per slot, so the dedupe of unchanged reasons works slot by slot.
                string who = name + " " + slot;
                EquipmentIndex index = ItemViewMapper.ToEquipmentIndex(slot);
                EquipmentElement current = equipment.GetEquipmentFromSlot(index);

                bool lockedByHand = playerArmor.Check(slot, MarkOf(current)) == PlayerSlotCheck.LockedByHand;
                bool wornLocked = current.Item != null && locked.Contains(current.Item.StringId);

                ItemView chosen = null;
                bool upgrade = false;
                EquipmentElement element;
                if (!lockedByHand && !wornLocked
                    && armor.TryGetValue(slot, out chosen)
                    && elementsById.TryGetValue(chosen.ItemId, out element) && element.Item != null)
                {
                    upgrade = PlayerArmorRules.IsUpgrade(
                        current.Item != null ? ItemViewMapper.ToView(current.Item) : null, ModifierRank(current),
                        chosen, ModifierRank(element));
                }

                string reason = PlayerArmorRules.SkipReason(true, lockedByHand, wornLocked, upgrade);
                if (reason != null)
                {
                    SuiteLog.Skip("equip", who, reason);
                    continue;
                }

                if (TrySwapSlot(equipment, index, chosen, elementsById, roster, slot.ToString(), hero, archetype, trigger, locked, "player, " + trigger))
                {
                    changed++;
                    playerArmor.RecordEquipped(slot, MarkOf(equipment.GetEquipmentFromSlot(index)));
                }
                else
                {
                    SuiteLog.Skip("equip", who, PlayerArmorRules.NothingBetter);
                }
            }

            return changed;
        }

        private static ArmorMark MarkOf(EquipmentElement element)
        {
            return element.Item == null
                ? ArmorMark.Empty
                : new ArmorMark(element.Item.StringId, element.ItemModifier != null ? element.ItemModifier.StringId : null);
        }

        /// <summary>
        /// Put the chosen item into a slot, returning the displaced one to the inventory.
        /// No-op when the slot already holds that item, so re-running is idempotent.
        /// </summary>
        private static bool TrySwapSlot(
            Equipment equipment,
            EquipmentIndex index,
            ItemView chosen,
            Dictionary<string, EquipmentElement> elementsById,
            ItemRoster roster,
            string slotLabel,
            Hero hero,
            CombatArchetype archetype,
            string trigger,
            HashSet<string> locked,
            string decisionInputs = null,
            LoadoutPreference decidedBy = null,
            List<KeyValuePair<EquipmentElement, int>> valuables = null,
            bool protectDisplaced = false)
        {
            if (!elementsById.TryGetValue(chosen.ItemId, out EquipmentElement element) || element.Item == null)
            {
                SuiteLog.Trace(slotLabel + ": chosen item " + chosen.ItemId + " no longer in candidate map - skipped");
                return false;
            }

            EquipmentElement current = equipment.GetEquipmentFromSlot(index);
            if (current.IsEqualTo(element))
            {
                SuiteLog.Trace(slotLabel + ": already wearing " + Describe(element) + " - no change");
                return false;
            }

            // A worn item the player locked keeps its slot.
            if (current.Item != null && locked.Contains(current.Item.StringId))
            {
                SuiteLog.Detail(slotLabel + ": worn " + Describe(current) + " is locked - no change");
                return false;
            }

            // Same item in another modifier variant: only a strictly better variant replaces the worn one,
            // otherwise "Fine X" worn and plain "X" stored would swap back and forth every pass.
            if (current.Item != null && !ItemRanking.ReplacesWorn(
                current.Item.StringId, ModifierRank(current), element.Item.StringId, ModifierRank(element)))
            {
                SuiteLog.Detail(slotLabel + ": worn " + Describe(current) + " is not worse than "
                    + Describe(element) + " - no change");
                return false;
            }

            // The exact element must still be in stock: an earlier slot in this same pass may have
            // taken the last one. Checking the element (not just the item) keeps the deduction below
            // guaranteed to hit an existing roster row.
            int stockIndex = roster.FindIndexOfElement(element);
            if (stockIndex < 0 || roster.GetElementNumber(stockIndex) <= 0)
            {
                // Either another slot took the last one this pass, or the pick is a piece the hero
                // already wears in a different slot - in both cases there is nothing to take.
                SuiteLog.Trace(slotLabel + ": " + Describe(element)
                    + " not available in the inventory (already worn or taken earlier this pass) - skipped");
                return false;
            }

            int stockBefore = roster.GetElementNumber(stockIndex);
            int displacedBefore = current.Item != null ? CountOf(roster, current) : 0;

            // Return the displaced item first, then take the new one: if anything went wrong in
            // between, the party would be up an item rather than silently down one.
            if (current.Item != null)
            {
                roster.AddToCounts(current, 1);
            }

            roster.AddToCounts(element, -1);
            equipment.AddEquipmentToSlotWithoutAgent(index, element);
            if (decidedBy != null || protectDisplaced)
            {
                NoteValuable(valuables, current, element.ItemValue);
            }

            int stockAfter = CountOf(roster, element);
            int displacedAfter = current.Item != null ? CountOf(roster, current) : 0;

            SuiteLog.Decision("equip", hero.Name.ToString(),
                decisionInputs ?? trigger + ", " + archetype + ", eff " + chosen.Effectiveness.ToString("0.#", CultureInfo.InvariantCulture)
                    + ", tier " + chosen.Tier + (decidedBy != null ? ", preference " + decidedBy.Describe() : string.Empty),
                "swap " + slotLabel,
                current.Item != null ? Describe(current) : "(empty)",
                Describe(element));
            SuiteLog.Count("equip", ProofOutcome.Changed);

            // Inventory bookkeeping, spelled out so a dupe or a vanished item is obvious in review:
            // the equipped item must drop by exactly one, the displaced one must rise by exactly one.
            SuiteLog.Trace("    inventory: " + element.Item.StringId + " " + stockBefore + " -> " + stockAfter
                + (current.Item != null
                    ? " | " + current.Item.StringId + " " + displacedBefore + " -> " + displacedAfter
                    : " | nothing displaced"));

            if (stockAfter != stockBefore - 1)
            {
                SuiteLog.Warn("    equipped item count changed by " + (stockAfter - stockBefore)
                    + ", expected -1 - possible duplication");
                SuiteLog.Count("equip", ProofOutcome.Failed);
            }

            if (current.Item != null && displacedAfter != displacedBefore + 1)
            {
                SuiteLog.Warn("    displaced item count changed by " + (displacedAfter - displacedBefore)
                    + ", expected +1 - possible item loss");
                SuiteLog.Count("equip", ProofOutcome.Failed);
            }

            return true;
        }

        /// <summary>
        /// Adds the hero's currently equipped items to the candidate pool so a swap only happens when
        /// the inventory genuinely holds something better. Worn items are not in the roster, so they
        /// are never deducted - <see cref="TrySwapSlot"/> leaves them where they are.
        /// </summary>
        private static int AddWornAsCandidates(
            Equipment equipment,
            Dictionary<string, EquipmentElement> elementsById,
            List<ItemView> candidates)
        {
            int added = 0;
            foreach (EquipmentIndex index in LoggedSlots())
            {
                EquipmentElement worn = equipment.GetEquipmentFromSlot(index);
                if (worn.Item == null || elementsById.ContainsKey(worn.Item.StringId))
                {
                    continue;
                }

                ItemView view = ItemViewMapper.ToView(worn.Item);
                if (view.Category == ItemCategory.Other)
                {
                    continue;
                }

                elementsById[worn.Item.StringId] = worn;
                candidates.Add(view);
                added++;
            }

            return added;
        }

        private static int CountOf(ItemRoster roster, EquipmentElement element)
        {
            int index = roster.FindIndexOfElement(element);
            return index >= 0 ? roster.GetElementNumber(index) : 0;
        }

        /// <summary>Item name including its modifier, so "Fine" vs plain variants are distinguishable.</summary>
        private static string Describe(EquipmentElement element)
        {
            if (element.Item == null)
            {
                return "(empty)";
            }

            string modifier = element.ItemModifier != null ? "{" + element.ItemModifier.Name + "} " : string.Empty;
            return modifier + element.Item.Name + " [" + element.Item.StringId + "]";
        }

        /// <summary>
        /// Lists the candidate pool per category, best first, so a pick can be judged against the
        /// alternatives it beat. Long tails are truncated - the top few are what the choice turns on.
        /// </summary>
        private static void LogCandidates(List<ItemView> candidates, HeroStatsAdapter stats)
        {
            if (!SuiteLog.DebugTrace)
            {
                return;
            }

            const int shownPerCategory = 5;
            foreach (IGrouping<ItemCategory, ItemView> group in candidates.GroupBy(c => c.Category))
            {
                List<ItemView> ranked = group
                    .OrderByDescending(c => c.Effectiveness)
                    .ThenByDescending(c => c.Tier)
                    .ToList();

                SuiteLog.Trace(group.Key + " (" + ranked.Count + "):");
                foreach (ItemView view in ranked.Take(shownPerCategory))
                {
                    string gate = string.Empty;
                    if (!string.IsNullOrEmpty(view.RequiredSkillId) && view.Difficulty > 0)
                    {
                        int heroSkill = stats.GetSkill(view.RequiredSkillId);
                        gate = "  requires " + view.RequiredSkillId + " " + view.Difficulty
                            + " (hero has " + heroSkill + ")"
                            + (heroSkill < view.Difficulty ? "  -> UNUSABLE" : string.Empty);
                    }

                    SuiteLog.Trace("    eff " + view.Effectiveness.ToString("0.#", CultureInfo.InvariantCulture)
                        + ", tier " + view.Tier + "  " + view.ItemId + gate);
                }

                if (ranked.Count > shownPerCategory)
                {
                    SuiteLog.Trace("    ... and " + (ranked.Count - shownPerCategory) + " more");
                }
            }
        }

        private static void LogHeroSkills(HeroStatsAdapter stats)
        {
            SuiteLog.Trace("skills: "
                + "1H " + stats.GetSkill(Suitability.Skills.OneHanded)
                + ", 2H " + stats.GetSkill(Suitability.Skills.TwoHanded)
                + ", Pole " + stats.GetSkill(Suitability.Skills.Polearm)
                + ", Bow " + stats.GetSkill(Suitability.Skills.Bow)
                + ", Xbow " + stats.GetSkill(Suitability.Skills.Crossbow)
                + ", Throw " + stats.GetSkill(Suitability.Skills.Throwing)
                + ", Ride " + stats.GetSkill(Suitability.Skills.Riding)
                + ", Ath " + stats.GetSkill(Suitability.Skills.Athletics));
        }

        private static void LogCurrentEquipment(Hero hero)
        {
            Equipment equipment = hero.BattleEquipment;
            if (equipment == null)
            {
                return;
            }

            var sb = new System.Text.StringBuilder("before: ");
            foreach (EquipmentIndex index in LoggedSlots())
            {
                EquipmentElement element = equipment.GetEquipmentFromSlot(index);
                if (element.Item != null)
                {
                    sb.Append(ItemViewMapper.SlotName(index)).Append("=").Append(element.Item.Name).Append("  ");
                }
            }

            SuiteLog.Trace(sb.ToString());
        }

        private static IEnumerable<EquipmentIndex> LoggedSlots()
        {
            yield return EquipmentIndex.Weapon0;
            yield return EquipmentIndex.Weapon1;
            yield return EquipmentIndex.Weapon2;
            yield return EquipmentIndex.Weapon3;
            yield return EquipmentIndex.Head;
            yield return EquipmentIndex.Body;
            yield return EquipmentIndex.Leg;
            yield return EquipmentIndex.Gloves;
            yield return EquipmentIndex.Cape;
            yield return EquipmentIndex.Horse;
            yield return EquipmentIndex.HorseHarness;
        }

        /// <summary>
        /// Ranks two roster rows of the same item so the better-modified one wins ("Fine" over plain,
        /// plain over "Rusty"). Unmodified items rank neutral.
        /// </summary>
        internal static float ModifierRank(EquipmentElement element)
        {
            return element.ItemModifier?.PriceMultiplier ?? 1f;
        }
    }
}
