using System.Collections.Generic;
using CompanionSuite.Core;

namespace CompanionSuite.Equip
{
    /// <summary>What caused a role change. Only the player's own clicks may move a horse.</summary>
    public enum RoleMountTrigger
    {
        /// <summary>Role picked in the hero detail screen.</summary>
        PlayerDetail = 0,

        /// <summary>Role settled in the muster screen: applied once when the window closes with Done, never per step.</summary>
        PlayerMuster = 1,

        /// <summary>Role picked in the legacy hero screen.</summary>
        PlayerLegacy = 2,

        /// <summary>The player clicked "Automatic" (role reset to the live suggestion).</summary>
        PlayerAutomatic = 3,

        /// <summary>The suggestion drifted with the skills: nobody asked for it, never touches gear.</summary>
        PassiveDrift = 4,

        /// <summary>A daily pass: never touches gear because of a role.</summary>
        DailyPass = 5,

        /// <summary>One click of the muster role stepper: stores the role, moves nothing (see <see cref="PlayerMuster"/>).</summary>
        PlayerMusterStep = 6,
    }

    /// <summary>What the rule wants done.</summary>
    public enum RoleMountAction
    {
        /// <summary>Nothing is moved; see <see cref="RoleMountDecision.Reason"/>.</summary>
        Skip = 0,

        /// <summary>Move the worn harness and/or horse into the roster (harness first).</summary>
        Remove = 1,

        /// <summary>Put the chosen horse (then harness) from the roster on the hero.</summary>
        Equip = 2,
    }

    /// <summary>Why the rule did nothing. The tokens double as proof-log reasons.</summary>
    public enum RoleMountSkipReason
    {
        None = 0,
        NotATrigger = 1,
        NoRole = 2,
        McmOff = 3,
        InBattle = 4,
        NoRoster = 5,
        QuestItem = 6,
        NothingWorn = 7,
        AlreadyMounted = 8,
        NoUsableHorse = 9,

        /// <summary>The hero is the player and the explicit player-gear switch is off.</summary>
        PlayerGearOff = 10,

        /// <summary>
        /// A foot role in an own clan party: vanilla sells horses and harnesses from that roster on town entry
        /// (PartiesBuyHorseCampaignBehavior, PartiesSellLootCampaignBehavior), so the horse stays worn.
        /// </summary>
        OwnPartySellsHorses = 11,

        /// <summary>The hero belongs to no party (governor, settlement-only hero): there is no inventory to use.</summary>
        NoParty = 12,

        /// <summary>A mission (town, village or other scene) is running, no battle.</summary>
        InMission = 13,
    }

    /// <summary>What a role change did to the hero's gear, for the result text.</summary>
    public enum RoleMountMove
    {
        /// <summary>No gear moved.</summary>
        None = 0,

        /// <summary>Horse and/or harness went into the party inventory.</summary>
        ToInventory = 1,

        /// <summary>A horse (and harness) came from the party inventory.</summary>
        FromInventory = 2,
    }

    /// <summary>Which item roster the horse moves into or comes from.</summary>
    public enum RoleMountRoster
    {
        None = 0,

        /// <summary>The main party's inventory.</summary>
        Main = 1,

        /// <summary>The roster of the clan party the hero belongs to.</summary>
        OwnParty = 2,
    }

    /// <summary>A horse or harness worn in its slot right now.</summary>
    public struct RoleMountWornFacts
    {
        public bool Present;
        public bool QuestItem;
        public bool Locked;

        /// <summary>Remove only: the roster already holds a quest row of the same item and modifier (the engine merges rows by item and modifier, the flag is ignored).</summary>
        public bool QuestTwinInRoster;

        /// <summary>Harness only: the family type of the worn harness (horse = 1, camel = 2, ...).</summary>
        public int Family;
    }

    /// <summary>A horse or harness lying in the roster, as a candidate for the mounted direction.</summary>
    public sealed class RoleMountCandidate
    {
        public RoleMountCandidate(ItemView item, bool usable, bool locked, bool questItem, int amount = 1, int family = 0)
        {
            Item = item;
            Usable = usable;
            Locked = locked;
            QuestItem = questItem;
            Amount = amount;
            Family = family;
        }

        /// <summary>Units in the roster row.</summary>
        public int Amount { get; }

        /// <summary>Family type of the mount's monster or of the harness; a harness fits only a horse of its own family.</summary>
        public int Family { get; }

        /// <summary>Category Mount or MountHarness; Effectiveness is the value used for ranking.</summary>
        public ItemView Item { get; }

        /// <summary>The hero's skill reaches the item's difficulty.</summary>
        public bool Usable { get; }

        /// <summary>The player locked it in the inventory: never auto-picked.</summary>
        public bool Locked { get; }

        public bool QuestItem { get; }
    }

    /// <summary>Engine-free snapshot of everything the rule needs, built by the integration layer.</summary>
    public sealed class RoleMountFacts
    {
        public CombatArchetype OldRole;
        public CombatArchetype NewRole;
        public RoleMountTrigger Trigger;

