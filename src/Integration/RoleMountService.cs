using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Engine glue of the role-mount rule (T-0705): a foot role puts the worn horse and harness into the party
    /// inventory, a mounted role takes the best usable one back. Reads the facts, asks <see cref="RoleMountRule"/>,
    /// executes. Only the battle equipment is touched, never the civilian set. Nothing is sold or destroyed, and
    /// nothing here throws into the game.
    /// </summary>
    public static class RoleMountService
    {
        private const string Feature = "role-mount";

        private static readonly Dictionary<string, int> WarnedDay = new Dictionary<string, int>();

        /// <summary>Forgets which heroes were warned today (new session, or the rig repeating the warning check).</summary>
        public static void ResetWarnings()
        {
            WarnedDay.Clear();
        }

        /// <summary>Applies the rule for one role change. Returns what happened to the hero's gear.</summary>
        public static RoleMountMove ApplyRoleChange(Hero hero, CombatArchetype effectiveRole, CombatArchetype oldRole, RoleMountTrigger trigger)
        {
            string who = hero?.Name?.ToString() ?? "?";
            List<string> movedSoFar = new List<string>();
            RoleMountMove direction = RoleMountMove.None;
            try
            {
                if (hero == null || !RoleMountRule.IsPlayerTrigger(trigger))
                {
                    return RoleMountMove.None;
                }

                Equipment equipment = hero.BattleEquipment;
                if (equipment == null)
                {
                    SuiteLog.Skip(Feature, who, "no battle equipment");
                    return RoleMountMove.None;
                }

                ItemRoster roster;
                Dictionary<RoleMountCandidate, EquipmentElement> elements = new Dictionary<RoleMountCandidate, EquipmentElement>();
                RoleMountFacts facts = BuildFacts(hero, equipment, effectiveRole, oldRole, trigger, out roster, elements);

                RoleMountDecision decision = RoleMountRule.Decide(facts);
                if (decision.Action == RoleMountAction.Skip)
                {
                    string reason = RoleMountText.ReasonText(decision.Reason)
                        + (decision.Roster == RoleMountRoster.None ? string.Empty : " in " + RoleMountText.RosterName(decision.Roster));
                    SuiteLog.Skip(Feature, who, reason);
                    return RoleMountMove.None;
                }

                string before;
                string after;
                direction = decision.Action == RoleMountAction.Remove ? RoleMountMove.ToInventory : RoleMountMove.FromInventory;
                bool moved = decision.Action == RoleMountAction.Remove
                    ? Remove(equipment, roster, decision, movedSoFar, out before, out after)
                    : EquipFromRoster(equipment, roster, decision, elements, movedSoFar, out before, out after);
                if (!moved)
                {
                    SuiteLog.Count(Feature, ProofOutcome.Failed);
                    return RoleMountMove.None;
                }

                SuiteLog.Decision(Feature, who, RoleMountText.Inputs(facts, decision), RoleMountText.DecisionText(decision), before, after);
                SuiteLog.Count(Feature, ProofOutcome.Changed);
                return direction;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("role-mount of " + who, ex);
                SuiteLog.Count(Feature, ProofOutcome.Failed);
                if (movedSoFar.Count == 0)
                {
                    return RoleMountMove.None;
                }

                // Part of the move happened before the fault: say what moved, and report the move to the caller.
                SuiteLog.Decision(Feature, who, "role " + effectiveRole + " (was " + oldRole + "), trigger " + RoleMountText.TriggerName(trigger),
                    "partial move (a later step failed)", string.Join(", ", movedSoFar), direction == RoleMountMove.ToInventory ? "party inventory" : "worn");
                SuiteLog.Count(Feature, ProofOutcome.Changed);
                return direction;
            }
        }

        /// <summary>
        /// Daily warning: a hero on Auto whose suggested role is a foot role still wears a horse, so vanilla puts
        /// him in the cavalry formation. At most one line per hero and day; never changes anything.
        /// </summary>
        public static void WarnFootWithHorse(Hero hero, CompanionProfile profile, int day)
        {
            try
            {
                if (hero == null || profile == null || !RoleMountSettings.Enabled)
                {
                    return;
                }

                bool auto = profile.ArchetypeSource == ValueSource.Suggested;
                Equipment equipment = hero.BattleEquipment;
                bool horseWorn = equipment != null && !equipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty;
                if (!RoleMountRule.ShouldWarnFootWithHorse(auto, profile.Archetype, horseWorn))
                {
                    return;
                }

                // Warn only where picking the role by hand would really move the horse: ask the rule as a player click.
                ItemRoster ignored;
                RoleMountFacts facts = BuildFacts(hero, equipment, profile.Archetype, profile.Archetype, RoleMountTrigger.PlayerDetail, out ignored, new Dictionary<RoleMountCandidate, EquipmentElement>());
                if (RoleMountRule.Decide(facts).Action != RoleMountAction.Remove)
                {
                    return;
                }

                string key = hero.StringId;
                int last;
                if (WarnedDay.TryGetValue(key, out last) && last == day)
                {
                    return;
                }

                WarnedDay[key] = day;
                SuiteLog.Warn("role-mount " + hero.Name + ": role Auto resolves to " + profile.Archetype
                    + " but a horse is worn - the vanilla formation stays Cavalry. Pick the role by hand to move the horse.");
            }
            catch (Exception ex)
            {
                SuiteLog.Error("role-mount warning of " + hero?.Name, ex);
            }
        }

        private static RoleMountFacts BuildFacts(
            Hero hero,
            Equipment equipment,
            CombatArchetype newRole,
            CombatArchetype oldRole,
            RoleMountTrigger trigger,
            out ItemRoster roster,
            Dictionary<RoleMountCandidate, EquipmentElement> elements)
        {
            HashSet<string> locked = InventoryLocks.Ids();
            RoleMountFacts facts = new RoleMountFacts
            {
                OldRole = oldRole,
                NewRole = newRole,
                Trigger = trigger,
                McmOn = RoleMountSettings.Enabled,
                IsPlayerHero = hero == Hero.MainHero,
                PlayerGearOn = PlayerArmorSettings.Enabled,
                PartyKind = HeroEligibility.PartyKindOf(hero),
                InBattle = hero.PartyBelongedTo != null && hero.PartyBelongedTo.MapEvent != null,
                InMission = Mission.Current != null,
            };

            // The rule decides the roster from the party kind; the same value picks the real roster here.
            roster = RosterOf(hero, facts.PartyKind);
            facts.Horse = WornFacts(equipment, EquipmentIndex.Horse, locked, roster);
            facts.Harness = WornFacts(equipment, EquipmentIndex.HorseHarness, locked, roster);
            facts.Candidates = roster != null ? Candidates(hero, roster, locked, elements) : new List<RoleMountCandidate>();
            return facts;
        }

        private static RoleMountWornFacts WornFacts(Equipment equipment, EquipmentIndex index, HashSet<string> locked, ItemRoster roster)
        {
            EquipmentElement element = equipment.GetEquipmentFromSlot(index);
            RoleMountWornFacts facts = new RoleMountWornFacts();
            facts.Present = !element.IsEmpty;
            if (facts.Present)
            {
                facts.QuestItem = element.IsQuestItem;
                facts.Locked = element.Item != null && locked.Contains(element.Item.StringId);
                facts.QuestTwinInRoster = HasQuestRow(roster, element);
                facts.Family = element.Item != null && element.Item.ArmorComponent != null ? element.Item.ArmorComponent.FamilyType : 0;
            }

            return facts;
        }

        /// <summary>The roster merges rows by item and modifier and ignores the quest flag, so a stored copy would join a quest row.</summary>
        private static bool HasQuestRow(ItemRoster roster, EquipmentElement element)
        {
            if (roster == null || element.Item == null)
            {
                return false;
            }

            int index = roster.FindIndexOfElement(element);
            return index >= 0 && roster.GetElementCopyAtIndex(index).EquipmentElement.IsQuestItem;
        }

        private static ItemRoster RosterOf(Hero hero, AwayPartyKind kind)
        {
            switch (kind)
            {
                case AwayPartyKind.Main:
                    return MobileParty.MainParty?.ItemRoster;
                case AwayPartyKind.OwnClanParty:
                    return hero.PartyBelongedTo?.ItemRoster;
                default:
                    return null;
            }
        }

        private static List<RoleMountCandidate> Candidates(
            Hero hero,
            ItemRoster roster,
            HashSet<string> locked,
            Dictionary<RoleMountCandidate, EquipmentElement> elements)
        {
            List<RoleMountCandidate> result = new List<RoleMountCandidate>();
            HeroStatsAdapter stats = new HeroStatsAdapter(hero);
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                EquipmentElement element = row.EquipmentElement;
                if (element.Item == null || row.Amount <= 0)
                {
                    continue;
                }

                // Riding mounts and harnesses only: the same filter as the market (no sumpter horses, mules or livestock).
                ItemView view = ItemViewMapper.ToView(element);
                if ((view.Category != ItemCategory.Mount && view.Category != ItemCategory.MountHarness) || !MarketGateway.IsEquipment(element.Item))
                {
                    continue;
                }

                bool usable = string.IsNullOrEmpty(view.RequiredSkillId)
                    || view.Difficulty <= 0
                    || stats.GetSkill(view.RequiredSkillId) >= view.Difficulty;
                int family = view.Category == ItemCategory.Mount
                    ? (element.Item.HorseComponent != null && element.Item.HorseComponent.Monster != null ? element.Item.HorseComponent.Monster.FamilyType : 0)
                    : (element.Item.ArmorComponent != null ? element.Item.ArmorComponent.FamilyType : 0);
                RoleMountCandidate candidate = new RoleMountCandidate(view, usable, locked.Contains(element.Item.StringId), element.IsQuestItem, row.Amount, family);
                result.Add(candidate);
                elements[candidate] = element;
            }

            return result;
        }

        /// <summary>Harness first, then horse; each slot is cleared before the roster gets the item, so a fault cannot duplicate it.</summary>
        private static bool Remove(Equipment equipment, ItemRoster roster, RoleMountDecision decision, List<string> worn, out string before, out string after)
        {
            if (decision.RemoveHarness)
            {
                worn.Add(MoveToRoster(equipment, roster, EquipmentIndex.HorseHarness));
            }

            if (decision.RemoveHorse)
            {
                worn.Add(MoveToRoster(equipment, roster, EquipmentIndex.Horse));
            }

            before = string.Join(", ", worn);
            after = RoleMountText.RosterName(decision.Roster);
            return true;
        }

        private static string MoveToRoster(Equipment equipment, ItemRoster roster, EquipmentIndex index)
        {
            EquipmentElement element = equipment.GetEquipmentFromSlot(index);
            string text = MarketGateway.Describe(element);
            equipment.AddEquipmentToSlotWithoutAgent(index, EquipmentElement.Invalid);
            try
            {
                roster.AddToCounts(element, 1);
            }
            catch
            {
                // The roster refused it: put the item back, nothing may vanish.
                equipment.AddEquipmentToSlotWithoutAgent(index, element);
                throw;
            }

            return text;
        }

        /// <summary>Horse first, then the harness; the item leaves the roster before it enters the slot and goes back if the slot refuses it.</summary>
        private static bool EquipFromRoster(
            Equipment equipment,
            ItemRoster roster,
            RoleMountDecision decision,
            Dictionary<RoleMountCandidate, EquipmentElement> elements,
            List<string> put,
            out string before,
            out string after)
        {
            before = RoleMountText.RosterName(decision.Roster);
            after = string.Empty;
            if (!MoveToSlot(equipment, roster, EquipmentIndex.Horse, elements[decision.Horse], put))
            {
                return false;
            }

            if (decision.Harness != null)
            {
                MoveToSlot(equipment, roster, EquipmentIndex.HorseHarness, elements[decision.Harness], put);
            }

            after = string.Join(", ", put);
            return true;
        }

        private static bool MoveToSlot(Equipment equipment, ItemRoster roster, EquipmentIndex index, EquipmentElement element, List<string> put)
        {
            // Never take from a quest row (the engine keys rows by item and modifier only): nothing moves.
            if (HasQuestRow(roster, element))
            {
                return false;
            }

            roster.AddToCounts(element, -1);
            try
            {
                equipment.AddEquipmentToSlotWithoutAgent(index, element);
            }
            catch
            {
                roster.AddToCounts(element, 1);
                throw;
            }

            put.Add(MarketGateway.Describe(element));
            return true;
        }
    }
}
