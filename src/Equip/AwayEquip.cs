using System;
using System.Collections.Generic;

namespace CompanionSuite.Equip
{
    /// <summary>How an Auto hero outside the main party gets its gear on the daily tick.</summary>
    public enum AwayPath
    {
        /// <summary>Not handled by the away pass (main party, player hero, ineligible, not Auto).</summary>
        None = 0,

        /// <summary>Member (not leader) of another clan party: takes better items from that party's roster.</summary>
        Member = 1,

        /// <summary>Leader of a clan party: loot-only pass from the party's own roster, no buying.</summary>
        Leader = 2,

        /// <summary>Governor in place in an own town: buys at that town's market from the allowance.</summary>
        Governor = 3,

        /// <summary>Idle hero (no party, no governor post) in a town of the player clan: buys at that market from the equipment pool.</summary>
        Resident = 4,
    }

    /// <summary>Where a hero currently is, as far as the away pass cares.</summary>
    public enum AwayPartyKind
    {
        /// <summary>The hero belongs to no party.</summary>
        None = 0,

        /// <summary>The player's main party (handled by the main-party daily pass).</summary>
        Main = 1,

        /// <summary>An active lord party of the player's clan other than the main party.</summary>
        OwnClanParty = 2,

        /// <summary>Any other party (caravan, garrison, foreign party): its inventory is not ours to take from.</summary>
        Other = 3,
    }

    /// <summary>Engine-free snapshot of one hero, built by the integration layer.</summary>
    public struct AwayHeroFacts
    {
        public bool IsPlayerHero;
        public bool IsAlive;
        public bool IsActive;
        public bool IsChild;
        public bool IsPrisoner;
        public bool EquipAuto;
        public AwayPartyKind PartyKind;

        /// <summary>The hero leads the party it belongs to.</summary>
        public bool LeadsParty;

        /// <summary>The hero governs an own town and has arrived there (no party, staying in that town).</summary>
        public bool IsGovernorInPlace;

        /// <summary>No party, no governor post, staying in a town (not a castle) of the player clan.</summary>
        public bool IsIdleInTown;

        /// <summary>
        /// The hero's party is in a map event or a siege (as attacker or besieged), or the governed town is
        /// under siege: nobody re-equips in the middle of that.
        /// </summary>
        public bool InBattleOrSiege;
    }

    /// <summary>Which away path (if any) a hero falls under. One place so the rules are testable.</summary>
    public static class AwayEquipEligibility
    {
        public static AwayPath Classify(AwayHeroFacts hero)
        {
            // Cheapest and strictest checks first: the player's own hero is never touched, and a hero whose
            // automation is not Auto is skipped before anything else (no roster scan for them).
            if (hero.IsPlayerHero || !hero.EquipAuto)
            {
                return AwayPath.None;
            }

            if (!hero.IsAlive || !hero.IsActive || hero.IsChild || hero.IsPrisoner || hero.InBattleOrSiege)
            {
                return AwayPath.None;
            }

            switch (hero.PartyKind)
            {
                case AwayPartyKind.OwnClanParty:
                    return hero.LeadsParty ? AwayPath.Leader : AwayPath.Member;
                case AwayPartyKind.None:
                    if (hero.IsGovernorInPlace)
                    {
                        return AwayPath.Governor;
                    }

                    return hero.IsIdleInTown ? AwayPath.Resident : AwayPath.None;
                default:
                    return AwayPath.None;
            }
        }

        /// <summary>The "in battle or siege" skip line: only for heroes this pass would otherwise handle (never for castle-bound idle heroes).</summary>
        public static bool WantsSkipLine(AwayHeroFacts hero)
        {
            return hero.InBattleOrSiege
                && (hero.PartyKind == AwayPartyKind.OwnClanParty
                    || (hero.PartyKind == AwayPartyKind.None && (hero.IsGovernorInPlace || hero.IsIdleInTown)));
        }
    }

    /// <summary>
    /// Stateless cadence of the governor market visits: a governor shops on one day in every N, and the day
    /// is staggered per governor so several governors do not all hit their markets on the same tick.
    /// Nothing is saved - after a load the schedule is simply the same again.
    /// </summary>
    public static class AwayCadence
    {
        /// <summary>A governor shops at most once per this many days.</summary>
        public const int GovernorIntervalDays = 3;

