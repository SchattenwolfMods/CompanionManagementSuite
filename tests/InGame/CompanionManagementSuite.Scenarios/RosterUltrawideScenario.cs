using System;
using System.Collections.Generic;
using System.Diagnostics;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using SandBox.GauntletUI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Engine.Options;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// T-0707 pool row of the roster window at 32:9 (the player runs 5120x1440; 2560x720 gives the same UI units), with
    /// the same population as the largest grid state of companion.roster-window (30 hired companions, the first leading
    /// a party, roles given). The window is opened after the switch with a stored 20 %, which opening must keep (slider
    /// binding), then the sections, the row geometry and texts are checked and one screenshot taken. In the same switch the
    /// allowance panel of the leader's party row is opened in its tallest state and checked in the active language and in
    /// German (one screenshot each).
    /// Run it LAST in a job: it changes the display, and where the original render size exceeds the desktop (test PC:
    /// 1760x1440 borderless on 1024x768) the engine cannot bring that size back, so later scenarios would run on another
    /// display. Percent, display, language and heroes are restored also on failure.
    /// </summary>
    public sealed class RosterUltrawideScenario : IScenario
    {
        private const int Companions = 30;
        private const int RestoreSettleTicks = 30;
        private const int ReservedBalance = 1234567;

        public string Id => "companion.roster-32x9";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            ClanPartyService parties = SuiteServices.ClanPartyService;
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            bool wired = parties != null && behavior != null;
            ctx.Check("setup.services-roster", wired, "ClanPartyService and the behavior available",
                wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            if (service == null || !AllowanceSettings.Current.Enabled)
            {
                ctx.Log("pool-32x9 skipped: the allowance is off");
                yield break;
            }

            Stopwatch mapWait = Stopwatch.StartNew();
            yield return ScenarioStep.Until(
                () => RosterWindowScenario.IsMapReady() || mapWait.Elapsed.TotalSeconds >= RosterWindowScenario.MapReadySeconds,
                RosterWindowScenario.MapReadySeconds + 5, "map screen ready, no loading window");
            yield return ScenarioStep.Ticks(1);
            bool mapReady = RosterWindowScenario.IsMapReady();
            ctx.Check("setup.map-ready", mapReady, "map screen on top and ready, no loading window",
                mapReady ? "ok" : "top " + ScreenManager.TopScreen + ", loading " + LoadingWindow.IsLoadingWindowActive);
            if (!mapReady)
            {
                yield break;
            }

            var hired = new List<Hero>();
            var previousHolders = new Dictionary<PartySupportRole, Hero>();
            try
            {
                bool joinedAll = true;
                while (hired.Count < Companions)
                {
                    Hero hero = CompanionFixture.Hire(ctx, "W" + (hired.Count + 1));
                    hired.Add(hero);
                    joinedAll &= CompanionFixture.CheckJoined(ctx, hero, "W" + hired.Count);
                }

                if (!joinedAll)
                {
                    yield break;
                }

                bool created = parties.CreatePartyFor(hired[0]);
                ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
                if (!created)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(1);
                RosterWindowScenario.GiveRoles(ctx, behavior, hired, previousHolders);
                yield return ScenarioStep.Ticks(1);

                foreach (ScenarioStep step in CheckUltrawide(ctx, service, behavior, hired[0]))
                {
                    yield return step;
                }
            }
            finally
            {
                string closeError = CompanionFixture.CloseRosterWindows();
                if (closeError != null)
                {
                    ctx.Log("CloseRosterWindows failed: " + closeError);
                }

                RosterWindowScenario.RemoveHired(hired, previousHolders);
            }

            RosterWindowScenario.CheckCleanup(ctx, behavior, hired);
        }

        private static IEnumerable<ScenarioStep> CheckUltrawide(IScenarioContext ctx, AllowanceService service,
            CompanionSuiteBehavior behavior, Hero leader)
        {
            // What Restore() has to put back, read before the switch.
            float displayMode = NativeOptions.GetConfig(NativeOptions.NativeOptionsType.DisplayMode);
            float resolutionOption = NativeOptions.GetConfig(NativeOptions.NativeOptionsType.ScreenResolution);
            float width = Screen.RealScreenResolutionWidth;
            float height = Screen.RealScreenResolutionHeight;
            int desktopWidth = 0;
            int desktopHeight = 0;
            NativeOptions.GetDesktopResolution(ref desktopWidth, ref desktopHeight);
            bool originalFitsDesktop = width <= desktopWidth && height <= desktopHeight;

            int found = service.EquipPoolPercent;
            using (DisplaySession display = ctx.Display())
            {
                try
                {
                    foreach (ScenarioStep step in display.Switch(2560, 720))
                    {
                        yield return step;
                    }

                    service.EquipPoolPercent = 20;
                    var o = new RosterWindowScenario.Opened();
                    foreach (ScenarioStep step in RosterWindowScenario.OpenWindow(o))
                    {
                        yield return step;
                    }

                    ctx.Check("pool-32x9.opened", o.Vm != null, "the roster window opens", o.Vm == null ? "not opened: " + ScreenManager.TopScreen : "ok");
                    if (o.Vm != null)
                    {
                        yield return ScenarioStep.Ticks(8);
                        SliderWidget slider = o.Root.FindChild("PoolSlider", true) as SliderWidget;
                        ctx.Check("pool-32x9.percent-kept", service.EquipPoolPercent == 20 && slider != null && slider.ValueInt == 20,
                            "opening the window keeps the stored 20 % and the slider shows it",
                            "stored " + service.EquipPoolPercent + ", slider " + (slider == null ? "missing" : slider.ValueInt.ToString()));
                        RosterWindowScenario.CheckSections(ctx, "pool-32x9", o);
                        foreach (ScenarioStep step in RosterWindowScenario.CheckPoolRow(ctx, "pool-32x9", o, false))
                        {
                            yield return step;
                        }

                        string fit = RosterWindowScenario.PoolTextProblem(o.Root);
                        ctx.Check("pool-32x9.text-fits", fit == null, "every pool row text is one line inside its widget", fit ?? "ok");
                        foreach (ScenarioStep step in ctx.Screenshot("roster-pool-32x9"))
                        {
                            yield return step;
                        }

                        o.Vm.ExecuteClose();
                        bool closed = false;
                        foreach (ScenarioStep step in RosterWindowScenario.WaitClosed(r => closed = r))
                        {
                            yield return step;
                        }

                        ctx.Check("pool-32x9.closed", closed, "Close pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);
                    }

                    // Same switch: the allowance panel of the leader's party row.
                    string windowError = CompanionFixture.CloseRosterWindows();
                    if (windowError != null)
                    {
                        ctx.Log("CloseRosterWindows failed: " + windowError);
                    }

                    foreach (ScenarioStep step in CheckAllowancePanel(ctx, service, behavior, leader))
                    {
                        yield return step;
                    }

                    if (originalFitsDesktop)
                    {
                        // Also checks the render size (display.restored) and ends the scenario when it is not back.
                        foreach (ScenarioStep step in display.Restore())
                        {
                            yield return step;
                        }
                    }
                    else
                    {
                        // Restore() would fail on a render size the engine cannot give back; Dispose() puts the same
                        // settings back without that check.
                        display.Dispose();
                        yield return ScenarioStep.Ticks(RestoreSettleTicks);
                        ctx.Log("pool-32x9 restore: render size not asserted, the original " + width + "x" + height
                            + " exceeds the desktop " + desktopWidth + "x" + desktopHeight + "; achieved "
                            + Screen.RealScreenResolutionWidth + "x" + Screen.RealScreenResolutionHeight);
                    }

                    float modeNow = NativeOptions.GetConfig(NativeOptions.NativeOptionsType.DisplayMode);
                    float optionNow = NativeOptions.GetConfig(NativeOptions.NativeOptionsType.ScreenResolution);
                    ctx.Check("pool-32x9.display-settings-restored",
                        Math.Round(modeNow) == Math.Round(displayMode) && Math.Round(optionNow) == Math.Round(resolutionOption),
                        "display mode " + displayMode + " and resolution option " + resolutionOption + " back",
                        "display mode " + modeNow + ", resolution option " + optionNow);
                }
                finally
                {
                    service.EquipPoolPercent = found;
                }
            }
        }

        /// <summary>
        /// The tallest state of the allowance panel (every row visible: reservation and release, the global-switch
        /// sentence, both button rows) with the longest amounts, checked with the companion.allowance-panel checks
        /// (the panel once ran below the bottom band at 1080 UI units, which 1760x1440 cannot show), first in the active
        /// language, then in German (T-0682: the longer German strings). One screenshot per language; the language is put
        /// back in the finally.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckAllowancePanel(IScenarioContext ctx, AllowanceService service,
            CompanionSuiteBehavior behavior, Hero leader)
        {
            const string prefix = "pool-32x9.allowance.";
            const string germanPrefix = "pool-32x9.allowance-de.";
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            PartyBase party = leader.PartyBelongedTo?.Party;
            bool ready = setup != null && party != null && HeroEligibility.IsOwnPartyLeader(leader);
            ctx.Check(prefix + "setup", ready, "LeaderSetupService and an own-party leader available",
                "setup " + (setup != null) + ", party " + (party != null));
            if (!ready)
            {
                yield break;
            }

            AllowanceAccount previous;
            bool hadAccount = service.TryGetAccount(leader, out previous);
            CompanionProfile profile = behavior.GetProfile(leader);
            AutomationLevel development = profile.DevelopmentAutomation;
            bool irreversible = DevelopmentService.AllowIrreversibleAutomation;
            string language = MBTextManager.ActiveTextLanguage;
            try
            {
                // Development Auto while the global switch is off shows the extra sentence under the header.
                DevelopmentService.AllowIrreversibleAutomation = false;
                profile.DevelopmentAutomation = AutomationLevel.Auto;
                behavior.SetProfile(leader, profile);
                service.Save(leader, new AllowanceAccount(AllowanceAccount.MaxPercent, false, ReservedBalance, true));
                LeaderSetupService.NotifyChanged(leader);

                foreach (ScenarioStep step in CheckOpenPanel(ctx, service, party, prefix, false, "Fully autonomous",
                    "allowance-panel-32x9"))
                {
                    yield return step;
                }

                PopClanScreen();
                yield return ScenarioStep.Ticks(3);
                bool closed = !(ScreenManager.TopScreen is GauntletClanScreen);
                ctx.Check(germanPrefix + "english-closed", closed, "the Clan screen is closed before the language switch",
                    closed ? "ok" : "still " + ScreenManager.TopScreen);
                if (!closed)
                {
                    yield break;
                }

                bool switched = MBTextManager.LanguageExistsInCurrentConfiguration(DetailDeScenario.GermanId, true)
                    && MBTextManager.ChangeLanguage(DetailDeScenario.GermanId);
                string autonomous = switched
                    ? DetailDeScenario.Lookup(DetailDeScenario.ReadGermanXml(ctx), "CMS_Allowance_AutonomousLabel")
                    : null;
                ctx.Check(germanPrefix + "german", autonomous != null,
                    "language switched to " + DetailDeScenario.GermanId + " and the German autonomous label read",
                    "switched " + switched + ", active " + MBTextManager.ActiveTextLanguage + ", label " + (autonomous ?? "missing"));
                if (autonomous == null)
                {
                    yield break;
                }

                // The panel is built anew, so every text is resolved in German.
                foreach (ScenarioStep step in CheckOpenPanel(ctx, service, party, germanPrefix, true, autonomous,
                    "allowance-panel-32x9-de"))
                {
                    yield return step;
                }
            }
            finally
            {
                PopClanScreen();
                if (MBTextManager.ActiveTextLanguage != language)
                {
                    bool restored = MBTextManager.ChangeLanguage(language);
                    ctx.Check(germanPrefix + "language-restored", restored && MBTextManager.ActiveTextLanguage == language,
                        "active language back to " + language, restored + ", active = " + MBTextManager.ActiveTextLanguage);
                }

                DevelopmentService.AllowIrreversibleAutomation = irreversible;
                profile.DevelopmentAutomation = development;
                behavior.SetProfile(leader, profile);
                if (hadAccount)
                {
                    service.Save(leader, previous);
                }
                else
                {
                    service.RemoveAccount(leader);
                }
            }
        }

        private static void PopClanScreen()
        {
            if (Game.Current != null && Game.Current.GameStateManager.ActiveState is ClanState)
            {
                Game.Current.GameStateManager.PopState(0);
            }
        }

        /// <summary>
        /// Opens Clan > Parties on the party's row (the panel state is set by the caller), checks that every row the panel
        /// can show at once is visible, runs the layout and text checks under <paramref name="prefix"/> and takes one
        /// screenshot. The Clan screen stays open; the caller pops it.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckOpenPanel(IScenarioContext ctx, AllowanceService service, PartyBase party,
            string prefix, bool german, string autonomousLabel, string screenshot)
        {
            Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<ClanState>(), 0);
            GauntletClanScreen screen = null;
            foreach (ScenarioStep step in AllowancePanelScenario.WaitForClanScreen(shown => screen = shown))
            {
                yield return step;
            }

            ctx.Check(prefix + "clan-screen", screen != null, "GauntletClanScreen on top with a data source and layer",
                screen != null ? "ok" : "top " + ScreenManager.TopScreen);
            if (screen == null)
            {
                yield break;
            }

            screen._dataSource.SelectParty(party);
            Widget root = AllowancePanelScenario.FindClanLayer(screen).UIContext.Root;
            for (int tick = 0; tick < 15 && root.FindChild(AllowancePanelLayout.PanelId, true) == null; tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }

            yield return ScenarioStep.Ticks(3);

            // The layout check tolerates hidden rows, so the worst case is asserted on its own.
            Widget panel = root.FindChild(AllowancePanelLayout.PanelId, true);
            var hidden = new List<string>();
            foreach (string id in new[] { "CmsAutonomousGlobalOffText", "CmsBalanceRow", "CmsReleaseButton", "CmsSendToMarketButton", "CmsMusterButton" })
            {
                Widget widget = panel?.FindChild(id, true);
                if (widget == null || !widget.IsRecursivelyVisible())
                {
                    hidden.Add(id);
                }
            }

            ctx.Check(prefix + "every-row-visible", hidden.Count == 0, "the panel is in its tallest state",
                hidden.Count == 0 ? "ok" : "hidden or missing: " + string.Join(", ", hidden));
            AllowancePanelLayout.Check(ctx, prefix, root, autonomousLabel);
            AllowancePanelLayout.CheckTexts(ctx, prefix, root, german, AllowanceAccount.MaxPercent, service.WeeklyIncomeBasis, ReservedBalance);
            foreach (ScenarioStep step in ctx.Screenshot(screenshot))
            {
                yield return step;
            }
        }
    }
}
