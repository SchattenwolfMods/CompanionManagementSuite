using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CompanionSuite.Core;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;
using DailyEquipSummary = CompanionSuite.Equip.DailyEquipSummary;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// E-away: Auto heroes outside the main party equip themselves on the daily tick. A member of a second clan
    /// party takes a clearly better body armor from THAT party's roster and the old piece lands there (path
    /// "away"); the leader of that party does the same from its own roster (path "loot", no buying); a locked
    /// helmet in the roster is left alone (and is taken once unlocked - the control); an item in the MAIN
    /// inventory is never touched by either; the player hero is unchanged; and the day produces exactly one
    /// summary line that names both heroes. Governor shopping (path "governor") needs a governed town of the
    /// player clan, which this campaign fixture cannot set up, so it is covered by unit tests only.
    /// </summary>
    public sealed class AwayEquipScenario : IScenario
    {
        private const string WornItemId = "padded_leather_shirt";
        private const string BetterItemId = "lamellar_with_scale_skirt";
        private const string SummaryLogText = "equip-chat day";
        private const string AwayLineText = "equip away pass:";

        public string Id => "companion.away-equip";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            ClanPartyService parties = SuiteServices.ClanPartyService;
            ctx.Check("setup.away-services", parties != null && SuiteServices.AwayEquipService != null,
                "ClanPartyService and AwayEquipService set", parties != null && SuiteServices.AwayEquipService != null ? "ok" : "null");
            if (parties == null || SuiteServices.AwayEquipService == null)
            {
                yield break;
            }

            ItemObject worn = MBObjectManager.Instance.GetObject<ItemObject>(WornItemId);
            ItemObject better = MBObjectManager.Instance.GetObject<ItemObject>(BetterItemId);
            ItemObject helmet = FindBest(ItemObject.ItemTypeEnum.HeadArmor);
            ItemObject legs = FindBest(ItemObject.ItemTypeEnum.LegArmor);
            bool itemsOk = worn != null && better != null && helmet != null && legs != null && better.Effectiveness > worn.Effectiveness;
            ctx.Check("setup.better-ungated", better != null && better.Difficulty == 0, BetterItemId + " has no skill gate",
                better != null ? better.Difficulty.ToString() : "missing");
            itemsOk = itemsOk && better.Difficulty == 0;
            ctx.Check("setup.items", itemsOk, WornItemId + ", " + BetterItemId + " (ranks higher), a gate-free helmet and leg armor exist",
                itemsOk ? "ok" : "missing or not better");

            IViewDataTracker tracker = Campaign.Current.GetCampaignBehavior<IViewDataTracker>();
            ctx.Check("setup.locks-reachable", tracker != null, "IViewDataTracker behavior present", tracker != null ? "ok" : "null");

            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            MethodInfo dailyHandler = typeof(CompanionSuiteBehavior).GetMethod("OnDailyTick", BindingFlags.Instance | BindingFlags.NonPublic);
            ctx.Check("setup.daily-handler", dailyHandler != null, "CompanionSuiteBehavior.OnDailyTick found", dailyHandler != null ? "ok" : "null");

            ItemRoster mainRoster = MobileParty.MainParty.ItemRoster;
            if (!itemsOk || tracker == null || dailyHandler == null)
            {
                yield break;
            }

            List<string> originalLocks = (tracker.GetInventoryLocks() ?? Enumerable.Empty<string>()).ToList();
            string mainBefore = MainHeroEquipment();
            var originalProfiles = new Dictionary<Hero, CompanionProfile>();
            Hero leader = null;
            Hero member = null;
            MobileParty party = null;
            var parkedGear = new List<KeyValuePair<EquipmentElement, int>>();
            int gearRowsAfter = -1;
            DailyEquipSummary previousSummary = null;
            ItemObject craftedSword = null;
            try
            {
                // Earlier scenarios may have reported this game day already: give this one its own summary.
                previousSummary = CompanionFixture.SwapDailySummary(behavior, new DailyEquipSummary());
                ctx.Check("setup.fresh-summary", previousSummary != null, "CompanionSuiteBehavior._dailySummary replaced for the scenario",
                    previousSummary != null ? "ok" : "field not found");

                // Leftover gear from earlier scenarios is parked and put back in finally, not required to be absent.
                parkedGear = ParkGear(mainRoster);
                ctx.Check("setup.parked-gear", true, "informational: gear rows parked from the main inventory",
                    DescribeParked(parkedGear));
                int gearRows = CountGearRows(mainRoster);
                ctx.Check("setup.clean-inventory", gearRows == 0, "no armor, weapon or mount rows in the main inventory after parking",
                    gearRows + " gear row(s)");
                if (gearRows != 0)
                {
                    goto cleanupChecks;
                }

                // Other companions must not compete for the items: park their profiles (put back in Restore).
                foreach (Hero other in behavior.ManagedHeroes().ToList())
                {
                    originalProfiles[other] = behavior.HasProfile(other) ? behavior.GetProfile(other) : null;
                    CompanionProfile parked = behavior.GetProfile(other);
                    parked.DefaultsApplied = true;
                    parked.EquipAutomation = AutomationLevel.Off;
                    behavior.SetProfile(other, parked);
                }

                leader = CompanionFixture.Hire(ctx, "AwayLeader");
                member = CompanionFixture.Hire(ctx, "AwayMember");
                bool joined = CompanionFixture.CheckJoined(ctx, leader, "AwayLeader")
                    & CompanionFixture.CheckJoined(ctx, member, "AwayMember");
                if (!joined)
                {
                    goto cleanupChecks;
                }

                bool created = parties.CreatePartyFor(leader);
                ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
                if (!created)
                {
                    goto cleanupChecks;
                }

                yield return ScenarioStep.Ticks(1);

                party = leader.PartyBelongedTo;
                bool leads = party != null && party != MobileParty.MainParty && HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.leader-of-second-party", leads, "leader leads an own party other than the main party", leads ? "ok" : "no");
                if (!leads)
                {
                    goto cleanupChecks;
                }

                AddHeroToPartyAction.Apply(member, party, false);
                bool memberAway = member.PartyBelongedTo == party
                    && HeroEligibility.PartyKindOf(member) == CompanionSuite.Equip.AwayPartyKind.OwnClanParty;
                ctx.Check("setup.member-in-second-party", memberAway, "member belongs to the leader's party (not the main party)",
                    member.PartyBelongedTo == null ? "no party" : (member.PartyBelongedTo == party ? "party ok, kind " + HeroEligibility.PartyKindOf(member) : "other party"));
                bool auto = behavior.GetProfile(leader).EquipAutomation == AutomationLevel.Auto
                    && behavior.GetProfile(member).EquipAutomation == AutomationLevel.Auto;
                ctx.Check("setup.both-auto", auto, "both heroes resolve to Equip Auto", auto ? "ok" : "no");
                if (!memberAway || !auto)
                {
                    goto cleanupChecks;
                }

                // Setup, all synchronous so nothing vanilla runs between it and the daily handler.
                foreach (Hero hero in new[] { leader, member })
                {
                    CompanionFixture.ClearBattleEquipment(hero);
                    hero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(worn));
                    CompanionFixture.SetSkill(hero, DefaultSkills.OneHanded, 100);
                }

                ItemRoster partyRoster = party.ItemRoster;
                int partyGear = CountGearRows(partyRoster);
                ctx.Check("setup.clean-party-roster", partyGear == 0, "no gear rows in the second party's roster", partyGear + " gear row(s)");
                if (partyGear != 0)
                {
                    goto cleanupChecks;
                }

                partyRoster.AddToCounts(better, 2);
                partyRoster.AddToCounts(helmet, 1);
                tracker.SetInventoryLocks(originalLocks.Concat(new[] { helmet.StringId }).Distinct().ToList());
                mainRoster.AddToCounts(legs, 1);   // control: the main inventory must stay out of reach

                int betterBefore = CountOf(partyRoster, better);
                int wornBefore = CountOf(partyRoster, worn);
                int helmetBefore = CountOf(partyRoster, helmet);
                int legsBefore = CountOf(mainRoster, legs);
                long logOffset = CompanionFixture.LogLength();

                dailyHandler.Invoke(behavior, null);

                // (b) member, (c) leader
                ItemObject memberBody = member.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
                ctx.Check("member.body", memberBody != null && memberBody.StringId == BetterItemId, BetterItemId,
                    memberBody != null ? memberBody.StringId : "(empty)");
                ItemObject leaderBody = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
                ctx.Check("leader.body", leaderBody != null && leaderBody.StringId == BetterItemId, BetterItemId,
                    leaderBody != null ? leaderBody.StringId : "(empty)");
                ctx.Check("party-roster.better-taken", CountOf(partyRoster, better) == betterBefore - 2,
                    BetterItemId + " " + betterBefore + " -> " + (betterBefore - 2), betterBefore + " -> " + CountOf(partyRoster, better));
                ctx.Check("party-roster.old-returned", CountOf(partyRoster, worn) == wornBefore + 2,
                    WornItemId + " " + wornBefore + " -> " + (wornBefore + 2) + " (both old pieces land in the party's roster)",
                    wornBefore + " -> " + CountOf(partyRoster, worn));
                ctx.Check("main-roster.old-not-returned-there", CountOf(mainRoster, worn) == 0,
                    "no " + WornItemId + " in the main inventory", CountOf(mainRoster, worn).ToString());

                // Locked item, and the main inventory, stay put.
                bool lockedKept = CountOf(partyRoster, helmet) == helmetBefore
                    && member.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head).IsEmpty
                    && leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head).IsEmpty;
                ctx.Check("locked.not-taken", lockedKept, "locked " + helmet.StringId + " stays in the party roster, nobody wears it",
                    "roster " + helmetBefore + " -> " + CountOf(partyRoster, helmet));
                bool mainUntouched = CountOf(mainRoster, legs) == legsBefore
                    && member.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Leg).IsEmpty
                    && leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Leg).IsEmpty;
                ctx.Check("main-inventory.untouched", mainUntouched, "leg armor in the main inventory is not used by away heroes",
                    "main " + legsBefore + " -> " + CountOf(mainRoster, legs));

                string mainAfter = MainHeroEquipment();
                ctx.Check("mainhero.unchanged", mainAfter == mainBefore, "MainHero equipment unchanged", mainAfter == mainBefore ? "ok" : "changed");

                // Logs: one equip decision per change with its path trigger, one away-pass decision, exactly one summary (equip-chat).
                string appended = CompanionFixture.ReadLogSince(logOffset);
                string[] lines = appended == null ? new string[0] : appended.Split('\n');
                string memberName = member.Name.ToString();
                string leaderName = leader.Name.ToString();
                bool memberLine = lines.Any(l => l.Contains("equip " + memberName + ": swap Body [away") && l.Contains(" -> "));
                bool leaderLine = lines.Any(l => l.Contains("equip " + leaderName + ": swap Body [loot") && l.Contains(" -> "));
                ctx.Check("log.member-line", memberLine, "an 'equip " + memberName + ": swap Body [away, ...] (old -> new)' line",
                    appended == null ? "no mod log file" : (memberLine ? "ok" : "not found"));
                ctx.Check("log.leader-line", leaderLine, "an 'equip " + leaderName + ": swap Body [loot, ...] (old -> new)' line",
                    appended == null ? "no mod log file" : (leaderLine ? "ok" : "not found"));
                int awayLines = lines.Count(l => l.Contains(AwayLineText));
                ctx.Check("log.one-away-count-line", awayLines == 1, "exactly 1 '" + AwayLineText + "' line", awayLines.ToString());
                string[] summaries = lines.Where(l => l.Contains(SummaryLogText)).ToArray();
                ctx.Check("log.one-summary", summaries.Length == 1, "exactly 1 '" + SummaryLogText + "' line", summaries.Length.ToString());
                bool namesBoth = summaries.Length == 1 && summaries[0].Contains(memberName) && summaries[0].Contains(leaderName);
                ctx.Check("log.summary-merges-paths", namesBoth, "the single summary names the member and the leader",
                    summaries.Length == 1 ? (namesBoth ? "ok" : "a name is missing") : "no single summary");

                // Control for locked.not-taken: once unlocked, one of the two takes the helmet.
                tracker.SetInventoryLocks(originalLocks);
                long secondOffset = CompanionFixture.LogLength();
                dailyHandler.Invoke(behavior, null);
                bool helmetTaken = CountOf(partyRoster, helmet) == helmetBefore - 1
                    && (!member.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head).IsEmpty
                        || !leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Head).IsEmpty);
                ctx.Check("locked.control-taken-when-unlocked", helmetTaken, "helmet " + helmet.StringId + " worn once unlocked",
                    "roster " + helmetBefore + " -> " + CountOf(partyRoster, helmet));
                string second = CompanionFixture.ReadLogSince(secondOffset);
                int secondSummaries = second == null ? -1 : second.Split('\n').Count(l => l.Contains(SummaryLogText));
                ctx.Check("log.no-second-summary", secondSummaries == 0, "no summary line on a second pass the same day",
                    secondSummaries < 0 ? "no mod log file" : secondSummaries.ToString());
                string mainFinal = MainHeroEquipment();
                ctx.Check("mainhero.unchanged-final", mainFinal == mainBefore, "MainHero equipment unchanged after both passes",
                    mainFinal == mainBefore ? "ok" : "changed");

                // The member must not compete for the pieces of the two blocks below.
                CompanionProfile memberProfile = behavior.GetProfile(member);
                memberProfile.EquipAutomation = AutomationLevel.Off;
                behavior.SetProfile(member, memberProfile);

                // ---- loadout.away (G3): "Two-handed" makes the away pass take the shield off the leader into the party roster.
                ItemObject oneHander = MBObjectManager.Instance.GetObject<ItemObject>("empire_sword_1_t2");
                ItemObject roundShield = MBObjectManager.Instance.GetObject<ItemObject>("leather_round_shield");
                ItemObject twoHander = MBObjectManager.Instance.GetObject<ItemObject>("battania_2haxe_1_t2");
                bool loadoutItems = oneHander != null && roundShield != null && twoHander != null;
                ctx.Check("loadout.away.items", loadoutItems, "sword, shield and two-handed axe exist", loadoutItems ? "ok" : "missing");
                if (loadoutItems)
                {
                    CompanionProfile before = behavior.GetProfile(leader);
                    CompanionProfile wish = behavior.GetProfile(leader);
                    wish.SetManualArchetype(CombatArchetype.Infantry);
                    wish.Loadout = new LoadoutPreference(MeleeStyle.TwoHanded, PolearmPreference.Auto, ArmorWeight.Auto);
                    behavior.SetProfile(leader, wish);
                    try
                    {
                        CompanionFixture.SetSkill(leader, DefaultSkills.TwoHanded, 150);
                        CompanionFixture.ClearBattleEquipment(leader);
                        leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(oneHander));
                        leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon1, new EquipmentElement(roundShield));
                        ParkGear(partyRoster);
                        partyRoster.AddToCounts(twoHander, 1);
                        int shieldMainBefore = CountOf(mainRoster, roundShield);
                        dailyHandler.Invoke(behavior, null);
                        bool shieldOn = false;
                        bool axeOn = false;
                        for (EquipmentIndex slot = EquipmentIndex.Weapon0; slot <= EquipmentIndex.Weapon3; slot++)
                        {
                            ItemObject held = leader.BattleEquipment.GetEquipmentFromSlot(slot).Item;
                            shieldOn |= held == roundShield;
                            axeOn |= held == twoHander;
                        }

                        // The shield is worth more than the axe: it goes to the player, since a lord party's roster is sold.
                        int shieldKept = CountOf(mainRoster, roundShield) - shieldMainBefore;
                        ctx.Check("loadout.away.unequip", axeOn && !shieldOn && shieldKept == 1 && CountOf(partyRoster, roundShield) == 0,
                            "the leader wears the two-hander, the more valuable shield is in the player's inventory, not the leader's",
                            "axe " + axeOn + ", shield worn " + shieldOn + ", moved to player " + shieldKept
                            + ", in leader roster " + CountOf(partyRoster, roundShield));
                        if (shieldKept > 0)
                        {
                            mainRoster.AddToCounts(roundShield, -shieldKept);
                        }
                    }
                    finally
                    {
                        behavior.SetProfile(leader, before);
                        CompanionFixture.ClearBattleEquipment(leader);
                    }
                }

                // ---- crafted.away: the leader wears the player-forged body piece, the party roster holds one better piece.
                // The flag is set and reset in the same tick as the pass (no yield), the reset is also in the finally.
                CompanionFixture.ClearBattleEquipment(leader);
                leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(worn));
                ParkGear(partyRoster);
                partyRoster.AddToCounts(better, 1);
                int craftedMainBefore = CountOf(mainRoster, worn);
                long craftedOffset = CompanionFixture.LogLength();
                CompanionFixture.SetCrafted(worn, true);
                try
                {
                    dailyHandler.Invoke(behavior, null);
                }
                finally
                {
                    CompanionFixture.SetCrafted(worn, false);
                }

                ItemObject craftedBody = leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Body).Item;
                ctx.Check("crafted.away.better-worn", craftedBody != null && craftedBody.StringId == BetterItemId,
                    BetterItemId + " worn by the leader", craftedBody != null ? craftedBody.StringId : "(empty)");
                ctx.Check("crafted.away.in-main-inventory", CountOf(mainRoster, worn) - craftedMainBefore == 1,
                    "the forged " + WornItemId + " is in the main party's inventory exactly +1", (CountOf(mainRoster, worn) - craftedMainBefore).ToString("+0;-0;0"));
                ctx.Check("crafted.away.not-in-party-roster", CountOf(partyRoster, worn) == 0,
                    "the forged piece is not in the party roster", CountOf(partyRoster, worn) + " unit(s)");
                int awayKept = CompanionFixture.KeptCraftedLines(CompanionFixture.ReadLogSince(craftedOffset), worn);
                ctx.Check("crafted.away.proof-line", awayKept == 1, "exactly one 'kept crafted item' line in the mod log", awayKept + " line(s)");
                int craftedLeft = CountOf(mainRoster, worn) - craftedMainBefore;
                if (craftedLeft > 0)
                {
                    mainRoster.AddToCounts(worn, -craftedLeft);
                }

                // ---- crafted.slot-move: a forged one-handed weapon the Bow role keeps as sidearm while the bow and the arrows are equipped
                // next to it. It must not be taken from the leader or end in a roster. Gate-free items, picked at runtime.
                ItemObject bow = FindBest(ItemObject.ItemTypeEnum.Bow);
                ItemObject arrows = FindBest(ItemObject.ItemTypeEnum.Arrows);
                craftedSword = FindBest(ItemObject.ItemTypeEnum.OneHandedWeapon);
                bool moveItems = bow != null && arrows != null && craftedSword != null;
                ctx.Check("crafted.slot-move.items", moveItems, "a gate-free bow, arrows and one-handed weapon exist",
                    moveItems ? bow.StringId + ", " + arrows.StringId + ", " + craftedSword.StringId : "missing");
                if (moveItems)
                {
                    CompanionProfile leaderProfile = behavior.GetProfile(leader);
                    leaderProfile.SetManualArchetype(CompanionSuite.Core.CombatArchetype.Bow);
                    behavior.SetProfile(leader, leaderProfile);
                    CompanionFixture.ClearBattleEquipment(leader);
                    leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Body, new EquipmentElement(better));
                    leader.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.Weapon0, new EquipmentElement(craftedSword));
                    ParkGear(partyRoster);
                    partyRoster.AddToCounts(bow, 1);
                    partyRoster.AddToCounts(arrows, 1);
                    EquipmentIndex slotBefore = SlotOf(leader, craftedSword);
                    int swordMainBefore = CountOf(mainRoster, craftedSword);
                    long moveOffset = CompanionFixture.LogLength();
                    CompanionFixture.SetCrafted(craftedSword, true);
                    try
                    {
                        dailyHandler.Invoke(behavior, null);
                    }
                    finally
                    {
                        CompanionFixture.SetCrafted(craftedSword, false);
                    }

                    EquipmentIndex slotAfter = SlotOf(leader, craftedSword);
                    // Since T-0686 a worn kit item keeps its slot (WeaponSlotPlanner), so the forged sidearm stays in Weapon0 while the
                    // bow and the arrows fill the empty slots. The pass must still have equipped them, else the checks below prove nothing.
                    List<string> weaponsAfter = WeaponIdsOf(leader);
                    bool kitWorn = weaponsAfter.Contains(bow.StringId) && weaponsAfter.Contains(arrows.StringId);
                    ctx.Check("crafted.slot-move.kit-equipped", kitWorn, "the pass equipped the bow and the arrows next to the forged weapon",
                        weaponsAfter.Count == 0 ? "no weapons" : string.Join(", ", weaponsAfter));
                    ctx.Check("crafted.slot-move.kept-slot", slotAfter == slotBefore, "the forged weapon kept its slot", slotBefore + " -> " + slotAfter);
                    ctx.Check("crafted.slot-move.still-worn", slotAfter != EquipmentIndex.None, craftedSword.StringId + " is still worn by the leader",
                        slotAfter.ToString());
                    ctx.Check("crafted.slot-move.not-in-rosters", CountOf(partyRoster, craftedSword) == 0 && CountOf(mainRoster, craftedSword) == swordMainBefore,
                        "the forged weapon is in neither the party roster nor the main inventory",
                        "party " + CountOf(partyRoster, craftedSword) + ", main " + (CountOf(mainRoster, craftedSword) - swordMainBefore).ToString("+0;-0;0"));
                    int moveKept = CompanionFixture.KeptCraftedLines(CompanionFixture.ReadLogSince(moveOffset), craftedSword);
                    ctx.Check("crafted.slot-move.no-proof-line", moveKept == 0, "no 'kept crafted item' line", moveKept + " line(s)");
                    int swordLeft = CountOf(mainRoster, craftedSword) - swordMainBefore;
                    if (swordLeft > 0)
                    {
                        mainRoster.AddToCounts(craftedSword, -swordLeft);
                    }
                }
            }
            finally
            {
                // First, so a throwing restore below cannot leave the scenario's summary in place for later scenarios.
                if (previousSummary != null)
                {
                    CompanionFixture.SwapDailySummary(behavior, previousSummary);
                }

                CompanionFixture.SetCrafted(worn, false);
                if (craftedSword != null)
                {
                    CompanionFixture.SetCrafted(craftedSword, false);
                }

                Restore(behavior, tracker, mainRoster, originalProfiles, originalLocks, leader, member, party, worn, better, helmet, legs, craftedSword);
                gearRowsAfter = CountGearRows(mainRoster);
                UnparkGear(mainRoster, parkedGear);
            }

            // Also reached from every early exit inside the try (goto), so the cleanup checks always run.
            cleanupChecks:
            ctx.Log("cleanup checks");
            bool gone = (leader == null || (leader.Clan != Clan.PlayerClan && !behavior.HasProfile(leader)))
                && (member == null || (member.Clan != Clan.PlayerClan && !behavior.HasProfile(member)));
            ctx.Check("cleanup.companions-removed", gone, "both hired companions left the clan and have no profile", gone ? "ok" : "still present");
            bool partyGone = party == null || !party.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "the second party is destroyed", partyGone ? "ok" : "still active");
            bool locksBack = (tracker.GetInventoryLocks() ?? Enumerable.Empty<string>()).OrderBy(x => x).SequenceEqual(originalLocks.OrderBy(x => x));
            ctx.Check("cleanup.locks-restored", locksBack, "inventory locks as before", locksBack ? "ok" : "differ");
            ctx.Check("cleanup.inventory-clean", gearRowsAfter == 0, "no gear rows left in the main inventory (before the parked rows go back)",
                gearRowsAfter + " gear row(s)");
            bool parkedBack = ParkedRestored(mainRoster, parkedGear);
            ctx.Check("cleanup.parked-gear-restored", parkedBack, parkedGear.Count + " parked gear row(s) back with their amounts",
                parkedBack ? "ok" : "counts differ");
        }

        /// <summary>Removes every gear row from the roster and returns what was removed.</summary>
        private static List<KeyValuePair<EquipmentElement, int>> ParkGear(ItemRoster roster)
        {
            var parked = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && ItemViewMapper.ToView(row.EquipmentElement.Item).Category != ItemCategory.Other)
                {
                    parked.Add(new KeyValuePair<EquipmentElement, int>(row.EquipmentElement, row.Amount));
                }
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, -entry.Value);
            }

            return parked;
        }

        private static void UnparkGear(ItemRoster roster, List<KeyValuePair<EquipmentElement, int>> parked)
        {
            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, entry.Value);
            }
        }

        private static bool ParkedRestored(ItemRoster roster, List<KeyValuePair<EquipmentElement, int>> parked)
        {
            if (CountGearRows(roster) != parked.Count)
            {
                return false;
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                int index = roster.FindIndexOfElement(entry.Key);
                if (index < 0 || roster.GetElementNumber(index) != entry.Value)
                {
                    return false;
                }
            }

            return true;
        }

        private static string DescribeParked(List<KeyValuePair<EquipmentElement, int>> parked)
        {
            return parked.Count == 0
                ? "none"
                : parked.Count + " row(s): " + string.Join(", ", parked.Select(p => p.Key.Item.StringId + " x" + p.Value));
        }

        /// <summary>Best item of a type with no skill gate, ties broken by id, so the choice is stable.</summary>
        private static ItemObject FindBest(ItemObject.ItemTypeEnum type)
        {
            return MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.ItemType == type && i.Difficulty == 0)
                .OrderByDescending(i => i.Effectiveness)
                .ThenBy(i => i.StringId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private static int CountGearRows(ItemRoster roster)
        {
            int rows = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemObject item = roster.GetElementCopyAtIndex(i).EquipmentElement.Item;
                if (item != null && ItemViewMapper.ToView(item).Category != ItemCategory.Other)
                {
                    rows++;
                }
            }

            return rows;
        }

        private static string MainHeroEquipment()
        {
            var parts = new List<string>();
            for (int slot = 0; slot < (int)EquipmentIndex.NumEquipmentSetSlots; slot++)
            {
                EquipmentElement element = Hero.MainHero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot);
                parts.Add(element.Item != null
                    ? element.Item.StringId + "/" + (element.ItemModifier != null ? element.ItemModifier.StringId : string.Empty)
                    : "-");
            }

            return string.Join(";", parts);
        }

        private static EquipmentIndex SlotOf(Hero hero, ItemObject item)
        {
            for (EquipmentIndex index = EquipmentIndex.WeaponItemBeginSlot; index < EquipmentIndex.NumEquipmentSetSlots; index++)
            {
                if (hero.BattleEquipment.GetEquipmentFromSlot(index).Item == item)
                {
                    return index;
                }
            }

            return EquipmentIndex.None;
        }

        private static List<string> WeaponIdsOf(Hero hero)
        {
            var list = new List<string>();
            for (EquipmentIndex index = EquipmentIndex.WeaponItemBeginSlot; index <= EquipmentIndex.ExtraWeaponSlot; index++)
            {
                ItemObject weapon = hero.BattleEquipment.GetEquipmentFromSlot(index).Item;
                if (weapon != null)
                {
                    list.Add(weapon.StringId);
                }
            }

            return list;
        }

        private static int CountOf(ItemRoster roster, ItemObject item)
        {
            int index = roster.FindIndexOfElement(new EquipmentElement(item));
            return index >= 0 ? roster.GetElementNumber(index) : 0;
        }

        /// <summary>
        /// Destroys the second party, removes both hired heroes and their profiles, and puts back the locks,
        /// the parked profiles and a clean main inventory. Synchronous, so it runs inside finally.
        /// </summary>
        private static void Restore(
            CompanionSuiteBehavior behavior,
            IViewDataTracker tracker,
            ItemRoster mainRoster,
            Dictionary<Hero, CompanionProfile> originalProfiles,
            List<string> originalLocks,
            Hero leader,
            Hero member,
            MobileParty party,
            params ItemObject[] testItems)
        {
            tracker.SetInventoryLocks(originalLocks);

            foreach (Hero hero in new[] { member, leader })
            {
                if (hero == null)
                {
                    continue;
                }

                CompanionFixture.ClearBattleEquipment(hero);
            }

            if (party != null && party != MobileParty.MainParty && party.IsActive)
            {
                if (party.CurrentSettlement != null)
                {
                    LeaveSettlementAction.ApplyForParty(party);
                }

                DestroyPartyAction.Apply(null, party);
            }

            foreach (Hero hero in new[] { member, leader })
            {
                if (hero == null)
                {
                    continue;
                }

                if (hero.Clan == Clan.PlayerClan)
                {
                    RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, hero);
                }

                behavior.RemoveProfile(hero);
            }

            // The test items were absent after parking (setup.clean-inventory), so whatever is left goes.
            foreach (ItemObject item in testItems.Where(i => i != null))
            {
                int left = CountOf(mainRoster, item);
                if (left > 0)
                {
                    mainRoster.AddToCounts(item, -left);
                }
            }

            foreach (KeyValuePair<Hero, CompanionProfile> entry in originalProfiles)
            {
                if (entry.Value == null)
                {
                    behavior.RemoveProfile(entry.Key);
                }
                else
                {
                    behavior.SetProfile(entry.Key, entry.Value);
                }
            }
        }
    }
}