        public static bool IsDue(int day, string heroId, int intervalDays)
        {
            if (intervalDays <= 1)
            {
                return true;
            }

            long offset = StableHash(heroId) % intervalDays;
            return ((day % intervalDays) + intervalDays) % intervalDays == offset;
        }

        /// <summary>FNV-1a, so the offset does not depend on the runtime's string hashing.</summary>
        private static long StableHash(string text)
        {
            uint hash = 2166136261;
            foreach (char c in text ?? string.Empty)
            {
                hash = (hash ^ c) * 16777619;
            }

            return hash;
        }
    }

    /// <summary>Counts of one away pass per path, for the single daily log line.</summary>
    public sealed class AwayTally
    {
        private readonly int[] _checked = new int[5];
        private readonly int[] _slots = new int[5];
        private int _governorsNotDue;
        private int _governorsSkipped;
        private int _itemsMovedToInventory;

        public int Checked(AwayPath path)
        {
            return _checked[(int)path];
        }

        public int Slots(AwayPath path)
        {
            return _slots[(int)path];
        }

        public int TotalSlots
        {
            get { return _slots[1] + _slots[2] + _slots[3] + _slots[4]; }
        }

        public void Add(AwayPath path, int slotsChanged)
        {
            _checked[(int)path]++;
            _slots[(int)path] += Math.Max(0, slotsChanged);
        }

        public void NoteGovernorNotDue()
        {
            _governorsNotDue++;
        }

        /// <summary>A governor who was due but could not shop (no account, siege, ...): not a checked hero.</summary>
        public void NoteGovernorSkipped()
        {
            _governorsSkipped++;
        }

        /// <summary>Items a governor's town could not pay for, handed to the player's inventory instead.</summary>
        public void NoteItemsMovedToInventory(int units)
        {
            _itemsMovedToInventory += Math.Max(0, units);
        }

        public int ItemsMovedToInventory
        {
            get { return _itemsMovedToInventory; }
        }

        /// <summary>The key inputs of the daily "away pass" decision (counts per path).</summary>
        public string Line()
        {
            return "members " + Checked(AwayPath.Member) + " checked/" + Slots(AwayPath.Member)
                + " slot(s), leaders " + Checked(AwayPath.Leader) + "/" + Slots(AwayPath.Leader)
                + ", governors " + Checked(AwayPath.Governor) + "/" + Slots(AwayPath.Governor)
                + ", residents " + Checked(AwayPath.Resident) + "/" + Slots(AwayPath.Resident)
                + " (" + _governorsNotDue + " not due, " + _governorsSkipped + " skipped); "
                + _itemsMovedToInventory + " item(s) moved to your inventory";
        }
    }

    /// <summary>
    /// Locked items are never replaced, on any path: a worn item whose id the player locked keeps its slot.
    /// Market shopping decides per category, so every category that could replace a locked worn piece is
    /// taken out of the offers (a weapon loadout is decided as a whole, so one locked weapon blocks all weapon
    /// categories).
    /// </summary>
    public static class WornLockRule
    {
        public static ItemCategory CategoryOf(EquipSlot slot)
        {
            switch (slot)
            {
                case EquipSlot.Head: return ItemCategory.HeadArmor;
                case EquipSlot.Body: return ItemCategory.BodyArmor;
                case EquipSlot.Leg: return ItemCategory.LegArmor;
                case EquipSlot.Gloves: return ItemCategory.HandArmor;
                case EquipSlot.Cape: return ItemCategory.Cape;
                case EquipSlot.Mount: return ItemCategory.Mount;
                default: return ItemCategory.MountHarness;
            }
        }

        /// <summary>Categories whose offers must not be made because a locked item is worn in their slot(s).</summary>
        public static HashSet<ItemCategory> BlockedCategories(IEnumerable<EquipSlot> lockedWornArmorSlots, bool anyWornWeaponLocked)
        {
            var blocked = new HashSet<ItemCategory>();
            foreach (EquipSlot slot in lockedWornArmorSlots)
            {
                blocked.Add(CategoryOf(slot));
            }

            if (anyWornWeaponLocked)
            {
                for (ItemCategory c = ItemCategory.OneHandedWeapon; c <= ItemCategory.Bolts; c++)
                {
                    blocked.Add(c);
                }
            }

            return blocked;
        }
    }
}
