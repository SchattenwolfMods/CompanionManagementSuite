using System;
using System.Collections.Generic;
using System.Reflection;
using CompanionSuite.Allowance;
using CompanionSuite.Integration;
using CompanionSuite.Trips;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using SandBox.GauntletUI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection.ClanManagement;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// AC11: the allowance panel in Clan > Parties. Opens the real Clan screen on the map, selects the
    /// companion's clan party through the clan VM and proves, without a screenshot, that
    /// (1) the UIExtenderEx mixin property is reachable on the selected party row,
    /// (2) our prefab was inserted into the live Gauntlet widget tree directly after PartiesWageCapParent,
    /// (3) a write through the VM property (the path the slider binding uses) reaches the account, and
    /// (4) the player's own party row reports the panel as hidden, and
    /// (5) a click on the two panel buttons reaches the mixin commands through the real Gauntlet binding
    /// (ButtonWidget.HandleClick -> EventFired("Click") -> GauntletView command -> UIExtenderEx mixin method;
    /// without [DataSourceMethod] on the mixin method that chain silently does nothing): the Muster button opens
    /// the Muster window as its own game state without crashing the map bar and closing it returns to the Clan
    /// panel on the same row; Send to market starts a trip.
    /// </summary>
    public sealed class AllowancePanelScenario : IScenario
    {
        private const string PanelId = "CmsAllowancePanel";
        private const string WageParentId = "PartiesWageCapParent";
        private const int Step = 4;
        private const int ExpectedWeekly = Step;

        // Reservation the scenario sets before the release click.
        private const int ReservedBalance = 1234;
        private const int ScreenWaitTicks = 60;
        private const int MusterSettleTicks = 30;

        public string Id => "companion.allowance-panel";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            ClanPartyService parties = SuiteServices.ClanPartyService;
            bool wired = service != null && parties != null;
            ctx.Check("setup.allowance-services", wired,
                "AllowanceService and ClanPartyService available", wired ? "ok" : "at least one is null");
            if (!wired)
            {
                yield break;
            }

            Hero leader = CompanionFixture.Hire(ctx, "Q");
            if (!CompanionFixture.CheckJoined(ctx, leader, "Q"))
            {
                yield break;
            }

            AllowanceSettings settings = AllowanceSettings.Current;
            bool enabled = settings.Enabled;
            int defaultWeekly = settings.DefaultPercent;

            bool created = parties.CreatePartyFor(leader);
            ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
            if (!created)
            {
                yield break;
            }

            try
            {
                yield return ScenarioStep.Ticks(1);

                bool eligible = HeroEligibility.IsOwnPartyLeader(leader);
                ctx.Check("setup.eligible", eligible, "IsOwnPartyLeader == true", eligible.ToString());
                if (!eligible)
                {
                    yield break;
                }

                settings.Enabled = true;

                // No account is pre-created and the default is 0: viewing must not create one (D3), and
                // the write of step 4 is then a real change from 0.
                settings.DefaultPercent = 0;

                PartyBase leaderParty = leader.PartyBelongedTo?.Party;
                if (leaderParty == null)
                {
                    ctx.Check("setup.party", false, "leader has a PartyBase", "null");
                    yield break;
                }

                // Open the Clan screen the way the map bar does.
                Game.Current.GameStateManager.PushState(Game.Current.GameStateManager.CreateState<ClanState>(), 0);

                GauntletClanScreen screen = null;
                foreach (ScenarioStep step in WaitForClanScreen(found => screen = found))
                {
                    yield return step;
                }

                bool up = screen != null;
                ctx.Check("setup.clan-screen", up, "GauntletClanScreen on top with a data source and layer",
                    up ? "ok" : "not up after " + ScreenWaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                if (!up)
                {
                    yield break;
                }

                ClanManagementVM clan = screen._dataSource;
                clan.SelectParty(leaderParty);
                yield return ScenarioStep.Ticks(3);

                ClanPartyItemVM row = clan.ClanParties.CurrentSelectedParty;
                bool rowOk = row != null && row.Leader == leader;
                ctx.Check("setup.row-selected", rowOk, "selected party row's leader is the companion",
                    row == null ? "no row selected" : (rowOk ? "ok" : "other leader: " + row.Leader?.Name));
                if (!rowOk)
                {
                    yield break;
                }

                // panel.no-account-on-view: merely viewing the panel must not create an account (D3).
                AllowanceAccount viewed;
                bool exists = service.TryGetAccount(leader, out viewed);
                ctx.Check("panel.no-account-on-view", !exists, "TryGetAccount(leader) == false after viewing the panel",
                    exists ? "account exists, weekly " + viewed.Percent : "no account");

                // panel.mixin: the mixin property resolves through the VM's own binding map (what Gauntlet uses).
                object visible = ((ViewModel)row).GetPropertyValue("CmsAllowanceVisible");
                bool mixinOk = visible is bool && (bool)visible;
                ctx.Check("panel.mixin", mixinOk, "CmsAllowanceVisible reachable via ViewModel.GetPropertyValue and true",
                    visible == null ? "property not found (mixin not applied)" : visible.ToString());

                // panel.widget: our panel is in the live widget tree, right after PartiesWageCapParent.
                GauntletLayer layer = FindClanLayer(screen);
                Widget root = layer?.UIContext?.Root;
                Widget panel = null;
                Widget wage = null;
                for (int tick = 0; tick < 10 && root != null; tick++)
                {
                    panel = root.FindChild(PanelId, true);
                    wage = root.FindChild(WageParentId, true);
                    if (panel != null && wage != null)
                    {
                        break;
                    }

                    yield return ScenarioStep.Ticks(1);
                }

                if (root == null)
                {
                    ctx.Check("panel.widget", false, "widget tree root available", "layer or UIContext.Root is null");
                }
                else if (panel == null || wage == null)
                {
                    ctx.Check("panel.widget", false, PanelId + " directly after " + WageParentId,
                        (panel == null ? PanelId + " missing" : PanelId + " found") + "; " + (wage == null ? WageParentId + " missing" : WageParentId + " found"));
                }
                else
                {
                    Widget parent = wage.ParentWidget;
                    bool sameParent = panel.ParentWidget == parent && parent != null;
                    int wageIndex = sameParent ? parent.GetChildIndex(wage) : -1;
                    int panelIndex = sameParent ? parent.GetChildIndex(panel) : -1;
                    bool placed = sameParent && wageIndex >= 0 && panelIndex == wageIndex + 1;
                    ctx.Check("panel.widget", placed, "same parent, panel index == wage index + 1",
                        sameParent ? "wage index " + wageIndex + ", panel index " + panelIndex : "different parents");
                }

                // panel.write: the slider writes through this property.
                ((ViewModel)row).SetPropertyValue("CmsAllowanceStep", Step);
                AllowanceAccount stored;
                bool have = service.TryGetAccount(leader, out stored);
                bool written = have && stored.Percent == ExpectedWeekly;
                ctx.Check("panel.write", written, "Percent == " + ExpectedWeekly + " after CmsAllowanceStep = " + Step,
                    have ? stored.Percent.ToString() : "no account");

                // A reservation to show and release (T-0682 design B); the account is the one panel.write just created.
                if (have)
                {
                    service.Save(leader, new AllowanceAccount(stored.Percent, false, ReservedBalance, stored.ShopsOnOwn));
                    LeaderSetupService.NotifyChanged(leader);
                }

                // allowance.*: layout of the block (balance row visible = the tallest state) at the rig's resolution.
                yield return ScenarioStep.Ticks(3);
                AllowancePanelLayout.Check(ctx, "allowance.", layer?.UIContext?.Root, "Fully autonomous");
                AllowancePanelLayout.CheckTexts(ctx, "allowance.", layer?.UIContext?.Root, false, ExpectedWeekly, service.WeeklyIncomeBasis, ReservedBalance);
                foreach (ScenarioStep step in ctx.Screenshot("allowance-panel-1080"))
                {
                    yield return step;
                }

                // release.*: a real hit-test click on "Release reservation" zeroes the balance (no gold moves) and disables the button.
                Widget releasePanel = layer?.UIContext?.Root?.FindChild(PanelId, true);
                ButtonWidget releaseButton = releasePanel?.FindChild("CmsReleaseButton", true) as ButtonWidget;
                bool releaseReady = releaseButton != null && releaseButton.IsRecursivelyVisible() && releaseButton.IsEnabled;
                ctx.Check("release.button-enabled", releaseReady, "release button visible and enabled with " + ReservedBalance + " reserved",
                    Describe(releaseButton));
                if (releaseReady)
                {
                    int goldBefore = Hero.MainHero.Gold;
                    UiClickResult release = UiClick.Click(releaseButton);
                    yield return ScenarioStep.Ticks(3);
                    AllowanceAccount released;
                    bool haveReleased = service.TryGetAccount(leader, out released);
                    ctx.Check("release.click", release.HitTarget && release.Clicked && haveReleased && released.Balance == 0,
                        "a real click hits the button and the balance is 0 afterwards",
                        release.Describe() + "; balance " + (haveReleased ? released.Balance.ToString() : "no account"));
                    ctx.Check("release.no-gold-moved", Hero.MainHero.Gold == goldBefore, "the player's gold is unchanged (rule D1)",
                        goldBefore + " -> " + Hero.MainHero.Gold);
                    ButtonWidget releaseAfter = layer?.UIContext?.Root?.FindChild(PanelId, true)?.FindChild("CmsReleaseButton", true) as ButtonWidget;
                    ctx.Check("release.button-disabled", releaseAfter != null && !releaseAfter.IsEnabled, "release button disabled at 0",
                        Describe(releaseAfter));
                    AllowancePanelLayout.CheckTexts(ctx, "release.", layer?.UIContext?.Root, false, ExpectedWeekly, service.WeeklyIncomeBasis, 0);
                }

                // allowance.treasury-on: the treasury option disables the slider and replaces the balance line.
                ((ViewModel)row).SetPropertyValue("CmsAllowanceUnlimited", true);
                yield return ScenarioStep.Ticks(3);
                Widget treasuryPanel = layer?.UIContext?.Root?.FindChild(PanelId, true);
                SliderWidget treasurySlider = treasuryPanel?.FindChild("CmsAllowanceSlider", true) as SliderWidget;
                Widget balanceRow = treasuryPanel?.FindChild("CmsBalanceRow", true);
                bool treasuryOk = treasurySlider != null && treasurySlider.IsDisabled && balanceRow != null && !balanceRow.IsRecursivelyVisible();
                ctx.Check("allowance.treasury-on", treasuryOk, "slider disabled and balance row hidden while the treasury option is on",
                    "slider " + (treasurySlider == null ? "missing" : "disabled " + treasurySlider.IsDisabled)
                    + ", balance row " + (balanceRow == null ? "missing" : "visible " + balanceRow.IsRecursivelyVisible()));
                AllowancePanelLayout.Check(ctx, "allowance.treasury-on.", layer?.UIContext?.Root, "Fully autonomous");
                foreach (ScenarioStep step in ctx.Screenshot("allowance-panel-treasury"))
                {
                    yield return step;
                }

                ((ViewModel)row).SetPropertyValue("CmsAllowanceUnlimited", false);
                yield return ScenarioStep.Ticks(3);

                // panel.hidden-for-player: the player's own party row hides the panel.
                clan.SelectParty(PartyBase.MainParty);
                yield return ScenarioStep.Ticks(3);
                ClanPartyItemVM playerRow = clan.ClanParties.CurrentSelectedParty;
                bool playerRowOk = playerRow != null && playerRow.Leader == Hero.MainHero;
                if (!playerRowOk)
                {
                    ctx.Check("panel.hidden-for-player", false, "player's party row selected",
                        playerRow == null ? "no row selected" : "other leader: " + playerRow.Leader?.Name);
                }
                else
                {
                    object playerVisible = ((ViewModel)playerRow).GetPropertyValue("CmsAllowanceVisible");
                    bool hidden = playerVisible is bool && !(bool)playerVisible;
                    ctx.Check("panel.hidden-for-player", hidden, "CmsAllowanceVisible == false on the player's row",
                        playerVisible == null ? "property not found" : playerVisible.ToString());
                }

                // ---- click.*: real widget clicks on the panel buttons, back on the leader's row. Fail-before for the
                // Muster click: rig job 20261215-155522-5321 crashed the game one frame after it (map bar read panel
                // hotkeys from a bare screen pushed over the Clan panel).
                clan.SelectParty(leaderParty);
                yield return ScenarioStep.Ticks(3);
                Widget clickPanel = layer?.UIContext?.Root?.FindChild(PanelId, true);
                ButtonWidget musterButton = clickPanel?.FindChild("CmsMusterButton", true) as ButtonWidget;
                ButtonWidget sendButton = clickPanel?.FindChild("CmsSendToMarketButton", true) as ButtonWidget;
                bool buttonsFound = musterButton != null && sendButton != null && musterButton.IsRecursivelyVisible()
                    && sendButton.IsRecursivelyVisible() && musterButton.IsEnabled;
                ctx.Check("click.buttons-found", buttonsFound, "both panel buttons exist and are recursively visible, Muster enabled",
                    "muster " + Describe(musterButton) + ", send " + Describe(sendButton));
                if (buttonsFound)
                {
                    bool clickInvoked = Click(musterButton);
                    yield return ScenarioStep.Ticks(MusterSettleTicks);
                    GameState active = Game.Current.GameStateManager.ActiveState;
                    bool open = active is MusterState && ScreenManager.TopScreen is MusterGauntletScreen;
                    ctx.Check("click.muster-opens", clickInvoked && open,
                        "click opens Muster as its own game state over the Clan panel and the game keeps ticking for " + MusterSettleTicks + " frames",
                        "HandleClick invoked " + clickInvoked + ", state " + (active?.GetType().Name ?? "null") + ", top " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));

                    // Close the way the window's Cancel / Esc does, then the Clan panel must come back on the leader's row.
                    bool closeCalled = open && InvokeClose(ScreenManager.TopScreen as MusterGauntletScreen);
                    GauntletClanScreen back = null;
                    for (int tick = 0; tick < ScreenWaitTicks; tick++)
                    {
                        yield return ScenarioStep.Ticks(1);
                        back = ScreenManager.TopScreen as GauntletClanScreen;
                        if (back != null && back._dataSource != null && Game.Current.GameStateManager.ActiveState is ClanState)
                        {
                            break;
                        }

                        back = null;
                    }

                    ctx.Check("click.muster-closed", closeCalled && back != null, "Clan screen and ClanState active again after closing Muster",
                        "close called " + closeCalled + ", top " + (ScreenManager.TopScreen?.GetType().Name ?? "null")
                        + ", state " + (Game.Current.GameStateManager.ActiveState?.GetType().Name ?? "null"));
                    ClanPartyItemVM backRow = back?._dataSource?.ClanParties?.CurrentSelectedParty;
                    ctx.Check("click.muster-returns-to-row", backRow != null && backRow.Leader == leader,
                        "Clan panel reopens on the leader's party row", backRow == null ? "no row selected" : "leader " + backRow.Leader?.Name);

                    // The map bar ticks again over the rebuilt Clan panel: it must survive and own the input focus.
                    yield return ScenarioStep.Ticks(5);
                    GauntletClanScreen after = ScreenManager.TopScreen as GauntletClanScreen;
                    GauntletLayer afterLayer = after == null ? null : FindClanLayer(after);
                    bool focused = afterLayer != null && ScreenManager.FocusedLayer == afterLayer;
                    ctx.Check("click.muster-clan-focused", focused, "Clan screen still on top and its layer has the input focus 5 frames later",
                        "top " + (ScreenManager.TopScreen?.GetType().Name ?? "null") + ", focused " + (ScreenManager.FocusedLayer?.GetType().Name ?? "null"));

                    // Send to market, on the rebuilt Clan panel (the Muster round trip replaced its widgets): with an
                    // account that shops on its own the click must start (or finish at once) a trip.
                    ButtonWidget sendAfter = afterLayer?.UIContext?.Root?.FindChild(PanelId, true)?.FindChild("CmsSendToMarketButton", true) as ButtonWidget;
                    TripService trips = SuiteServices.TripService;
                    MobileParty leaderMobile = leader.PartyBelongedTo;
                    if (trips == null || leaderMobile == null || sendAfter == null)
                    {
                        ctx.Check("click.send-setup", false, "TripService, leader party and Send button on the rebuilt panel available",
                            "trips " + (trips != null) + ", party " + (leaderMobile != null) + ", send " + Describe(sendAfter));
                    }
                    else
                    {
                        sendButton = sendAfter;
                        service.Save(leader, new AllowanceAccount(1000, false, 5000, true));
                        LeaderSetupService.NotifyChanged(leader);
                        yield return ScenarioStep.Ticks(2);
                        TripPhase before = trips.GetTrip(leader).Phase;
                        bool sendEnabled = sendButton.IsEnabled;
                        ctx.Check("click.send-enabled", sendEnabled && before == TripPhase.Idle,
                            "send button enabled and no trip before the click", "enabled " + sendEnabled + ", phase " + before);
                        bool sendHandled = Click(sendButton);
                        TripPhase phaseAfter = trips.GetTrip(leader).Phase;
                        ctx.Check("click.send-trip", sendHandled && (phaseAfter == TripPhase.Travelling || phaseAfter == TripPhase.Arrived || phaseAfter == TripPhase.Done),
                            "click on Send to market starts a trip (Travelling) or shops at once (Done)",
                            "HandleClick invoked " + sendHandled + ", phase " + before + " -> " + phaseAfter);
                    }
                }
            }
            finally
            {
                // Pop and push are synchronous; close the screens before the party they show goes away.
                for (int guard = 0; guard < 4 && Game.Current != null && Game.Current.GameStateManager.ActiveState is MusterState; guard++)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                if (Game.Current != null && Game.Current.GameStateManager.ActiveState is ClanState)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                settings.Enabled = enabled;
                settings.DefaultPercent = defaultWeekly;
                SuiteServices.TripService?.CancelTrip(leader);
                service.RemoveAccount(leader);
                MobileParty party = leader.PartyBelongedTo;
                if (party != null && party != MobileParty.MainParty)
                {
                    DestroyPartyAction.Apply(null, party);
                }
            }
        }

        /// <summary>
        /// Fires a click through the widget exactly as a mouse release does after its hit test: the protected
        /// ButtonWidget.HandleClick runs the disabled check and EventFired("Click"), which the GauntletView turns
        /// into the bound command. (OnMouseReleased itself needs a real mouse position, so it is not used.)
        /// </summary>
        private static bool Click(ButtonWidget button)
        {
            MethodInfo handle = typeof(ButtonWidget).GetMethod("HandleClick", BindingFlags.Instance | BindingFlags.NonPublic);
            if (handle == null)
            {
                return false;
            }

            handle.Invoke(button, null);
            return true;
        }

        /// <summary>Runs the window's own close path (what Cancel, Done and Esc call).</summary>
        private static bool InvokeClose(MusterGauntletScreen screen)
        {
            MethodInfo close = typeof(MusterGauntletScreen).GetMethod("Close", BindingFlags.Instance | BindingFlags.NonPublic);
            if (screen == null || close == null)
            {
                return false;
            }

            close.Invoke(screen, null);
            return true;
        }

        private static string Describe(ButtonWidget button)
        {
            return button == null ? "missing" : "visible " + button.IsRecursivelyVisible() + ", enabled " + button.IsEnabled;
        }

        /// <summary>Ticks until the pushed Clan screen is on top with a data source and layer; reports it only then.</summary>
        internal static IEnumerable<ScenarioStep> WaitForClanScreen(Action<GauntletClanScreen> report)
        {
            for (int tick = 0; tick < ScreenWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                GauntletClanScreen screen = ScreenManager.TopScreen as GauntletClanScreen;
                if (screen != null && screen._dataSource != null && FindClanLayer(screen) != null)
                {
                    report(screen);
                    yield break;
                }
            }
        }

        internal static GauntletLayer FindClanLayer(ScreenBase screen)
        {
            for (int i = 0; i < screen.Layers.Count; i++)
            {
                GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                {
                    return layer;
                }
            }

            return null;
        }
    }
}
