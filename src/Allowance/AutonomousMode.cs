using System;
using CompanionSuite.Core;

namespace CompanionSuite.Allowance
{
    /// <summary>What the "Autonomous" toggle writes; a null <see cref="Percent"/> leaves the allowance untouched.</summary>
    public sealed class AutonomousChange
    {
        public AutonomousChange(int? weeklyAmount, AutomationLevel development, bool shopsOnOwn)
        {
            Percent = weeklyAmount;
            Development = development;
            ShopsOnOwn = shopsOnOwn;
        }

        public int? Percent { get; }

        public AutomationLevel Development { get; }

        public bool ShopsOnOwn { get; }
    }

    /// <summary>
    /// Decision logic of the one-step "Autonomous" toggle (allowance + development Auto + self-shopping together).
    /// The state is computed from the stored values, so nothing extra is saved. Engine-free.
    /// </summary>
    public static class AutonomousMode
    {
        /// <summary>Only own-party leaders can be Autonomous: a non-leader has no percent allowance (the pool pays it), so the state could never read as on.</summary>
        public static bool IsAvailableFor(bool isOwnPartyLeader)
        {
            return isOwnPartyLeader;
        }

        /// <summary>The development level OFF returns to: the non-irreversible default of a profile.</summary>
        public const AutomationLevel OffDevelopmentLevel = AutomationLevel.Off;

        /// <summary>On when the leader has an allowance (weekly amount or unlimited), development is Auto and they shop on their own.</summary>
        public static bool IsOn(int weeklyAmount, bool unlimited, AutomationLevel development, bool shopsOnOwn)
        {
            return (weeklyAmount > 0 || unlimited) && development == AutomationLevel.Auto && shopsOnOwn;
        }

        /// <summary>
        /// ON: keeps an amount the player already set, otherwise takes <paramref name="defaultWeeklyAmount"/>
        /// (clamped to the account maximum); development Auto; self-shopping on. Null when that leaves no allowance
        /// (amount 0 and not unlimited): the caller then changes nothing, because the state could never read as on.
        /// </summary>
        public static AutonomousChange TurnOn(int currentWeeklyAmount, bool unlimited, int defaultWeeklyAmount)
        {
            int amount = currentWeeklyAmount;
            if (amount <= 0 && !unlimited)
            {
                amount = Math.Max(0, Math.Min(defaultWeeklyAmount, AllowanceAccount.MaxPercent));
                if (amount <= 0)
                {
                    return null;
                }
            }

            return new AutonomousChange(amount, AutomationLevel.Auto, true);
        }

        /// <summary>OFF: development back to the default level, self-shopping off; allowance amount and balance are not touched.</summary>
        public static AutonomousChange TurnOff()
        {
            return new AutonomousChange(null, OffDevelopmentLevel, false);
        }

        /// <summary>Auto only acts while the global irreversible-automation switch is on; the toggle then shows a hint.</summary>
        public static bool ShowGlobalSwitchHint(AutomationLevel development, bool globalSwitchOn)
        {
            return development == AutomationLevel.Auto && !globalSwitchOn;
        }
    }
}
