using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Persistence;
using CompanionSuite.Shopping;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Market shopping of a party leader in a town: checks eligibility, reads the market, lets the
    /// engine-free <see cref="ShoppingPlanner"/> decide, then executes the plan step by step and books the
    /// player's actual gold delta against the leader's allowance ledger.
    /// </summary>
    public sealed class LeaderShoppingService
    {
        private readonly CompanionSuiteBehavior _profiles;
        private readonly AllowanceService _allowance;
        private readonly MarketGateway _gateway;
        private readonly LeaderEquipApplier _applier;
        private readonly ShoppingPlanner _planner;
        private readonly AutoEquipService _equip;

        public LeaderShoppingService(
            CompanionSuiteBehavior profiles,
            AllowanceService allowance,
            MarketGateway gateway,
            LeaderEquipApplier applier,
            ShoppingPlanner planner,
            AutoEquipService equip)
        {
            _equip = equip;
            _profiles = profiles;
            _allowance = allowance;
            _gateway = gateway;
            _applier = applier;
            _planner = planner;
        }

        /// <summary>Shopping tunables, written by the MCM bridge (group "7. Shopping").</summary>
        public static ShoppingSettings Settings { get; } = new ShoppingSettings();

        /// <summary>
        /// One shopping visit of <paramref name="leader"/> in <paramref name="settlement"/>. Deterministic for a
        /// given game state; the settlement-entered hook calls it and the in-game test rig can call it directly.
        /// </summary>
        public ShoppingResult ShopNow(Hero leader, Settlement settlement)
        {
            return Shop(leader, settlement, ShopMode.Leader);
        }

        /// <summary>
        /// One market visit of a governor at the town they govern, paid from their allowance exactly like a
        /// leader's (budget, reserve, resale of displaced items back into the balance). No chat line of its
        /// own: the caller folds the result into the day's single summary. Never creates an account.
        /// </summary>
        public ShoppingResult ShopAsGovernor(Hero governor)
        {
            Settlement town = governor?.GovernorOf?.Settlement;
            ShoppingResult result = null;
            try
            {
                result = Shop(governor, town, ShopMode.Governor);
            }
            finally
            {
                ReleaseTransitGuarded(result);
            }

            return result;
        }

        /// <summary>
        /// One market visit of a hero who is idle in a town of the player clan (no party, no governor post), paid from the
        /// equipment pool like a governor's: direct trade through the visit scratch roster, nothing stays in the settlement.
        /// No chat line of its own. Never creates an account.
        /// </summary>
        public ShoppingResult ShopAsResident(Hero hero)
        {
            Settlement town = hero?.CurrentSettlement;
            ShoppingResult result = null;
            try
            {
                result = Shop(hero, town, ShopMode.Resident);
            }
            finally
            {
                ReleaseTransitGuarded(result);
            }

            return result;
        }

        /// <summary>
        /// Releases the visit scratch roster in a <c>finally</c>: a fault here is logged and counted and must never replace the
        /// shopping result (or the exception in flight). Whatever could not move stays in the scratch roster instead of vanishing.
        /// </summary>
        private static void ReleaseTransitGuarded(ShoppingResult result)
        {
            try
            {
                int moved = MarketGateway.ReleaseTransit();
                if (result != null)
                {
                    result.ItemsMovedToInventory = moved;
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("release visit transit", ex);
                if (result == null || !result.Failed)
                {
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                }

                if (result != null)
                {
                    result.Failed = true;
                }
            }
        }

        /// <summary>
        /// One market visit of a companion who travels with the main party (D19), paid from their allowance like a
        /// leader's. Their party roster is the player's inventory, so this uses the governor mechanics: a per-visit scratch
        /// roster and a direct trade against the town. No chat line of its own (the town-visit service folds the results
        /// into one). Never creates an account. A budget of 0 ends the visit before the market is read.
        /// </summary>
        public ShoppingResult ShopAsMainPartyMember(Hero hero, Settlement settlement)
        {
            int goldBefore = Hero.MainHero != null ? Hero.MainHero.Gold : 0;
            ShoppingResult result = null;
            try
            {
                result = Shop(hero, settlement, ShopMode.MainParty, executed => result = executed);
            }
            catch (Exception ex)
            {
                // A fault outside the inner try: keep what the visit already recorded (bought/sold ids) and report the purse delta.
                SuiteLog.Error("main party shopping " + (hero != null ? hero.Name.ToString() : "(null hero)"), ex);
                if (result == null)
                {
                    result = ShoppingResult.Executed();
                }

                if (!result.Failed)
                {
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                }

                result.Failed = true;
                result.StopReason = "error: " + ex.GetType().Name;
                result.NetCost = Hero.MainHero != null ? goldBefore - Hero.MainHero.Gold : 0;
            }
            finally
            {
                // A displaced item the town could not pay for goes to the party inventory, whatever happened.
                ReleaseTransitGuarded(result);
            }

            return result;
        }

        /// <summary>Which path a shopping visit runs on; decides the eligibility rules, the chat lines and the log wording.</summary>
        private enum ShopMode
        {
            /// <summary>A leader of an own party of the clan: items transit the leader's own party roster.</summary>
            Leader = 0,

            /// <summary>A governor in place: no party, direct trade at the town they govern.</summary>
            Governor = 1,

            /// <summary>A companion in the main party: direct trade, the player's inventory is never used.</summary>
            MainParty = 2,

            /// <summary>A hero idle in a town of the player clan: no party, no post, direct trade at that town (equipment pool).</summary>
            Resident = 3,
        }

        /// <summary>What one purchase step did, for the <c>[pool]</c> proof line.</summary>
        private sealed class StepReceipt
        {
            public readonly List<string> Slots = new List<string>();
            public readonly List<string> OldItems = new List<string>();
            public readonly List<string> NewItems = new List<string>();
            public int Paid;
            public int Received;
            public bool MarketBuy;
        }

        private ShoppingResult Shop(Hero leader, Settlement settlement, ShopMode mode, Action<ShoppingResult> onExecuted = null)
        {
            AllowanceAccount account;
            string skip;
            switch (mode)
            {
                case ShopMode.Governor:
                    skip = CheckGovernorEligibility(leader, settlement, out account);
                    break;
                case ShopMode.MainParty:
                    skip = CheckMainPartyEligibility(leader, settlement, out account);
                    break;
                case ShopMode.Resident:
                    skip = CheckResidentEligibility(leader, settlement, out account);
                    break;
                default:
                    skip = CheckEligibility(leader, settlement, out account);
                    break;
            }

            if (skip != null)
            {
                SuiteLog.Skip("shopping", leader != null ? leader.Name.ToString() : "(null hero)", skip);
                return ShoppingResult.Skipped(skip);
            }

            // Pool-funded = every non-leader mode: P = 0 blocks spending, Unlimited is ignored, the per-item cap is 1.0 (on a copy).
            bool poolFunded = mode != ShopMode.Leader;
            if (poolFunded)
            {
                if (!EquipPool.MaySpend(_allowance.EquipPoolPercent))
                {
                    const string poolOff = "equipment pool is off";
                    SuiteLog.Skip("shopping", leader.Name.ToString(), poolOff);
                    return ShoppingResult.Skipped(poolOff);
                }

                // An idle hero (Resident) may be a leader without a party and keeps his Unlimited flag (design 2.5).
                if (mode != ShopMode.Resident && account.ClearUnlimited())
                {
                    _allowance.Save(leader, account);
                    SuiteLog.Notice("pool: non-leader unlimited cleared for " + leader.Name);
                }
            }

            ShoppingSettings settings = poolFunded ? Settings.WithMaxShareOfBudgetPerItem(EquipPool.PerItemShare) : Settings;
            AllowanceSettings allowanceSettings = AllowanceSettings.Current;
            int reserve = PlayerReserve.Current();
            int playerStart = Hero.MainHero.Gold;
            int budget = poolFunded ? account.PoolBudget(playerStart, reserve) : account.AvailableBudget(playerStart, reserve);

            if (mode == ShopMode.MainParty)
            {
                // Nothing to spend: end the visit before the market is read, also when a sale alone could have paid for a swap.
                string budgetSkip = MainPartyShoppingRules.Text(
                    MainPartyShoppingRules.SkipForBudget(account.Unlimited, account.Balance, playerStart, reserve));
                if (budgetSkip != null)
                {
                    SuiteLog.Skip("shopping", leader.Name.ToString(), budgetSkip);
                    return ShoppingResult.Skipped(budgetSkip);
                }
            }

            // The player's reserve, not the allowance, is what limits the budget (D1: "says so" when it stops).
            bool reserveBound = (account.Unlimited && !poolFunded) || Math.Max(0, playerStart - reserve) < account.Balance;

            CombatArchetype archetype = ResolveArchetype(leader);

            // Guard only: the shared resolver always falls back to a role, so this cannot trigger today.
            if (archetype == CombatArchetype.Undefined)
            {
                SuiteLog.Skip("shopping", leader.Name.ToString(), "no archetype");
                return ShoppingResult.Skipped("no archetype");
            }

            ShoppingResult result;
            bool failed;
            bool reserveStop;
            int netCost;
            PassScope scope = SuiteLog.Pass("Shopping: " + leader.Name + " in " + settlement.Name, true);
            try
            {
                int leaderStart = leader.Gold;
                result = ShoppingResult.Executed();
                if (onExecuted != null)
                {
                    onExecuted(result);
                }

                // Items that sit in the leader's party roster on the way to the town; sold back after a fault.
                var inFlight = new List<EquipmentElement>();

                // Slots this visit emptied (slot + old item), so a fault before the new item is worn can put the old one back.
                var emptiedSlots = new List<KeyValuePair<EquipmentIndex, EquipmentElement>>();

                // Replaced pieces that must never be sold (T-0598), with the value of what replaced them.
                var valuables = new List<KeyValuePair<EquipmentElement, int>>();
                failed = false;
                reserveStop = false;
                int offerCount = 0;
                ShoppingPlan lastPlan = null;
                try
                {
                    SuiteLog.Trace("archetype: " + archetype);
                    SuiteLog.Trace("budget: " + budget + " (balance " + (account.Unlimited ? "unlimited" : account.Balance.ToString())
                        + ", player gold " + playerStart + ", reserve " + reserve + ")");
                    if (budget <= 0)
                    {
                        // No gold to spend, but the planner may still equip free loot (budget 0 buys nothing else).
                        SuiteLog.Trace("no budget - only own loot can be equipped");
                    }

                    MarketSnapshot snapshot = _gateway.Read(settlement, leader, mode == ShopMode.MainParty);
                    SuiteLog.Trace("offers: " + snapshot.Offers.Count + " (town gold " + snapshot.TownGold + ")");
                    offerCount = snapshot.Offers.Count;
                    LoadoutPreference preference = _profiles.GetProfile(leader).Loadout;
                    var request = new ShoppingRequest(
                        archetype,
                        new HeroStatsAdapter(leader),
                        snapshot.WornArmor,
                        snapshot.WornWeapons,
                        snapshot.Offers,
                        Math.Max(0, budget),
                        settings,
                        snapshot.TownGold,
                        preference);
                    ShoppingPlan plan = _planner.Plan(request);
                    lastPlan = plan;
                    if (!preference.IsDefault)
                    {
                        LogLoadout(leader, preference, plan);
                    }

                    SuiteLog.Trace("planned steps: " + plan.Purchases.Count + " (net " + plan.TotalNetCost + ")");

                    foreach (Purchase purchase in plan.Purchases)
                    {
                        int spentSoFar = playerStart - Hero.MainHero.Gold;
                        int purseBefore = Hero.MainHero.Gold;
                        string detail;
                        var receipt = new StepReceipt();
                        string decidedBy = purchase.ByPreference ? preference.Describe() : null;
                        StopKind stop = ExecuteStep(
                            leader, settlement, snapshot, purchase, budget - spentSoFar, reserve, mode, result, inFlight, emptiedSlots, valuables, receipt,
                            decidedBy != null ? ", preference " + decidedBy : string.Empty, out detail);
                        // Only a step that ended with a bought item in a slot is a purchase; a rolled-back step (the spread loss is on
                        // the rollback warning) writes no line. The price is what the share really paid, so price - resale = balance change.
                        if (poolFunded && receipt.MarketBuy && PoolPurchaseLine.IsPurchase(receipt.NewItems.Count))
                        {
                            receipt.Paid = PoolPurchaseLine.PriceFor(purseBefore - Hero.MainHero.Gold, receipt.Received);
                            LogPoolStep(leader, settlement, mode, purchase, receipt, account.Balance - spentSoFar,
                                account.Balance - (playerStart - Hero.MainHero.Gold), purseBefore, decidedBy);
                        }

                        if (stop != StopKind.None)
                        {
                            result.StopReason = detail;
                            SuiteLog.Trace("stopped: " + detail);
                            reserveStop = stop == StopKind.Funds || (stop == StopKind.Budget && reserveBound);
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed = true;
                    result.Failed = true;
                    SuiteLog.Error("shopping " + leader.Name, ex);
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                    result.StopReason = "error: " + ex.GetType().Name;
                }

                if (failed)
                {
                    Recover(leader, settlement, inFlight, emptiedSlots, valuables);
                }
                else if (lastPlan != null)
                {
                    LogEmptySlots(leader, lastPlan, archetype.ToString(), Math.Max(0, budget - (playerStart - Hero.MainHero.Gold)));
                }

                // Whatever gold the leader still holds goes back to the player BEFORE the cost is measured, so the
                // ledger books what the player really lost and nothing stays stranded with the leader.
                try
                {
                    MarketGateway.RestoreLeaderGold(leader, leaderStart, reserve);
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("shopping gold restore " + leader.Name, ex);
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                }

                // Book whatever actually moved, also after an error, so the ledger never drifts from the purse.
                netCost = playerStart - Hero.MainHero.Gold;
                if (!account.Unlimited && netCost > account.Balance)
                {
                    SuiteLog.Warn("net cost " + netCost + " exceeds the allowance balance " + account.Balance + " - balance drops to 0");
                }

                account.Spend(netCost);
                _allowance.Save(leader, account);
                result.NetCost = netCost;
                result.RemainingBudget = account.AvailableBudget(Hero.MainHero.Gold, reserve);

                if (leader.Gold != leaderStart)
                {
                    SuiteLog.Warn("leader gold " + leaderStart + " -> " + leader.Gold + " after shopping, expected unchanged");
                }

                if (result.BoughtItemIds.Count > 0 || result.SoldItemIds.Count > 0)
                {
                    SuiteLog.Decision("shopping", leader.Name.ToString(),
                        archetype + ", budget " + budget + ", " + offerCount + " offer(s) in " + settlement.Name
                            + (result.StopReason != null ? ", stopped: " + result.StopReason : string.Empty),
                        "bought [" + string.Join(", ", result.BoughtItemIds) + "] sold [" + string.Join(", ", result.SoldItemIds) + "]",
                        "gold " + playerStart + " budget " + budget,
                        "gold " + Hero.MainHero.Gold + " budget " + result.RemainingBudget + " (net cost " + netCost + ")");
                    SuiteLog.Count("shopping", ProofOutcome.Changed);
                }
                else if (!failed)
                {
                    // The main-party skip line must be stable text (SPEC 8d); the detail is in the trace line above.
                    SuiteLog.Skip("shopping", leader.Name.ToString(),
                        result.StopReason == null ? "nothing worth buying"
                            : mode == ShopMode.MainParty ? "stopped by budget or reserve" : "stopped: " + result.StopReason);
                    SuiteLog.Trace("shopping skip detail: budget " + budget + ", " + offerCount + " offer(s) in " + settlement.Name);
                }

                scope.Complete(result.BoughtItemIds.Count > 0 || result.SoldItemIds.Count > 0 || failed,
                "net cost " + netCost + ", remaining budget " + result.RemainingBudget);
            }
            finally
            {
                scope.Dispose();
            }

            if (result.BoughtItemIds.Count > 0 && mode != ShopMode.Governor && mode != ShopMode.Resident)
            {
                _allowance.NotePurchase(leader);
            }

            if (result.BoughtItemIds.Count > 0 && mode == ShopMode.Leader)
            {
                PlayerMessages.LeaderPurchase(
                    leader.Name.ToString(),
                    string.Join(", ", result.BoughtNames),
                    string.Join(", ", result.LootNames),
                    settlement.Name.ToString(),
                    netCost,
                    result.RemainingBudget,
                    account.Unlimited,
                    allowanceSettings.ShowMessages);
            }

            // Budget 0 because of the reserve and nothing equipped from loot: say why nothing was bought.
            if (budget <= 0 && reserveBound && result.BoughtItemIds.Count == 0)
            {
                reserveStop = true;
            }

            if (failed && netCost != 0 && mode == ShopMode.Leader)
            {
                PlayerMessages.LeaderShoppingFailed(
                    leader.Name.ToString(), settlement.Name.ToString(), netCost, allowanceSettings.ShowMessages);
            }

            if (reserveStop && !failed && mode == ShopMode.Leader)
            {
                PlayerMessages.LeaderShoppingStopped(
                    leader.Name.ToString(), settlement.Name.ToString(), reserve, allowanceSettings.ShowMessages);
            }

            return result;
        }

        /// <summary>The visit's loadout lines; names a locked worn weapon, which blocks every weapon purchase (G3).</summary>
        private static void LogLoadout(Hero leader, LoadoutPreference preference, ShoppingPlan plan)
        {
            var reasons = new List<string>(plan.LoadoutNotes);
            if (preference.Melee != MeleeStyle.Auto || preference.Polearm != PolearmPreference.Auto)
            {
                HashSet<string> locked = InventoryLocks.Ids();
                for (int slot = 0; slot < LeaderEquipApplier.MaxWeaponSlots; slot++)
                {
                    ItemObject item = leader.BattleEquipment
                        .GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot)).Item;
                    if (item != null && locked.Contains(item.StringId))
                    {
                        reasons.Add("worn weapon locked, no weapon purchase");
                    }
                }
            }

            EquipApplier.LogLoadout(leader.Name.ToString(), preference, reasons);
        }

        /// <summary>
        /// One reason line per role slot that is still empty after the visit (proof log only, not counted as a skip).
        /// Slots the role kit leaves empty are not reported; logging never throws into the purchase flow.
        /// </summary>
        private static void LogEmptySlots(Hero leader, ShoppingPlan plan, string archetype, int budgetLeft)
        {
            try
            {
                Equipment equipment = leader.BattleEquipment;
                string who = leader.Name.ToString();
                int weaponsToReport = plan.UnfilledWeapons;
                for (int slot = 0; slot < LeaderEquipApplier.MaxWeaponSlots && weaponsToReport > 0; slot++)
                {
                    if (equipment.GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot)).IsEmpty)
                    {
                        weaponsToReport--;
                        string name = SlotNames.Weapon(slot);
                        SuiteLog.SkipReason("shopping", who + " " + name, EmptySlotReason.NoneBought(name, budgetLeft));
                    }
                }

                foreach (KeyValuePair<EquipSlot, bool> unfilled in plan.UnfilledArmor)
                {
                    if (!equipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(unfilled.Key)).IsEmpty)
                    {
                        continue;
                    }

                    // No harness line while the horse is missing: the harness depends on it.
                    if (unfilled.Key == EquipSlot.MountHarness && equipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty)
                    {
                        continue;
                    }

                    string name = SlotNames.Armor(unfilled.Key);
                    SuiteLog.SkipReason("shopping", who + " " + name,
                        unfilled.Value ? EmptySlotReason.NoneBought(name, budgetLeft) : EmptySlotReason.NoneOnOffer(name, archetype));
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Warn("empty-slot reasons for " + leader.Name + " failed: " + ex.Message);
            }
        }

        /// <summary>
        /// After a fault: sells every item still in transit in the leader's roster back to the town, so a
        /// half-finished purchase does not leave bought gear in the party. Failures are logged, never thrown.
        /// </summary>
        private void Recover(
            Hero leader,
            Settlement settlement,
            List<EquipmentElement> inFlight,
            List<KeyValuePair<EquipmentIndex, EquipmentElement>> emptiedSlots,
            List<KeyValuePair<EquipmentElement, int>> valuables)
        {
            // First put emptied slots back: an old item that is still in transit and whose slot is still empty
            // was never replaced, so it is worn again instead of sold.
            foreach (KeyValuePair<EquipmentIndex, EquipmentElement> emptied in emptiedSlots)
            {
                try
                {
                    if (inFlight.Contains(emptied.Value) && leader.BattleEquipment.GetEquipmentFromSlot(emptied.Key).IsEmpty)
                    {
                        EquipmentElement ignored;
                        if (_applier.TryEquip(leader, emptied.Key, emptied.Value, out ignored))
                        {
                            inFlight.Remove(emptied.Value);
                            SuiteLog.Notice("shopping recovery: put " + MarketGateway.Describe(emptied.Value) + " back into " + ItemViewMapper.SlotName(emptied.Key));
                        }
                    }
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("shopping recovery restore " + MarketGateway.Describe(emptied.Value), ex);
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                }
            }

            foreach (EquipmentElement element in inFlight.ToArray())
            {
                try
                {
                    int received;
                    if (element.Item.IsCraftedByPlayer)
                    {
                        // Never sold: it goes to the player's inventory.
                        if (!MarketGateway.KeepCrafted(leader, element))
                        {
                            SuiteLog.Warn("recovery: " + MarketGateway.Describe(element) + " is player-forged but not in the roster - nothing moved");
                        }
                    }
                    else if (valuables.Exists(v => v.Key.IsEqualTo(element)))
                    {
                        // Never sold, also after a fault (T-0598).
                        if (!MarketGateway.KeepValuable(leader, element, valuables.Find(v => v.Key.IsEqualTo(element)).Value))
                        {
                            SuiteLog.Warn("recovery: " + MarketGateway.Describe(element) + " is not in the roster - nothing moved");
                        }
                    }
                    else if (_gateway.TrySellUnit(settlement, leader, element, out received))
                    {
                        SuiteLog.Notice("shopping recovery: sold " + MarketGateway.Describe(element) + " back (" + received + " gold)");
                    }
                    else
                    {
                        SuiteLog.Warn("recovery: could not sell " + MarketGateway.Describe(element) + " back - it stays in the party inventory");
                    }
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("shopping recovery " + MarketGateway.Describe(element), ex);
                    SuiteLog.Count("shopping", ProofOutcome.Failed);
                }
            }
        }

        /// <summary>Null if the leader may shop here now, else the reason why not. Never creates an account (D3).</summary>
        private string CheckEligibility(Hero leader, Settlement settlement, out AllowanceAccount account)
        {
            account = null;
            if (!AllowanceSettings.Current.Enabled)
            {
                return "allowance disabled";
            }

            if (leader == null || settlement == null)
            {
                return "no leader or settlement";
            }

            if (!HeroEligibility.IsManageable(leader) || !HeroEligibility.IsOwnPartyLeader(leader))
            {
                return "not an own-party leader of the player clan";
            }

            MobileParty party = leader.PartyBelongedTo;
            if (party == MobileParty.MainParty)
            {
                return "travels with the main party";
            }

            if (!_allowance.TryGetAccount(leader, out account))
            {
                return "no allowance account";
            }

            if (!account.ShopsOnOwn)
            {
                return "shopping on own is off";
            }

            if (!settlement.IsTown || settlement.Town == null)
            {
                return "not a town";
            }

            if (party.CurrentSettlement != settlement)
            {
                return "party is not in " + settlement.Name;
            }

            if (FactionManager.IsAtWarAgainstFaction(party.MapFaction, settlement.MapFaction))
            {
                return "at war with the town";
            }

            if (settlement.IsUnderSiege)
            {
                return "town under siege";
            }

            if (party.MapEvent != null)
            {
                return "party is in a battle";
            }

            return null;
        }

        /// <summary>
        /// Null if the governor may shop at the town they govern now, else the reason why not. Same account rule as
        /// the leader (D3): an existing account with self-shopping on, never created here.
        /// </summary>
        private string CheckGovernorEligibility(Hero governor, Settlement settlement, out AllowanceAccount account)
        {
            account = null;
            if (!AllowanceSettings.Current.Enabled)
            {
                return "allowance disabled";
            }

            if (governor == null || settlement == null || governor == Hero.MainHero)
            {
                return "no governor or town";
            }

            if (!HeroEligibility.IsManageable(governor) || !HeroEligibility.IsGovernorInPlace(governor)
                || governor.GovernorOf.Settlement != settlement)
            {
                return "not a governor in place in a town of the player clan";
            }

            if (!_allowance.TryGetAccount(governor, out account))
            {
                return "no allowance account";
            }

            if (!account.ShopsOnOwn)
            {
                return "shopping on own is off";
            }

            if (!settlement.IsTown || settlement.Town == null)
            {
                return "not a town";
            }

            if (settlement.IsUnderSiege)
            {
                return "town under siege";
            }

            return null;
        }

        /// <summary>
        /// Null if a hero idle in a town of the player clan may shop there now, else the reason why not. Same account rule as
        /// the governor: an existing account with self-shopping on (the pool creates it), never created here. A castle-bound
        /// hero never gets here (the away pass does not classify him), so there is no skip line for him.
        /// </summary>
        private string CheckResidentEligibility(Hero hero, Settlement settlement, out AllowanceAccount account)
        {
            account = null;
            if (!AllowanceSettings.Current.Enabled)
            {
                return "allowance disabled";
            }

            if (hero == null || settlement == null || hero == Hero.MainHero)
            {
                return "no hero or town";
            }

            if (!HeroEligibility.IsIdleInPlayerTown(hero) || hero.CurrentSettlement != settlement)
            {
                return "not idle in a town of the player clan";
            }

            if (!_allowance.TryGetAccount(hero, out account))
            {
                return "no allowance account";
            }

            if (!account.ShopsOnOwn)
            {
                return "shopping on own is off";
            }

            if (settlement.IsUnderSiege)
            {
                return "town under siege";
            }

            return null;
        }

        /// <summary>
        /// Null if the companion may shop in this town now, else the stable reason why not (no names, no numbers: the
        /// skip dedupe relies on it). Never creates an account. The budget is checked by the caller.
        /// </summary>
        private string CheckMainPartyEligibility(Hero hero, Settlement settlement, out AllowanceAccount account)
        {
            account = null;
            if (hero == null || settlement == null || hero == Hero.MainHero)
            {
                return "no companion or town";
            }

            if (!HeroEligibility.IsManageable(hero) || !HeroEligibility.IsMainPartyCompanion(hero))
            {
                return "not a companion of the player clan in the main party";
            }

            bool hasAccount = _allowance.TryGetAccount(hero, out account);
            MainPartyShoppingSkip reason = MainPartyShoppingRules.SkipForHero(
                AllowanceSettings.Current.Enabled,
                _profiles.GetProfile(hero).EquipAutomation == AutomationLevel.Auto,
                hasAccount,
                hasAccount && account.ShopsOnOwn);
            if (reason != MainPartyShoppingSkip.None)
            {
                return MainPartyShoppingRules.Text(reason);
            }

            MobileParty party = MobileParty.MainParty;
            if (!settlement.IsTown || settlement.Town == null)
            {
                return "not a town";
            }

            if (party == null || party.CurrentSettlement != settlement)
            {
                return "main party is not in the town";
            }

            if (FactionManager.IsAtWarAgainstFaction(party.MapFaction, settlement.MapFaction))
            {
                return "at war with the town";
            }

            if (settlement.IsUnderSiege)
            {
                return "town under siege";
            }

            if (party.MapEvent != null)
            {
                return "main party is in a battle";
            }

            if (Hero.MainHero.IsPrisoner)
            {
                return "player is a prisoner";
            }

            return null;
        }

        /// <summary>The role Auto-Equip uses (pinned only when set by hand, else the live suggestion with its fallback).</summary>
        private CombatArchetype ResolveArchetype(Hero leader)
        {
            string source;
            return _equip.ResolveArchetype(leader, _profiles.GetProfile(leader), out source);
        }

        private enum StopKind
        {
            None = 0,

            /// <summary>The remaining budget no longer covers the step.</summary>
            Budget = 1,

            /// <summary>The player's gold would drop below the reserve (or the purchase cannot be paid).</summary>
            Funds = 2,
        }

        /// <summary>
        /// Executes one purchase step: buy (or take from loot), equip, sell what was displaced. Returns
        /// <see cref="StopKind.None"/> to continue with the next step, or why the whole visit stops. A step
        /// whose item vanished is skipped; a step the player cannot fund stops the visit so the priority
        /// order holds. <paramref name="inFlight"/> tracks items that sit in the leader's roster mid-step.
        /// </summary>
        private StopKind ExecuteStep(
            Hero leader,
            Settlement settlement,
            MarketSnapshot snapshot,
            Purchase purchase,
            int remainingBudget,
            int reserve,
            ShopMode mode,
            ShoppingResult result,
            List<EquipmentElement> inFlight,
            List<KeyValuePair<EquipmentIndex, EquipmentElement>> emptiedSlots,
            List<KeyValuePair<EquipmentElement, int>> valuables,
            StepReceipt receipt,
            string preferenceNote,
            out string detail)
        {
            detail = null;
            SuiteLog.Trace(purchase.Step + ": planned net " + purchase.NetCost);

            // The mount may be gone since planning (e.g. its step was skipped): a harness needs a horse.
            if (purchase.Step == ShoppingStep.Harness
                && leader.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.Horse).IsEmpty)
            {
                SuiteLog.Warn("    no horse in the slot - harness step skipped");
                return StopKind.None;
            }

            var acquired = new List<EquipmentElement>();
            int grossNow = 0;
            foreach (MarketOffer offer in purchase.Acquired)
            {
                EquipmentElement element;
                if (!snapshot.TryGetElement(offer, out element))
                {
                    SuiteLog.Warn("    offer " + offer.Item.ItemId + " is not from this market snapshot - step skipped");
                    return StopKind.None;
                }

                acquired.Add(element);
                if (offer.Source == OfferSource.TownMarket)
                {
                    grossNow += _gateway.CurrentBuyPrice(settlement, leader, element);
                }
            }

            var replacedSlots = new List<EquipmentIndex>();
            foreach (WornItem worn in purchase.Replaced)
            {
                EquipmentIndex index;
                if (!snapshot.TryGetSlot(worn, out index))
                {
                    SuiteLog.Warn("    replaced item " + worn.Item.ItemId + " is not worn - step skipped");
                    return StopKind.None;
                }

                replacedSlots.Add(index);
            }

            List<EquipmentIndex> targets = _applier.TargetSlots(leader, purchase.Step, acquired.Count, replacedSlots);
            if (targets == null)
            {
                SuiteLog.Warn("    " + acquired.Count + " item(s) do not fit the free/replaced slots - step skipped");
                return StopKind.None;
            }

            // Prices move per unit; re-check against the budget left with the price the town asks right now.
            if (grossNow - purchase.ResalePrice > remainingBudget)
            {
                detail = purchase.Step + " now costs " + (grossNow - purchase.ResalePrice) + " net, budget left " + remainingBudget;
                return StopKind.Budget;
            }

            // Loot-only steps (grossNow == 0) cost nothing and must not trip the reserve guard.
            if (grossNow > 0 && Hero.MainHero.Gold - grossNow < reserve)
            {
                detail = "player cannot fund " + purchase.Step + " (" + grossNow + " gold) above the reserve";
                return StopKind.Funds;
            }

            // 1. Buy every market unit of the step into the leader's party roster; both-or-neither for weapon + ammo.
            var bought = new List<EquipmentElement>();
            var paidFor = new List<int>();
            var paidByIndex = new int[acquired.Count]; // gold paid per acquired item (0 for loot), for the per-slot proof line
            for (int i = 0; i < acquired.Count; i++)
            {
                if (purchase.Acquired[i].Source != OfferSource.TownMarket)
                {
                    continue;
                }

                int paid;
                string failure;
                if (!_gateway.TryBuyUnit(settlement, leader, acquired[i], reserve, out paid, out failure))
                {
                    SuiteLog.Warn("    " + failure);
                    RollBack(settlement, leader, bought, paidFor, inFlight);

                    // A vanished item only costs this step; missing funds end the visit.
                    if (MarketGateway.InStock(settlement.ItemRoster, acquired[i]))
                    {
                        detail = failure;
                        return StopKind.Funds;
                    }

                    return StopKind.None;
                }

                bought.Add(acquired[i]);
                paidFor.Add(paid);
                paidByIndex[i] = paid;
                receipt.Paid += paid;
                receipt.MarketBuy = true;
                inFlight.Add(acquired[i]);
            }

            // Remembered before a piece leaves its slot, so that the recovery after a fault does not sell it either.
            List<EquipmentElement> takenOff = replacedSlots.Union(targets)
                .Select(index => leader.BattleEquipment.GetEquipmentFromSlot(index))
                .Where(e => !e.IsEmpty)
                .ToList();
            int[] successors = ReplacedGearRule.SuccessorValues(
                takenOff.Select(e => ItemViewMapper.ToView(e)).ToList(), acquired.Select(e => ItemViewMapper.ToView(e)));
            var keptNow = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < takenOff.Count; i++)
            {
                if (ReplacedGearRule.KeepsForValue(takenOff[i].ItemValue, successors[i]))
                {
                    keptNow.Add(new KeyValuePair<EquipmentElement, int>(takenOff[i], successors[i]));
                }
            }

            valuables.AddRange(keptNow);

            // 2. Free replaced weapon slots that no new item takes over, then equip; displaced items land in the leader's roster.
            var toSell = new List<EquipmentElement>();
            foreach (EquipmentIndex index in replacedSlots)
            {
                if (!targets.Contains(index))
                {
                    EquipmentElement removed = _applier.Unequip(leader, index);
                    if (!removed.IsEmpty)
                    {
                        toSell.Add(removed);
                        inFlight.Add(removed);
                        emptiedSlots.Add(new KeyValuePair<EquipmentIndex, EquipmentElement>(index, removed));
                    }
                }
            }

            for (int i = 0; i < acquired.Count; i++)
            {
                EquipmentElement displaced;
                if (!_applier.TryEquip(leader, targets[i], acquired[i], out displaced))
                {
                    continue;
                }

                inFlight.Remove(acquired[i]);
                // One proof line per filled slot in every mode: hero, slot, item, source and the gold paid (loot: 0).
                bool fromMarket = purchase.Acquired[i].Source == OfferSource.TownMarket;
                string modeLabel = mode == ShopMode.MainParty ? "main party, " : mode == ShopMode.Governor ? "governor, "
                    : mode == ShopMode.Resident ? "idle, " : "party leader, ";
                if (fromMarket)
                {
                    receipt.Slots.Add(ItemViewMapper.SlotName(targets[i]));
                    receipt.OldItems.Add(displaced.IsEmpty ? "(empty)" : MarketGateway.Describe(displaced));
                    receipt.NewItems.Add(MarketGateway.Describe(acquired[i]));
                }

                // A market purchase of a pool-funded hero is written once per step on the [pool] line; loot and leaders keep this line.
                if (PoolPurchaseLine.WritesEquipLine(mode != ShopMode.Leader, fromMarket))
                {
                    SuiteLog.Decision("equip", leader.Name.ToString(),
                        modeLabel + (fromMarket ? "bought" : "loot") + " in " + settlement.Name + " (" + purchase.Step + "), paid " + paidByIndex[i] + " gold" + preferenceNote,
                        "swap " + ItemViewMapper.SlotName(targets[i]),
                        displaced.IsEmpty ? "(empty)" : MarketGateway.Describe(displaced),
                        MarketGateway.Describe(acquired[i]));
                }

                if (MarketGateway.TradesDirectly(leader))
                {
                    // Party leaders are counted by their per-visit "shopping" decision instead.
                    SuiteLog.Count("equip", ProofOutcome.Changed);
                }

                result.BoughtItemIds.Add(acquired[i].Item.StringId);
                if (purchase.Acquired[i].Source == OfferSource.TownMarket)
                {
                    result.BoughtNames.Add(acquired[i].Item.Name.ToString());
                }
                else
                {
                    result.LootNames.Add(acquired[i].Item.Name.ToString());
                }

                if (!displaced.IsEmpty)
                {
                    toSell.Add(displaced);
                    inFlight.Add(displaced);
                }
            }

            // 3. Sell what the leader no longer wears straight back to the town; proceeds go to the player.
            //    A town without the gold keeps nothing of ours: the old item stays in the leader's roster (a
            //    governor has none: it is handed to the player's inventory when the visit ends).
            //    A locked item is never sold; a player-forged one goes to the player's inventory (never sold, D19), as does
            //    one worth more than its replacement (T-0598).
            HashSet<string> locked = InventoryLocks.Ids();
            foreach (EquipmentElement old in toSell)
            {
                int received;
                // Claimed one per unit: of two identical pieces only the unpaired one is kept.
                int kept = keptNow.FindIndex(v => v.Key.IsEqualTo(old));
                ReplacedGearFate fate = ReplacedGearRule.Decide(locked.Contains(old.Item.StringId), old.Item.IsCraftedByPlayer,
                    kept >= 0);
                if (fate == ReplacedGearFate.KeepCrafted)
                {
                    // In flight until it has arrived: if the move throws, the recovery must try again.
                    if (MarketGateway.KeepCrafted(leader, old))
                    {
                        inFlight.Remove(old);
                    }
                    else
                    {
                        SuiteLog.Warn("    " + MarketGateway.Describe(old) + " is player-forged but not in the roster - nothing moved");
                    }
                }
                else if (fate == ReplacedGearFate.KeepValuable)
                {
                    int successorValue = keptNow[kept].Value;
                    keptNow.RemoveAt(kept);
                    if (MarketGateway.KeepValuable(leader, old, successorValue))
                    {
                        inFlight.Remove(old);
                    }
                    else
                    {
                        SuiteLog.Warn("    " + MarketGateway.Describe(old) + " is not in the roster - nothing moved");
                    }
                }
                else if (fate == ReplacedGearFate.KeepLocked)
                {
                    inFlight.Remove(old);
                    SuiteLog.Warn("    " + MarketGateway.Describe(old) + " is locked - not sold");
                }
                else if (_gateway.TrySellUnit(settlement, leader, old, out received))
                {
                    inFlight.Remove(old);
                    result.SoldItemIds.Add(old.Item.StringId);
                    receipt.Received += received;
                }
                else
                {
                    inFlight.Remove(old);
                    SuiteLog.Warn("    " + MarketGateway.Describe(old) + (MarketGateway.TradesDirectly(leader)
                        ? " not sold - the town cannot pay, it goes to the player's inventory"
                        : " not sold - it stays in the party inventory"));
                }
            }

            return StopKind.None;
        }

        /// <summary>One <c>[pool]</c> proof line for a purchase step of a pool-funded hero; logging never throws into the purchase flow.</summary>
        private static void LogPoolStep(
            Hero hero, Settlement settlement, ShopMode mode, Purchase purchase, StepReceipt receipt, int shareBefore, int shareAfter, int purseBefore,
            string decidedBy)
        {
            try
            {
                SuiteLog.Line(PoolPurchaseLine.Format(new PoolPurchase
                {
                    Hero = hero.Name.ToString(),
                    Path = mode == ShopMode.Governor ? PoolPath.Governor : mode == ShopMode.Resident ? PoolPath.Idle : PoolPath.MainParty,
                    Town = settlement.Name.ToString(),
                    Step = purchase.Step.ToString(),
                    Slot = string.Join("+", receipt.Slots),
                    OldItem = string.Join(" + ", receipt.OldItems),
                    NewItem = string.Join(" + ", receipt.NewItems),
                    Price = receipt.Paid,
                    Resale = receipt.Received,
                    ShareBefore = Math.Max(0, shareBefore),
                    ShareAfter = Math.Max(0, shareAfter),
                    PurseBefore = purseBefore,
                    PurseAfter = Hero.MainHero.Gold,
                    Preference = decidedBy,
                }));
            }
            catch (Exception ex)
            {
                SuiteLog.Error("pool proof line " + hero.Name, ex);
            }
        }

        /// <summary>Undoes the market units of a step that could not be completed; logs failures and the spread loss.</summary>
        private void RollBack(
            Settlement settlement, Hero leader, List<EquipmentElement> bought, List<int> paidFor, List<EquipmentElement> inFlight)
        {
            int spreadLoss = 0;
            for (int i = 0; i < bought.Count; i++)
            {
                int refunded;
                if (bought[i].Item.IsCraftedByPlayer)
                {
                    // Cannot be sold back: keep it for the player, the price paid stays spent.
                    if (MarketGateway.KeepCrafted(leader, bought[i]))
                    {
                        inFlight.Remove(bought[i]);
                        SuiteLog.Warn("    rollback: kept player-forged " + MarketGateway.Describe(bought[i]) + " (paid " + paidFor[i] + ")");
                    }
                    else
                    {
                        SuiteLog.Warn("    rollback: " + MarketGateway.Describe(bought[i]) + " is player-forged but not in the roster - nothing moved");
                    }
                }
                else if (_gateway.TrySellUnit(settlement, leader, bought[i], out refunded))
                {
                    inFlight.Remove(bought[i]);
                    spreadLoss += paidFor[i] - refunded;
                }
                else
                {
                    SuiteLog.Warn("    rollback: could not sell " + MarketGateway.Describe(bought[i])
                        + " back (paid " + paidFor[i] + ") - it stays in the party inventory");
                }
            }

            if (bought.Count > 0)
            {
                SuiteLog.Warn("    rollback of " + bought.Count + " unit(s) cost " + spreadLoss + " gold in buy/sell spread");
            }
        }
    }
}