        /// <summary>The MCM toggle for the feature.</summary>
        public bool McmOn;

        /// <summary>The hero is the player's own character.</summary>
        public bool IsPlayerHero;

        /// <summary>The explicit player-gear switch (auto-equip armor for the player); only read for the player hero.</summary>
        public bool PlayerGearOn;

        public AwayPartyKind PartyKind;

        /// <summary>The hero's party is in a map event.</summary>
        public bool InBattle;

        /// <summary>A mission (battle or scene) is running.</summary>
        public bool InMission;

        public RoleMountWornFacts Horse;
        public RoleMountWornFacts Harness;

        /// <summary>Horses and harnesses in the roster the hero would use (may be null or empty).</summary>
        public IReadOnlyList<RoleMountCandidate> Candidates;
    }

    /// <summary>The rule's verdict. Item fields are set only for Equip.</summary>
    public sealed class RoleMountDecision
    {
        private RoleMountDecision(
            RoleMountAction action,
            RoleMountSkipReason reason,
            RoleMountRoster roster,
            bool removeHarness,
            bool removeHorse,
            RoleMountCandidate horse,
            RoleMountCandidate harness,
            int spareHorses)
        {
            Action = action;
            Reason = reason;
            Roster = roster;
            RemoveHarness = removeHarness;
            RemoveHorse = removeHorse;
            Horse = horse;
            Harness = harness;
            SpareHorses = spareHorses;
        }

        public RoleMountAction Action { get; }

        public RoleMountSkipReason Reason { get; }

        /// <summary>The roster to use; None when the rule skipped before choosing one.</summary>
        public RoleMountRoster Roster { get; }

        /// <summary>Remove: take the harness off (always before the horse).</summary>
        public bool RemoveHarness { get; }

        /// <summary>Remove: take the horse off.</summary>
        public bool RemoveHorse { get; }

        /// <summary>Equip: the chosen horse.</summary>
        public RoleMountCandidate Horse { get; }

        /// <summary>Equip: the chosen harness, or null.</summary>
        public RoleMountCandidate Harness { get; }

        /// <summary>Usable horse units (not locked, no pack animals) lying in the roster before the move (for the proof line).</summary>
        public int SpareHorses { get; }

        internal static RoleMountDecision Skip(RoleMountSkipReason reason, RoleMountRoster roster = RoleMountRoster.None, int spareHorses = 0)
        {
            return new RoleMountDecision(RoleMountAction.Skip, reason, roster, false, false, null, null, spareHorses);
        }

        internal static RoleMountDecision Remove(RoleMountRoster roster, bool harness, bool horse, int spareHorses)
        {
            return new RoleMountDecision(RoleMountAction.Remove, RoleMountSkipReason.None, roster, harness, horse, null, null, spareHorses);
        }

        internal static RoleMountDecision Equip(RoleMountRoster roster, RoleMountCandidate horse, RoleMountCandidate harness, int spareHorses)
        {
            return new RoleMountDecision(RoleMountAction.Equip, RoleMountSkipReason.None, roster, false, false, horse, harness, spareHorses);
        }
    }

    /// <summary>
    /// A foot role puts the horse and harness down, a mounted role takes the best one up again (T-0705).
    /// Pure: the glue reads the facts and executes the decision. Governors, garrison heroes and heroes in
    /// foreign parties have no roster of their own and are skipped, never moved into the main inventory.
    /// </summary>
    public static class RoleMountRule
    {
        public static RoleMountDecision Decide(RoleMountFacts facts)
        {
            if (!IsPlayerTrigger(facts.Trigger))
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.NotATrigger);
            }

