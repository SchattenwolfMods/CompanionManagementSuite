using System;
using System.Collections.Generic;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Persistence;
using TaleWorlds.CampaignSystem;

namespace CompanionSuite.Integration
{
    /// <summary>A screen that re-reads a hero's setup or allowance when it changes elsewhere.</summary>
    internal interface ISetupChangeListener
    {
        void OnSetupChanged(Hero hero);
    }

    /// <summary>
    /// Reads and writes the per-hero setup the roster screen and the Muster window both edit: combat role
    /// (archetype), development automation level and the one-step "Autonomous" mode. The stored
    /// <see cref="CompanionProfile"/> and allowance account are the only state; this service keeps none, so
    /// every screen shows the same values.
    /// </summary>
    public sealed class LeaderSetupService
    {
        /// <summary>The archetypes a player may pin (same list as the roster role editor).</summary>
        public static readonly CombatArchetype[] AssignableArchetypes =
        {
            CombatArchetype.Infantry,
            CombatArchetype.Bow,
            CombatArchetype.Crossbow,
            CombatArchetype.Cavalry,
            CombatArchetype.HorseArcher,
            CombatArchetype.Skirmisher,
            CombatArchetype.MountedSkirmisher,
        };

        private readonly CompanionSuiteBehavior _behavior;
        private readonly AllowanceService _allowance;

        public LeaderSetupService(CompanionSuiteBehavior behavior, AllowanceService allowance)
        {
            _behavior = behavior;
            _allowance = allowance;
        }

        private static readonly object ListenersLock = new object();
        private static readonly List<WeakReference<ISetupChangeListener>> Listeners = new List<WeakReference<ISetupChangeListener>>();

        /// <summary>
        /// Subscribes a screen to setup/allowance changes. Held weakly: vanilla may drop a view model without
        /// finalizing it, and a strong static reference would then keep it (and its party and hero) alive forever.
        /// </summary>
        internal static void Register(ISetupChangeListener listener)
        {
            if (listener == null)
            {
                return;
            }

            lock (ListenersLock)
            {
                Listeners.Add(new WeakReference<ISetupChangeListener>(listener));
            }
        }

        internal static void Unregister(ISetupChangeListener listener)
        {
            lock (ListenersLock)
            {
                Listeners.RemoveAll(reference =>
                {
                    ISetupChangeListener target;
                    return !reference.TryGetTarget(out target) || ReferenceEquals(target, listener);
                });
            }
        }

        /// <summary>
        /// Tells every open screen that the hero's setup or allowance changed, so a second screen showing the same
        /// hero can refresh. Raised on the game thread; one failing listener does not stop the others.
        /// </summary>
        public static void NotifyChanged(Hero hero)
        {
            List<ISetupChangeListener> live = new List<ISetupChangeListener>();
            lock (ListenersLock)
            {
                Listeners.RemoveAll(reference =>
                {
                    ISetupChangeListener target;
                    if (!reference.TryGetTarget(out target))
                    {
                        return true;
                    }

                    live.Add(target);
                    return false;
                });
            }

            foreach (ISetupChangeListener listener in live)
            {
                try
                {
                    listener.OnSetupChanged(hero);
                }
                catch (Exception ex)
                {
                    SuiteLog.Error("setup: change notification", ex);
                    SuiteLog.Count("setup", ProofOutcome.Failed);
                }
            }
        }

        /// <summary>Archetype and development can be set for any hero the suite manages; development never for the player.</summary>
        public bool CanSetup(Hero hero)
        {
            return HeroEligibility.IsManageable(hero) && DevelopmentService.CanDevelop(hero);
        }

        /// <summary>
        /// The archetype in force now, and whether the player pinned it (false = follows the suggestion). With nothing
        /// stored yet the suggestion is shown, like development applies it.
        /// </summary>
        public CombatArchetype GetArchetype(Hero hero, out bool pinned)
        {
            CompanionProfile profile = _behavior.GetProfile(hero);
            pinned = profile.ArchetypeSource == ValueSource.ManualOverride;
            if (profile.Archetype != CombatArchetype.Undefined)
            {
                return profile.Archetype;
            }

            return _behavior.SuggestArchetype(hero).Archetype;
        }

