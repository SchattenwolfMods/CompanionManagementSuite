using System;
using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Shopping;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
// Vanilla also defines an ItemCategory (trade goods); alias ours to keep both usable here.
using ItemCategory = CompanionSuite.Equip.ItemCategory;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// The only place market shopping moves gold or items between a party leader and a town.
    /// <para>
    /// Ledger rule (D1): allowance gold stays with the player until the moment of a purchase. Every unit
    /// is pre-funded from the player with its exact price, bought by the leader through the vanilla trade
    /// action, and any difference is reconciled so the leader's own <see cref="Hero.Gold"/> (the party's
    /// wage purse) ends exactly where it started. Sale proceeds go straight back to the player.
    /// </para>
    /// <para>
    /// D17: items only ever transit the leader's own party roster; the player's
    /// <c>MobileParty.MainParty.ItemRoster</c> is never touched.
    /// </para>
    /// <para>
    /// A hero without a party roster of their own trades directly (<see cref="TradesDirectly"/>): a governor in
    /// place (no party) and a companion in the main party (whose party roster IS the player's inventory, D17).
    /// Their purchases transit a scratch roster (<see cref="RosterOf"/>) that only lives for one visit, and the
    /// trade runs straight against the town's own roster and gold, with the player's purse paying and receiving
    /// exactly as for a leader.
    /// </para>
    /// </summary>
    public sealed class MarketGateway
    {
        // Scratch roster of the direct-trade visit in progress; empty before and after every visit.
        private static readonly ItemRoster VisitTransit = new ItemRoster();

        private static readonly EquipSlot[] ArmorSlots =
        {
            EquipSlot.Head, EquipSlot.Body, EquipSlot.Leg, EquipSlot.Gloves,
            EquipSlot.Cape, EquipSlot.Mount, EquipSlot.MountHarness,
        };

        /// <summary>
        /// Reads the town's equipment stock with current buy prices, the leader's own party loot (price 0)
        /// and the leader's worn gear with its resale price into one planner-ready snapshot. With
        /// <paramref name="mainPartyRating"/> (D19, companion in the main party) an offer is rated with a bonus-free and a worn
        /// item with a malus-free modifier factor (<see cref="MainPartyShoppingRules"/>), prices and item ids unchanged.
        /// </summary>
        public MarketSnapshot Read(Settlement settlement, Hero leader, bool mainPartyRating = false)
        {
            Func<double, double> offerRule = mainPartyRating ? (Func<double, double>)MainPartyShoppingRules.OfferFactor : null;
            Func<double, double> wornRule = mainPartyRating ? (Func<double, double>)MainPartyShoppingRules.WornFactor : null;
            var snapshot = new MarketSnapshot();
            snapshot.TownGold = TownGold(settlement);
            MobileParty party = PricingParty(leader);
            Town town = settlement.Town;

            // Locked items are never taken (from the party's own loot) and never replaced (a locked worn piece
            // keeps its slot: no offers of the categories that could replace it).
            HashSet<string> locked = InventoryLocks.Ids();
            HashSet<ItemCategory> blocked = BlockedByWornLocks(leader.BattleEquipment, locked);

            ItemRoster stock = settlement.ItemRoster;
            for (int i = 0; i < stock.Count; i++)
            {
                ItemRosterElement row = stock.GetElementCopyAtIndex(i);
                EquipmentElement element = row.EquipmentElement;
                if (row.Amount <= 0 || !IsEquipment(element.Item) || blocked.Contains(ItemViewMapper.CategoryOf(element.Item)))
                {
                    continue;
                }

                int price = town.GetItemPrice(element, party, false);
                snapshot.AddOffer(new MarketOffer(ItemViewMapper.ToView(element, offerRule), price, OfferSource.TownMarket), element);
            }

            ItemRoster loot = RosterOf(leader);
            for (int i = 0; i < loot.Count; i++)
            {
                ItemRosterElement row = loot.GetElementCopyAtIndex(i);
                EquipmentElement element = row.EquipmentElement;
                if (row.Amount <= 0 || !IsEquipment(element.Item) || blocked.Contains(ItemViewMapper.CategoryOf(element.Item)))
                {
                    continue;
                }

                if (locked.Contains(element.Item.StringId))
                {
                    SuiteLog.Detail("locked, not offered as loot: " + Describe(element));
                    continue;
                }

                snapshot.AddOffer(new MarketOffer(ItemViewMapper.ToView(element, offerRule), 0, OfferSource.PartyLoot), element);
            }

            Equipment equipment = leader.BattleEquipment;
            foreach (EquipSlot slot in ArmorSlots)
            {
                EquipmentIndex index = ItemViewMapper.ToEquipmentIndex(slot);
                EquipmentElement worn = equipment.GetEquipmentFromSlot(index);
                if (!worn.IsEmpty)
                {
                    snapshot.AddWornArmor(slot, ToWorn(town, party, worn, wornRule), index);
                }
            }

            for (int slot = 0; slot < LeaderEquipApplier.MaxWeaponSlots; slot++)
            {
                var index = (EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot);
                EquipmentElement worn = equipment.GetEquipmentFromSlot(index);
                if (!worn.IsEmpty)
                {
                    snapshot.AddWornWeapon(ToWorn(town, party, worn, wornRule), index);
                }
            }

            return snapshot;
        }

        /// <summary>Categories that must not be offered because the hero wears a locked item in their slot.</summary>
        private static HashSet<ItemCategory> BlockedByWornLocks(Equipment equipment, HashSet<string> locked)
        {
            var lockedArmor = new List<EquipSlot>();
            foreach (EquipSlot slot in ArmorSlots)
            {
                EquipmentElement worn = equipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(slot));
                if (!worn.IsEmpty && locked.Contains(worn.Item.StringId))
                {
                    lockedArmor.Add(slot);
                    SuiteLog.Detail("locked worn item keeps its slot: " + slot + " " + Describe(worn));
                }
            }

            bool weaponLocked = false;
            for (int slot = 0; slot < LeaderEquipApplier.MaxWeaponSlots; slot++)
            {
                EquipmentElement worn = equipment.GetEquipmentFromSlot((EquipmentIndex)((int)EquipmentIndex.Weapon0 + slot));
                if (!worn.IsEmpty && locked.Contains(worn.Item.StringId))
                {
                    weaponLocked = true;
                    SuiteLog.Detail("locked worn weapon keeps the loadout: " + Describe(worn));
                }
            }

            return WornLockRule.BlockedCategories(lockedArmor, weaponLocked);
        }

        /// <summary>Empties the visit scratch roster without paying out (a new session must not inherit items).</summary>
        public static void ClearTransit()
        {
            VisitTransit.Clear();
        }

        /// <summary>
        /// The roster the hero's items transit: the leader's own party roster, or for a hero who trades directly
        /// (a governor in place, a companion in the main party) the scratch roster of the visit in progress. Never
        /// the player's inventory: for a main-party hero this is NOT <c>PartyBelongedTo.ItemRoster</c>.
        /// </summary>
        public static ItemRoster RosterOf(Hero hero)
        {
            return TradesDirectly(hero) ? VisitTransit : hero.PartyBelongedTo.ItemRoster;
        }

        /// <summary>
        /// Whether the hero has no party roster of their own and so trades directly against the town through the
        /// scratch roster: a governor in place (no party) or a companion whose party is the player's main party.
        /// </summary>
        public static bool TradesDirectly(Hero hero)
        {
            MobileParty party = hero.PartyBelongedTo;
            return party == null || party == MobileParty.MainParty;
        }

        /// <summary>The party whose trade skills set the price: the leader's own, else the player's (who pays).</summary>
        private static MobileParty PricingParty(Hero hero)
        {
            return hero.PartyBelongedTo ?? MobileParty.MainParty;
        }

        /// <summary>
        /// Hands whatever is still in the visit scratch roster (a displaced item the town could not pay
        /// for) to the player's party inventory, so nothing is lost; returns how many units moved.
        /// </summary>
        public static int ReleaseTransit()
        {
            int moved = 0;
            for (int i = VisitTransit.Count - 1; i >= 0; i--)
            {
                ItemRosterElement row = VisitTransit.GetElementCopyAtIndex(i);
                if (row.Amount <= 0 || row.EquipmentElement.Item == null)
                {
                    continue;
                }

                MobileParty.MainParty.ItemRoster.AddToCounts(row.EquipmentElement, row.Amount);
                VisitTransit.AddToCounts(row.EquipmentElement, -row.Amount);
                moved += row.Amount;
                SuiteLog.Warn("visit transit: " + Describe(row.EquipmentElement) + " x" + row.Amount
                    + " could not be sold - moved to the player's party inventory");
            }

            return moved;
        }

        /// <summary>
        /// Moves one unit of a player-forged piece from the hero's roster to the player's inventory (target first, then
        /// source: it must never be lost). False if the piece is not forged or the source does not hold it.
        /// </summary>
        public static bool KeepCrafted(Hero hero, EquipmentElement element)
        {
            if (element.Item == null || !element.Item.IsCraftedByPlayer || !MoveToPlayer(hero, element))
            {
                return false;
            }

            LogKeptCrafted(hero, element);
            return true;
        }

        /// <summary>
        /// Moves a piece a loadout preference replaced, worth more than its replacement, from the hero's roster to the
        /// player's inventory (T-0598): vanilla sells a lord party's roster on town entry. False if the source does not
        /// hold it.
        /// </summary>
        public static bool KeepValuable(Hero hero, EquipmentElement element, int replacementValue)
        {
            if (element.Item == null || !MoveToPlayer(hero, element))
            {
                return false;
            }

            SuiteLog.Notice("kept valuable item " + Describe(element) + ": worth " + element.ItemValue + ", replaced by "
                + hero.Name + "'s loadout preference with a piece worth " + replacementValue
                + ", not sold, moved to the player's inventory");
            return true;
        }

        private static bool MoveToPlayer(Hero hero, EquipmentElement element)
        {
            ItemRoster source = RosterOf(hero);
            if (!InStock(source, element))
            {
                return false;
            }

            MobileParty.MainParty.ItemRoster.AddToCounts(element, 1);
            source.AddToCounts(element, -1);
            return true;
        }

        /// <summary>The one proof line for a forged piece that went to the player's inventory.</summary>
        public static void LogKeptCrafted(Hero hero, EquipmentElement element)
        {
            SuiteLog.Notice("kept crafted item " + element.Item.Name + ": player-forged, not sold, moved from "
                + hero.Name + " to the player's inventory");
        }

        /// <summary>Current price of one unit the leader would pay the town.</summary>
        public int CurrentBuyPrice(Settlement settlement, Hero leader, EquipmentElement element)
        {
            return settlement.Town.GetItemPrice(element, PricingParty(leader), false);
        }

        /// <summary>Current price the town pays for one unit of the element.</summary>
        public int CurrentSellPrice(Settlement settlement, Hero leader, EquipmentElement element)
        {
            return settlement.Town.GetItemPrice(element, PricingParty(leader), true);
        }

        /// <summary>Gold the town can pay out right now.</summary>
        public static int TownGold(Settlement settlement)
        {
            return settlement.SettlementComponent.Gold;
        }

        /// <summary>Whether the town still has at least one unit of exactly this element (item and modifier).</summary>
        public static bool InStock(ItemRoster roster, EquipmentElement element)
        {
            int index = roster.FindIndexOfElement(element);
            return index >= 0 && roster.GetElementNumber(index) > 0;
        }

        /// <summary>
        /// Buys one unit for the leader into the leader's party roster, paid from the player's purse.
        /// Fails without moving anything if the unit is gone or the player cannot pay it without dropping
        /// below <paramref name="playerReserve"/>. <paramref name="paid"/> is the player's actual gold delta.
        /// </summary>
        public bool TryBuyUnit(Settlement settlement, Hero leader, EquipmentElement element, int playerReserve, out int paid, out string failure)
        {
            paid = 0;
            failure = null;
            Hero player = Hero.MainHero;
            MobileParty party = leader.PartyBelongedTo;

            if (!InStock(settlement.ItemRoster, element))
            {
                failure = "no longer in stock: " + element.Item.StringId;
                return false;
            }

            int price = CurrentBuyPrice(settlement, leader, element);
            if (player.Gold - price < playerReserve)
            {
                failure = "player cannot fund " + element.Item.StringId + " (" + price + " gold) above the reserve of " + playerReserve;
                return false;
            }

            if (TradesDirectly(leader))
            {
                return BuyDirect(settlement, player, element, price, out paid, out failure);
            }

            int leaderBefore = leader.Gold;
            int playerBefore = player.Gold;

            try
            {
                GiveGoldAction.ApplyBetweenCharacters(player, leader, price, true);
                // First argument is the SELLER, second the BUYER (vanilla parameter names are misleading).
                SellItemsAction.Apply(settlement.Party, party.Party, new ItemRosterElement(element, 1), 1, settlement);
            }
            finally
            {
                // Also after a fault: the pre-funded gold must not stay with the leader.
                Reconcile(leader, leaderBefore, playerReserve, "buy " + element.Item.StringId);
            }

            paid = playerBefore - player.Gold;
            SuiteLog.Trace("bought " + Describe(element) + " for " + price + " (player paid " + paid + ")");
            return true;
        }

        /// <summary>
        /// Sells one unit from the leader's party roster to the town and passes the proceeds to the player.
        /// False if the item is not in the leader's roster; <paramref name="received"/> is the player's actual gold delta.
        /// </summary>
        public bool TrySellUnit(Settlement settlement, Hero leader, EquipmentElement element, out int received)
        {
            received = 0;
            if (element.Item != null && element.Item.IsCraftedByPlayer)
            {
                // Central guard: a forged piece is never sold (vanilla deletes it from the town's stock daily).
                SuiteLog.Trace("not sold: " + Describe(element) + " is player-forged");
                return false;
            }

            MobileParty party = leader.PartyBelongedTo;
            if (!InStock(RosterOf(leader), element))
            {
                SuiteLog.Warn("cannot sell " + Describe(element) + " - not in " + leader.Name + "'s "
                    + (TradesDirectly(leader) ? "transit roster" : "party roster"));
                return false;
            }

            // A town cannot pay out gold it does not have; vanilla would hand the leader the full price anyway
            // and clamp the town at 0, creating gold from nothing. Keep the item instead.
            int offered = CurrentSellPrice(settlement, leader, element);
            if (TownGold(settlement) < offered)
            {
                SuiteLog.Warn("cannot sell " + Describe(element) + " - " + settlement.Name + " holds "
                    + TownGold(settlement) + " gold, the price is " + offered);
                return false;
            }

            Hero player = Hero.MainHero;
            int leaderBefore = leader.Gold;
            int playerBefore = player.Gold;

            if (TradesDirectly(leader))
            {
                return SellDirect(settlement, player, element, offered, out received);
            }

            try
            {
                // Seller first: the leader's party sells to the town.
                SellItemsAction.Apply(party.Party, settlement.Party, new ItemRosterElement(element, 1), 1, settlement);
            }
            finally
            {
                Reconcile(leader, leaderBefore, PlayerReserve.Current(), "sell " + element.Item.StringId);
            }

            received = player.Gold - playerBefore;
            SuiteLog.Trace("sold " + Describe(element) + " to the town (player received " + received + ")");
            return true;
        }

        /// <summary>
        /// Direct purchase against the town (governor or main-party companion): the player pays, the unit moves from the town's stock into the
        /// scratch roster, and the town books the vanilla trade tax like <c>SellItemsAction</c> does when a party
        /// buys from a settlement. All steps are undone if a later one throws; the gold delta is re-read and logged.
        /// </summary>
        private static bool BuyDirect(Settlement settlement, Hero player, EquipmentElement element, int price, out int paid, out string failure)
        {
            paid = 0;
            failure = null;
            int before = player.Gold;
            Town town = settlement.Town;
            bool goldPaid = false;
            bool taken = false;
            bool added = false;
            int tax = 0;
            bool taxBooked = false;
            int commission = 0;
            try
            {
                GiveGoldAction.ApplyForCharacterToSettlement(player, settlement, price, true);
                goldPaid = true;
                settlement.ItemRoster.AddToCounts(element, -1);
                taken = true;
                VisitTransit.AddToCounts(element, 1);
                added = true;

                tax = MBRandom.RoundRandomized(price * Campaign.Current.Models.SettlementTaxModel.GetTownTaxRatio(town));
                settlement.SettlementComponent.ChangeGold(-tax);
                taxBooked = true;
                commission = (int)Campaign.Current.Models.SettlementTaxModel.GetTownCommissionChangeBasedOnSecurity(town, tax);
                town.TradeTaxAccumulated += commission;
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("direct buy " + Describe(element), ex);
                TryUndo(() => { if (taxBooked) { settlement.SettlementComponent.ChangeGold(tax); } });
                TryUndo(() => { if (added) { VisitTransit.AddToCounts(element, -1); } });
                TryUndo(() => { if (taken) { settlement.ItemRoster.AddToCounts(element, 1); } });
                TryUndo(() => { if (goldPaid) { GiveGoldAction.ApplyForSettlementToCharacter(settlement, player, price, true); } });
                paid = before - player.Gold;
                failure = "direct purchase of " + element.Item.StringId + " failed and was reversed (player gold delta " + paid + ")";
                if (paid != 0)
                {
                    SuiteLog.Warn("    direct buy reversal left a player gold delta of " + paid);
                }

                return false;
            }

            paid = before - player.Gold;
            SuiteLog.Detail("direct bought " + Describe(element) + " for " + price + " (player paid " + paid + ", tax " + tax + ")");
            return true;
        }

        /// <summary>
        /// Direct sale to the town (governor or main-party companion): the unit moves from the scratch roster into the town's stock and the town
        /// pays the player. If the payment step throws before any gold moved, the unit is taken back.
        /// </summary>
        private static bool SellDirect(Settlement settlement, Hero player, EquipmentElement element, int offered, out int received)
        {
            received = 0;
            int before = player.Gold;
            VisitTransit.AddToCounts(element, -1);
            settlement.ItemRoster.AddToCounts(element, 1);
            try
            {
                GiveGoldAction.ApplyForSettlementToCharacter(settlement, player, offered, true);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("direct sell " + Describe(element), ex);
                received = player.Gold - before;
                if (received == 0)
                {
                    TryUndo(() => settlement.ItemRoster.AddToCounts(element, -1));
                    TryUndo(() => VisitTransit.AddToCounts(element, 1));
                    return false;
                }

                SuiteLog.Warn("    direct sell: gold already moved (" + received + "), keeping the sale");
                return true;
            }

            received = player.Gold - before;
            SuiteLog.Detail("direct sold " + Describe(element) + " to the town (player received " + received + ")");
            return true;
        }

        private static void TryUndo(System.Action undo)
        {
            try
            {
                undo();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("direct trade reversal", ex);
            }
        }

        /// <summary>
        /// Safety net after a fault: returns any gold the leader holds above <paramref name="target"/> to the
        /// player, and tops up a shortfall from the player only if that keeps the player at or above
        /// <paramref name="playerReserve"/>; otherwise the shortfall is logged.
        /// </summary>
        public static void RestoreLeaderGold(Hero leader, int target, int playerReserve)
        {
            int drift = leader.Gold - target;
            if (drift > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(leader, Hero.MainHero, drift, true);
            }
            else if (drift < 0)
            {
                int shortfall = -drift;
                if (Hero.MainHero.Gold - shortfall >= playerReserve)
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, leader, shortfall, true);
                }
                else
                {
                    SuiteLog.Warn("leader is " + shortfall + " gold short and the reserve of " + playerReserve + " forbids a top-up");
                }
            }

            if (leader.Gold != target)
            {
                SuiteLog.Warn("leader gold " + leader.Gold + " after restore, expected " + target);
            }
        }

        /// <summary>
        /// Puts the leader's gold back to <paramref name="target"/>: surplus goes to the player, a shortfall
        /// is topped up from the player. Gold transfers clamp silently, so the result is re-read and logged.
        /// </summary>
        private static void Reconcile(Hero leader, int target, int playerReserve, string what)
        {
            int drift = leader.Gold - target;
            if (drift > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(leader, Hero.MainHero, drift, true);
            }
            else if (drift < 0)
            {
                int shortfall = -drift;
                if (Hero.MainHero.Gold - shortfall >= playerReserve)
                {
                    SuiteLog.Warn("    " + what + ": leader paid " + shortfall + " more than pre-funded - topping up from the player");
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, leader, shortfall, true);
                }
                else
                {
                    SuiteLog.Warn("    " + what + ": leader is " + shortfall + " gold short and the reserve of " + playerReserve + " forbids a top-up");
                }
            }

            if (leader.Gold != target)
            {
                SuiteLog.Warn("    " + what + ": leader gold " + leader.Gold + " after reconcile, expected " + target);
            }
        }

        private static WornItem ToWorn(Town town, MobileParty party, EquipmentElement worn, Func<double, double> factorRule)
        {
            return new WornItem(ItemViewMapper.ToView(worn, factorRule),
                ReplacedGearRule.ResaleValue(worn.Item.IsCraftedByPlayer, town.GetItemPrice(worn, party, true)));
        }

        /// <summary>Armor, weapons, ammo, shields, riding mounts and harness; no trade goods, pack animals or livestock.</summary>
        internal static bool IsEquipment(ItemObject item)
        {
            if (item == null || ItemViewMapper.CategoryOf(item) == ItemCategory.Other)
            {
                return false;
            }

            return item.ItemType != ItemObject.ItemTypeEnum.Horse
                || (item.HorseComponent != null && item.HorseComponent.IsMount);
        }

        internal static string Describe(EquipmentElement element)
        {
            if (element.Item == null)
            {
                return "(empty)";
            }

            return element.ItemModifier != null
                ? element.Item.StringId + " [" + element.ItemModifier.StringId + "]"
                : element.Item.StringId;
        }
    }
}
