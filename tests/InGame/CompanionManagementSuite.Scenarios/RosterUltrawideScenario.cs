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
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Engine.Options;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// T-0707 pool row of the roster window at 32:9 (the player runs 5120x1440; 2560x720 gives the same UI units), with
    /// the same population as the largest grid state of companion.roster-window (30 hired companions, the first leading
    /// a party, roles given). The window is opened after the switch with a stored 20 %, which opening must keep (slider
    /// binding), then the sections, the row geometry and texts are checked and one screenshot taken.
    /// Run it LAST in a job: it changes the display, and where the original render size exceeds the desktop (test PC:
    /// 1760x1440 borderless on 1024x768) the engine cannot bring that size back, so later scenarios would run on another
    /// display. Percent, display and heroes are restored also on failure.
    /// </summary>
    public sealed class RosterUltrawideScenario : IScenario
    {
        private const int Companions = 30;
        private const int RestoreSettleTicks = 30;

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

                foreach (ScenarioStep step in CheckPoolRowUltrawide(ctx, service))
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

        private static IEnumerable<ScenarioStep> CheckPoolRowUltrawide(IScenarioContext ctx, AllowanceService service)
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
    }
}
