using System.Collections.Generic;
using System.Reflection;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// Slice G1+G5: the one-step "Autonomous" toggle and the archetype / development setup row. Proven through the
    /// service (ON: allowance default or kept amount, development Auto, self-shopping on; OFF: balance and amount
    /// untouched, development Off, shopping off, player gold never moved), through the live Muster window VM
    /// (steppers and the toggle write the same stored profile/account the roster screen reads) and through the
    /// global-switch hint. Global settings, account, profile and party are put back in the finally; nothing is saved.
    /// </summary>
    public sealed class AutonomousSetupScenario : IScenario
    {
        private const int ScreenWaitTicks = 60;
        private const int CloseWaitTicks = 20;
        private const int KeptWeekly = 12;
        private const int Balance = 700;
        private const int DefaultWeekly = 5;

        public string Id => "companion.autonomous-setup";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService allowance = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            bool wired = allowance != null && parties != null && setup != null && behavior != null;
            ctx.Check("setup.services", wired, "AllowanceService, ClanPartyService, LeaderSetupService available",
                wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "A");
            if (!CompanionFixture.CheckJoined(ctx, leader, "A"))
            {
                yield break;
            }

            // Remember every global the scenario changes.
            AllowanceSettings settings = AllowanceSettings.Current;
            bool oldEnabled = settings.Enabled;
            int oldDefaultWeekly = settings.DefaultPercent;
            int oldAutonomousDefault = settings.AutonomousDefaultPercent;
            bool oldIrreversible = DevelopmentService.AllowIrreversibleAutomation;

            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            try
            {
                yield return ScenarioStep.Ticks(1);

                MobileParty party = leader.PartyBelongedTo;
                bool eligible = HeroEligibility.IsOwnPartyLeader(leader) && party != null && party != MobileParty.MainParty;
                ctx.Check("setup.eligible", eligible, "leader leads an own party (not the main party)", eligible.ToString());
                bool canSetup = setup.CanSetup(leader);
                ctx.Check("setup.can-setup", canSetup, "CanSetup(leader) true", canSetup.ToString());
                if (!eligible || !canSetup)
                {
                    yield break;
                }

                settings.Enabled = true;
                settings.DefaultPercent = 0;
                settings.AutonomousDefaultPercent = DefaultWeekly;
                DevelopmentService.AllowIrreversibleAutomation = true;

                allowance.RemoveAccount(leader);
                behavior.SetProfile(leader, new CompanionProfile { DefaultsApplied = true });
                AllowanceAccount existing;
                bool noAccount = !allowance.TryGetAccount(leader, out existing);
                ctx.Check("setup.no-account", noAccount, "leader starts without an allowance account", noAccount ? "none" : "account exists");
                ctx.Check("setup.initial-off", !setup.IsAutonomous(leader) && setup.GetDevelopment(leader) == AutomationLevel.Off,
                    "not autonomous, development Off at the start",
                    "autonomous " + setup.IsAutonomous(leader) + ", development " + setup.GetDevelopment(leader));
                if (!noAccount)
                {
                    yield break;
                }

                int gold = Hero.MainHero.Gold;

                // ---- refused: default amount 0 and no allowance -> nothing is changed (no account, development untouched).
                settings.AutonomousDefaultPercent = 0;
                bool zeroResult = setup.SetAutonomous(leader, true);
                AllowanceAccount zeroAccount;
                bool zeroHas = allowance.TryGetAccount(leader, out zeroAccount);
                ctx.Check("refused.no-amount", !zeroResult && !zeroHas && setup.GetDevelopment(leader) == AutomationLevel.Off
                    && !setup.IsAutonomous(leader),
                    "SetAutonomous(true) with default 0 and no allowance returns false and changes nothing",
                    "result " + zeroResult + ", account " + zeroHas + ", development " + setup.GetDevelopment(leader));
                settings.AutonomousDefaultPercent = DefaultWeekly;

                // ---- refused: allowance master switch off.
                settings.Enabled = false;
                bool masterResult = setup.SetAutonomous(leader, true);
                AllowanceAccount masterAccount;
                bool masterHas = allowance.TryGetAccount(leader, out masterAccount);
                ctx.Check("refused.master-switch", !masterResult && !masterHas && setup.GetDevelopment(leader) == AutomationLevel.Off,
                    "SetAutonomous(true) with the allowance master switch off returns false and changes nothing",
                    "result " + masterResult + ", account " + masterHas + ", development " + setup.GetDevelopment(leader));
                settings.Enabled = true;

                // ---- on: no account -> MCM default amount, self-shopping, development Auto.
                bool onResult = setup.SetAutonomous(leader, true);
                AllowanceAccount account;
                bool has = allowance.TryGetAccount(leader, out account);
                ctx.Check("on.applied", onResult && has && setup.IsAutonomous(leader),
                    "SetAutonomous(true) returns true, account exists, IsAutonomous true",
                    "result " + onResult + ", account " + has + ", autonomous " + setup.IsAutonomous(leader));
                if (!has)
                {
                    yield break;
                }

                ctx.Check("on.weekly-default", account.Percent == DefaultWeekly,
                    "weekly amount == autonomous default " + DefaultWeekly, account.Percent.ToString());
                ctx.Check("on.shops", account.ShopsOnOwn, "self-shopping on", account.ShopsOnOwn.ToString());
                ctx.Check("on.development-auto", setup.GetDevelopment(leader) == AutomationLevel.Auto
                    && behavior.GetProfile(leader).DevelopmentAutomation == AutomationLevel.Auto,
                    "profile development Auto (service and stored profile)", behavior.GetProfile(leader).DevelopmentAutomation.ToString());

                // ---- on keeps an existing amount.
                setup.SetAutonomous(leader, false);
                allowance.Save(leader, new AllowanceAccount(KeptWeekly, false, 0, false));
                setup.SetAutonomous(leader, true);
                allowance.TryGetAccount(leader, out account);
                ctx.Check("on.keeps-amount", account != null && account.Percent == KeptWeekly && account.ShopsOnOwn
                    && setup.IsAutonomous(leader),
                    "existing weekly " + KeptWeekly + " kept, shopping on, autonomous",
                    account == null ? "no account" : "weekly " + account.Percent + ", shops " + account.ShopsOnOwn);

                // ---- off: balance and amount stay, development Off, shopping off.
                allowance.Save(leader, new AllowanceAccount(KeptWeekly, false, Balance, true));
                bool offResult = setup.SetAutonomous(leader, false);
                allowance.TryGetAccount(leader, out account);
                ctx.Check("off.applied", offResult && account != null && !setup.IsAutonomous(leader),
                    "SetAutonomous(false) returns true, account kept, IsAutonomous false",
                    "result " + offResult + ", autonomous " + setup.IsAutonomous(leader));
                ctx.Check("off.balance-kept", account != null && account.Balance == Balance,
                    "balance still " + Balance, account == null ? "no account" : account.Balance.ToString());
                ctx.Check("off.weekly-kept", account != null && account.Percent == KeptWeekly,
                    "weekly amount still " + KeptWeekly, account == null ? "no account" : account.Percent.ToString());
                ctx.Check("off.shops-off", account != null && !account.ShopsOnOwn, "self-shopping off",
                    account == null ? "no account" : account.ShopsOnOwn.ToString());
                ctx.Check("off.development-off", setup.GetDevelopment(leader) == AutomationLevel.Off,
                    "development Off", setup.GetDevelopment(leader).ToString());
                ctx.Check("gold.unchanged", Hero.MainHero.Gold == gold,
                    "player gold unchanged across on/off (" + gold + ")", Hero.MainHero.Gold.ToString());

                // ---- window: steppers and toggle through the live VM.
                allowance.RemoveAccount(leader);
                behavior.SetProfile(leader, new CompanionProfile { DefaultsApplied = true });

                var win = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, win))
                {
                    yield return step;
                }

                bool up = win.Vm != null;
                ctx.Check("window.open", up, "Muster window up with a view model",
                    up ? "ok" : "not up, top screen: " + (ScreenManager.TopScreen != null ? ScreenManager.TopScreen.GetType().Name : "null"));
                if (!up)
                {
                    yield break;
                }

                MusterVM vm = win.Vm;
                ctx.Check("window.setup-visible", vm.SetupVisible, "SetupVisible true for an own-party leader", vm.SetupVisible.ToString());
                ctx.Check("window.initial", !vm.IsAutonomous && vm.DevelopmentNameText == DevLabel(AutomationLevel.Off),
                    "VM starts not autonomous, development shows Off",
                    "autonomous " + vm.IsAutonomous + ", development text '" + vm.DevelopmentNameText + "'");

                // archetype: Automatic -> next pins the first assignable one, next again the second, previous goes back.
                bool pinned;
                setup.GetArchetype(leader, out pinned);
                ctx.Check("window.archetype-auto-start", !pinned && vm.ArchetypeNameText.StartsWith("Auto:"),
                    "archetype starts on Automatic (not pinned)", "pinned " + pinned + ", text '" + vm.ArchetypeNameText + "'");

                CombatArchetype first = LeaderSetupService.AssignableArchetypes[0];
                CombatArchetype second = LeaderSetupService.AssignableArchetypes[1];
                vm.ExecuteNextArchetype();
                ctx.Check("window.archetype-next-1", ArchetypeMatches(setup, behavior, leader, vm, first, true),
                    "next -> pinned " + first + "; profile, setup service and VM text agree", ArchetypeState(setup, behavior, leader, vm));
                vm.ExecuteNextArchetype();
                ctx.Check("window.archetype-next-2", ArchetypeMatches(setup, behavior, leader, vm, second, true),
                    "next -> pinned " + second + "; profile, setup service and VM text agree", ArchetypeState(setup, behavior, leader, vm));
                vm.ExecutePreviousArchetype();
                ctx.Check("window.archetype-previous", ArchetypeMatches(setup, behavior, leader, vm, first, true),
                    "previous -> pinned " + first + " again", ArchetypeState(setup, behavior, leader, vm));
                vm.ExecutePreviousArchetype();
                setup.GetArchetype(leader, out pinned);
                ctx.Check("window.archetype-back-to-auto", !pinned && behavior.GetProfile(leader).ArchetypeSource != ValueSource.ManualOverride
                    && vm.ArchetypeNameText.StartsWith("Auto:"),
                    "previous -> back on Automatic (pin dropped)", ArchetypeState(setup, behavior, leader, vm));

                // development: previous from Off stays Off (no wrap to the irreversible Auto), next -> Suggest.
                vm.ExecutePreviousDevelopment();
                ctx.Check("window.development-previous-clamped", behavior.GetProfile(leader).DevelopmentAutomation == AutomationLevel.Off
                    && vm.DevelopmentNameText == DevLabel(AutomationLevel.Off),
                    "previous development from Off stays Off", behavior.GetProfile(leader).DevelopmentAutomation.ToString());
                ctx.Check("window.autonomous-visible", vm.AutonomousVisible && vm.AllowanceBlockVisible,
                    "toggle and allowance block visible with the master switch on",
                    "toggle " + vm.AutonomousVisible + ", block " + vm.AllowanceBlockVisible);
                vm.ExecuteNextDevelopment();
                AutomationLevel stored = behavior.GetProfile(leader).DevelopmentAutomation;
                ctx.Check("window.development-next", stored == AutomationLevel.Suggest && setup.GetDevelopment(leader) == stored
                    && vm.DevelopmentNameText == DevLabel(AutomationLevel.Suggest),
                    "next development -> Suggest; profile (roster read path), service and VM text agree",
                    "profile " + stored + ", VM '" + vm.DevelopmentNameText + "'");
                ctx.Check("window.suggest-not-autonomous", !vm.IsAutonomous && !setup.IsAutonomous(leader),
                    "Suggest alone is not Autonomous", "vm " + vm.IsAutonomous);

                // toggle on the VM like step "on". The irreversible confirmation would open a modal inquiry that nobody
                // answers here, so the global switch is off for this click: no inquiry is needed, which is asserted.
                DevelopmentService.AllowIrreversibleAutomation = false;
                ctx.Check("window.no-inquiry-needed", !AutonomousToggle.NeedsConfirmation(leader, true),
                    "no confirmation inquiry needed while irreversible automation is off",
                    AutonomousToggle.NeedsConfirmation(leader, true).ToString());
                vm.IsAutonomous = true;
                AllowanceAccount vmAccount;
                bool vmHas = allowance.TryGetAccount(leader, out vmAccount);
                ctx.Check("window.toggle-on", vmHas && vm.IsAutonomous && setup.IsAutonomous(leader)
                    && vmAccount.Percent == DefaultWeekly && vmAccount.ShopsOnOwn
                    && behavior.GetProfile(leader).DevelopmentAutomation == AutomationLevel.Auto
                    && vm.DevelopmentNameText == DevLabel(AutomationLevel.Auto),
                    "VM toggle ON: account weekly " + DefaultWeekly + ", shopping on, profile development Auto, VM text Auto",
                    vmHas ? "weekly " + vmAccount.Percent + ", shops " + vmAccount.ShopsOnOwn + ", development "
                        + behavior.GetProfile(leader).DevelopmentAutomation + ", VM '" + vm.DevelopmentNameText + "'" : "no account");
                ctx.Check("window.allowance-block", vm.HasAllowance && !vm.HasNoAllowance,
                    "allowance block of the window shows the new account", "HasAllowance " + vm.HasAllowance);

                if (vmHas)
                {
                    allowance.Save(leader, new AllowanceAccount(vmAccount.Percent, false, Balance, true));
                }

                vm.IsAutonomous = false;
                AllowanceAccount vmOff;
                bool vmOffHas = allowance.TryGetAccount(leader, out vmOff);
                ctx.Check("window.toggle-off", vmOffHas && !vm.IsAutonomous && !setup.IsAutonomous(leader)
                    && vmOff.Balance == Balance && vmOff.Percent == DefaultWeekly && !vmOff.ShopsOnOwn
                    && behavior.GetProfile(leader).DevelopmentAutomation == AutomationLevel.Off
                    && vm.DevelopmentNameText == DevLabel(AutomationLevel.Off),
                    "VM toggle OFF: balance " + Balance + " and weekly " + DefaultWeekly + " kept, shopping off, development Off",
                    vmOffHas ? "balance " + vmOff.Balance + ", weekly " + vmOff.Percent + ", shops " + vmOff.ShopsOnOwn
                        + ", development " + behavior.GetProfile(leader).DevelopmentAutomation : "no account");
                DevelopmentService.AllowIrreversibleAutomation = true;
                ctx.Check("window.gold-unchanged", Hero.MainHero.Gold == gold, "player gold unchanged", Hero.MainHero.Gold.ToString());

                bool closed = false;
                vm.ExecuteCancel();
                foreach (ScenarioStep step in WaitClosed(r => closed = r))
                {
                    yield return step;
                }

                ctx.Check("window.closed", closed, "window closed again", closed ? "ok" : "still open after " + CloseWaitTicks + " ticks");
                if (!closed)
                {
                    yield break;
                }

                // ---- hint: Auto while the global switch is off shows the hint; with the switch on it does not.
                setup.SetAutonomous(leader, true);
                DevelopmentService.AllowIrreversibleAutomation = false;
                ctx.Check("hint.service-on", setup.ShowGlobalSwitchHint(leader),
                    "switch off + Autonomous -> ShowGlobalSwitchHint true", setup.ShowGlobalSwitchHint(leader).ToString());

                var hintOff = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, hintOff))
                {
                    yield return step;
                }

                ctx.Check("hint.vm-visible", hintOff.Vm != null && hintOff.Vm.GlobalSwitchHintVisible && hintOff.Vm.IsAutonomous,
                    "window with switch off: GlobalSwitchHintVisible true, IsAutonomous true",
                    hintOff.Vm == null ? "window not up" : "hint " + hintOff.Vm.GlobalSwitchHintVisible + ", autonomous " + hintOff.Vm.IsAutonomous);
                bool closedHint = false;
                if (hintOff.Vm != null)
                {
                    hintOff.Vm.ExecuteCancel();
                    foreach (ScenarioStep step in WaitClosed(r => closedHint = r))
                    {
                        yield return step;
                    }
                }

                DevelopmentService.AllowIrreversibleAutomation = true;
                ctx.Check("hint.service-off", !setup.ShowGlobalSwitchHint(leader),
                    "switch on + Autonomous -> ShowGlobalSwitchHint false", setup.ShowGlobalSwitchHint(leader).ToString());

                var hintOn = new Opened();
                foreach (ScenarioStep step in OpenWindow(leader, hintOn))
                {
                    yield return step;
                }

                ctx.Check("hint.vm-hidden", hintOn.Vm != null && !hintOn.Vm.GlobalSwitchHintVisible && hintOn.Vm.IsAutonomous,
                    "window with switch on: GlobalSwitchHintVisible false, IsAutonomous true",
                    hintOn.Vm == null ? "window not up" : "hint " + hintOn.Vm.GlobalSwitchHintVisible + ", autonomous " + hintOn.Vm.IsAutonomous);
                if (hintOn.Vm != null)
                {
                    hintOn.Vm.ExecuteCancel();
                    foreach (ScenarioStep step in WaitClosed(r => closedHint = r))
                    {
                        yield return step;
                    }
                }
            }
            finally
            {
                // A window left open by a failed path would keep its state (and screen) on top.
                if (Game.Current != null && Game.Current.GameStateManager.ActiveState is MusterState)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                settings.Enabled = oldEnabled;
                settings.DefaultPercent = oldDefaultWeekly;
                settings.AutonomousDefaultPercent = oldAutonomousDefault;
                DevelopmentService.AllowIrreversibleAutomation = oldIrreversible;

                allowance.RemoveAccount(leader);
                behavior.SetProfile(leader, new CompanionProfile { DefaultsApplied = true });

                MobileParty leaderParty = leader.PartyBelongedTo;
                if (leaderParty != null && leaderParty != MobileParty.MainParty)
                {
                    DestroyPartyAction.Apply(null, leaderParty);
                }
            }

            // ---- cleanup, asserted after the finally block's work.
            bool settingsBack = settings.Enabled == oldEnabled && settings.DefaultPercent == oldDefaultWeekly
                && settings.AutonomousDefaultPercent == oldAutonomousDefault
                && DevelopmentService.AllowIrreversibleAutomation == oldIrreversible;
            ctx.Check("cleanup.settings", settingsBack, "global settings restored",
                "enabled " + settings.Enabled + ", default " + settings.DefaultPercent + ", autonomous default "
                + settings.AutonomousDefaultPercent + ", irreversible " + DevelopmentService.AllowIrreversibleAutomation);
            AllowanceAccount leftover;
            bool noneLeft = !allowance.TryGetAccount(leader, out leftover);
            ctx.Check("cleanup.account-removed", noneLeft, "allowance account removed", noneLeft ? "removed" : "still stored");
            CompanionProfile profile = behavior.GetProfile(leader);
            ctx.Check("cleanup.profile-reset", profile.DevelopmentAutomation == AutomationLevel.Off
                && profile.ArchetypeSource != ValueSource.ManualOverride,
                "profile reset (development Off, no pinned archetype)",
                profile.DevelopmentAutomation + ", " + profile.ArchetypeSource);
            bool partyGone = leader.PartyBelongedTo == null || leader.PartyBelongedTo == MobileParty.MainParty
                || !leader.PartyBelongedTo.IsActive;
            ctx.Check("cleanup.party-gone", partyGone, "leader no longer leads an active own party", partyGone ? "ok" : "party still active");
            bool noWindow = !(ScreenManager.TopScreen is MusterGauntletScreen);
            ctx.Check("cleanup.no-window", noWindow, "no Muster window left on top", noWindow ? "ok" : "still open");
        }

        private sealed class Opened
        {
            public MusterVM Vm;
        }

        private static string DevLabel(AutomationLevel level)
        {
            // Same default (English) text the VM builds from its string ids.
            switch (level)
            {
                case AutomationLevel.Suggest: return "Suggest";
                case AutomationLevel.Auto: return "Auto";
                default: return "Off";
            }
        }

        private static bool ArchetypeMatches(LeaderSetupService setup, CompanionSuiteBehavior behavior, Hero hero, MusterVM vm,
            CombatArchetype expected, bool expectPinned)
        {
            bool pinned;
            CombatArchetype now = setup.GetArchetype(hero, out pinned);
            CompanionProfile profile = behavior.GetProfile(hero);
            return now == expected && pinned == expectPinned
                && profile.Archetype == expected && (profile.ArchetypeSource == ValueSource.ManualOverride) == expectPinned
                && vm.ArchetypeNameText == ArchetypeDisplay.Label(expected);
        }

        private static string ArchetypeState(LeaderSetupService setup, CompanionSuiteBehavior behavior, Hero hero, MusterVM vm)
        {
            bool pinned;
            CombatArchetype now = setup.GetArchetype(hero, out pinned);
            CompanionProfile profile = behavior.GetProfile(hero);
            return "service " + now + (pinned ? " (pinned)" : " (auto)") + ", profile " + profile.Archetype + "/" + profile.ArchetypeSource
                + ", VM '" + vm.ArchetypeNameText + "'";
        }

        private static IEnumerable<ScenarioStep> OpenWindow(Hero leader, Opened result)
        {
            MusterGauntletScreen.Open(leader);
            for (int tick = 0; tick < ScreenWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                MusterGauntletScreen screen = ScreenManager.TopScreen as MusterGauntletScreen;
                if (screen == null)
                {
                    continue;
                }

                FieldInfo field = typeof(MusterGauntletScreen).GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
                MusterVM vm = field == null ? null : field.GetValue(screen) as MusterVM;
                if (vm != null)
                {
                    result.Vm = vm;
                    yield break;
                }
            }
        }

        private static IEnumerable<ScenarioStep> WaitClosed(System.Action<bool> report)
        {
            for (int tick = 0; tick < CloseWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                if (!(ScreenManager.TopScreen is MusterGauntletScreen))
                {
                    report(true);
                    yield break;
                }
            }

            report(false);
        }
    }
}