        /// <summary>
        /// Pins an archetype; null drops the pin and re-applies the suggestion (as the roster role editor does). False when it failed.
        /// The one funnel for every player role write: after the role is stored, <see cref="RoleMountService"/> moves the horse
        /// for a foot or mounted role (T-0705). Role editing is open to any manageable hero, the player included.
        /// </summary>
        public bool SetArchetype(Hero hero, CombatArchetype? archetype, RoleMountTrigger trigger)
        {
            RoleMountMove move;
            return SetArchetype(hero, archetype, trigger, out move);
        }

        /// <summary>As above; <paramref name="move"/> tells whether a horse or harness moved to or from the party inventory.</summary>
        public bool SetArchetype(Hero hero, CombatArchetype? archetype, RoleMountTrigger trigger, out RoleMountMove move)
        {
            move = RoleMountMove.None;
            if (!HeroEligibility.IsManageable(hero))
            {
                return false;
            }

            CombatArchetype roleBefore;
            CombatArchetype roleAfter;
            try
            {
                bool wasPinned;
                roleBefore = GetArchetype(hero, out wasPinned);
                string archetypeBefore = roleBefore + (wasPinned ? " (pinned)" : " (automatic)");
                CompanionProfile profile = _behavior.GetProfile(hero);
                if (archetype.HasValue)
                {
                    profile.SetManualArchetype(archetype.Value);
                }
                else
                {
                    profile.ResetArchetypeToAuto();
                    profile.ApplySuggestedArchetype(_behavior.SuggestArchetype(hero).Archetype);
                }

                // Read for the log before writing, so a failing read cannot follow a stored change.
                bool isPinned = profile.ArchetypeSource == ValueSource.ManualOverride;
                CombatArchetype shown = profile.Archetype != CombatArchetype.Undefined
                    ? profile.Archetype
                    : _behavior.SuggestArchetype(hero).Archetype;
                string archetypeAfter = shown + (isPinned ? " (pinned)" : " (automatic)");
                roleAfter = shown;
                _behavior.SetProfile(hero, profile);
                SuiteLog.Decision("setup", hero.Name.ToString(), "player choice", "set archetype", archetypeBefore, archetypeAfter);
                SuiteLog.Count("setup", ProofOutcome.Changed);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("setup: archetype of " + hero.Name, ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
                return false;
            }

            move = RoleMountService.ApplyRoleChange(hero, roleAfter, roleBefore, trigger);
            NotifyChanged(hero);
            return true;
        }

        public AutomationLevel GetDevelopment(Hero hero)
        {
            return _behavior.GetProfile(hero).DevelopmentAutomation;
        }

        /// <summary>Stores the development level; false when it failed.</summary>
        public bool SetDevelopment(Hero hero, AutomationLevel level)
        {
            if (!CanSetup(hero))
            {
                return false;
            }

            try
            {
                CompanionProfile profile = _behavior.GetProfile(hero);
                AutomationLevel levelBefore = profile.DevelopmentAutomation;
                profile.DevelopmentAutomation = level;
                _behavior.SetProfile(hero, profile);
                SuiteLog.Decision("setup", hero.Name.ToString(), "player choice", "set development", levelBefore.ToString(), level.ToString());
                SuiteLog.Count("setup", ProofOutcome.Changed);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("setup: development of " + hero.Name, ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
                return false;
            }

            NotifyChanged(hero);
            return true;
        }

        /// <summary>Computed, nothing stored: allowance, development Auto and self-shopping together.</summary>
        public bool IsAutonomous(Hero hero)
        {
            AllowanceAccount account;
            return _allowance != null
                && AutonomousMode.IsAvailableFor(HeroEligibility.IsOwnPartyLeader(hero))
                && _allowance.TryGetAccount(hero, out account)
                && AutonomousMode.IsOn(account.Percent, account.Unlimited, GetDevelopment(hero), account.ShopsOnOwn);
        }

        /// <summary>True when development is Auto but the global irreversible-automation switch is off (Auto then does not act).</summary>
        public bool ShowGlobalSwitchHint(Hero hero)
        {
            return AutonomousMode.ShowGlobalSwitchHint(GetDevelopment(hero), DevelopmentService.AllowIrreversibleAutomation);
        }

        /// <summary>
        /// Applies the Autonomous toggle. Needs an own-party leader (non-leaders have no percent allowance, the equipment pool pays them) and, for ON, the
        /// allowance master switch; false if the hero cannot take it, no allowance amount results, or writing failed
        /// (then the previous account and profile are put back). Turning off never touches the allowance amount or balance.
        /// Non-interactive: the confirmation for the irreversible Auto level is the caller's (the UI's) job.
        /// </summary>
        public bool SetAutonomous(Hero hero, bool on)
        {
            if (_allowance == null || !CanSetup(hero) || !_allowance.IsEligible(hero)
                || !AutonomousMode.IsAvailableFor(HeroEligibility.IsOwnPartyLeader(hero)))
            {
                return false;
            }

            if (on && !AllowanceSettings.Current.Enabled)
            {
                return false;
            }

            AllowanceAccount previousAccount = null;
            AutomationLevel? previousLevel = null;
            bool hadAccount = false;
            bool accountWritten = false;
            try
            {
                // Compute everything first; nothing is written until the whole change is known.
                hadAccount = _allowance.TryGetAccount(hero, out AllowanceAccount stored);
                if (!on && !hadAccount)
                {
                    // Autonomous needs an account, so without one it is already off: write nothing (OFF never creates an account).
                    return true;
                }

                AllowanceAccount account = hadAccount
                    ? stored
                    : new AllowanceAccount(AllowanceSettings.Current.DefaultPercent, false, 0, true);
                previousAccount = new AllowanceAccount(account.Percent, account.Unlimited, account.Balance, account.ShopsOnOwn);

                AutonomousChange change = on
                    ? AutonomousMode.TurnOn(account.Percent, account.Unlimited, AllowanceSettings.Current.AutonomousDefaultPercent)
                    : AutonomousMode.TurnOff();
                if (change == null)
                {
                    return false;
                }

                CompanionProfile profile = _behavior.GetProfile(hero);
                previousLevel = profile.DevelopmentAutomation;

                if (change.Percent.HasValue)
                {
                    account.SetPercent(change.Percent.Value);
                }

                account.SetShopsOnOwn(change.ShopsOnOwn);
                profile.DevelopmentAutomation = change.Development;

                _allowance.Save(hero, account);
                accountWritten = true;
                _behavior.SetProfile(hero, profile);
                SuiteLog.Decision("setup", hero.Name.ToString(), "player choice", "set autonomous " + (on ? "on" : "off"),
                    "weekly " + (previousAccount.Unlimited ? "unlimited" : previousAccount.Percent.ToString())
                        + ", shops " + previousAccount.ShopsOnOwn + ", development " + previousLevel,
                    "weekly " + (account.Unlimited ? "unlimited" : account.Percent.ToString())
                        + ", shops " + account.ShopsOnOwn + ", development " + profile.DevelopmentAutomation);
                SuiteLog.Count("setup", ProofOutcome.Changed);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("setup: autonomous of " + hero.Name, ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
                RestoreAfterFailure(hero, hadAccount, previousAccount, accountWritten, previousLevel);
                return false;
            }

            NotifyChanged(hero);
            return true;
        }

        /// <summary>Best effort: puts the account and the development level back to what they were before a failed write.</summary>
        private void RestoreAfterFailure(Hero hero, bool hadAccount, AllowanceAccount previousAccount, bool accountWritten, AutomationLevel? previousLevel)
        {
            try
            {
                if (accountWritten)
                {
                    if (hadAccount)
                    {
                        _allowance.Save(hero, previousAccount);
                    }
                    else
                    {
                        _allowance.RemoveAccount(hero);
                    }
                }

                if (previousLevel.HasValue)
                {
                    CompanionProfile profile = _behavior.GetProfile(hero);
                    if (profile.DevelopmentAutomation != previousLevel.Value)
                    {
                        profile.DevelopmentAutomation = previousLevel.Value;
                        _behavior.SetProfile(hero, profile);
                    }
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("setup: restore after a failed autonomous change of " + hero.Name, ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
            }
        }
    }
}