            bool foot = CombatRoles.IsFootRole(facts.NewRole);
            bool mounted = CombatRoles.IsMountedRole(facts.NewRole);
            if (!foot && !mounted)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.NoRole);
            }

            if (!facts.McmOn)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.McmOff);
            }

            // The player's own gear changes only when the player explicitly allowed it.
            if (facts.IsPlayerHero && !facts.PlayerGearOn)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.PlayerGearOff);
            }

            if (facts.InBattle)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.InBattle);
            }

            if (facts.InMission)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.InMission);
            }

            RoleMountRoster roster = RosterFor(facts.PartyKind);
            if (roster == RoleMountRoster.None)
            {
                return RoleMountDecision.Skip(facts.PartyKind == AwayPartyKind.None ? RoleMountSkipReason.NoParty : RoleMountSkipReason.NoRoster);
            }

            int spare = CountSpareHorses(facts.Candidates);
            return foot ? DecideRemove(facts, roster, spare) : DecideEquip(facts, roster, spare);
        }

        /// <summary>
        /// True when a hero on Auto is classified as a foot role yet still wears a horse: the vanilla formation
        /// is then Cavalry although CS thinks Infantry/Ranged. Used by the daily warning only.
        /// </summary>
        public static bool ShouldWarnFootWithHorse(bool roleIsAuto, CombatArchetype effectiveRole, bool horseWorn)
        {
            return roleIsAuto && horseWorn && CombatRoles.IsFootRole(effectiveRole);
        }

        public static bool IsPlayerTrigger(RoleMountTrigger trigger)
        {
            return trigger != RoleMountTrigger.PassiveDrift
                && trigger != RoleMountTrigger.DailyPass
                && trigger != RoleMountTrigger.PlayerMusterStep;
        }

        /// <summary>
        /// The muster window moves a horse once, when it closes with Done, and only when the role differs from the one
        /// the window opened with. Steps in between (Crossbow, Cavalry, Skirmisher) never move anything.
        /// </summary>
        public static bool MovesOnMusterDone(CombatArchetype roleAtOpen, CombatArchetype roleNow)
        {
            return roleAtOpen != roleNow;
        }

        /// <summary>Cancel and Esc put the role and its pin back to the state of the opening when either changed.</summary>
        public static bool NeedsMusterRoleRestore(CombatArchetype roleAtOpen, bool pinnedAtOpen, CombatArchetype roleNow, bool pinnedNow)
        {
            return roleAtOpen != roleNow || pinnedAtOpen != pinnedNow;
        }

        private static RoleMountRoster RosterFor(AwayPartyKind kind)
        {
            switch (kind)
            {
                case AwayPartyKind.Main:
                    return RoleMountRoster.Main;
                case AwayPartyKind.OwnClanParty:
                    return RoleMountRoster.OwnParty;
                default:
                    return RoleMountRoster.None;
            }
        }

        private static RoleMountDecision DecideRemove(RoleMountFacts facts, RoleMountRoster roster, int spare)
        {
            bool horse = facts.Horse.Present;
            bool harness = facts.Harness.Present;
            if (!horse && !harness)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.NothingWorn, roster, spare);
            }

            // A quest item is not moved: IsEqualTo ignores the quest flag, a moved element could merge with a normal row.
            // A harness without its horse would be left behind otherwise, so either one blocks the whole move.
            // The same holds when the roster already has a quest row of that item: the moved element would merge into it.
            if ((horse && (facts.Horse.QuestItem || facts.Horse.QuestTwinInRoster))
                || (harness && (facts.Harness.QuestItem || facts.Harness.QuestTwinInRoster)))
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.QuestItem, roster, spare);
            }

            // Only the main party is exempt from the vanilla town-entry sales; elsewhere a stored horse would be sold.
            if (roster == RoleMountRoster.OwnParty)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.OwnPartySellsHorses, roster, spare);
            }

            // A lock guards against sale and auto-transfer, not against moving the item: removal is allowed.
            // Picking a foot role again removes a horse the player put on by hand: that is the explicit way to fix
            // the Cavalry formation of a foot hero, so the old role is deliberately not part of the decision.
            return RoleMountDecision.Remove(roster, harness, horse, spare);
        }

        private static RoleMountDecision DecideEquip(RoleMountFacts facts, RoleMountRoster roster, int spare)
        {
            if (facts.Horse.Present)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.AlreadyMounted, roster, spare);
            }

            // A worn harness without a horse: prefer a horse of the harness's family, else the best horse.
            RoleMountCandidate horse = null;
            if (facts.Harness.Present)
            {
                horse = Best(facts.Candidates, ItemCategory.Mount, facts.Harness.Family);
            }

            horse = horse ?? Best(facts.Candidates, ItemCategory.Mount, null);
            if (horse == null)
            {
                return RoleMountDecision.Skip(RoleMountSkipReason.NoUsableHorse, roster, spare);
            }

            // A harness fits only a horse of its own family; with no matching harness none is taken.
            RoleMountCandidate harness = facts.Harness.Present ? null : Best(facts.Candidates, ItemCategory.MountHarness, horse.Family);
            return RoleMountDecision.Equip(roster, horse, harness, spare);
        }

        private static int CountSpareHorses(IReadOnlyList<RoleMountCandidate> candidates)
        {
            int count = 0;
            if (candidates != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    RoleMountCandidate candidate = candidates[i];
                    if (candidate.Item.Category == ItemCategory.Mount && candidate.Usable && !candidate.Locked && !candidate.QuestItem)
                    {
                        count += candidate.Amount;
                    }
                }
            }

            return count;
        }

        private static RoleMountCandidate Best(IReadOnlyList<RoleMountCandidate> candidates, ItemCategory category, int? family)
        {
            RoleMountCandidate best = null;
            if (candidates == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                RoleMountCandidate candidate = candidates[i];
                if (candidate.Item.Category != category || !candidate.Usable || candidate.Locked || candidate.QuestItem)
                {
                    continue;
                }

                if (family.HasValue && candidate.Family != family.Value)
                {
                    continue;
                }

                if (best == null || ItemRanking.IsBetter(candidate.Item, best.Item))
                {
                    best = candidate;
                }
            }

            return best;
        }
    }
}
