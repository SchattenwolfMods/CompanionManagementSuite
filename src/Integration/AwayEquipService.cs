using System;
using System.Collections.Generic;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Persistence;
using CompanionSuite.Shopping;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// The daily equip pass for Auto heroes who are NOT in the player's main party, so the suite visibly works
    /// across the clan. Three paths, all inventory first, never the player hero, never locked items, never a
    /// downgrade (<see cref="EquipApplier"/>):
    /// <list type="bullet">
    /// <item>members of another clan party equip from that party's roster ("away");</item>
    /// <item>party leaders equip from their own party's roster, loot only, no buying ("loot");</item>
    /// <item>governors in place shop at their town's market from their allowance, at most once per
    /// <see cref="AwayCadence.GovernorIntervalDays"/> days ("governor").</item>
    /// </list>
    /// No UI of its own: the changes feed the day's single summary line.
    /// </summary>
    public sealed class AwayEquipService
    {
        private readonly CompanionSuiteBehavior _behavior;
        private readonly AutoEquipService _equip;
        private readonly EquipApplier _applier;
        private readonly LeaderShoppingService _shopping;

        public AwayEquipService(
            CompanionSuiteBehavior behavior,
            AutoEquipService equip,
            EquipApplier applier,
            LeaderShoppingService shopping)
        {
            _behavior = behavior;
            _equip = equip;
            _applier = applier;
            _shopping = shopping;
        }

        /// <summary>
        /// One pass over all managed heroes. Reports each hero's changed slots in <paramref name="changes"/>
        /// and returns the counts per path. Faults are logged, never thrown into the daily tick.
        /// </summary>
        public AwayTally RunDaily(int day, List<EquipChange> changes, bool allowShopping = true)
        {
            var tally = new AwayTally();
            if (Campaign.Current == null)
            {
                return tally;
            }

            // Quiet pass: a day without a change writes no per-hero block and no pass decision.
            PassScope scope = SuiteLog.Pass("automatic equip pass (away)", true);
            try
            {
                // One lock set for the whole run, not one per hero.
                HashSet<string> locked = InventoryLocks.Ids();
                foreach (Hero hero in new List<Hero>(_behavior.ManagedHeroes()))
                {
                    if (hero == Hero.MainHero)
                    {
                        continue;
                    }

                    // Cheapest filter first: heroes whose automation is not Auto cost nothing here.
                    CompanionProfile profile = _behavior.GetProfile(hero);
                    int changed;
                    AwayPath path = AwayPath.None;
                    try
                    {
                        // Facts are read inside the try so one hero's exception cannot abort the pass.
                        AwayHeroFacts facts = FactsOf(hero);
                        path = AwayEquipEligibility.Classify(facts);
                        if (profile.EquipAutomation != AutomationLevel.Auto)
                        {
                            // Only heroes this pass would otherwise handle are worth a skip line.
                            if (path != AwayPath.None)
                            {
                                SuiteLog.Skip("equip", hero.Name.ToString(), "auto-equip is " + profile.EquipAutomation + ", not Auto");
                            }

                            continue;
                        }

                        if (path == AwayPath.None)
                        {
                            if (AwayEquipEligibility.WantsSkipLine(facts))
                            {
                                SuiteLog.Skip("equip", hero.Name.ToString(), "in battle or siege");
                            }

                            continue;
                        }

                        changed = RunPath(hero, profile, path, day, tally, locked, allowShopping);
                    }
                    catch (Exception ex)
                    {
                        SuiteLog.Error("away equip " + hero.Name + " (" + path + ")", ex);
                        SuiteLog.Count("equip", ProofOutcome.Failed);
                        continue;
                    }

                    if (changed >= 0)
                    {
                        tally.Add(path, changed);
                        if (changed > 0)
                        {
                            changes.Add(new EquipChange(hero.Name.ToString(), changed));
                        }
                    }
                }

                SuiteLog.Decision("equip", "away pass", tally.Line(), tally.TotalSlots + " slot(s) changed", null, null);
                scope.Complete(tally.TotalSlots > 0 || tally.ItemsMovedToInventory > 0, "total slots changed: " + tally.TotalSlots);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("automatic equip pass (away)", ex);
                SuiteLog.Count("equip", ProofOutcome.Failed);
                scope.Fail("aborted after error");
            }
            finally
            {
                scope.Dispose();
            }

            return tally;
        }

        /// <summary>Slots changed for the hero, or -1 when the hero was not handled today (governor not due or skipped).</summary>
        private int RunPath(Hero hero, CompanionProfile profile, AwayPath path, int day, AwayTally tally, HashSet<string> locked, bool allowShopping)
        {
            if (path == AwayPath.Governor || path == AwayPath.Resident)
            {
                // Session start never buys: the cadence is stateless per day, so a save/reload on a due day
                // would let the governor spend money a second time. The daily tick does the shopping.
                if (!allowShopping)
                {
                    return -1;
                }

                if (!AwayCadence.IsDue(day, hero.StringId, AwayCadence.GovernorIntervalDays))
                {
                    tally.NoteGovernorNotDue();
                    return -1;
                }

                ShoppingResult result = path == AwayPath.Resident ? _shopping.ShopAsResident(hero) : _shopping.ShopAsGovernor(hero);
                if (result == null || !result.Ran)
                {
                    // No account, siege, switched off ...: skipped, not counted as a checked governor.
                    // The shopping service already wrote and counted the skip with its reason.
                    tally.NoteGovernorSkipped();
                    return -1;
                }

                tally.NoteItemsMovedToInventory(result.ItemsMovedToInventory);
                return result.BoughtItemIds.Count;
            }

            // Member or leader: the roster of the party the hero belongs to. A party's roster is only ever
            // read through the same applier rules as the main party inventory.
            MobileParty party = hero.PartyBelongedTo;
            if (party == null || party == MobileParty.MainParty)
            {
                return 0;
            }

            // Quiet when there is nothing to take: no per-hero log block for a roster without usable gear. A weapon
            // preference runs only if it has a worn weapon to put back (G3).
            bool takeable = HasTakeableGear(party.ItemRoster, locked);
            bool weaponWant = profile.Loadout.Melee != MeleeStyle.Auto || profile.Loadout.Polearm != PolearmPreference.Auto;
            if (!takeable && !weaponWant)
            {
                return 0;
            }

            string source;
            CombatArchetype archetype = _equip.ResolveArchetype(hero, profile, out source);
            if (!takeable && (archetype == CombatArchetype.Undefined
                || !_applier.NeedsUnequip(hero, archetype, profile.Loadout, locked)))
            {
                return 0;
            }

            string tag = path == AwayPath.Leader ? "loot" : "away";
            SuiteLog.Trace(hero.Name + ": archetype " + archetype + " from " + source + ", " + tag
                + " pass from the roster of " + party.Name);

            List<EquipmentElement> craftedBefore = WornCrafted(hero);
            List<EquipmentElement> wornBefore = Worn(hero);
            try
            {
                return _applier.EquipHero(hero, archetype, profile.Loadout, profile.EquipAutomation, tag, party.ItemRoster, locked);
            }
            finally
            {
                KeepReplacedCrafted(hero, craftedBefore);
                KeepReplacedValuables(hero, wornBefore);
            }
        }

        /// <summary>The player-forged pieces the hero wears in the battle equipment, one entry per slot.</summary>
        private static List<EquipmentElement> WornCrafted(Hero hero)
        {
            return Worn(hero).FindAll(e => e.Item.IsCraftedByPlayer);
        }

        /// <summary>The pieces the hero wears in the battle equipment, one entry per slot.</summary>
        private static List<EquipmentElement> Worn(Hero hero)
        {
            var worn = new List<EquipmentElement>();
            for (EquipmentIndex index = EquipmentIndex.WeaponItemBeginSlot; index < EquipmentIndex.NumEquipmentSetSlots; index++)
            {
                EquipmentElement element = hero.BattleEquipment.GetEquipmentFromSlot(index);
                if (element.Item != null)
                {
                    worn.Add(element);
                }
            }

            return worn;
        }

        /// <summary>
        /// Like <see cref="KeepReplacedCrafted"/>, for pieces worth more than their successor (T-0598), judged over the whole
        /// pass. Forged pieces are already handled there.
        /// </summary>
        private static void KeepReplacedValuables(Hero hero, List<EquipmentElement> wornBefore)
        {
            // Guarded as a whole and per piece: this runs in a finally.
            try
            {
                foreach (KeyValuePair<EquipmentElement, int> valuable in ReplacedGearRule.TakenOffForLess(
                    wornBefore, Worn(hero), (x, y) => x.IsEqualTo(y), e => ItemViewMapper.ToView(e)))
                {
                    EquipmentElement element = valuable.Key;
                    if (element.Item.IsCraftedByPlayer)
                    {
                        continue;
                    }

                    try
                    {
                        if (!MarketGateway.KeepValuable(hero, element, valuable.Value))
                        {
                            SuiteLog.Warn("    " + MarketGateway.Describe(element) + " is not in the party roster - nothing moved");
                        }
                    }
                    catch (Exception ex)
                    {
                        SuiteLog.Error("keep valuable " + MarketGateway.Describe(element) + " of " + hero.Name, ex);
                        SuiteLog.Count("equip", ProofOutcome.Failed);
                    }
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("keep valuables of " + hero.Name, ex);
                SuiteLog.Count("equip", ProofOutcome.Failed);
            }
        }

        /// <summary>
        /// Vanilla sells a lord party's roster on town entry, so a player-forged piece the pass took off goes to the player's
        /// inventory (T-0687). Done after the whole pass: a weapon that only moved to another slot passes through the roster.
        /// </summary>
        private static void KeepReplacedCrafted(Hero hero, List<EquipmentElement> craftedBefore)
        {
            if (craftedBefore.Count == 0)
            {
                return;
            }

            foreach (EquipmentElement element in ReplacedGearRule.NoLongerWorn(craftedBefore, WornCrafted(hero), (x, y) => x.IsEqualTo(y)))
            {
                // Guarded per piece: this runs in a finally and must neither hide the pass's own error nor skip the next piece.
                try
                {
                    if (!MarketGateway.KeepCrafted(hero, element))
                    {
                        SuiteLog.Warn("    " + MarketGateway.Describe(element) + " is player-forged but not in the party roster - nothing moved");
                    }
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("keep player-forged " + MarketGateway.Describe(element) + " of " + hero.Name, ex);
                    SuiteLog.Count("equip", ProofOutcome.Failed);
                }
            }
        }

        private static bool HasTakeableGear(ItemRoster roster, HashSet<string> locked)
        {
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                ItemObject item = row.EquipmentElement.Item;
                if (item != null && row.Amount > 0 && !locked.Contains(item.StringId)
                    && (ItemViewMapper.CategoryOf(item) != CompanionSuite.Equip.ItemCategory.Other
                        || (BannerSettings.Enabled && item.IsBannerItem)))
                {
                    return true;
                }
            }

            return false;
        }

        private static AwayHeroFacts FactsOf(Hero hero)
        {
            MobileParty party = hero.PartyBelongedTo;
            Settlement governed = hero.GovernorOf?.Settlement;
            return new AwayHeroFacts
            {
                IsPlayerHero = hero == Hero.MainHero,
                IsAlive = hero.IsAlive,
                IsActive = hero.IsActive,
                IsChild = hero.IsChild,
                IsPrisoner = hero.IsPrisoner,
                EquipAuto = true,
                PartyKind = HeroEligibility.PartyKindOf(hero),
                LeadsParty = party != null && party.LeaderHero == hero,
                IsGovernorInPlace = HeroEligibility.IsGovernorInPlace(hero),
                IsIdleInTown = HeroEligibility.IsIdleInPlayerTown(hero),
                InBattleOrSiege = party != null
                    ? party.MapEvent != null || party.SiegeEvent != null || party.BesiegedSettlement != null
                    : (governed ?? hero.CurrentSettlement) != null
                        && ((governed ?? hero.CurrentSettlement).IsUnderSiege || (governed ?? hero.CurrentSettlement).SiegeEvent != null),
            };
        }
    }
}
