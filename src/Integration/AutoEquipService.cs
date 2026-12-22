using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Persistence;
using CompanionSuite.Suitability;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Decides who gets equipped and when. Automation is per hero and per facet: only heroes whose
    /// equip facet is set to <see cref="AutomationLevel.Auto"/> are touched by the automatic pass,
    /// while the manual command equips regardless of level. The player hero is equipped automatically
    /// only for ARMOR and only while the MCM switch is on (<see cref="PlayerArmorSettings"/>, default off);
    /// the player can also be equipped on demand.
    /// </summary>
    public sealed class AutoEquipService
    {
        private readonly CompanionSuiteBehavior _behavior;
        private readonly EquipApplier _applier;

        // Lock state before this inventory session's pass that changed the player's armor; restored when vanilla
        // rolls that pass back (Reset/Cancel), so a rollback is never mistaken for a hand change. Reset at the
        // start of every inventory pass, so a skipped pass leaves nothing to roll back.
        private readonly PlayerArmorRollback _playerArmorRollback = new PlayerArmorRollback();

        public AutoEquipService(CompanionSuiteBehavior behavior, EquipApplier applier)
        {
            _behavior = behavior;
            _applier = applier;
        }

        /// <summary>
        /// Automatic pass, triggered when the inventory screen opens. Only heroes opted into
        /// <see cref="AutomationLevel.Auto"/> are equipped, plus the player's armor if that switch is on.
        /// </summary>
        public int RunAutomaticPass()
        {
            // A new inventory session: no snapshot from an earlier one may survive, whatever this pass does.
            _playerArmorRollback.Begin();

            // An inventory screen can be pushed outside an active campaign (other mods, custom battle);
            // without a campaign there is no player clan to manage.
            if (Campaign.Current == null)
            {
                return 0;
            }

            return Guarded("automatic equip pass (inventory opened)", true, () =>
            {
                // The player goes first (armor only, behind the switch): the player opted in, so a better piece
                // bought or looted is theirs before an Auto companion takes it from the same inventory.
                int changed = RunPlayerArmorPass("inventory");
                int skippedNotAuto = 0;
                foreach (Hero hero in _behavior.ManagedHeroes())
                {
                    if (hero == Hero.MainHero)
                    {
                        continue;
                    }

                    // Away heroes are out of this pass's scope; AwayEquipService owns their skip line.
                    if (!HeroEligibility.IsInMainParty(hero))
                    {
                        continue;
                    }

                    CompanionProfile profile = _behavior.GetProfile(hero);
                    if (profile.EquipAutomation != AutomationLevel.Auto)
                    {
                        skippedNotAuto++;
                        SuiteLog.Skip("equip", hero.Name.ToString(), "auto-equip is " + profile.EquipAutomation + ", not Auto");
                        continue;
                    }

                    changed += EquipWithProfile(hero, profile, "inventory");
                }

                SuiteLog.Trace("heroes not opted into auto-equip: " + skippedNotAuto
                    + (skippedNotAuto > 0
                        ? " (turn it on per hero via Alt+A -> hero -> Auto-equip)"
                        : string.Empty));

                return changed;
            });
        }

        /// <summary>
        /// Daily pass: one equip pass for every Auto hero travelling with the main party, on the same
        /// rules as the inventory-open pass (never locked items, never a downgrade; the player only for
        /// armor behind the switch). Reports each hero's changed slots in <paramref name="changes"/> for the
        /// day's single summary line; no UI of its own. <paramref name="trigger"/> labels the player's
        /// proof-log lines ("daily", or "session-start" for the first round of a session).
        /// </summary>
        public int RunDailyPass(List<EquipChange> changes, string trigger = "daily")
        {
            if (Campaign.Current == null)
            {
                return 0;
            }

            return Guarded("automatic equip pass (daily)", true, () =>
            {
                int total = 0;
                int checkedHeroes = 0;

                // The player first, as in the inventory pass: their opted-in armor upgrade comes before the companions'.
                int playerChanged = RunPlayerArmorPass(trigger);
                if (playerChanged > 0)
                {
                    total += playerChanged;
                    changes.Add(new EquipChange(Hero.MainHero.Name.ToString(), playerChanged));
                }

                foreach (Hero hero in new List<Hero>(_behavior.ManagedHeroes()))
                {
                    if (hero == Hero.MainHero)
                    {
                        continue;
                    }

                    // Away heroes are out of this pass's scope; AwayEquipService owns their skip line.
                    if (!HeroEligibility.IsInMainParty(hero))
                    {
                        continue;
                    }

                    CompanionProfile profile = _behavior.GetProfile(hero);
                    if (profile.EquipAutomation != AutomationLevel.Auto)
                    {
                        SuiteLog.Skip("equip", hero.Name.ToString(), "auto-equip is " + profile.EquipAutomation + ", not Auto");
                        continue;
                    }

                    checkedHeroes++;
                    int changed = EquipWithProfile(hero, profile, "daily");
                    if (changed > 0)
                    {
                        total += changed;
                        changes.Add(new EquipChange(hero.Name.ToString(), changed));
                    }
                }

                SuiteLog.Decision("equip", "daily pass", checkedHeroes + " hero(es) checked", total + " slot(s) changed", null, null);
                return total;
            });
        }

        /// <summary>
        /// Inventory step of a main-party town visit (D19): the normal companion equip path (trigger "town") for each
        /// hero from the party inventory, before anybody buys anything. Only heroes in the main party whose Equip level is
        /// Auto, never the player hero; guarded like the other passes, and one hero's fault does not stop the others.
        /// Returns the changed slots per hero (heroes that were skipped are not in the result).
        /// <para>
        /// Player first (T-0630): while <see cref="PlayerArmorSettings.Enabled"/> is on, armor in the inventory that is an
        /// upgrade for a player slot the player did not change by hand is withheld from the companions here
        /// (<see cref="LocksWithPlayerUpgrades"/>); the next regular pass, which runs the player first, decides about it.
        /// This only reads the player and never changes them.
        /// </para>
        /// </summary>
        public Dictionary<Hero, int> EquipForTownVisit(IEnumerable<Hero> heroes)
        {
            var result = new Dictionary<Hero, int>();
            if (Campaign.Current == null || heroes == null)
            {
                return result;
            }

            Guarded("automatic equip pass (town visit)", true, () =>
            {
                int total = 0;
                HashSet<string> locked = null;
                foreach (Hero hero in new List<Hero>(heroes))
                {
                    if (hero == null || hero == Hero.MainHero)
                    {
                        continue;
                    }

                    if (!HeroEligibility.IsInMainParty(hero))
                    {
                        SuiteLog.Skip("equip", hero.Name.ToString(), "not travelling with the party");
                        continue;
                    }

                    CompanionProfile profile = _behavior.GetProfile(hero);
                    if (profile.EquipAutomation != AutomationLevel.Auto)
                    {
                        SuiteLog.Skip("equip", hero.Name.ToString(), "auto-equip is " + profile.EquipAutomation + ", not Auto");
                        continue;
                    }

                    try
                    {
                        // Built once for the whole visit and only when someone is actually equipped.
                        locked = locked ?? LocksWithPlayerUpgrades();
                        int changed = EquipWithProfile(hero, profile, "town", locked);
                        result[hero] = changed;
                        total += changed;
                    }
                    catch (Exception ex)
                    {
                        SuiteLog.Error("town visit equip " + hero.Name, ex);
                        SuiteLog.Count("equip", ProofOutcome.Failed);
                    }
                }

                return total;
            });

            return result;
        }

        /// <summary>
        /// The inventory locks plus - while the player's armor switch is on - the id of every armor item in the party
        /// inventory that is an upgrade (<see cref="PlayerArmorRules.IsUpgrade"/>, modifier rank included) for a player
        /// armor slot that is not hand-locked and whose worn piece is not inventory-locked. Passed to the companion equip as
        /// its locked ids, so those items stay in the inventory for the player. Read-only on the player: the hand locks are
        /// asked with <see cref="PlayerArmorLocks.IsLockedFor"/>, never <c>Check</c>, which would change them.
        /// <para>
        /// Side effect of withholding by id: <c>EquipApplier</c> lets a locked id that a companion already WEARS keep its
        /// slot. So a companion who wears a piece with a withheld id keeps it for this one visit step, even if the inventory
        /// holds a different, better piece for that slot. That is acceptable: nothing is lost, the daily pass (no
        /// withholding) upgrades the companion afterwards, and the alternative (taking the player's upgrade first) would
        /// break the player-first rule.
        /// </para>
        /// </summary>
        private HashSet<string> LocksWithPlayerUpgrades()
        {
            HashSet<string> locked = InventoryLocks.Ids();
            Hero player = Hero.MainHero;
            Equipment worn = player != null ? player.BattleEquipment : null;
            ItemRoster roster = MobileParty.MainParty?.ItemRoster;
            if (!PlayerArmorSettings.Enabled || worn == null || roster == null)
            {
                return locked;
            }

            PlayerArmorLocks handLocks = _behavior.PlayerArmor;
            var withheld = new HashSet<string>(locked);
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                EquipmentElement candidate = row.EquipmentElement;
                if (candidate.Item == null || row.Amount <= 0 || locked.Contains(candidate.Item.StringId))
                {
                    continue;
                }

                EquipSlot slot;
                if (!TryPlayerArmorSlot(ItemViewMapper.CategoryOf(candidate.Item), out slot))
                {
                    continue;
                }

                EquipmentElement current = worn.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(slot));
                ArmorMark mark = current.Item == null
                    ? ArmorMark.Empty
                    : new ArmorMark(current.Item.StringId, current.ItemModifier != null ? current.ItemModifier.StringId : null);
                if (handLocks.IsLockedFor(slot, mark) || (current.Item != null && locked.Contains(current.Item.StringId)))
                {
                    continue;
                }

                if (PlayerArmorRules.IsUpgrade(
                    current.Item != null ? ItemViewMapper.ToView(current.Item) : null,
                    EquipApplier.ModifierRank(current),
                    ItemViewMapper.ToView(candidate.Item),
                    EquipApplier.ModifierRank(candidate)))
                {
                    withheld.Add(candidate.Item.StringId);
                }
            }

            if (withheld.Count > locked.Count)
            {
                SuiteLog.Trace("town visit: " + (withheld.Count - locked.Count) + " inventory item id(s) withheld for the player's armor");
            }

            return withheld;
        }

        /// <summary>The player armor slot an inventory armor category belongs to; false for weapons, mounts and the rest.</summary>
        private static bool TryPlayerArmorSlot(ItemCategory category, out EquipSlot slot)
        {
            switch (category)
            {
                case ItemCategory.HeadArmor: slot = EquipSlot.Head; return true;
                case ItemCategory.BodyArmor: slot = EquipSlot.Body; return true;
                case ItemCategory.LegArmor: slot = EquipSlot.Leg; return true;
                case ItemCategory.HandArmor: slot = EquipSlot.Gloves; return true;
                case ItemCategory.Cape: slot = EquipSlot.Cape; return true;
                default: slot = EquipSlot.Head; return false;
            }
        }

        /// <summary>
        /// The player's armor-only pass (T-0630): better armor from the main party inventory, never gold, never
        /// weapons or the horse, never a downgrade, never a slot the player changed by hand. The switch is
        /// checked first; while it is off nothing is touched and one "switch off" skip line is logged (the
        /// skip dedupe writes it once until the reason changes, so it does not spam). Returns the changed slots.
        /// </summary>
        private int RunPlayerArmorPass(string trigger)
        {
            Hero player = Hero.MainHero;
            if (player == null || player.IsDead || player.Name == null)
            {
                return 0;
            }

            if (player.IsPrisoner)
            {
                SuiteLog.Skip("equip", player.Name.ToString(), "player is a prisoner");
                return 0;
            }

            if (!PlayerArmorSettings.Enabled)
            {
                SuiteLog.Skip("equip", player.Name.ToString(), PlayerArmorRules.SwitchOff);
                return 0;
            }

            PlayerArmorLocks locks = _behavior.PlayerArmor;
            bool inventory = trigger == "inventory";
            string before = inventory ? locks.Serialize() : null;
            int changed = _applier.EquipHero(player, CombatArchetype.Infantry, LoadoutPreference.Default, AutomationLevel.Off, trigger, null, null, locks);
            if (inventory && changed > 0)
            {
                _playerArmorRollback.Capture(before);
            }

            return changed;
        }

        /// <summary>
        /// Vanilla rolled the last inventory pass back (Reset/Cancel restored the pre-open equipment): put the
        /// player's armor memory back too, otherwise the restored old piece would look like a hand change.
        /// </summary>
        public void RollBackPlayerArmorPass()
        {
            string snapshot = _playerArmorRollback.TakeForRollback();
            if (snapshot == null)
            {
                return;
            }

            _behavior.PlayerArmor.Load(snapshot);
            SuiteLog.Line("equip: inventory pass rolled back by vanilla, player armor memory restored");
        }

        /// <summary>
        /// Whether a hero can be equipped at all. Gear comes out of the main party's inventory, so a
        /// hero who is not travelling with it cannot be reached - equipping a governor two provinces
        /// away would teleport the items to them.
        /// </summary>
        public static bool CanEquip(Hero hero)
        {
            return HeroEligibility.IsInMainParty(hero);
        }

        /// <summary>Equip a single hero on explicit player command, whatever its automation level.</summary>
        public int EquipNow(Hero hero)
        {
            if (hero == null)
            {
                return 0;
            }

            if (hero == Hero.MainHero)
            {
                return Guarded("manual equip: " + hero.Name, false, EquipPlayerManually);
            }

            if (!CanEquip(hero))
            {
                SuiteLog.Skip("equip", hero.Name.ToString(), "manual equip refused: not travelling with the party");
                return 0;
            }

            return Guarded("manual equip: " + hero.Name, false, () => EquipWithProfile(hero, _behavior.GetProfile(hero), "manual"));
        }

        /// <summary>
        /// On-demand equip of the player's own hero: never the full companion equip (weapons, horse), only the
        /// armor-only pass with the hand locks (label "manual"), and only while the MCM switch is on; with the
        /// switch off the player is skipped with a log line.
        /// </summary>
        private int EquipPlayerManually()
        {
            if (PlayerArmorRules.ManualPath(PlayerArmorSettings.Enabled) == ManualPlayerEquip.Skip)
            {
                SuiteLog.Skip("equip", Hero.MainHero.Name.ToString(), PlayerArmorRules.SwitchOff);
                return 0;
            }

            return RunPlayerArmorPass("manual");
        }

        /// <summary>
        /// Equip every hero travelling with the party on explicit player command. The player hero gets
        /// only the armor-only path, and only while the MCM switch is on (<see cref="EquipPlayerManually"/>).
        /// </summary>
        public int EquipAllNow()
        {
            return Guarded("manual equip: everyone", false, () =>
            {
                List<Hero> heroes = new List<Hero>(_behavior.ManagedHeroes());

                // The player first, as in the automatic passes.
                int changed = heroes.Contains(Hero.MainHero) ? EquipPlayerManually() : 0;
                int skippedAway = 0;
                foreach (Hero hero in heroes)
                {
                    if (hero == Hero.MainHero)
                    {
                        continue;
                    }

                    if (!CanEquip(hero))
                    {
                        skippedAway++;
                        SuiteLog.Skip("equip", hero.Name.ToString(), "not travelling with the party");
                        continue;
                    }

                    changed += EquipWithProfile(hero, _behavior.GetProfile(hero), "manual");
                }

                if (skippedAway > 0)
                {
                    SuiteLog.Trace("heroes away from the party (governors, own parties): " + skippedAway);
                }

                return changed;
            });
        }

        /// <summary>
        /// Runs a pass inside a logged section, turning any fault into a log entry instead of an
        /// unexplained crash mid-game - the whole point of a playtest trace.
        /// </summary>
        private static int Guarded(string what, bool quietWhenUnchanged, Func<int> pass)
        {
            using (PassScope scope = SuiteLog.Pass(what, quietWhenUnchanged))
            {
                try
                {
                    int changed = pass();
                    scope.Complete(changed > 0, "total slots changed: " + changed);
                    return changed;
                }
                catch (Exception ex)
                {
                    SuiteLog.Error(what, ex);
                    SuiteLog.Count("equip", ProofOutcome.Failed);
                    scope.Fail("aborted after error");
                    return 0;
                }
            }
        }

        private int EquipWithProfile(Hero hero, CompanionProfile profile, string trigger, HashSet<string> lockedIds = null)
        {
            if (hero == Hero.MainHero)
            {
                // Safety net: the player never gets the full companion equip, whatever the caller.
                SuiteLog.Skip("equip", hero.Name.ToString(), "full equip refused for the player");
                return 0;
            }

            string source;
            CombatArchetype archetype = ResolveArchetype(hero, profile, out source);

            SuiteLog.Trace(hero.Name + ": archetype " + archetype + " from " + source
                + ", equip automation " + profile.EquipAutomation);

            return _applier.EquipHero(hero, archetype, profile.Loadout, profile.EquipAutomation, trigger, null, lockedIds);
        }

        /// <summary>
        /// The role a hero is equipped as: the pinned archetype, else the live suggestion (skills change),
        /// with a fallback role for a hero without any weapon skill instead of skipping them. Shared with
        /// the away pass so both equip the same way.
        /// </summary>
        internal CombatArchetype ResolveArchetype(Hero hero, CompanionProfile profile, out string source)
        {
            CombatArchetype archetype = profile.Archetype;
            source = "pinned";
            if (profile.ArchetypeSource != ValueSource.ManualOverride || archetype == CombatArchetype.Undefined)
            {
                ArchetypeSuggestion suggestion = ArchetypeFallback.Resolve(
                    _behavior.ApplySuggestion(hero), new HeroStatsAdapter(hero));
                archetype = suggestion.Archetype;
                source = "live suggestion (" + suggestion.Reason + ")";
            }

            return archetype;
        }
    }
}
