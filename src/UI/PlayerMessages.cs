using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Shopping;
using CompanionSuite.Trips;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI
{
    /// <summary>Uniform player-facing info messages, so they can be muted from one place.</summary>
    public static class PlayerMessages
    {
        public static void Info(TextObject text, bool enabled)
        {
            if (!enabled || text == null)
            {
                return;
            }

            InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Colors.Green));
        }

        /// <summary>Weekly payday line; silent when nobody received anything.</summary>
        public static void AllowancePayday(PaydayResult result, bool enabled)
        {
            if (result.Recipients <= 0)
            {
                return;
            }

            var text = new TextObject("{=CMS_Allowance_Payday}Allowance day: {TOTAL} gold set aside for {COUNT} hero(es).");
            text.SetTextVariable("TOTAL", result.TotalCredited);
            text.SetTextVariable("COUNT", result.Recipients);
            Info(text, enabled);
        }

        /// <summary>
        /// A party leader shopped. <paramref name="bought"/> are market purchases, <paramref name="fromLoot"/> items
        /// taken from the party's own loot; either may be empty. Unlimited accounts have no remaining amount to show.
        /// </summary>
        public static void LeaderPurchase(
            string leader, string bought, string fromLoot, string town, int netCost, int remainingBudget, bool unlimited, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(bought))
            {
                TextObject text;
                if (netCost > 0)
                {
                    text = new TextObject("{=CMS_Shopping_Purchase}{LEADER} bought {ITEMS} in {TOWN} for {COST} gold net.");
                    text.SetTextVariable("COST", netCost);
                }
                else if (netCost == 0)
                {
                    text = new TextObject("{=CMS_Shopping_PurchaseEven}{LEADER} bought {ITEMS} in {TOWN} at no net cost.");
                }
                else
                {
                    text = new TextObject("{=CMS_Shopping_PurchaseGain}{LEADER} bought {ITEMS} in {TOWN} and came out {GAIN} gold ahead after selling old gear.");
                    text.SetTextVariable("GAIN", -netCost);
                }

                text.SetTextVariable("LEADER", leader);
                text.SetTextVariable("ITEMS", bought);
                text.SetTextVariable("TOWN", town);
                parts.Add(text.ToString());
            }

            if (!string.IsNullOrEmpty(fromLoot))
            {
                var text = new TextObject(string.IsNullOrEmpty(bought)
                    ? "{=CMS_Shopping_Loot}{LEADER} equipped {ITEMS} from loot in {TOWN}."
                    : "{=CMS_Shopping_LootAlso}Equipped {ITEMS} from loot.");
                text.SetTextVariable("LEADER", leader);
                text.SetTextVariable("ITEMS", fromLoot);
                text.SetTextVariable("TOWN", town);
                parts.Add(text.ToString());
                if (string.IsNullOrEmpty(bought) && netCost < 0)
                {
                    var gain = new TextObject("{=CMS_Shopping_ResaleGain}Selling old gear brought {GAIN} gold.");
                    gain.SetTextVariable("GAIN", -netCost);
                    parts.Add(gain.ToString());
                }
            }

            if (unlimited)
            {
                parts.Add(new TextObject("{=CMS_Allowance_RemainingUnlimited}Allowance: unlimited.").ToString());
            }
            else
            {
                var remaining = new TextObject("{=CMS_Allowance_Remaining}Remaining allowance: {BUDGET} gold.");
                remaining.SetTextVariable("BUDGET", remainingBudget);
                parts.Add(remaining.ToString());
            }

            InformationManager.DisplayMessage(new InformationMessage(string.Join(" ", parts), Colors.Green));
        }

        /// <summary>
        /// The one chat line of a main-party town visit (D19): who bought what for how much net, plus the slots companions
        /// took from the inventory. Silent when nothing changed or when muted. Returns whether a line was shown.
        /// </summary>
        public static bool MainPartyVisit(string town, MainPartyVisitLine line, bool enabled)
        {
            if (!enabled || line == null || line.Kind == MainPartyLineKind.None)
            {
                return false;
            }

            var inventory = new List<string>();
            foreach (KeyValuePair<string, int> entry in line.InventoryEntries)
            {
                TextObject slots = entry.Value == 1
                    ? new TextObject("{=CMS_Auto_DailyEntryOne}{NAME} (1 slot)")
                    : new TextObject("{=CMS_Auto_DailyEntryMany}{NAME} ({COUNT} slots)")
                        .SetTextVariable("COUNT", entry.Value);
                inventory.Add(slots.SetTextVariable("NAME", entry.Key).ToString());
            }

            TextObject text;
            if (line.Kind == MainPartyLineKind.EventsOnly)
            {
                text = new TextObject("{=CMS_Shopping_VisitEventsOnly}Companion Suite: shopping in {TOWN}:");
            }
            else if (line.Kind == MainPartyLineKind.InventoryOnly)
            {
                text = new TextObject("{=CMS_Shopping_VisitInventoryOnly}Companion Suite: in {TOWN}, companions took better gear from your inventory: {LIST}.")
                    .SetTextVariable("LIST", string.Join(", ", inventory));
            }
            else
            {
                if (line.NetCost > 0)
                {
                    text = new TextObject("{=CMS_Shopping_VisitCost}Companion Suite: companions shopped in {TOWN} for {COST} gold net: {LIST}.")
                        .SetTextVariable("COST", line.NetCost);
                }
                else if (line.NetCost == 0)
                {
                    text = new TextObject("{=CMS_Shopping_VisitEven}Companion Suite: companions shopped in {TOWN} at no net cost: {LIST}.");
                }
                else
                {
                    text = new TextObject("{=CMS_Shopping_VisitGain}Companion Suite: companions shopped in {TOWN} and came out {GAIN} gold ahead: {LIST}.")
                        .SetTextVariable("GAIN", -line.NetCost);
                }

                text.SetTextVariable("LIST", line.Shoppers);
            }

            text.SetTextVariable("TOWN", town ?? string.Empty);
            string message = text.ToString();
            if (inventory.Count > 0 && line.Kind == MainPartyLineKind.Shopped)
            {
                message += " " + new TextObject("{=CMS_Shopping_VisitFromInventory}From your inventory: {LIST}.")
                    .SetTextVariable("LIST", string.Join(", ", inventory)).ToString();
            }

            if (line.MovedToInventory > 0)
            {
                message += " " + new TextObject("{=CMS_Shopping_VisitMoved}The town could not pay for {COUNT} item(s); they are now in your inventory.")
                    .SetTextVariable("COUNT", line.MovedToInventory).ToString();
            }

            if (line.ErrorWithGold)
            {
                message += " " + (line.ErrorNetCost > 0
                    ? new TextObject("{=CMS_Shopping_VisitError}An error interrupted the shopping; {COST} gold net was spent.")
                        .SetTextVariable("COST", line.ErrorNetCost)
                    : new TextObject("{=CMS_Shopping_VisitErrorNoAmount}An error interrupted the shopping.")).ToString();
            }

            InformationManager.DisplayMessage(new InformationMessage(message, Colors.Green));
            return true;
        }

        /// <summary>A party leader stopped shopping because the player's gold would fall below the minimum reserve (D1).</summary>
        public static void LeaderShoppingStopped(string leader, string town, int reserve, bool enabled)
        {
            var text = new TextObject("{=CMS_Shopping_Stopped}{LEADER} stopped shopping in {TOWN}: your gold would fall below the reserve of {RESERVE}.");
            text.SetTextVariable("LEADER", leader);
            text.SetTextVariable("TOWN", town);
            text.SetTextVariable("RESERVE", reserve);
            Info(text, enabled);
        }

        /// <summary>One short note when a shopping visit hit an error after gold had already moved.</summary>
        public static void LeaderShoppingFailed(string leader, string town, int netCost, bool enabled)
        {
            var text = new TextObject("{=CMS_Shopping_ShopFailed}{LEADER}'s shopping in {TOWN} was interrupted by an error; {COST} gold net was booked against the allowance.");
            text.SetTextVariable("LEADER", leader);
            text.SetTextVariable("TOWN", town);
            text.SetTextVariable("COST", netCost);
            Info(text, enabled);
        }

        /// <summary>A leader's party set out for a town to shop (manual order or automatic trip).</summary>
        public static void TripStarted(string leader, string town, bool enabled)
        {
            var text = new TextObject("{=CMS_Trip_Started}{LEADER} is heading to {TOWN} to go shopping.");
            text.SetTextVariable("LEADER", leader);
            text.SetTextVariable("TOWN", town);
            Info(text, enabled);
        }

        /// <summary>A plan-managed party set out for a town of its plan culture to recruit (automatic recruitment trip).</summary>
        public static void TripStartedRecruit(string leader, string town, bool enabled)
        {
            var text = new TextObject("{=CMS_Trip_StartedRecruit}{LEADER} is heading to {TOWN} to recruit troops.");
            text.SetTextVariable("LEADER", leader);
            text.SetTextVariable("TOWN", town);
            Info(text, enabled);
        }

        /// <summary>A trip ended early; the leader's party is back under normal AI control.</summary>
        public static void TripCancelled(string leader, TripCancelReason reason, TripPurpose purpose, bool enabled)
        {
            var text = purpose == TripPurpose.Recruitment
                ? new TextObject("{=CMS_Trip_CancelledRecruit}{LEADER}'s recruitment trip was cancelled: {REASON}.")
                : new TextObject("{=CMS_Trip_Cancelled}{LEADER}'s shopping trip was cancelled: {REASON}.");
            text.SetTextVariable("LEADER", leader);
            text.SetTextVariable("REASON", TripReasonText(reason));
            Info(text, enabled);
        }

        /// <summary>The player-visible text for a refused trip order; <paramref name="town"/> is only used for NoRoute.</summary>
        public static TextObject TripRefusalText(TripRefusal refusal, string town)
        {
            switch (refusal)
            {
                case TripRefusal.AllowanceOff:
                    return new TextObject("{=CMS_Trip_RefusalAllowanceOff}the allowance feature is switched off");
                case TripRefusal.NotLeader:
                    return new TextObject("{=CMS_Trip_RefusalNotLeader}not the leader of an own party of the clan");
                case TripRefusal.InMainParty:
                    return new TextObject("{=CMS_Trip_RefusalInMainParty}travels with the main party");
                case TripRefusal.NoAccount:
                    return new TextObject("{=CMS_Trip_RefusalNoAccount}there is no allowance for this leader");
                case TripRefusal.ShoppingOff:
                    return new TextObject("{=CMS_Trip_RefusalShoppingOff}shopping on their own is switched off");
                case TripRefusal.AlreadyOnTrip:
                    return new TextObject("{=CMS_Trip_RefusalAlreadyOnTrip}already on a shopping trip");
                case TripRefusal.InArmy:
                    return new TextObject("{=CMS_Trip_RefusalInArmy}the party is in an army");
                case TripRefusal.InBattle:
                    return new TextObject("{=CMS_Trip_RefusalInBattle}the party is in a battle");
                case TripRefusal.InSiege:
                    return new TextObject("{=CMS_Trip_RefusalInSiege}the party is in a siege");
                case TripRefusal.NoTown:
                    return new TextObject("{=CMS_Trip_RefusalNoTown}no friendly town with a market is reachable");
                case TripRefusal.NoRoute:
                    return new TextObject("{=CMS_Trip_RefusalNoRoute}there is no route to {TOWN}")
                        .SetTextVariable("TOWN", town ?? string.Empty);
                default:
                    return new TextObject("{=CMS_Trip_RefusalError}something went wrong");
            }
        }

        private static TextObject TripReasonText(TripCancelReason reason)
        {
            switch (reason)
            {
                case TripCancelReason.Army:
                    return new TextObject("{=CMS_Trip_ReasonArmy}the party joined an army");
                case TripCancelReason.Battle:
                    return new TextObject("{=CMS_Trip_ReasonBattle}the party is in a battle");
                case TripCancelReason.Siege:
                    return new TextObject("{=CMS_Trip_ReasonSiege}the party is in a siege");
                case TripCancelReason.War:
                    return new TextObject("{=CMS_Trip_ReasonWar}the town turned hostile");
                case TripCancelReason.TownBesieged:
                    return new TextObject("{=CMS_Trip_ReasonBesieged}the town is under siege");
                case TripCancelReason.Timeout:
                    return new TextObject("{=CMS_Trip_ReasonTimeout}the trip took too long");
                case TripCancelReason.TargetLost:
                    return new TextObject("{=CMS_Trip_ReasonLost}the town is no longer available");
                case TripCancelReason.LeaderLost:
                    return new TextObject("{=CMS_Trip_ReasonLeaderLost}the leader no longer leads the party");
                case TripCancelReason.Manual:
                    return new TextObject("{=CMS_Trip_ReasonManual}cancelled by order");
                default:
                    return new TextObject("{=CMS_Trip_ReasonOther}unknown reason");
            }
        }
    }
}
