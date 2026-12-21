using System.Globalization;
using CompanionSuite.Core;

namespace CompanionSuite.Equip
{
    /// <summary>Proof-log text of the role-mount move. Pure formatting; the caller passes it to SuiteLog.</summary>
    public static class RoleMountText
    {
        public static string TriggerName(RoleMountTrigger trigger)
        {
            switch (trigger)
            {
                case RoleMountTrigger.PlayerDetail: return "player-detail";
                case RoleMountTrigger.PlayerMuster: return "player-muster";
                case RoleMountTrigger.PlayerMusterStep: return "player-muster-step";
                case RoleMountTrigger.PlayerLegacy: return "player-legacy";
                case RoleMountTrigger.PlayerAutomatic: return "player-automatic";
                case RoleMountTrigger.PassiveDrift: return "passive-drift";
                default: return "daily-pass";
            }
        }

        public static string RosterName(RoleMountRoster roster)
        {
            switch (roster)
            {
                case RoleMountRoster.Main: return "party inventory (main)";
                case RoleMountRoster.OwnParty: return "party inventory (own party)";
                default: return "no roster";
            }
        }

        public static string ReasonText(RoleMountSkipReason reason)
        {
            switch (reason)
            {
                case RoleMountSkipReason.NotATrigger: return "not a player role change";
                case RoleMountSkipReason.NoRole: return "no role set";
                case RoleMountSkipReason.McmOff: return "MCM toggle off";
                case RoleMountSkipReason.PlayerGearOff: return "player gear switch off";
                case RoleMountSkipReason.InBattle: return "battle in progress";
                case RoleMountSkipReason.InMission: return "mission running (scene)";
                case RoleMountSkipReason.NoParty: return "no party (governor or settlement hero)";
                case RoleMountSkipReason.NoRoster: return "foreign, caravan or garrison party";
                case RoleMountSkipReason.QuestItem: return "horse or harness is a quest item";
                case RoleMountSkipReason.NothingWorn: return "no horse worn";
                case RoleMountSkipReason.AlreadyMounted: return "horse already worn";
                case RoleMountSkipReason.NoUsableHorse: return "no usable horse in roster";
                case RoleMountSkipReason.OwnPartySellsHorses: return "own party would sell a stored horse in town";
                default: return "none";
            }
        }

        /// <summary>Inputs column: <c>role Infantry (was Cavalry), trigger player-detail, spare horses 2</c>.</summary>
        public static string Inputs(RoleMountFacts facts, RoleMountDecision decision)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "role {0} (was {1}), trigger {2}, spare horses {3}",
                facts.NewRole,
                facts.OldRole,
                TriggerName(facts.Trigger),
                decision.SpareHorses);
        }

        /// <summary>Decision column: <c>unequip HorseHarness, Horse</c>, <c>equip Horse, HorseHarness</c> or <c>skip: reason</c>.</summary>
        public static string DecisionText(RoleMountDecision decision)
        {
            switch (decision.Action)
            {
                case RoleMountAction.Remove:
                    return "unequip " + (decision.RemoveHarness ? "HorseHarness" : string.Empty)
                        + (decision.RemoveHarness && decision.RemoveHorse ? ", " : string.Empty)
                        + (decision.RemoveHorse ? "Horse" : string.Empty);
                case RoleMountAction.Equip:
                    return "equip Horse" + (decision.Harness != null ? ", HorseHarness" : string.Empty);
                default:
                    return "skip: " + ReasonText(decision.Reason);
            }
        }

        /// <summary>One-line skip text: <c>skip role-mount Name: reason (roster)</c>.</summary>
        public static string SkipLine(string hero, RoleMountDecision decision)
        {
            string line = "skip role-mount " + hero + ": " + ReasonText(decision.Reason);
            return decision.Roster == RoleMountRoster.None ? line : line + " in " + RosterName(decision.Roster);
        }
    }
}
