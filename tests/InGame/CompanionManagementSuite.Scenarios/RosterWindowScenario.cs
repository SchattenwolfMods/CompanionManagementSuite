using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using CompanionSuite.UI.Gauntlet;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Engine;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade.GauntletUI.Widgets;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// The Alt+A roster window (RosterGauntletScreen), a grid of portrait tiles (the player first, then the
    /// companions). It once rendered without a background (non-existent sprite), listed the player as a row with a
    /// raw "Undefined" and had no buttons. Proven through the live screen: VM state, widget lookup (container,
    /// canvas/frame sprites resolved, close button, one tile widget per hero with a real vanilla portrait), a
    /// screenshot per state (1, 6, 16 and 30 hired companions) and the click paths (player tile -> detail, companion
    /// tile -> hero detail view C, plus a screenshot of view C); plus the hotkey toggle of Open(). The empty state needs a clan without companions and
    /// is skipped (logged, not failed) when the campaign has some; nothing is saved. Every hired hero, its party and
    /// any screen are removed again in the finally.
    /// </summary>
    public sealed class RosterWindowScenario : IScenario
    {
        private const int ScreenWaitTicks = 60;
        private const int CloseWaitTicks = 20;
        internal const double MapReadySeconds = 120;

        public string Id => "companion.roster-window";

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

            // The suite may start this scenario while the campaign is still loading; a window pushed over a map that
            // is not ready keeps the loading screen up and no screenshot can be taken.
            Stopwatch mapWait = Stopwatch.StartNew();
            yield return ScenarioStep.Until(() => IsMapReady() || mapWait.Elapsed.TotalSeconds >= MapReadySeconds,
                MapReadySeconds + 5, "map screen ready, no loading window");
            yield return ScenarioStep.Ticks(1);
            bool mapReady = IsMapReady();
            ctx.Check("setup.map-ready", mapReady, "map screen on top and ready, no loading window",
                mapReady ? "ok" : "top " + ScreenManager.TopScreen + ", loading " + LoadingWindow.IsLoadingWindowActive);
            if (!mapReady)
            {
                yield break;
            }

            Hero leader = null;
            var hired = new List<Hero>();
            var previousHolders = new Dictionary<PartySupportRole, Hero>();
            try
            {
                // ---- empty.*: only meaningful when the clan has no companion at all.
                int others = behavior.ManagedHeroes().Count(h => h != Hero.MainHero);
                if (others > 0)
                {
                    ctx.Log("empty.* skipped: " + others + " managed companion(s) already in the campaign and they are not removed safely");
                    ctx.Check("empty.skipped", true, "empty state needs a clan without companions",
                        "skipped, " + others + " companion(s) present");
                }
                else
                {
                    Opened empty = new Opened();
                    foreach (ScenarioStep step in OpenWindow(empty))
                    {
                        yield return step;
                    }

                    ctx.Check("empty.opened", empty.Vm != null, "TopScreen is RosterGauntletScreen with a VM and the container widget",
                        empty.Vm == null ? "not opened: " + ScreenManager.TopScreen : "ok");
                    if (empty.Vm != null)
                    {
                        ctx.Check("empty.has-no-rows", empty.Vm.HasNoRows && !empty.Vm.HasRows, "HasNoRows true, HasRows false",
                            "HasNoRows " + empty.Vm.HasNoRows);
                        ctx.Check("empty.text", !string.IsNullOrWhiteSpace(empty.Vm.EmptyText) && !empty.Vm.EmptyText.Contains("{="),
                            "EmptyText non-empty and resolved", "'" + empty.Vm.EmptyText + "'");
                        bool onlyPlayer = empty.Vm.Heroes.Count == 1 && empty.Vm.Heroes[0].IsPlayer && empty.Vm.Heroes[0].Hero == Hero.MainHero;
                        ctx.Check("empty.player-tile-only", onlyPlayer, "exactly one tile, the player's",
                            "tiles " + empty.Vm.Heroes.Count + ", player first " + (empty.Vm.Heroes.Count > 0 && empty.Vm.Heroes[0].IsPlayer));
                        Widget emptyText = empty.Root.GetAllChildrenOfTypeRecursive<TextWidget>(t => t.Text == empty.Vm.EmptyText).FirstOrDefault();
                        Widget emptyGrid = empty.Root.FindChild("HeroSections", true);
                        ctx.Check("empty.text-below-player-tile", emptyText != null && emptyText.IsRecursivelyVisible() && emptyGrid != null
                            && emptyText.GlobalPosition.Y >= emptyGrid.GlobalPosition.Y + emptyGrid.Size.Y - 0.5f,
                            "the empty text widget is visible below the player tile",
                            emptyText == null ? "not found" : "text top " + emptyText.GlobalPosition.Y + ", grid top " + (emptyGrid == null ? -1f : emptyGrid.GlobalPosition.Y));
                        CheckFrame(ctx, "empty", empty.Root);
                        ctx.Check("empty.close-button", FindVisible(empty.Root, "RosterCloseButton") != null,
                            "widget RosterCloseButton exists and is visible", "looked up");
                        CheckPlayerTile(ctx, "empty", empty);

                        foreach (ScenarioStep step in ctx.Screenshot("roster-empty"))
                        {
                            yield return step;
                        }

                        empty.Vm.ExecuteClose();
                        bool closed = false;
                        foreach (ScenarioStep step in WaitClosed(r => closed = r))
                        {
                            yield return step;
                        }

                        ctx.Check("empty.closed", closed, "VM close command pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);
                    }
                }

                // ---- grid-1 / grid-6 / grid-16: hired companions (the first leads an own party), the window must show
                // one tile per hero with a real portrait, wrap, and not overlap the footer.
                leader = CompanionFixture.Hire(ctx, "R");
                hired.Add(leader);
                if (!CompanionFixture.CheckJoined(ctx, leader, "R"))
                {
                    yield break;
                }

                bool created = parties.CreatePartyFor(leader);
                ctx.Check("setup.party-created", created, "CreatePartyFor returns true", created ? "ok" : "false");
                if (!created)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(1);

                // Tile width per state (companions -> units), to prove the tiles shrink as the count grows.
                var tileWidths = new Dictionary<int, int>();
                bool rolesGiven = false;
                int[] stateCompanions = { 1, 6, 16, 30 };
                foreach (int target in stateCompanions)
                {
                    bool joinedAll = true;
                    while (hired.Count < target)
                    {
                        Hero extra = CompanionFixture.Hire(ctx, "R" + (hired.Count + 1));
                        hired.Add(extra);
                        joinedAll &= CompanionFixture.CheckJoined(ctx, extra, "R" + hired.Count);
                    }

                    if (!joinedAll)
                    {
                        yield break;
                    }

                    // From six companions on, some hold combat roles and party roles so the corner icons are on screen.
                    if (target >= 6 && !rolesGiven)
                    {
                        rolesGiven = GiveRoles(ctx, behavior, hired, previousHolders);
                    }

                    yield return ScenarioStep.Ticks(1);
                    foreach (ScenarioStep step in CheckGridState(ctx, "grid-" + target, others + target, rolesGiven, tileWidths, target))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in CheckTileClicks(ctx, "grid-" + target, others + target + 1, rolesGiven))
                    {
                        yield return step;
                    }
                }

                CheckTileSizesShrink(ctx, tileWidths);

                // ---- detail-c.*: view C of the party leader (hired[0]): the tile click shows it inside the window in place of the
                // grid, the subtitle is hidden, the screenshot is the proof; Back returns to the grid. No per-element clicks here.
                foreach (ScenarioStep step in CheckHeroDetailView(ctx, leader))
                {
                    yield return step;
                }

                // ---- click.c.*: every button of view C proven by a real hit-test click, on the first, a middle and the last
                // hired companion's tile and on the party leader's (the one with the Muster button).
                foreach (ScenarioStep step in CheckDetailClicks(ctx, behavior, hired))
                {
                    yield return step;
                }

                // ---- player.*: the "Your character" row shows a detail block inside the roster; Back returns to the list;
                // "Open character screen" closes the roster and pushes the vanilla CharacterDeveloperState.
                ctx.Check("player.no-inquiry-before", !InformationManager.IsAnyInquiryActive(), "no inquiry active before the player checks",
                    "inquiry " + InformationManager.IsAnyInquiryActive());
                Opened player = new Opened();
                foreach (ScenarioStep step in OpenWindow(player))
                {
                    yield return step;
                }

                ctx.Check("player.opened", player.Vm != null, "TopScreen is RosterGauntletScreen with a VM", player.Vm == null ? "not opened: " + ScreenManager.TopScreen : "ok");
                if (player.Vm != null)
                {
                    ctx.Check("player.starts-in-list", !player.Vm.IsPlayerDetailOpen && player.Vm.ShowRows, "a fresh window starts in list mode",
                        "detail open " + player.Vm.IsPlayerDetailOpen);

                    player.Vm.Heroes[0].ExecuteSelect();
                    yield return ScenarioStep.Ticks(3);
                    Widget detail = FindVisible(player.Root, "PlayerDetail");
                    Widget list = player.Root.FindChild("HeroScroll", true);
                    bool detailShown = player.Vm.IsPlayerDetailOpen && detail != null && Width(detail) > 0f && Height(detail) > 0f
                        && (list == null || !list.IsRecursivelyVisible()) && ScreenManager.TopScreen is RosterGauntletScreen
                        && !InformationManager.IsAnyInquiryActive();
                    ctx.Check("player.detail-shown", detailShown, "roster still on top, IsPlayerDetailOpen, PlayerDetail visible, list hidden, no inquiry",
                        "detail open " + player.Vm.IsPlayerDetailOpen + ", detail " + (detail == null ? "missing/hidden" : "visible")
                        + ", list visible " + (list != null && list.IsRecursivelyVisible()) + ", top " + ScreenManager.TopScreen);

                    // The tile grid is replaced by the detail block, so title and status are not shown twice.
                    Widget grid = player.Root.FindChild("HeroSections", true);
                    bool gridHidden = grid == null || !grid.IsRecursivelyVisible();
                    ctx.Check("player.tiles-hidden-in-detail", gridHidden && detail != null && detail.IsRecursivelyVisible() && !player.Vm.ShowRows,
                        "in detail mode the tile grid is not visible and PlayerDetail is",
                        "grid visible " + (grid != null && grid.IsRecursivelyVisible()) + ", detail " + (detail != null && detail.IsRecursivelyVisible()));

                    // The "select a companion" subtitle does not apply to the player detail.
                    Widget subtitle = player.Root.FindChild("RosterSubtitle", true);
                    ctx.Check("player.subtitle-hidden-in-detail", subtitle != null && !subtitle.IsRecursivelyVisible() && !player.Vm.ShowSubtitle,
                        "in detail mode the subtitle widget exists and is not recursively visible",
                        subtitle == null ? "subtitle widget not found" : "recursively visible " + subtitle.IsRecursivelyVisible());

                    foreach (ScenarioStep step in ctx.Screenshot("roster-player"))
                    {
                        yield return step;
                    }

                    player.Vm.ExecuteBackToList();
                    yield return ScenarioStep.Ticks(3);
                    Widget listAgain = player.Root.FindChild("HeroScroll", true);
                    bool backToList = !player.Vm.IsPlayerDetailOpen && player.Vm.ShowRows && FindVisible(player.Root, "PlayerDetail") == null
                        && listAgain != null && listAgain.IsRecursivelyVisible();
                    ctx.Check("player.back-to-list", backToList, "Back hides the detail block and shows the list again",
                        "detail open " + player.Vm.IsPlayerDetailOpen + ", list visible " + (listAgain != null && listAgain.IsRecursivelyVisible()));

                    Widget subtitleAgain = player.Root.FindChild("RosterSubtitle", true);
                    ctx.Check("player.subtitle-back-in-list", subtitleAgain != null && subtitleAgain.IsRecursivelyVisible() && player.Vm.ShowSubtitle,
                        "after Back the subtitle is visible again",
                        subtitleAgain == null ? "subtitle widget not found" : "recursively visible " + subtitleAgain.IsRecursivelyVisible());

                    player.Vm.Heroes[0].ExecuteSelect();
                    yield return ScenarioStep.Ticks(2);
                    player.Vm.ExecuteOpenCharacterScreen();
                    bool developer = false;
                    for (int tick = 0; tick < ScreenWaitTicks && !developer; tick++)
                    {
                        yield return ScenarioStep.Ticks(1);
                        developer = Game.Current.GameStateManager.ActiveState is CharacterDeveloperState;
                    }

                    bool rosterGone = !(ScreenManager.TopScreen is RosterGauntletScreen);
                    ctx.Check("player.opens-character-screen", developer && rosterGone,
                        "Open character screen closes the roster and the active game state is CharacterDeveloperState",
                        "state " + Game.Current.GameStateManager.ActiveState + ", top screen " + ScreenManager.TopScreen);

                    if (developer)
                    {
                        Game.Current.GameStateManager.PopState(0);
                    }

                    bool mapBack = false;
                    for (int tick = 0; tick < ScreenWaitTicks && !mapBack; tick++)
                    {
                        yield return ScenarioStep.Ticks(1);
                        mapBack = Game.Current.GameStateManager.ActiveState is MapState;
                    }

                    ctx.Check("player.map-back", mapBack, "MapState active again after popping the character screen",
                        "state " + Game.Current.GameStateManager.ActiveState);
                }

                // ---- toggle.*: the hotkey opens, the second press closes, the third opens a fresh window.
                RosterGauntletScreen.Open();
                yield return ScenarioStep.Ticks(2);
                RosterGauntletScreen first = ScreenManager.TopScreen as RosterGauntletScreen;
                ctx.Check("toggle.first-open", first != null, "first Open() puts the roster on top", ScreenManager.TopScreen?.ToString() ?? "null");

                RosterGauntletScreen.Open();
                yield return ScenarioStep.Ticks(2);
                bool toggledOff = !(ScreenManager.TopScreen is RosterGauntletScreen);
                ctx.Check("toggle.second-closes", toggledOff, "second Open() closes the roster (toggle)",
                    toggledOff ? "closed" : "still open");

                RosterGauntletScreen.Open();
                yield return ScenarioStep.Ticks(2);
                RosterGauntletScreen third = ScreenManager.TopScreen as RosterGauntletScreen;
                ctx.Check("toggle.third-reopens", third != null && !ReferenceEquals(third, first),
                    "third Open() opens a fresh roster (no stale screen)",
                    third == null ? "not open" : (ReferenceEquals(third, first) ? "same stale instance" : "new instance"));

                string toggleCloseError = CompanionFixture.CloseRosterWindows();
                ctx.Check("toggle.window-closed", toggleCloseError == null, "the window left by toggle.* closes",
                    toggleCloseError ?? "ok");
            }
            finally
            {
                // An inquiry left over would block the next scenario's input.
                for (int guard = 0; guard < 4 && InformationManager.IsAnyInquiryActive(); guard++)
                {
                    InformationManager.HideInquiry();
                }

                // A character screen left over from the player.* checks would hide the map.
                for (int guard = 0; guard < 4 && Game.Current != null && Game.Current.GameStateManager.ActiveState is CharacterDeveloperState; guard++)
                {
                    Game.Current.GameStateManager.PopState(0);
                }

                // A window left open by a failed path would keep a screen on top and its focus layer on the input
                // (the roster window and the Muster window; a failing pop is only logged).
                string closeError = CompanionFixture.CloseRosterWindows();
                if (closeError != null)
                {
                    ctx.Log("CloseRosterWindows failed: " + closeError);
                }

                RemoveHired(hired, previousHolders);
            }

            // ---- cleanup, asserted after the finally block's work.
            CheckCleanup(ctx, behavior, hired);
        }

        /// <summary>Gives the party roles back to their previous holders, destroys the hired heroes' own parties and removes them.</summary>
        internal static void RemoveHired(List<Hero> hired, Dictionary<PartySupportRole, Hero> previousHolders)
        {
            foreach (KeyValuePair<PartySupportRole, Hero> previous in previousHolders)
            {
                if (previous.Value != null && !previous.Value.IsDead && previous.Value.PartyBelongedTo == MobileParty.MainParty)
                {
                    PartyRoleGateway.Assign(previous.Key, previous.Value);
                }
            }

            foreach (Hero h in hired)
            {
                MobileParty party = h.PartyBelongedTo;
                if (party != null && party != MobileParty.MainParty)
                {
                    DestroyPartyAction.Apply(null, party);
                }

                if (h.Clan == Clan.PlayerClan)
                {
                    RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, h);
                }
            }
        }

        /// <summary>cleanup.*: no window on top, the hired heroes gone and none of them leading a party.</summary>
        internal static void CheckCleanup(IScenarioContext ctx, CompanionSuiteBehavior behavior, List<Hero> hired)
        {
            bool noWindow = !(ScreenManager.TopScreen is RosterGauntletScreen) && !(ScreenManager.TopScreen is MusterGauntletScreen);
            ctx.Check("cleanup.no-window", noWindow, "no roster or Muster window left on top", noWindow ? "ok" : "still " + ScreenManager.TopScreen);
            if (hired.Count > 0)
            {
                int stillThere = hired.Count(h => h.Clan == Clan.PlayerClan || behavior.ManagedHeroes().Contains(h));
                ctx.Check("cleanup.companions-removed", stillThere == 0, "all " + hired.Count + " hired companions no longer in the clan or managed",
                    stillThere + " still in the clan or managed");
                bool partyGone = hired.All(h => h.PartyBelongedTo == null || h.PartyBelongedTo == MobileParty.MainParty || !h.PartyBelongedTo.IsActive);
                ctx.Check("cleanup.party-gone", partyGone, "no hired hero leads an active own party", partyGone ? "ok" : "party still active");
            }
        }

        internal sealed class Opened
        {
            public RosterVM Vm;
            public Widget Root;
        }

        /// <summary>All tile widgets in display order: the grids of the sections one after the other.</summary>
        internal static List<Widget> TileWidgets(Widget root)
        {
            var tiles = new List<Widget>();
            Widget sections = root == null ? null : root.FindChild("HeroSections", true);
            for (int i = 0; sections != null && i < sections.ChildCount; i++)
            {
                Widget grid = sections.GetChild(i).FindChild("HeroList", true);
                if (grid != null)
                {
                    tiles.AddRange(grid.Children);
                }
            }

            return tiles;
        }

        /// <summary>
        /// sections.*: player alone and first, then the non-empty sections in display order with a one-line heading; every
        /// tile in the section its live state asks for; each section's grid shows all its rows below its heading (none
        /// collapsed) and the sections do not overlap.
        /// </summary>
        internal static void CheckSections(IScenarioContext ctx, string tag, Opened o)
        {
            List<RosterSectionVM> sections = o.Vm.Sections.ToList();
            bool order = sections.Count > 0 && sections[0].Section == RosterSection.Player && sections[0].Heroes.Count == 1
                && sections.All(s => s.Heroes.Count > 0 && s.HasTitle == (s.Section != RosterSection.Player))
                && sections.Zip(sections.Skip(1), (a, b) => a.Section < b.Section).All(x => x)
                && sections.SelectMany(s => s.Heroes).SequenceEqual(o.Vm.Heroes);
            string counts = string.Join(", ", sections.Select(s => s.Section + " " + s.Heroes.Count));
            ctx.Check(tag + ".sections.order", order, "player first and alone, non-empty sections in display order, same order as the tile list", counts);
            string[] misplaced = sections.Skip(1).SelectMany(s => s.Heroes.Where(h => ExpectedSection(h.Hero) != s.Section)
                .Select(h => h.Hero.Name + " in " + s.Section + ", expected " + ExpectedSection(h.Hero))).ToArray();
            ctx.Check(tag + ".sections.placement", misplaced.Length == 0 && (o.Vm.Heroes.Count == 1 || sections.Any(s => s.Section == RosterSection.LeadingParty)),
                "every companion sits in the section the party rosters and fiefs ask for; the party leader gives a Leading section",
                misplaced.Length == 0 ? counts : string.Join("; ", misplaced));

            Widget list = o.Root.FindChild("HeroSections", true);
            if (list == null || list.ChildCount != sections.Count)
            {
                ctx.Check(tag + ".sections.widgets", false, "one widget block per section", list == null ? "HeroSections missing" : "blocks " + list.ChildCount);
                return;
            }

            float scale = o.Root.Context.Scale;
            var problems = new List<string>();
            float previousBottom = float.MinValue;
            for (int i = 0; i < sections.Count; i++)
            {
                RosterSectionVM section = sections[i];
                Widget block = list.GetChild(i);
                TextWidget title = block.FindChild("RosterSectionTitle", true) as TextWidget;
                GridWidget grid = block.FindChild("HeroList", true) as GridWidget;
                if (title == null || grid == null || grid.ChildCount != section.Heroes.Count)
                {
                    problems.Add(section.Section + ": title or grid missing, or tile count differs");
                    continue;
                }

                float top = grid.GlobalPosition.Y;
                if (title.IsRecursivelyVisible() != section.HasTitle)
                {
                    problems.Add(section.Section + ": heading visibility");
                }
                else if (section.HasTitle)
                {
                    string fit = DetailDeScenario.TextFitProblem(title);
                    if (fit != null || title.Text != section.TitleText || Math.Abs(Height(title) - TileGridLayout.SectionHeaderHeight * scale) > 1.5f
                        || top < title.GlobalPosition.Y + title.Size.Y - 0.5f)
                    {
                        problems.Add(section.Section + ": heading '" + title.Text + "' " + (fit ?? "size or position"));
                    }
                }

                List<Widget> tiles = grid.Children.ToList();
                int columns = o.Vm.Layout.Columns;
                int rows = tiles.Select(t => (int)Math.Round(t.GlobalPosition.Y)).Distinct().Count();
                if (grid.ColumnCount != columns || rows != (section.Heroes.Count + columns - 1) / columns
                    || tiles.Any(t => Height(t) <= 0f || t.GlobalPosition.Y < top - 0.5f || t.GlobalPosition.Y + t.Size.Y > top + grid.Size.Y + 0.5f))
                {
                    problems.Add(section.Section + ": " + rows + " row(s) for " + section.Heroes.Count + " tiles in " + grid.ColumnCount + " columns, grid height " + grid.Size.Y);
                }

                if (block.GlobalPosition.Y < previousBottom - 0.5f)
                {
                    problems.Add(section.Section + ": overlaps the section above");
                }

                previousBottom = block.GlobalPosition.Y + block.Size.Y;
            }

            ctx.Check(tag + ".sections.geometry", problems.Count == 0, "headings above their grids, every row shown, no overlap",
                problems.Count == 0 ? "ok" : string.Join("; ", problems.ToArray()));
        }

        /// <summary>
        /// The expected section, deliberately not through the mod's own mapping: asked from the other side (party leaders,
        /// fief governors, the main party roster) instead of the hero properties the mod reads.
        /// </summary>
        private static RosterSection ExpectedSection(Hero hero)
        {
            if (hero.PartyBelongedToAsPrisoner != null)
            {
                return RosterSection.Elsewhere;
            }

            if (MobileParty.All.Any(p => p != MobileParty.MainParty && p.LeaderHero == hero))
            {
                return RosterSection.LeadingParty;
            }

            if (Town.AllFiefs.Any(t => t.Governor == hero))
            {
                return RosterSection.Governor;
            }

            return MobileParty.MainParty.MemberRoster.Contains(hero.CharacterObject) ? RosterSection.InMyParty : RosterSection.Elsewhere;
        }

        /// <summary>The player's tile: first in the VM, carries the player's name, and its widget exists, is visible and sized.</summary>
        private static void CheckPlayerTile(IScenarioContext ctx, string tag, Opened opened)
        {
            Widget firstTile = TileWidgets(opened.Root).FirstOrDefault();
            bool shown = firstTile != null && firstTile.IsRecursivelyVisible() && Width(firstTile) > 0f && Height(firstTile) > 0f;
            ctx.Check(tag + ".player-tile", shown, "the first tile widget exists, is visible and has a size",
                firstTile == null ? "missing" : "visible " + firstTile.IsRecursivelyVisible() + ", size " + Width(firstTile) + "x" + Height(firstTile));
            string expected = Hero.MainHero.Name?.ToString();
            RosterItemVM first = opened.Vm.Heroes.FirstOrDefault();
            ctx.Check(tag + ".player-name", first != null && first.IsPlayer && first.NameText == expected,
                "the first tile is the player's, named like Hero.MainHero", "'" + (first == null ? null : first.NameText) + "' vs '" + expected + "'");
        }

        /// <summary>
        /// One grid state with the window open: tile count, player first, a real portrait on every tile, wrapping,
        /// no overlap with the footer, scrollbar when the grid overflows; screenshot; close.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckGridState(IScenarioContext ctx, string tag, int companions, bool rolesGiven,
            Dictionary<int, int> tileWidths, int stateKey)
        {
            Opened o = new Opened();
            foreach (ScenarioStep step in OpenWindow(o))
            {
                yield return step;
            }

            ctx.Check(tag + ".opened", o.Vm != null, "TopScreen is RosterGauntletScreen with a VM and the container widget",
                o.Vm == null ? "not opened: " + ScreenManager.TopScreen : "ok");
            if (o.Vm == null)
            {
                yield break;
            }

            // Portrait textures bind on the first frames after the movie loads.
            yield return ScenarioStep.Ticks(8);

            int expected = companions + 1;
            ctx.Check(tag + ".tile-count", o.Vm.Heroes.Count == expected, expected + " tiles (" + companions + " companions + the player)",
                "VM tiles " + o.Vm.Heroes.Count);
            ctx.Check(tag + ".player-first", o.Vm.Heroes.Count > 0 && o.Vm.Heroes[0].IsPlayer && o.Vm.Heroes[0].Hero == Hero.MainHero
                && o.Vm.Heroes.Count(r => r.IsPlayer) == 1, "exactly one player tile and it is first",
                "player tiles " + o.Vm.Heroes.Count(r => r.IsPlayer));
            bool texts = o.Vm.Heroes.All(r => !string.IsNullOrWhiteSpace(r.NameText) && !string.IsNullOrWhiteSpace(r.StatusText)
                && !r.StatusText.Contains("{=") && !r.StatusText.Contains("Undefined"));
            ctx.Check(tag + ".tile-texts", texts, "every tile has a name and a resolved status line", texts ? "ok" : "a tile has an empty or unresolved text");
            CheckPlayerTile(ctx, tag, o);

            Widget grid = o.Root.FindChild("HeroSections", true);
            List<Widget> tiles = TileWidgets(o.Root);
            ctx.Check(tag + ".tile-widgets", tiles.Count == expected && tiles.All(t => t.IsRecursivelyVisible() && Width(t) > 0f && Height(t) > 0f),
                expected + " visible tile widgets in the section grids", "widgets " + tiles.Count);
            CheckSections(ctx, tag, o);

            // Real vanilla portrait: an ImageIdentifierWidget with a non-empty ImageId on every tile.
            int portraits = tiles.Count(t => t.GetAllChildrenRecursive(x => x is ImageIdentifierWidget).OfType<ImageIdentifierWidget>()
                .Any(w => !string.IsNullOrEmpty(w.ImageId)));
            ctx.Check(tag + ".portraits", portraits == expected && expected > 0, "every tile has an ImageIdentifierWidget with a non-empty ImageId",
                portraits + " of " + expected);

            // Dynamic layout: the columns and the tile size are computed from the live width of the scroll area (the same
            // measurement the screen uses), not a fixed count; the grid widget and every tile must carry the result.
            Widget clipRect = o.Root.FindChild("ClipRect", true);
            GridWidget gridWidget = grid == null ? null : grid.FindChild("HeroList", true) as GridWidget;
            float scale = o.Root.Context.Scale;
            float inverse = o.Root.Context.InverseScale;
            if (clipRect != null && gridWidget != null && tiles.Count > 0)
            {
                TileGridLayoutResult live = TileGridLayout.ComputeSections(Width(clipRect) * inverse, Height(clipRect) * inverse,
                    o.Vm.Sections.Select(s => s.Heroes.Count).ToList(), TileGridLayout.SectionHeaderHeight * o.Vm.Sections.Count(s => s.HasTitle));
                TileGridLayoutResult applied = o.Vm.Layout;
                bool sameAsLive = applied.Columns == live.Columns && applied.TileWidth == live.TileWidth && applied.TileHeight == live.TileHeight;
                ctx.Check(tag + ".layout-live", live.Columns > 0 && sameAsLive && gridWidget.ColumnCount == live.Columns,
                    "columns > 0, the VM layout equals the one computed from the live scroll width, and the grid widget has that column count",
                    "live " + Width(clipRect) * inverse + "x" + Height(clipRect) * inverse + " -> " + live.Columns + " col, tile " + live.TileWidth + "x" + live.TileHeight
                    + "; VM " + applied.Columns + " col, tile " + applied.TileWidth + "x" + applied.TileHeight + "; grid ColumnCount " + gridWidget.ColumnCount);

                bool tileSizes = tiles.All(tile => System.Math.Abs(Width(tile) - live.TileWidth * scale) <= 1.5f
                    && System.Math.Abs(Height(tile) - live.TileHeight * scale) <= 1.5f);
                ctx.Check(tag + ".tile-size", tileSizes, "every tile widget is " + live.TileWidth + "x" + live.TileHeight + " units",
                    "first tile " + Width(tiles[0]) + "x" + Height(tiles[0]) + " px at scale " + scale);

                int rows = tiles.Select(t => (int)System.Math.Round(t.GlobalPosition.Y)).Distinct().Count();
                ctx.Check(tag + ".wraps", rows == live.Rows && (expected <= live.Columns || rows > 1),
                    "the sections wrap into " + live.Rows + " row(s) of " + live.Columns, "distinct row Y values " + rows);

                bool inWidth = live.Columns * live.CellWidth * scale <= Width(clipRect) + 1f || live.Columns == 1;
                ctx.Check(tag + ".tiles-fit-width", inWidth && live.TileWidth >= TileGridLayout.MinTileWidth && live.TileWidth <= TileGridLayout.MaxTileWidth,
                    "the columns fit the scroll width and the tile width is within [" + TileGridLayout.MinTileWidth + ", " + TileGridLayout.MaxTileWidth + "]",
                    live.Columns + " cols x " + live.CellWidth + " cell vs width " + Width(clipRect) * inverse + ", tile " + live.TileWidth);

                // Scrolls only when the smallest tiles do not fit either: the grid overflows exactly when the layout says so.
                bool overflowing = grid.Size.Y > clipRect.Size.Y + 0.5f;
                ctx.Check(tag + ".scroll-only-when-needed", overflowing == live.NeedsScroll,
                    "the grid overflows the scroll area exactly when the layout reports NeedsScroll (" + live.NeedsScroll + ")",
                    "overflow " + overflowing + ", grid height " + grid.Size.Y + ", clip " + clipRect.Size.Y);
                tileWidths[stateKey] = live.TileWidth;
            }
            else
            {
                ctx.Check(tag + ".layout-live", false, "ClipRect, a GridWidget HeroList and tiles exist",
                    "clip " + (clipRect != null) + ", grid " + (gridWidget != null) + ", tiles " + tiles.Count);
            }

            CheckTileDecorations(ctx, tag, o, tiles, rolesGiven);

            Widget legend = FindVisible(o.Root, "RosterLegend");
            Widget footerWidget = o.Root.FindChild("RosterCloseFooter", true);
            ctx.Check(tag + ".legend", legend != null && Width(legend) > 0f && Height(legend) > 0f && footerWidget != null
                && legend.GlobalPosition.Y + legend.Size.Y <= footerWidget.GlobalPosition.Y + 0.5f
                && (clipRect == null || clipRect.GlobalPosition.Y + clipRect.Size.Y <= legend.GlobalPosition.Y + 0.5f),
                "the legend line is visible between the grid and the footer",
                legend == null ? "missing" : "top " + legend.GlobalPosition.Y + ", bottom " + (legend.GlobalPosition.Y + legend.Size.Y)
                + ", grid area bottom " + (clipRect == null ? -1f : clipRect.GlobalPosition.Y + clipRect.Size.Y));

            // Fit or scroll: the visible area ends above the footer; an overflowing grid shows its scrollbar, a fitting one lies inside it.
            Widget clip = o.Root.FindChild("ClipRect", true);
            Widget footer = o.Root.FindChild("RosterCloseFooter", true);
            Widget scrollbar = o.Root.FindChild("Scrollbar", true);
            if (grid != null && clip != null && footer != null)
            {
                float clipBottom = clip.GlobalPosition.Y + clip.Size.Y;
                bool aboveFooter = clipBottom <= footer.GlobalPosition.Y + 0.5f;
                bool overflow = grid.Size.Y > clip.Size.Y + 0.5f;
                bool inside = tiles.All(t => t.GlobalPosition.X + t.Size.X <= clip.GlobalPosition.X + clip.Size.X + 0.5f);
                bool lastInside = tiles.Count == 0 || tiles.Max(t => t.GlobalPosition.Y + t.Size.Y) <= clipBottom + 0.5f;
                bool fitOrScroll = overflow ? scrollbar != null && scrollbar.IsRecursivelyVisible() : lastInside;
                ctx.Check(tag + ".fits-or-scrolls", aboveFooter && inside && fitOrScroll,
                    "scroll area ends above the footer, tiles inside its width, and the grid fits or shows a scrollbar",
                    "clip bottom " + clipBottom + ", footer top " + footer.GlobalPosition.Y + ", overflow " + overflow + ", tiles inside width " + inside
                    + ", last tile inside " + lastInside + ", scrollbar visible " + (scrollbar != null && scrollbar.IsRecursivelyVisible()));
            }
            else
            {
                ctx.Check(tag + ".fits-or-scrolls", false, "HeroList, ClipRect and RosterCloseFooter exist",
                    "grid " + (grid != null) + ", clip " + (clip != null) + ", footer " + (footer != null));
            }

            string musterText = new TextObject("{=CMS_Muster_ButtonOpen}Muster plan...").ToString();
            bool noMuster = !o.Root.GetAllChildrenOfTypeRecursive<TextWidget>(t => t.Text == musterText && t.IsRecursivelyVisible()).Any();
            ctx.Check(tag + ".no-muster-button", noMuster, "no Muster plan button on the tiles or in the grid view", noMuster ? "ok" : "found");

            foreach (ScenarioStep step in ctx.Screenshot(tag))
            {
                yield return step;
            }

            foreach (ScenarioStep step in CheckPoolRow(ctx, tag, o, stateKey == 6))
            {
                yield return step;
            }

            o.Vm.ExecuteClose();
            bool closed = false;
            foreach (ScenarioStep step in WaitClosed(r => closed = r))
            {
                yield return step;
            }

            ctx.Check(tag + ".closed", closed, "VM close command pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);
        }

        /// <summary>
        /// T-0707 pool row above the grid: fixed row height and box widths, title / slider / value / live line side by side without
        /// overlap, the row ends above the grid. With <paramref name="moveSlider"/> the real slider widget is moved to 10 and back to 0:
        /// the stored percent and the live line follow at once (one screenshot with the pool on). The percent found is restored.
        /// </summary>
        internal static IEnumerable<ScenarioStep> CheckPoolRow(IScenarioContext ctx, string tag, Opened o, bool moveSlider)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            bool expected = service != null && AllowanceSettings.Current.Enabled;
            Widget row = o.Root.FindChild("PoolRow", true);
            bool shown = row != null && row.IsRecursivelyVisible();
            ctx.Check(tag + ".pool.visibility", shown == expected, "the pool row is visible exactly with the allowance on (" + expected + ")", "visible " + shown);
            if (!expected || !shown)
            {
                yield break;
            }

            float scale = o.Root.Context.Scale;
            Widget title = o.Root.FindChild("PoolTitleBox", true);
            Widget sliderBox = o.Root.FindChild("PoolSliderBox", true);
            Widget value = o.Root.FindChild("PoolValue", true);
            TextWidget live = o.Root.FindChild("PoolLive", true) as TextWidget;
            Widget label = o.Root.FindChild("PoolPercentLabel", true);
            SliderWidget slider = o.Root.FindChild("PoolSlider", true) as SliderWidget;
            Widget clip = o.Root.FindChild("ClipRect", true);
            // The window frame, not the UI root: Root.Size is the render size times the UI scale, not the screen size.
            Widget window = o.Root.FindChild("RosterContainer", true);
            if (title == null || sliderBox == null || value == null || live == null || label == null || slider == null || clip == null || window == null)
            {
                ctx.Check(tag + ".pool.widgets", false, "all pool row widgets, ClipRect and RosterContainer exist", "a widget is missing");
                yield break;
            }

            ctx.Check(tag + ".pool.fixed-sizes", Math.Abs(Height(row) - 66 * scale) <= 1.5f && Math.Abs(Width(title) - 190 * scale) <= 1.5f
                && Math.Abs(Width(sliderBox) - 400 * scale) <= 1.5f && Math.Abs(Width(value) - 70 * scale) <= 1.5f && Math.Abs(Width(live) - 420 * scale) <= 1.5f,
                "row height 66 and widths 190 / 400 / 70 / 420 units whatever the texts are",
                "row " + Height(row) + ", title " + Width(title) + ", slider " + Width(sliderBox) + ", value " + Width(value) + ", live " + Width(live) + " px at scale " + scale);
            ctx.Check(tag + ".pool.no-overlap", title.GlobalPosition.X + title.Size.X <= sliderBox.GlobalPosition.X + 0.5f
                && sliderBox.GlobalPosition.X + sliderBox.Size.X <= value.GlobalPosition.X + 0.5f
                && value.GlobalPosition.X + value.Size.X <= live.GlobalPosition.X + 0.5f
                && IsInside(slider, sliderBox),
                "title, slider, value and live line are side by side and the slider stays inside its box",
                "title x " + title.GlobalPosition.X + ", slider x " + sliderBox.GlobalPosition.X + ", value x " + value.GlobalPosition.X + ", live x " + live.GlobalPosition.X);
            ctx.Check(tag + ".pool.above-grid", IsInside(row, window) && label.GlobalPosition.Y + label.Size.Y <= row.GlobalPosition.Y + row.Size.Y + 0.5f
                && row.GlobalPosition.Y + row.Size.Y <= clip.GlobalPosition.Y + 0.5f,
                "the row is inside the window and ends above the grid",
                "row " + row.GlobalPosition.X + "," + row.GlobalPosition.Y + " size " + row.Size + ", window " + window.GlobalPosition.X + ","
                + window.GlobalPosition.Y + " size " + window.Size + ", grid top " + clip.GlobalPosition.Y);

            if (!moveSlider)
            {
                yield break;
            }

            int found = service.EquipPoolPercent;
            try
            {
                slider.ValueInt = 10;
                yield return ScenarioStep.Ticks(3);
                bool recipient;
                EquipPoolPreview pool = service.PreviewEquipPool(Hero.MainHero, out recipient);
                string expectedLine = new TextObject("{=CMS_Pool_Line}{N} heroes x {M} gold per week")
                    .SetTextVariable("N", pool.Recipients).SetTextVariable("M", pool.Share).ToString();
                ctx.Check(tag + ".pool.slider-on", service.EquipPoolPercent == 10 && pool.Recipients > 0 && live.Text == expectedLine,
                    "moving the slider to 10 stores 10 % and the live line shows '" + expectedLine + "'",
                    "stored " + service.EquipPoolPercent + ", recipients " + pool.Recipients + ", line '" + live.Text + "'");
                foreach (ScenarioStep step in ctx.Screenshot("roster-pool-on"))
                {
                    yield return step;
                }

                slider.ValueInt = 0;
                yield return ScenarioStep.Ticks(3);
                string off = new TextObject("{=CMS_Pool_LineOff}off").ToString();
                ctx.Check(tag + ".pool.slider-off", service.EquipPoolPercent == 0 && live.Text == off,
                    "moving the slider to 0 stores 0 and the live line shows '" + off + "'",
                    "stored " + service.EquipPoolPercent + ", line '" + live.Text + "'");
            }
            finally
            {
                service.EquipPoolPercent = found;
            }
        }

        /// <summary>Null when every text of the pool row is on one line inside its widget, else the ones that are not.</summary>
        internal static string PoolTextProblem(Widget root)
        {
            var problems = new List<string>();
            foreach (string id in new[] { "PoolTitle", "PoolValue", "PoolLive", "PoolPercentLabel" })
            {
                TextWidget text = root.FindChild(id, true) as TextWidget;
                string problem = text == null ? "missing" : string.IsNullOrWhiteSpace(text.Text) ? "empty" : DetailDeScenario.TextFitProblem(text);
                if (problem != null)
                {
                    problems.Add(id + ": " + problem);
                }
            }

            return problems.Count == 0 ? null : string.Join("; ", problems);
        }

        private static readonly string[] CombatIconSprites =
        {
            @"General\TroopTypeIcons\icon_troop_type_infantry", @"General\TroopTypeIcons\icon_troop_type_bow",
            @"General\TroopTypeIcons\icon_troop_type_cavalry", @"General\TroopTypeIcons\icon_troop_type_horse_archer",
        };

        private static readonly string[] PartyIconSprites =
        {
            @"SPGeneral\Skills\gui_skills_icon_scouting_tiny", @"SPGeneral\Skills\gui_skills_icon_steward_tiny",
            @"SPGeneral\Skills\gui_skills_icon_engineering_tiny", @"SPGeneral\Skills\gui_skills_icon_medicine_tiny",
        };

        /// <summary>
        /// Gives the hired heroes combat roles (infantry, bow, cavalry, horse archer in turn, the last one stays unset) and
        /// the leader-less ones party roles in the main party (scout, quartermaster and surgeon on one hero, engineer on
        /// another), remembering who held each role before so the finally block can restore it.
        /// </summary>
        internal static bool GiveRoles(IScenarioContext ctx, CompanionSuiteBehavior behavior, List<Hero> hired, Dictionary<PartySupportRole, Hero> previousHolders)
        {
            CombatArchetype[] combat = { CombatArchetype.Infantry, CombatArchetype.Bow, CombatArchetype.Cavalry, CombatArchetype.HorseArcher };
            for (int i = 0; i < combat.Length && i < hired.Count - 1; i++)
            {
                CompanionProfile profile = behavior.GetProfile(hired[i]);
                profile.SetManualArchetype(combat[i]);
                behavior.SetProfile(hired[i], profile);
            }

            // hired[0] leads an own party; the others travel with the main party where the roles can be assigned.
            List<Hero> inMainParty = hired.Where(h => h.PartyBelongedTo == MobileParty.MainParty).ToList();
            if (inMainParty.Count < 2)
            {
                ctx.Check("setup.roles-given", false, "at least two hired heroes travel with the main party", "only " + inMainParty.Count);
                return false;
            }

            foreach (PartySupportRole role in new[] { PartySupportRole.Scout, PartySupportRole.Quartermaster, PartySupportRole.Engineer, PartySupportRole.Surgeon })
            {
                previousHolders[role] = PartyRoleGateway.GetHolder(role);
            }

            bool scout = PartyRoleGateway.Assign(PartySupportRole.Scout, inMainParty[0]);
            bool surgeon = PartyRoleGateway.Assign(PartySupportRole.Surgeon, inMainParty[0]);
            bool quartermaster = PartyRoleGateway.Assign(PartySupportRole.Quartermaster, inMainParty[0]);
            bool engineer = PartyRoleGateway.Assign(PartySupportRole.Engineer, inMainParty[1]);
            ctx.Check("setup.roles-given", scout || surgeon || quartermaster || engineer,
                "at least one party role was assigned to a hired hero (vanilla may cap roles per hero)",
                "scout " + scout + ", surgeon " + surgeon + ", quartermaster " + quartermaster + ", engineer " + engineer);
            return true;
        }

        /// <summary>
        /// click.*: real mouse clicks through the engine's hit test (TestRig UiClick) on the first (the player), the first companion,
        /// a middle and the last tile, then on the combat and party corner icons. Each click must land on that tile's button,
        /// open what that tile opens (companion: view C, the hero detail, for exactly that hero, the roster staying on top, no inquiry;
        /// player: the detail block) and write its line to the mod log. A tile below the visible area is scrolled into view first.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckTileClicks(IScenarioContext ctx, string tag, int tileCount, bool rolesGiven)
        {
            var indices = new List<int> { 0 };
            foreach (int i in new[] { 1, tileCount / 2, tileCount - 1 })
            {
                if (i >= 0 && i < tileCount && !indices.Contains(i))
                {
                    indices.Add(i);
                }
            }

            foreach (int index in indices)
            {
                Opened o = new Opened();
                foreach (ScenarioStep step in OpenWindow(o))
                {
                    yield return step;
                }

                string id = "click." + tag + ".tile-" + index;
                ctx.Check(id + ".opened", o.Vm != null && o.Vm.Heroes.Count == tileCount, "the window opens with " + tileCount + " tiles",
                    o.Vm == null ? "not opened: " + ScreenManager.TopScreen : "tiles " + o.Vm.Heroes.Count);
                if (o.Vm == null || o.Vm.Heroes.Count != tileCount)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);
                List<Widget> widgets = TileWidgets(o.Root);
                ButtonWidget tile = index >= widgets.Count ? null : widgets[index] as ButtonWidget;
                ctx.Check(id + ".found", tile != null, "tile " + index + " of the roster is a button", tile == null ? "missing" : "ok");
                if (tile == null)
                {
                    yield break;
                }

                foreach (ScenarioStep step in ScrollIntoView(ctx, id, o, tile))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in ClickAndVerify(ctx, id, o, tile, o.Vm.Heroes[index], null))
                {
                    yield return step;
                }
            }

            if (!rolesGiven)
            {
                yield break;
            }

            foreach (bool combat in new[] { true, false })
            {
                Opened o = new Opened();
                foreach (ScenarioStep step in OpenWindow(o))
                {
                    yield return step;
                }

                string id = "click." + tag + (combat ? ".combat-icon" : ".party-icon");
                if (o.Vm == null)
                {
                    ctx.Check(id + ".opened", false, "the window opens", "not opened: " + ScreenManager.TopScreen);
                    yield break;
                }

                yield return ScenarioStep.Ticks(3);
                string[] sprites = combat ? CombatIconSprites : PartyIconSprites;
                List<Widget> widgets = TileWidgets(o.Root);
                ButtonWidget tile = null;
                Widget icon = null;
                for (int i = 1; i < widgets.Count && icon == null; i++)
                {
                    ButtonWidget candidate = widgets[i] as ButtonWidget;
                    Widget found = candidate == null ? null : candidate.GetAllChildrenRecursive(x => x != null)
                        .FirstOrDefault(w => sprites.Contains(SpriteNameOf(w)) && w.IsRecursivelyVisible() && Width(w) > 0f && Height(w) > 0f);
                    if (found != null)
                    {
                        tile = candidate;
                        icon = found;
                    }
                }

                ctx.Check(id + ".found", icon != null, "a companion tile shows a " + (combat ? "combat" : "party") + " role icon",
                    icon == null ? "none visible on any tile" : "ok");
                if (icon == null)
                {
                    yield break;
                }

                foreach (ScenarioStep step in ScrollIntoView(ctx, id, o, tile))
                {
                    yield return step;
                }

                float iconCentre = icon.GlobalPosition.X + icon.Size.X / 2f;
                float tileCentre = tile.GlobalPosition.X + tile.Size.X / 2f;
                ctx.Check(id + ".corner", combat ? iconCentre < tileCentre : iconCentre > tileCentre,
                    combat ? "the combat icon sits in the left half of its tile" : "the party icon sits in the right half of its tile",
                    "icon centre " + iconCentre + ", tile centre " + tileCentre);

                int index = widgets.IndexOf(tile);
                foreach (ScenarioStep step in ClickAndVerify(ctx, id, o, tile, o.Vm.Heroes[index], icon))
                {
                    yield return step;
                }
            }
        }

        /// <summary>View C for one hero: shown through the tile, grid and subtitle hidden, screenshot, Back to the grid, then Close.</summary>
        private static IEnumerable<ScenarioStep> CheckHeroDetailView(IScenarioContext ctx, Hero hero)
        {
            Opened o = new Opened();
            foreach (ScenarioStep step in OpenWindow(o))
            {
                yield return step;
            }

            if (o.Vm == null)
            {
                ctx.Check("detail-c.opened", false, "the window opens", "not opened: " + ScreenManager.TopScreen);
                yield break;
            }

            yield return ScenarioStep.Ticks(8);
            RosterItemVM tile = o.Vm.Heroes.FirstOrDefault(t => t.Hero == hero);
            ctx.Check("detail-c.tile", tile != null, "the party leader has a tile", tile == null ? "missing" : "ok");
            if (tile == null)
            {
                yield break;
            }

            tile.ExecuteSelect();
            yield return ScenarioStep.Ticks(8);
            Widget detail = FindVisible(o.Root, "HeroDetail");
            Widget grid = o.Root.FindChild("HeroSections", true);
            Widget subtitle = o.Root.FindChild("RosterSubtitle", true);
            bool shown = o.Vm.IsHeroDetailOpen && o.Vm.HeroDetail.Hero == hero && detail != null && Width(detail) > 0f && Height(detail) > 0f
                && (grid == null || !grid.IsRecursivelyVisible()) && ScreenManager.TopScreen is RosterGauntletScreen && !InformationManager.IsAnyInquiryActive();
            ctx.Check("detail-c.shown", shown, "view C for the leader is visible, the grid is hidden, the roster is on top, no inquiry",
                "open " + o.Vm.IsHeroDetailOpen + ", detail " + (detail == null ? "missing/hidden" : "visible") + ", grid visible " + (grid != null && grid.IsRecursivelyVisible()));
            ctx.Check("detail-c.subtitle-hidden", subtitle != null && !subtitle.IsRecursivelyVisible() && !o.Vm.ShowSubtitle,
                "the subtitle is hidden in view C", subtitle == null ? "subtitle widget not found" : "recursively visible " + subtitle.IsRecursivelyVisible());

            Widget loadout = detail == null ? null : detail.FindChild("DetailLoadoutRow", true);
            ctx.Check("detail-c.loadout-row", loadout != null && loadout.IsRecursivelyVisible(), "the loadout row is visible in the screenshot",
                loadout == null ? "missing" : "visible " + loadout.IsRecursivelyVisible());

            foreach (ScenarioStep step in ctx.Screenshot("roster-detail-c"))
            {
                yield return step;
            }

            o.Vm.HeroDetail.ExecuteBack();
            yield return ScenarioStep.Ticks(4);
            Widget gridAgain = o.Root.FindChild("HeroSections", true);
            ctx.Check("detail-c.back-to-grid", !o.Vm.IsHeroDetailOpen && o.Vm.ShowRows && gridAgain != null && gridAgain.IsRecursivelyVisible()
                && FindVisible(o.Root, "HeroDetail") == null && ScreenManager.TopScreen is RosterGauntletScreen,
                "Back hides view C and shows the grid again, the window stays open", "open " + o.Vm.IsHeroDetailOpen + ", show rows " + o.Vm.ShowRows);

            o.Vm.ExecuteClose();
            bool closed = false;
            foreach (ScenarioStep step in WaitClosed(r => closed = r))
            {
                yield return step;
            }

            ctx.Check("detail-c.closed", closed, "Close pops the roster screen", closed ? "popped" : "still " + ScreenManager.TopScreen);
        }

        /// <summary>State of one run of view C on one hero: the open window, the tile tag used in the check ids and the click bookkeeping.</summary>
        private sealed class DetailRun
        {
            public IScenarioContext Ctx;
            public Opened O = new Opened();
            public string Tag;
            public Hero Hero;
            public string Name;
            public bool InquirySeen;
            public long LastLogStart;

            /// <summary>The hero's allowance account as found before any click (D19 shopping row), put back first in the finally.</summary>
            public bool AccountHad;
            public int AccountWeekly;
            public bool AccountUnlimited;
            public int AccountBalance;
            public bool AccountShops;

            /// <summary>The player's gold before the shopping checks changed it; -1 = not changed. Put back in the finally.</summary>
            public int GoldStart = -1;

            /// <summary>True while the player's gold is the arranged value (not yet put back).</summary>
            public bool GoldChanged;

            public HeroDetailVM Vm
            {
                get { return O.Vm.HeroDetail; }
            }

            public string Id(string element)
            {
                return "click.c." + Tag + "." + element;
            }

            /// <summary>A widget inside the HeroDetail block by its Id, or null.</summary>
            public Widget Find(string id)
            {
                Widget detail = O.Root == null ? null : O.Root.FindChild("HeroDetail", true);
                return detail == null ? null : detail.FindChild(id, true);
            }
        }

        /// <summary>
        /// click.c.*: view C of the first, a middle and the last hired companion (tile order) and of the party leader (hired[0], the
        /// one with the Muster button). Each run opens the view by a real tile click, then clicks every button of the view by a real
        /// hit-test click and checks the effect and the log line; Back and Close are clicked as well. Profiles are put back afterwards.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckDetailClicks(IScenarioContext ctx, CompanionSuiteBehavior behavior, List<Hero> hired)
        {
            Hero leader = hired[0];
            Opened probe = new Opened();
            foreach (ScenarioStep step in OpenWindow(probe))
            {
                yield return step;
            }

            if (probe.Vm == null)
            {
                ctx.Check("click.c.opened", false, "the window opens", "not opened: " + ScreenManager.TopScreen);
                yield break;
            }

            List<Hero> order = probe.Vm.Heroes.Select(t => t.Hero).Where(h => h != null && h != leader && hired.Contains(h)).ToList();
            probe.Vm.ExecuteClose();
            foreach (ScenarioStep step in WaitClosed(r => { }))
            {
                yield return step;
            }

            ctx.Check("click.c.tiles-available", order.Count > 0, "at least one hired companion besides the leader has a tile",
                "companion tiles " + order.Count);
            var picks = new List<KeyValuePair<string, Hero>>();
            var seen = new List<Hero>();
            string[] tags = { "first", "mid", "last" };
            int[] at = { 0, order.Count / 2, order.Count - 1 };
            for (int i = 0; i < tags.Length && order.Count > 0; i++)
            {
                if (!seen.Contains(order[at[i]]))
                {
                    seen.Add(order[at[i]]);
                    picks.Add(new KeyValuePair<string, Hero>(tags[i], order[at[i]]));
                }
            }

            picks.Add(new KeyValuePair<string, Hero>("leader", leader));
            foreach (KeyValuePair<string, Hero> pick in picks)
            {
                foreach (ScenarioStep step in CheckDetailForHero(ctx, behavior, pick.Key, pick.Value, pick.Value == leader))
                {
                    yield return step;
                }
            }
        }

        private static IEnumerable<ScenarioStep> CheckDetailForHero(IScenarioContext ctx, CompanionSuiteBehavior behavior, string tag, Hero hero, bool isLeader)
        {
            var r = new DetailRun { Ctx = ctx, Tag = tag, Hero = hero, Name = hero.Name.ToString() };
            string name = r.Name;
            CompanionProfile original = behavior.GetProfile(hero);
            AllowanceAccount accountFound = ReadAccount(hero);
            r.AccountHad = accountFound != null;
            if (accountFound != null)
            {
                r.AccountWeekly = accountFound.Percent;
                r.AccountUnlimited = accountFound.Unlimited;
                r.AccountBalance = accountFound.Balance;
                r.AccountShops = accountFound.ShopsOnOwn;
            }

            // Equip now moves items between the shared main inventory and the hero; both are put back in the finally.
            ItemRoster inventory = MobileParty.MainParty.ItemRoster;
            Dictionary<string, ItemRosterElement> inventoryBefore = RosterRows(inventory);
            EquipmentElement[] gearBefore = GearOf(hero);
            string accountRestoreError = null;
            try
            {
                CompanionFixture.GivePoints(hero, 3, 1);
                foreach (ScenarioStep step in OpenViaTile(r, "open", true))
                {
                    yield return step;
                }

                if (r.O.Vm == null || !r.O.Vm.IsHeroDetailOpen || r.O.Vm.HeroDetail.Hero != hero)
                {
                    yield break;
                }

                CheckDetailGeometry(ctx, r.Id("geometry.detail-normal"), r.O.Root, "normal state", true);
                CheckSkillSheet(ctx, r.Id("sheet"), r.O.Root, r.O.Vm.HeroDetail);

                // ---- Suggestion text: the skill is named in the game language, never by its raw StringId (T-0670).
                string rawInSuggestion = CompanionFixture.RawSkillIdsIn(r.Vm.SuggestionText);
                ctx.Check(r.Id("suggestion.no-raw-skill-id"), rawInSuggestion.Length == 0,
                    "SuggestionText contains no raw skill StringId as a whole word", rawInSuggestion.Length == 0 ? "'" + r.Vm.SuggestionText + "'"
                    : "raw id(s) " + rawInSuggestion + " in '" + r.Vm.SuggestionText + "'");

                // ---- Role: a role other than the current one pins it, Automatic drops the pin again.
                Widget roleGrid = r.Find("DetailRoleGrid");
                // One button per assignable role plus Automatic (last); derived so a new role can't silently break this.
                int roleButtons = HeroDetailRules.AssignableArchetypes.Count + 1;
                int resetAt = roleButtons - 1;
                bool allRoles = roleGrid != null && roleGrid.ChildCount == roleButtons && r.Vm.RoleOptions.Count == roleButtons
                    && r.Vm.RoleOptions[resetAt].IsReset;
                ctx.Check(r.Id("role-grid"), allRoles, "the role grid holds " + roleButtons + " buttons, one per role option, Automatic last",
                    roleGrid == null ? "grid missing" : "buttons " + roleGrid.ChildCount + ", options " + r.Vm.RoleOptions.Count);
                if (allRoles)
                {
                    CompanionProfile current = behavior.GetProfile(hero);
                    int pickIndex = r.Vm.RoleOptions[0].Archetype != current.Archetype ? 0 : 1;
                    HeroRoleOptionVM option = r.Vm.RoleOptions[pickIndex];
                    foreach (ScenarioStep step in ClickInDetail(r, "role-" + option.Archetype.ToString().ToLowerInvariant(), roleGrid.GetChild(pickIndex),
                        () =>
                        {
                            CompanionProfile p = behavior.GetProfile(hero);
                            int selected = r.Vm.RoleOptions.Count(o => o.IsSelected);
                            return p.Archetype == option.Archetype && p.ArchetypeSource == ValueSource.ManualOverride && option.IsSelected && selected == 1
                                ? null : "profile " + p.Archetype + "/" + p.ArchetypeSource + ", option selected " + option.IsSelected + ", selected options " + selected;
                        },
                        () => ((ButtonWidget)roleGrid.GetChild(pickIndex)).IsSelected ? null : "the button does not show IsSelected",
                        "UI click: hero detail role " + option.Archetype + " " + name,
                        "UI result: hero detail role " + name + ": " + current.Archetype + " -> " + option.Archetype + " (ManualOverride)"))
                    {
                        yield return step;
                    }

                    HeroRoleOptionVM reset = r.Vm.RoleOptions[resetAt];
                    foreach (ScenarioStep step in ClickInDetail(r, "role-automatic", roleGrid.GetChild(resetAt),
                        () =>
                        {
                            CompanionProfile p = behavior.GetProfile(hero);
                            return p.ArchetypeSource == ValueSource.Suggested && reset.IsReset && reset.IsSelected && !option.IsSelected
                                ? null : "profile source " + p.ArchetypeSource + ", Automatic selected " + reset.IsSelected + ", pinned option selected " + option.IsSelected;
                        },
                        () => ((ButtonWidget)roleGrid.GetChild(resetAt)).IsSelected ? null : "the Automatic button does not show IsSelected",
                        "UI click: hero detail role automatic " + name,
                        "UI result: hero detail role automatic " + name + ": " + option.Archetype + " -> "))
                    {
                        yield return step;
                    }
                }

                // ---- Loadout preferences (G3): visible on every hero; clicked through every value on the first one.
                foreach (ScenarioStep step in CheckLoadoutRow(r, behavior))
                {
                    yield return step;
                }

                // ---- Auto-equip: flips, then is restored.
                foreach (ScenarioStep step in CheckToggle(r, behavior, "auto-equip", "DetailAutoEquipButton", "auto-equip", p => p.EquipAutomation,
                    vm => vm.IsAutoEquipOn, l => l == AutomationLevel.Auto, "roster-detail-autoequip"))
                {
                    yield return step;
                }

                // ---- Shopping row (D19): toggle, plus, minus on the allowance account; hidden for the party leader.
                foreach (ScenarioStep step in CheckShoppingRow(r, behavior, isLeader))
                {
                    yield return step;
                }

                // ---- Equip now: clickable in the main party; disabled and without effect outside it.
                Widget equip = r.Find("DetailEquipNowButton");
                bool inParty = hero.PartyBelongedTo == MobileParty.MainParty;
                ctx.Check(r.Id("equip-now.enabled-matches-party"), equip != null && r.Vm.EquipNowEnabled == inParty && equip.IsEnabled == inParty,
                    "the button is enabled exactly when the hero travels in the main party (" + inParty + ")",
                    equip == null ? "button missing" : "VM " + r.Vm.EquipNowEnabled + ", widget " + equip.IsEnabled);
                if (inParty)
                {
                    foreach (ScenarioStep step in ClickInDetail(r, "equip-now", equip,
                        () => r.Vm.ResultText.Length > 0 ? null : "no result text shown",
                        null,
                        "UI click: hero detail equip now " + name,
                        "UI result: hero detail equip now " + name + ": ",
                        "slot(s) changed"))
                    {
                        yield return step;
                    }
                }
                else if (equip != null)
                {
                    string resultBefore = r.Vm.ResultText;
                    long start = CompanionFixture.LogLength();
                    UiClickResult disabledClick = UiClick.Click(equip);
                    string disabledLog = (CompanionFixture.ReadLogSince(start) ?? string.Empty);
                    ctx.Check(r.Id("equip-now.disabled-no-effect"), !disabledLog.Contains("slot(s) changed") && r.Vm.ResultText == resultBefore,
                        "a click on the disabled button changes no equipment and shows no result",
                        disabledClick.Describe() + "; log has 'slot(s) changed' " + disabledLog.Contains("slot(s) changed") + ", result text '" + r.Vm.ResultText + "'");
                    yield return ScenarioStep.Ticks(3);
                }

                // ---- Develop now: the first click arms, Cancel changes nothing, arm again and Confirm applies.
                Widget develop = r.Find("DetailDevelopButton");
                string developBefore = DevelopState(hero);
                if (!r.Vm.DevelopEnabled)
                {
                    ctx.Log("develop.preview-no-raw-skill-id skipped for " + name + ": no pending development, nothing to arm");
                    ctx.Check(r.Id("develop.disabled-when-nothing"), develop != null && !develop.IsEnabled,
                        "nothing to apply: the Develop now button is disabled", develop == null ? "button missing" : "enabled " + develop.IsEnabled);
                    if (develop != null)
                    {
                        UiClickResult none = UiClick.Click(develop);
                        ctx.Check(r.Id("develop.disabled-no-effect"), !r.Vm.IsDevelopArmed && DevelopState(hero) == developBefore,
                            "a click on the disabled button arms nothing and changes nothing", none.Describe() + "; armed " + r.Vm.IsDevelopArmed);
                        yield return ScenarioStep.Ticks(3);
                    }
                }
                else
                {
                    foreach (ScenarioStep step in ClickInDetail(r, "develop", develop,
                        () => r.Vm.IsArmed && r.Vm.IsDevelopArmed ? null : "armed " + r.Vm.IsArmed + ", IsDevelopArmed " + r.Vm.IsDevelopArmed,
                        () => ArmedBlockProblem(r, true),
                        "UI click: hero detail develop now " + name,
                        "UI result: hero detail develop now " + name + ": armed,"))
                    {
                        yield return step;
                    }

                    CheckDetailGeometry(ctx, r.Id("geometry.detail-armed"), r.O.Root, "armed development state", true);

                    string rawInPreview = CompanionFixture.RawSkillIdsIn(r.Vm.PreviewText);
                    string previewFlat = r.Vm.PreviewText.Replace("\n", " | ");
                    ctx.Check(r.Id("develop.preview-no-raw-skill-id"), r.Vm.PreviewText.Length > 0 && rawInPreview.Length == 0,
                        "the armed PreviewText is not empty and has no raw skill StringId as a whole word",
                        rawInPreview.Length == 0 ? "'" + previewFlat + "'" : "raw id(s) " + rawInPreview + " in '" + previewFlat + "'");

                    foreach (ScenarioStep step in ClickInDetail(r, "develop-cancel", r.Find("DetailDevelopCancelButton"),
                        () => !r.Vm.IsArmed && !r.Vm.IsDevelopArmed && DevelopState(hero) == developBefore
                            ? null : "armed " + r.Vm.IsArmed + ", state changed " + (DevelopState(hero) != developBefore),
                        () => ArmedBlockProblem(r, false),
                        "UI click: hero detail develop cancel " + name,
                        "UI result: hero detail develop now " + name + ": cancelled, nothing applied"))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in ClickInDetail(r, "develop-rearm", r.Find("DetailDevelopButton"),
                        () => r.Vm.IsArmed ? null : "not armed again",
                        () => ArmedBlockProblem(r, true),
                        "UI click: hero detail develop now " + name))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in ClickInDetail(r, "develop-confirm", r.Find("DetailDevelopConfirmButton"),
                        () => !r.Vm.IsArmed && DevelopState(hero) != developBefore
                            ? null : "armed " + r.Vm.IsArmed + ", state unchanged " + (DevelopState(hero) == developBefore) + " (" + DevelopState(hero) + ")",
                        () => ArmedBlockProblem(r, false),
                        "UI click: hero detail develop confirm " + name,
                        "UI result: hero detail develop now " + name + ": "))
                    {
                        yield return step;
                    }
                }

                // ---- Cycle development: Off -> Suggest -> Auto -> Off, three clicks back to the start.
                AutomationLevel level = behavior.GetProfile(hero).DevelopmentAutomation;
                AutomationLevel start3 = level;
                for (int click = 1; click <= 3; click++)
                {
                    AutomationLevel previous = level;
                    level = previous == AutomationLevel.Off ? AutomationLevel.Suggest : previous == AutomationLevel.Suggest ? AutomationLevel.Auto : AutomationLevel.Off;
                    AutomationLevel expected = level;
                    foreach (ScenarioStep step in ClickInDetail(r, "cycle-dev.click" + click, r.Find("DetailCycleDevelopmentButton"),
                        () => behavior.GetProfile(hero).DevelopmentAutomation == expected ? null : "level " + behavior.GetProfile(hero).DevelopmentAutomation,
                        null,
                        "UI click: hero detail development automation " + name,
                        "UI result: hero detail development automation " + name + ": " + previous + " -> " + expected))
                    {
                        yield return step;
                    }

                    CheckFlagButton(r, "cycle-dev.click" + click, "DetailCycleDevelopmentButton", r.Vm.IsDevelopmentAutomationOn, expected != AutomationLevel.Off,
                        "Suggest and Auto count as on");
                }

                ctx.Check(r.Id("cycle-dev.back-to-start"), behavior.GetProfile(hero).DevelopmentAutomation == start3,
                    "three clicks lead back to " + start3, "level " + behavior.GetProfile(hero).DevelopmentAutomation);

                // ---- Party automation: toggles, then is restored.
                foreach (ScenarioStep step in CheckToggle(r, behavior, "party-auto", "DetailPartyAutoButton", "party-role automation", p => p.PartyRoleAutomation,
                    vm => vm.IsPartyRoleAutomationOn, l => l != AutomationLevel.Off, null))
                {
                    yield return step;
                }

                // ---- Muster plan: only on the party leader; the roster closes and the Muster window opens.
                Widget muster = r.Find("DetailMusterButton");
                bool musterVisible = muster != null && muster.IsRecursivelyVisible();
                ctx.Check(r.Id("muster.visibility"), musterVisible == isLeader && r.Vm.CanMuster == isLeader,
                    "the Muster button is visible exactly for the party leader (" + isLeader + ")",
                    "widget visible " + musterVisible + ", CanMuster " + r.Vm.CanMuster);
                if (isLeader && musterVisible)
                {
                    foreach (ScenarioStep step in ClickInDetail(r, "muster", muster,
                        () => ScreenManager.TopScreen is RosterGauntletScreen ? "the roster is still on top" : null,
                        null,
                        "UI click: hero detail muster plan " + name,
                        "UI result: hero detail muster plan " + name + ": opened"))
                    {
                        yield return step;
                    }

                    ctx.Check(r.Id("muster.not-refused"),
                        !(CompanionFixture.ReadLogSince(r.LastLogStart) ?? string.Empty).Contains("UI result: hero detail muster plan " + name + ": refused"),
                        "the hand-off to the Muster window is not refused", "the log says the hand-off was refused");

                    bool musterUp = false;
                    for (int tick = 0; tick < ScreenWaitTicks && !musterUp; tick++)
                    {
                        musterUp = ScreenManager.TopScreen is MusterGauntletScreen;
                        if (!musterUp)
                        {
                            yield return ScenarioStep.Ticks(1);
                        }
                    }

                    ctx.Check(r.Id("muster.window-opens"), musterUp, "the Muster window is on top after the click",
                        "top " + ScreenManager.TopScreen);
                    if (musterUp)
                    {
                        FieldInfo field = typeof(MusterGauntletScreen).GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
                        MusterVM musterVm = field == null ? null : field.GetValue(ScreenManager.TopScreen) as MusterVM;
                        if (musterVm != null)
                        {
                            musterVm.ExecuteCancel();
                        }

                        bool musterGone = false;
                        for (int tick = 0; tick < CloseWaitTicks && !musterGone; tick++)
                        {
                            yield return ScenarioStep.Ticks(1);
                            musterGone = !(ScreenManager.TopScreen is MusterGauntletScreen) && !(Game.Current.GameStateManager.ActiveState is MusterState);
                        }

                        ctx.Check(r.Id("muster.window-closes"), musterVm != null && musterGone, "the Muster window closes through its own Cancel path",
                            "view model " + (musterVm != null) + ", top " + ScreenManager.TopScreen + ", state " + Game.Current.GameStateManager.ActiveState);
                        if (!musterGone)
                        {
                            yield break;
                        }
                    }
                    else
                    {
                        yield break;
                    }

                    foreach (ScenarioStep step in OpenViaTile(r, "reopen-after-muster", true))
                    {
                        yield return step;
                    }

                    if (r.O.Vm == null || !r.O.Vm.IsHeroDetailOpen)
                    {
                        yield break;
                    }
                }

                // ---- Back: the grid is visible again, view C hidden. Then a second tile click and Close from view C.
                foreach (ScenarioStep step in ClickInDetail(r, "back", r.Find("DetailBackButton"),
                    () => r.O.Vm.IsHeroDetailOpen ? "view C is still open" : null,
                    () =>
                    {
                        Widget grid = r.O.Root.FindChild("HeroSections", true);
                        return r.O.Vm.ShowRows && grid != null && grid.IsRecursivelyVisible() && FindVisible(r.O.Root, "HeroDetail") == null
                            ? null : "grid visible " + (grid != null && grid.IsRecursivelyVisible()) + ", HeroDetail visible " + (FindVisible(r.O.Root, "HeroDetail") != null);
                    },
                    "UI click: hero detail back " + name,
                    "UI window: hero detail " + name + " closed"))
                {
                    yield return step;
                }

                ctx.Check(r.Id("no-inquiry"), !r.InquirySeen && !InformationManager.IsAnyInquiryActive(),
                    "no inquiry opened by any click in view C", "seen " + r.InquirySeen + ", active now " + InformationManager.IsAnyInquiryActive());

                foreach (ScenarioStep step in OpenViaTile(r, "reopen", false))
                {
                    yield return step;
                }

                if (r.O.Vm == null || !r.O.Vm.IsHeroDetailOpen)
                {
                    yield break;
                }

                foreach (ScenarioStep step in ClickInDetail(r, "close", r.O.Root.FindChild("RosterCloseButton", true), null, null, "UI click: roster Close"))
                {
                    yield return step;
                }

                bool closed = false;
                foreach (ScenarioStep step in WaitClosed(res => closed = res))
                {
                    yield return step;
                }

                bool clear = !InformationManager.IsAnyInquiryActive() && !(ScreenManager.TopScreen is RosterGauntletScreen) && !(ScreenManager.TopScreen is MusterGauntletScreen);
                ctx.Check(r.Id("close.closed"), closed && clear, "Close from view C pops the roster and leaves no window or inquiry on top",
                    "closed " + closed + ", top " + ScreenManager.TopScreen + ", inquiry " + InformationManager.IsAnyInquiryActive());
                ctx.Check(r.Id("close.logged"), (CompanionFixture.ReadLogSince(r.LastLogStart) ?? string.Empty).Contains("UI window: hero detail " + name + " closed"),
                    "the log records the end of the hero detail", "line missing after offset " + r.LastLogStart);
            }
            finally
            {
                try
                {
                    RestoreAccount(r);
                }
                catch (Exception ex)
                {
                    accountRestoreError = ex.GetType().Name + " " + ex.Message;
                }

                try
                {
                    if (r.GoldChanged)
                    {
                        SetPlayerGold(r.GoldStart);
                        r.GoldChanged = false;
                    }
                }
                catch (Exception ex)
                {
                    accountRestoreError = (accountRestoreError == null ? string.Empty : accountRestoreError + "; ") + "gold " + ex.GetType().Name + " " + ex.Message;
                }

                behavior.SetProfile(hero, original);
                RestoreRoster(inventory, inventoryBefore);
                RestoreGear(hero, gearBefore);
            }

            ctx.Check(r.Id("shopping.account-restore-ran"), accountRestoreError == null && (r.GoldStart < 0 || Hero.MainHero.Gold == r.GoldStart),
                "putting the allowance account and the player's gold back raised no error and the gold is as found",
                accountRestoreError ?? "ok");

            string inventoryDiff = DescribeRosterDiff(inventoryBefore, RosterRows(inventory));
            bool gearSame = GearOf(hero).Select(ItemKey).SequenceEqual(gearBefore.Select(ItemKey));
            ctx.Check(r.Id("equip-now.restore-ok"), inventoryDiff.Length == 0 && gearSame,
                "the main inventory and the hero's battle equipment are back to what they were before the clicks",
                "inventory differences: " + (inventoryDiff.Length == 0 ? "none" : inventoryDiff) + "; equipment restored " + gearSame);

            AllowanceAccount accountNow = ReadAccount(hero);
            bool accountSame = r.AccountHad
                ? accountNow != null && accountNow.Percent == r.AccountWeekly && accountNow.Unlimited == r.AccountUnlimited
                    && accountNow.Balance == r.AccountBalance && accountNow.ShopsOnOwn == r.AccountShops
                : accountNow == null;
            ctx.Check(r.Id("shopping.account-restored"), accountSame, "the allowance account is exactly as found before the clicks ("
                + (r.AccountHad ? "weekly " + r.AccountWeekly + ", unlimited " + r.AccountUnlimited + ", balance " + r.AccountBalance + ", shops " + r.AccountShops : "no account") + ")",
                accountNow == null ? "no account" : "weekly " + accountNow.Percent + ", unlimited " + accountNow.Unlimited + ", balance " + accountNow.Balance + ", shops " + accountNow.ShopsOnOwn);

            CompanionProfile now = behavior.GetProfile(hero);
            ctx.Check(r.Id("profile-restored"), now.Archetype == original.Archetype && now.ArchetypeSource == original.ArchetypeSource
                && now.EquipAutomation == original.EquipAutomation && now.DevelopmentAutomation == original.DevelopmentAutomation
                && now.PartyRoleAutomation == original.PartyRoleAutomation, "the profile is back to what it was before the clicks",
                now.Archetype + "/" + now.ArchetypeSource + ", equip " + now.EquipAutomation + ", dev " + now.DevelopmentAutomation + ", party " + now.PartyRoleAutomation);
        }

        private static void SetPlayerGold(int target)
        {
            int diff = Hero.MainHero.Gold - target;
            if (diff > 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, diff, true);
            }
            else if (diff < 0)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, -diff, true);
            }
        }

        /// <summary>The stored allowance account of a hero (a copy), or null; never creates one, ignores eligibility.</summary>
        private static AllowanceAccount ReadAccount(Hero hero)
        {
            // Raw store, no eligibility filter: a stored account of a hero who is not eligible must still read as stored.
            AllowanceBehavior behavior = Campaign.Current != null ? Campaign.Current.GetCampaignBehavior<AllowanceBehavior>() : null;
            AllowanceAccount account;
            return behavior != null && behavior.TryGetAccount(hero, out account) ? account : null;
        }

        /// <summary>Puts the account back to what <see cref="DetailRun"/> found, including "no account".</summary>
        private static void RestoreAccount(DetailRun r)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            if (service == null)
            {
                return;
            }

            if (r.AccountHad)
            {
                service.Save(r.Hero, new AllowanceAccount(r.AccountWeekly, r.AccountUnlimited, r.AccountBalance, r.AccountShops));
            }
            else
            {
                service.RemoveAccount(r.Hero);
            }
        }

        /// <summary>Sets a known account for the next click and lets the view re-read it (Load runs Rebuild).</summary>
        private static IEnumerable<ScenarioStep> ArrangeAccount(DetailRun r, int weekly, bool unlimited, int balance, bool shops)
        {
            SuiteServices.AllowanceService.Save(r.Hero, new AllowanceAccount(weekly, unlimited, balance, shops));
            r.Vm.Load(r.Hero);
            yield return ScenarioStep.Ticks(3);
        }

        private static string AccountState(Hero hero)
        {
            AllowanceAccount a = ReadAccount(hero);
            return a == null ? "no account" : "weekly " + a.Percent + ", unlimited " + a.Unlimited + ", balance " + a.Balance + ", shops " + a.ShopsOnOwn;
        }

        /// <summary>
        /// D19 shopping row (T-0707). Party leader: row hidden. Pool-funded hero: row visible without a percent stepper; the toggle is
        /// clicked twice (no account counts as On, so the first click opens a 0 % account with shopping off and the second turns it on),
        /// the text names the pool share and the saved gold, an unlimited flag is ignored, an empty balance shows a note and a pool at
        /// 0 % says that nothing is spent. Account and pool percent are restored.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckShoppingRow(DetailRun r, CompanionSuiteBehavior behavior, bool isLeader)
        {
            IScenarioContext ctx = r.Ctx;
            AllowanceService service = SuiteServices.AllowanceService;
            bool expected = !isLeader && service != null && AllowanceSettings.Current.Enabled && service.IsEligible(r.Hero);
            Widget row = r.Find("DetailAllowanceRow");
            Widget toggle = r.Find("DetailShoppingButton");
            bool shown = row != null && row.IsRecursivelyVisible() && toggle != null && toggle.IsRecursivelyVisible();
            ctx.Check(r.Id("shopping.visibility"), shown == expected && r.Vm.ShowShoppingRow == expected,
                "the shopping row is visible exactly for a pool-funded hero with the allowance on (" + expected + "; a party leader never)",
                "widget visible " + shown + ", VM " + r.Vm.ShowShoppingRow);
            if (!expected)
            {
                yield break;
            }

            ctx.Check(r.Id("shopping.no-stepper"), r.Find("DetailAllowanceMinusButton") == null && r.Find("DetailAllowancePlusButton") == null,
                "the row has no percent stepper", "a stepper button exists");

            // Toggle twice from whatever was found.
            bool had = r.AccountHad;
            bool on = HeroShoppingRules.PoolShopsOn(r.AccountHad, r.AccountShops);
            int keptWeekly = r.AccountHad ? r.AccountWeekly : 0;
            bool keptUnlimited = r.AccountHad && r.AccountUnlimited;
            int keptBalance = r.AccountHad ? r.AccountBalance : 0;
            for (int click = 1; click <= 2; click++)
            {
                string before = on ? "On" : "Off";
                bool after = HeroShoppingRules.ShopsAfterToggle(had, on);
                foreach (ScenarioStep step in ClickInDetail(r, "shopping.toggle" + click, r.Find("DetailShoppingButton"),
                    () =>
                    {
                        AllowanceAccount a = ReadAccount(r.Hero);
                        if (a == null || a.ShopsOnOwn != after)
                        {
                            return "account " + AccountState(r.Hero) + ", expected shops " + after;
                        }

                        if (a.Percent != keptWeekly || a.Unlimited != keptUnlimited || a.Balance != keptBalance)
                        {
                            return "expected weekly " + keptWeekly + ", unlimited " + keptUnlimited + ", balance " + keptBalance + ": " + AccountState(r.Hero);
                        }

                        return r.Vm.IsShoppingOn == after ? null : "VM IsShoppingOn " + r.Vm.IsShoppingOn;
                    },
                    () => ((ButtonWidget)r.Find("DetailShoppingButton")).IsSelected == after ? null : "the button's IsSelected is not " + after,
                    "UI click: hero detail shopping " + r.Name,
                    "UI result: hero detail shopping " + r.Name + ": " + before + " -> " + (after ? "On" : "Off")))
                {
                    yield return step;
                }

                had = true;
                on = after;
            }

            ctx.Check(r.Id("shopping.toggle.account-kept"), ReadAccount(r.Hero) != null,
                "switching shopping off keeps the account (it is the already-considered marker)", AccountState(r.Hero));

            // The note depends on Equip level, balance and the player's gold against the reserve, so all three are arranged (put back in the
            // finally of CheckDetailForHero): Equip Auto, gold well above the reserve.
            CompanionProfile arranged = behavior.GetProfile(r.Hero);
            AutomationLevel equipFound = arranged.EquipAutomation;
            arranged.EquipAutomation = AutomationLevel.Auto;
            behavior.SetProfile(r.Hero, arranged);
            if (r.GoldStart < 0)
            {
                r.GoldStart = Hero.MainHero.Gold;
            }

            r.GoldChanged = true;
            SetPlayerGold(PlayerReserve.Current() + 20000);

            int percentFound = service.EquipPoolPercent;
            // The test clan has no income; without a positive basis every pool share is 0.
            Action restoreBasis = CompanionFixture.SeedIncomeBasis(service, 100000);
            try
            {
                service.EquipPoolPercent = 10;

                // Negative case: something saved, gold above the reserve, Equip Auto -> nothing blocks buying, no note. The stored
                // unlimited flag is ignored for a pool-funded hero.
                foreach (ScenarioStep step in ArrangeAccount(r, 0, true, 400, true))
                {
                    yield return step;
                }

                bool recipient;
                EquipPoolPreview pool = service.PreviewEquipPool(r.Hero, out recipient);
                int share = recipient ? pool.Share : 0;
                ctx.Check(r.Id("shopping.share-positive"), recipient && share > 0, "the hero is a recipient with a share above 0 at 10 %",
                    "recipient " + recipient + ", share " + share);
                int next = EquipPool.NextCredit(share, AllowanceSettings.Current.AllowanceCap, 400);
                string expectedText = share > 0 && next == 0
                    ? new TextObject("{=CMS_Detail_PoolShareFull}Saved amount is full: {SAVED} gold, nothing is added").SetTextVariable("SAVED", 400).ToString()
                    : new TextObject("{=CMS_Detail_PoolShare}Weekly pool share: {SHARE} gold. Saved: {SAVED} gold")
                        .SetTextVariable("SHARE", next).SetTextVariable("SAVED", 400).ToString();
                ctx.Check(r.Id("shopping.amount-text"), r.Vm.AllowanceText == expectedText,
                    "the text names the pool share and the saved gold, unlimited ignored: '" + expectedText + "'", "'" + r.Vm.AllowanceText + "'");

                Widget quietNote = r.Find("DetailShoppingNote");
                Widget quietRow = r.Find("DetailAllowanceRow");
                ctx.Check(r.Id("shopping.no-note"), quietRow != null && quietRow.IsRecursivelyVisible() && !r.Vm.ShowShoppingNote && r.Vm.ShoppingNoteText.Length == 0 && (quietNote == null || !quietNote.IsRecursivelyVisible()),
                    "with the row visible, a balance above 0, gold above the reserve and Equip Auto no note shows",
                    "'" + r.Vm.ShoppingNoteText + "', show " + r.Vm.ShowShoppingNote);

                // Empty balance: the one thing that blocks buying is the balance, so exactly that note shows; the geometry check then covers row plus note.
                foreach (ScenarioStep step in ArrangeAccount(r, 0, false, 0, true))
                {
                    yield return step;
                }

                int firstCredit = EquipPool.NextCredit(share, AllowanceSettings.Current.AllowanceCap, 0);
                string expectedNote = firstCredit > 0
                    ? new TextObject("{=CMS_Detail_ShopNoteEmpty}Nothing saved yet: the next allowance day adds {AMOUNT} gold.")
                        .SetTextVariable("AMOUNT", firstCredit).ToString()
                    : new TextObject("{=CMS_Detail_ShopNoteZero}Nothing saved yet: the weekly amount is 0, so nothing is added.").ToString();
                Widget note = r.Find("DetailShoppingNote");
                ctx.Check(r.Id("shopping.note"), r.Vm.ShowShoppingNote && note != null && note.IsRecursivelyVisible() && r.Vm.ShoppingNoteText == expectedNote,
                    "an empty balance (pool 10 %, gold above the reserve, Equip Auto) shows exactly the note '" + expectedNote + "'",
                    "'" + r.Vm.ShoppingNoteText + "', visible " + (note != null && note.IsRecursivelyVisible()));
                CheckDetailGeometry(ctx, r.Id("geometry.detail-shopping-note"), r.O.Root, "shopping row with note", true);
                if (r.Tag == "first")
                {
                    foreach (ScenarioStep step in ctx.Screenshot("roster-detail-shopping"))
                    {
                        yield return step;
                    }
                }

                // Pool off: saved gold is shown as not spent and the note says so.
                service.EquipPoolPercent = 0;
                foreach (ScenarioStep step in ArrangeAccount(r, 0, false, 400, true))
                {
                    yield return step;
                }

                string offText = new TextObject("{=CMS_Detail_PoolShareOff}Pool off. Saved: {SAVED} gold (not spent)").SetTextVariable("SAVED", 400).ToString();
                string offNote = new TextObject("{=CMS_Detail_ShopNotePoolOff}The equipment pool is off: nothing is bought. Set it above the hero tiles.").ToString();
                ctx.Check(r.Id("shopping.pool-off"), r.Vm.AllowanceText == offText && r.Vm.ShoppingNoteText == offNote,
                    "with the pool at 0 % the row says the saved gold is not spent", "'" + r.Vm.AllowanceText + "' / '" + r.Vm.ShoppingNoteText + "'");
            }
            finally
            {
                service.EquipPoolPercent = percentFound;
                restoreBasis?.Invoke();
            }

            // Put the arranged state back here (the finally of CheckDetailForHero stays as the safety net).
            CompanionProfile back = behavior.GetProfile(r.Hero);
            back.EquipAutomation = equipFound;
            behavior.SetProfile(r.Hero, back);
            if (r.GoldChanged)
            {
                SetPlayerGold(r.GoldStart);
                r.GoldChanged = false;
            }

            r.Vm.Load(r.Hero);
            yield return ScenarioStep.Ticks(2);
        }

        /// <summary>
        /// G3: the row under the equipment buttons. On the first companion every axis is clicked through all its values back to
        /// Auto (label, stored value, log line, highlight); the row geometry is checked while all three axes are set.
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckLoadoutRow(DetailRun r, CompanionSuiteBehavior behavior)
        {
            Widget row = r.Find("DetailLoadoutRow");
            r.Ctx.Check(r.Id("loadout.visible"), row != null && row.IsRecursivelyVisible(), "the loadout row is visible",
                row == null ? "missing" : "visible " + row.IsRecursivelyVisible());
            if (r.Tag != "first")
            {
                yield break;
            }

            var axes = new[]
            {
                new LoadoutAxis("melee", "DetailLoadoutMeleeButton", p => p.Melee.ToString(), vm => vm.LoadoutMeleeText,
                    new[] { "OneHandedShield", "TwoHanded", "Auto" }, new[] { "1H + shield", "Two-handed", "Auto" }),
                new LoadoutAxis("polearm", "DetailLoadoutPolearmButton", p => p.Polearm.ToString(), vm => vm.LoadoutPolearmText,
                    new[] { "Yes", "No", "Auto" }, new[] { "Yes", "No", "Auto" }),
                new LoadoutAxis("armor", "DetailLoadoutArmorButton", p => p.Armor.ToString(), vm => vm.LoadoutArmorText,
                    new[] { "Light", "Medium", "Heavy", "Auto" }, new[] { "Light", "Medium", "Heavy", "Auto" }),
            };

            // First pass sets every axis to its first value, the second pass walks the rest back to Auto.
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (LoadoutAxis axis in axes)
                {
                    int from = pass == 0 ? 0 : 1;
                    int to = pass == 0 ? 1 : axis.Values.Length;
                    for (int i = from; i < to; i++)
                    {
                        string before = axis.Stored(behavior.GetProfile(r.Hero).Loadout);
                        string value = axis.Values[i];
                        string label = axis.Labels[i];
                        foreach (ScenarioStep step in ClickInDetail(r, "loadout." + axis.Name + "." + value.ToLowerInvariant(), r.Find(axis.ButtonId),
                            () =>
                            {
                                string stored = axis.Stored(behavior.GetProfile(r.Hero).Loadout);
                                return stored == value && axis.Label(r.Vm) == label ? null : "stored " + stored + ", label '" + axis.Label(r.Vm) + "'";
                            },
                            () =>
                            {
                                var button = r.Find(axis.ButtonId) as ButtonWidget;
                                bool selected = button != null && button.IsSelected;
                                return selected == (value != "Auto") ? null : "IsSelected " + selected + " for " + value;
                            },
                            "UI click: hero detail loadout " + axis.Name + " " + r.Name,
                            "loadout " + r.Name + ": " + axis.Name + " " + before + " -> " + value))
                        {
                            yield return step;
                        }
                    }
                }

                if (pass == 0)
                {
                    CheckDetailGeometry(r.Ctx, r.Id("geometry.detail-loadout-set"), r.O.Root, "all loadout axes set", true);
                }
            }

            LoadoutPreference end = behavior.GetProfile(r.Hero).Loadout;
            r.Ctx.Check(r.Id("loadout.reset"), end.IsDefault, "all three axes are Auto again", end.Describe());
        }

        private sealed class LoadoutAxis
        {
            public LoadoutAxis(string name, string buttonId, Func<LoadoutPreference, string> stored, Func<HeroDetailVM, string> label,
                string[] values, string[] labels)
            {
                Name = name;
                ButtonId = buttonId;
                Stored = stored;
                Label = label;
                Values = values;
                Labels = labels;
            }

            public string Name { get; }
            public string ButtonId { get; }
            public Func<LoadoutPreference, string> Stored { get; }
            public Func<HeroDetailVM, string> Label { get; }
            public string[] Values { get; }
            public string[] Labels { get; }
        }

        /// <summary>Opens view C by a real click on the hero's tile (in a fresh window or the open one), checking the hit, the effect and the log.</summary>
        private static IEnumerable<ScenarioStep> OpenViaTile(DetailRun r, string element, bool newWindow)
        {
            string id = r.Id(element);
            if (newWindow)
            {
                r.O = new Opened();
                foreach (ScenarioStep step in OpenWindow(r.O))
                {
                    yield return step;
                }
            }

            if (r.O.Vm == null)
            {
                r.Ctx.Check(id + ".window", false, "the window opens", "not opened: " + ScreenManager.TopScreen);
                yield break;
            }

            yield return ScenarioStep.Ticks(3);
            RosterItemVM item = r.O.Vm.Heroes.FirstOrDefault(t => t.Hero == r.Hero);
            int index = item == null ? -1 : r.O.Vm.Heroes.IndexOf(item);
            List<Widget> widgets = TileWidgets(r.O.Root);
            ButtonWidget tile = index < 0 || index >= widgets.Count ? null : widgets[index] as ButtonWidget;
            r.Ctx.Check(id + ".tile", tile != null, "the hero has a tile button in the roster", tile == null ? "missing (index " + index + ")" : "index " + index);
            if (tile == null)
            {
                yield break;
            }

            foreach (ScenarioStep step in ScrollIntoView(r.Ctx, id, r.O, tile))
            {
                yield return step;
            }

            r.LastLogStart = CompanionFixture.LogLength();
            UiClickResult click = UiClick.Click(tile);
            bool inquiry = InformationManager.IsAnyInquiryActive();
            r.InquirySeen |= inquiry;
            bool opens = r.O.Vm.IsHeroDetailOpen && r.O.Vm.HeroDetail.Hero == r.Hero && ScreenManager.TopScreen is RosterGauntletScreen && !inquiry;
            string log = (CompanionFixture.ReadLogSince(r.LastLogStart) ?? string.Empty);
            r.Ctx.Check(id + ".points-inside", click.PointInsideTarget, "the click point lies inside the tile", click.Describe());
            r.Ctx.Check(id + ".hit", click.HitTarget && click.Clicked, "the tile button itself takes the click (no child or sibling steals it)",
                click.Describe() + " (tile " + UiClick.Describe(tile) + ")");
            r.Ctx.Check(id + ".opens", opens, "view C opens for " + r.Name + ", the roster stays on top, no inquiry",
                "detail open " + r.O.Vm.IsHeroDetailOpen + ", top " + ScreenManager.TopScreen + ", inquiry " + inquiry);
            r.Ctx.Check(id + ".logged", log.Contains("UI click: roster tile " + r.Name + " -> hero detail") && log.Contains("UI window: hero detail " + r.Name + " opened"),
                "the log records the tile click and the opened hero detail", log.Length == 0 ? "log empty or unreadable" : "line missing");
            yield return ScenarioStep.Ticks(8);
        }

        /// <summary>
        /// One real click on a button of view C: it is visible and enabled, the click point lies inside it, the engine's hit test returns the
        /// button itself, <paramref name="effect"/> (null = fine, else what was found; read right after the click, before the harness
        /// closes inquiries) holds, the log (from an offset taken just before the click) has every needle, and after a few ticks
        /// <paramref name="settled"/> holds (visibility that follows the binding).
        /// </summary>
        private static IEnumerable<ScenarioStep> ClickInDetail(DetailRun r, string element, Widget button, Func<string> effect, Func<string> settled,
            params string[] logNeedles)
        {
            string id = r.Id(element);
            bool usable = button != null && button.IsRecursivelyVisible() && button.IsEnabled && Width(button) > 0f && Height(button) > 0f;
            r.Ctx.Check(id + ".usable", usable, "the button exists, is visible, enabled and sized",
                button == null ? "missing" : "visible " + button.IsRecursivelyVisible() + ", enabled " + button.IsEnabled + ", size " + Width(button) + "x" + Height(button));
            if (!usable)
            {
                yield break;
            }

            r.LastLogStart = CompanionFixture.LogLength();
            UiClickResult click = UiClick.Click(button);
            r.InquirySeen |= InformationManager.IsAnyInquiryActive();
            string problem = effect == null ? null : effect();
            string log = (CompanionFixture.ReadLogSince(r.LastLogStart) ?? string.Empty);
            r.Ctx.Check(id + ".points-inside", click.PointInsideTarget, "the click point lies inside the button", click.Describe());
            r.Ctx.Check(id + ".hit", click.HitTarget && click.Clicked, "the button itself takes the click (no child or sibling steals it)",
                click.Describe() + " (button " + UiClick.Describe(button) + ")");
            if (effect != null)
            {
                r.Ctx.Check(id + ".effect", problem == null, "the click has its effect", problem ?? "ok");
            }

            string missing = string.Empty;
            foreach (string needle in logNeedles)
            {
                if (!log.Contains(needle))
                {
                    missing += (missing.Length > 0 ? " | " : string.Empty) + needle;
                }
            }

            r.Ctx.Check(id + ".logged", missing.Length == 0, "the log has " + string.Join(" | ", logNeedles),
                missing.Length == 0 ? "ok" : (log.Length == 0 ? "log empty or unreadable; missing: " : "missing: ") + missing);
            yield return ScenarioStep.Ticks(3);
            if (settled != null)
            {
                string late = settled();
                r.Ctx.Check(id + ".settled", late == null, "the view follows the change", late ?? "ok");
            }
        }

        /// <summary>
        /// An automation toggle: each click moves the level as HeroDetailRules.Toggle does and logs before -> after (Suggest -> Auto -> Off, Off -> Auto -> Off).
        /// <paramref name="flag"/> reads the VM's On flag the button's IsSelected is bound to; it must follow the level via <paramref name="isOn"/> and the widget must match it.
        /// With a <paramref name="shotPrefix"/> (first companion only) the detail view is screenshotted in the Off and in the On state, as "prefix-off"/"prefix-on".
        /// </summary>
        private static IEnumerable<ScenarioStep> CheckToggle(DetailRun r, CompanionSuiteBehavior behavior, string element, string buttonId, string logName,
            Func<CompanionProfile, AutomationLevel> read, Func<HeroDetailVM, bool> flag, Func<AutomationLevel, bool> isOn, string shotPrefix)
        {
            AutomationLevel start = read(behavior.GetProfile(r.Hero));
            AutomationLevel level = start;
            bool shoot = shotPrefix != null && r.Tag == "first";
            string shotsTaken = string.Empty;
            if (shoot)
            {
                string name = shotPrefix + (flag(r.Vm) ? "-on" : "-off");
                shotsTaken += name;
                foreach (ScenarioStep step in r.Ctx.Screenshot(name))
                {
                    yield return step;
                }
            }

            for (int click = 1; click <= 2; click++)
            {
                AutomationLevel previous = level;
                bool flagBefore = flag(r.Vm);
                level = HeroDetailRules.Toggle(previous);
                AutomationLevel expected = level;
                foreach (ScenarioStep step in ClickInDetail(r, element + ".click" + click, r.Find(buttonId),
                    () => read(behavior.GetProfile(r.Hero)) == expected ? null : "level " + read(behavior.GetProfile(r.Hero)),
                    null,
                    "UI click: hero detail " + logName + " " + r.Name,
                    "UI result: hero detail " + logName + " " + r.Name + ": " + previous + " -> " + expected))
                {
                    yield return step;
                }

                CheckFlagButton(r, element + ".click" + click, buttonId, flag(r.Vm), isOn(expected), "the level decides the flag (auto-equip: only Auto; party roles: Suggest and Auto)");
                if (previous != AutomationLevel.Suggest)
                {
                    r.Ctx.Check(r.Id(element + ".click" + click + ".flag-flipped"), flag(r.Vm) != flagBefore,
                        "the On flag flips with the click (" + previous + " -> " + expected + ")", "before " + flagBefore + ", after " + flag(r.Vm));
                }

                if (shoot)
                {
                    string name = shotPrefix + (flag(r.Vm) ? "-on" : "-off");
                    if (!shotsTaken.Contains(name))
                    {
                        shotsTaken += name;
                        foreach (ScenarioStep step in r.Ctx.Screenshot(name))
                        {
                            yield return step;
                        }
                    }
                }
            }

            AutomationLevel end = read(behavior.GetProfile(r.Hero));
            AutomationLevel twice = HeroDetailRules.Toggle(HeroDetailRules.Toggle(start));
            r.Ctx.Check(r.Id(element + ".restored"), end == twice, "two clicks from " + start + " end on " + twice + " (the real toggle sequence)", "level " + end);
        }

        /// <summary>The On flag matches the level just reached, and the button widget's IsSelected shows exactly that flag (T-0670: Off dark, On highlighted).</summary>
        private static void CheckFlagButton(DetailRun r, string element, string buttonId, bool vmFlag, bool expectedFlag, string rule)
        {
            ButtonWidget button = r.Find(buttonId) as ButtonWidget;
            r.Ctx.Check(r.Id(element + ".flag"), vmFlag == expectedFlag, "the VM On flag is " + expectedFlag + " (" + rule + ")", "flag " + vmFlag);
            r.Ctx.Check(r.Id(element + ".is-selected"), button != null && button.IsSelected == vmFlag,
                "the button widget's IsSelected equals the VM flag (" + vmFlag + ")",
                button == null ? "button missing or not a ButtonWidget" : "IsSelected " + button.IsSelected);
        }

        /// <summary>Null when the armed block (warning, preview, Confirm and Cancel) is shown or hidden as expected, else what was seen.</summary>
        private static string ArmedBlockProblem(DetailRun r, bool armed)
        {
            Widget block = r.Find("DetailDevelopArmed");
            Widget develop = r.Find("DetailDevelopButton");
            bool blockShown = block != null && block.IsRecursivelyVisible();
            bool developShown = develop != null && develop.IsRecursivelyVisible();
            return blockShown == armed && developShown == !armed
                ? null : "armed block visible " + blockShown + ", Develop now visible " + developShown + " (expected " + armed + " / " + !armed + ")";
        }

        private static string ItemKey(EquipmentElement element)
        {
            return (element.Item == null ? "(empty)" : element.Item.StringId) + "|" + (element.ItemModifier == null ? string.Empty : element.ItemModifier.StringId);
        }

        /// <summary>The rows of an item roster by item and modifier (copies, so later changes to the roster do not alter them).</summary>
        private static Dictionary<string, ItemRosterElement> RosterRows(ItemRoster roster)
        {
            var rows = new Dictionary<string, ItemRosterElement>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.Amount > 0)
                {
                    rows[ItemKey(row.EquipmentElement)] = row;
                }
            }

            return rows;
        }

        /// <summary>Row-by-row differences between two roster snapshots ("key before -> after"), empty when equal.</summary>
        private static string DescribeRosterDiff(Dictionary<string, ItemRosterElement> before, Dictionary<string, ItemRosterElement> after)
        {
            var diffs = new List<string>();
            foreach (string key in before.Keys.Union(after.Keys))
            {
                int was = before.ContainsKey(key) ? before[key].Amount : 0;
                int now = after.ContainsKey(key) ? after[key].Amount : 0;
                if (was != now)
                {
                    diffs.Add(key + " " + was + " -> " + now);
                }
            }

            return string.Join(", ", diffs.ToArray());
        }

        /// <summary>Puts the roster back to the snapshot by adding the difference of every row.</summary>
        private static void RestoreRoster(ItemRoster roster, Dictionary<string, ItemRosterElement> before)
        {
            Dictionary<string, ItemRosterElement> current = RosterRows(roster);
            foreach (string key in before.Keys.Union(current.Keys).ToList())
            {
                int was = before.ContainsKey(key) ? before[key].Amount : 0;
                int now = current.ContainsKey(key) ? current[key].Amount : 0;
                if (was != now)
                {
                    roster.AddToCounts(before.ContainsKey(key) ? before[key].EquipmentElement : current[key].EquipmentElement, was - now);
                }
            }
        }

        private static EquipmentElement[] GearOf(Hero hero)
        {
            var slots = new EquipmentElement[(int)EquipmentIndex.NumEquipmentSetSlots];
            for (int slot = 0; slot < slots.Length; slot++)
            {
                slots[slot] = hero.BattleEquipment.GetEquipmentFromSlot((EquipmentIndex)slot);
            }

            return slots;
        }

        private static void RestoreGear(Hero hero, EquipmentElement[] slots)
        {
            for (int slot = 0; slot < slots.Length; slot++)
            {
                hero.BattleEquipment.AddEquipmentToSlotWithoutAgent((EquipmentIndex)slot, slots[slot]);
            }
        }

        /// <summary>Everything development can change on a hero, as one string: free points, spent focus and attributes, perks.</summary>
        private static string DevelopState(Hero hero)
        {
            int focus = 0;
            foreach (SkillObject skill in Skills.All)
            {
                focus += hero.HeroDeveloper.GetFocus(skill);
            }

            int attributes = 0;
            foreach (CharacterAttribute attribute in Attributes.All)
            {
                attributes += hero.GetAttributeValue(attribute);
            }

            int perks = 0;
            foreach (PerkObject perk in PerkObject.All)
            {
                if (hero.GetPerkValue(perk))
                {
                    perks++;
                }
            }

            return "unspent " + hero.HeroDeveloper.UnspentFocusPoints + "/" + hero.HeroDeveloper.UnspentAttributePoints
                + ", focus " + focus + ", attributes " + attributes + ", perks " + perks;
        }

        /// <summary>Scrolls the tile into the visible scroll area when it is not, then asserts it is inside.</summary>
        internal static IEnumerable<ScenarioStep> ScrollIntoView(IScenarioContext ctx, string id, Opened o, Widget tile)
        {
            Widget clip = o.Root.FindChild("ClipRect", true);
            ScrollablePanel panel = o.Root.FindChild("HeroScroll", true) as ScrollablePanel;
            if (clip == null || panel == null)
            {
                ctx.Check(id + ".in-view", false, "ClipRect and the HeroScroll panel exist", "clip " + (clip != null) + ", panel " + (panel != null));
                yield break;
            }

            if (!InClip(tile, clip))
            {
                panel.ScrollToChild(tile);
                yield return ScenarioStep.Ticks(4);
            }

            ctx.Check(id + ".in-view", InClip(tile, clip), "the tile lies inside the visible scroll area",
                "tile y " + tile.GlobalPosition.Y + ".." + (tile.GlobalPosition.Y + tile.Size.Y) + ", clip " + clip.GlobalPosition.Y + ".." + (clip.GlobalPosition.Y + clip.Size.Y));
        }

        private static bool InClip(Widget tile, Widget clip)
        {
            return tile.GlobalPosition.Y >= clip.GlobalPosition.Y - 0.5f
                && tile.GlobalPosition.Y + tile.Size.Y <= clip.GlobalPosition.Y + clip.Size.Y + 0.5f;
        }

        /// <summary>
        /// One real click (on the tile's centre, or on <paramref name="pointWidget"/> inside it) and its consequences. The harness
        /// closes inquiries on its own tick, so the inquiry is read right after the click.
        /// </summary>
        private static IEnumerable<ScenarioStep> ClickAndVerify(IScenarioContext ctx, string id, Opened o, ButtonWidget tile, RosterItemVM vm, Widget pointWidget)
        {
            ctx.Check(id + ".no-inquiry-before", !InformationManager.IsAnyInquiryActive(), "no inquiry is active before the click",
                "inquiry " + InformationManager.IsAnyInquiryActive());
            long logStart = CompanionFixture.LogLength();
            UiClickResult click = pointWidget == null ? UiClick.Click(tile) : UiClick.Click(pointWidget);
            bool inquiry = InformationManager.IsAnyInquiryActive();
            bool rosterOnTop = ScreenManager.TopScreen is RosterGauntletScreen;
            bool detailOpen = o.Vm.IsPlayerDetailOpen;

            ctx.Check(id + ".hit", ReferenceEquals(click.Hit, tile) && click.Clicked && click.PointInsideTarget,
                pointWidget == null ? "the press lands on the tile's button" : "the press on the corner icon lands on the tile's button, not on the icon",
                click.Describe() + " (tile " + UiClick.Describe(tile) + ")");

            string name = vm.Hero.Name.ToString();
            string log = (CompanionFixture.ReadLogSince(logStart) ?? string.Empty);
            if (vm.IsPlayer)
            {
                ctx.Check(id + ".opens", detailOpen && rosterOnTop && !inquiry, "the player tile opens the detail block inside the window",
                    "detail open " + detailOpen + ", roster on top " + rosterOnTop + ", inquiry " + inquiry);
                ctx.Check(id + ".logged", log.Contains("UI click: roster tile 'Your character' -> player detail"),
                    "the mod log records the player tile click", log.Length == 0 ? "log empty or unreadable: " + SuiteLog.LogPath : "line missing");
                if (rosterOnTop)
                {
                    o.Vm.ExecuteClose();
                    foreach (ScenarioStep step in WaitClosed(r => { }))
                    {
                        yield return step;
                    }
                }
            }
            else
            {
                bool forThisHero = o.Vm.IsHeroDetailOpen && o.Vm.HeroDetail.Hero == vm.Hero;
                ctx.Check(id + ".opens", forThisHero && rosterOnTop && !inquiry, "the click opens view C for exactly " + name + " inside the window, no inquiry",
                    "hero detail open " + o.Vm.IsHeroDetailOpen + ", for this hero " + forThisHero + ", roster on top " + rosterOnTop + ", inquiry " + inquiry);
                bool onlyThis = log.Contains("UI click: roster tile " + name + " -> hero detail")
                    && log.Contains("UI window: hero detail " + name + " opened")
                    && CountOf(log, "UI window: hero detail ") == 1;
                ctx.Check(id + ".logged", onlyThis, "the mod log records the click and the hero detail window of exactly " + name,
                    log.Length == 0 ? "log empty or unreadable: " + SuiteLog.LogPath
                        : "click " + log.Contains("UI click: roster tile " + name + " -> hero detail")
                        + ", window " + log.Contains("UI window: hero detail " + name + " opened")
                        + ", hero-detail window lines " + CountOf(log, "UI window: hero detail "));
                if (rosterOnTop)
                {
                    long closeStart = CompanionFixture.LogLength();
                    o.Vm.ExecuteClose();
                    foreach (ScenarioStep step in WaitClosed(r => { }))
                    {
                        yield return step;
                    }

                    bool clear = !InformationManager.IsAnyInquiryActive() && !(ScreenManager.TopScreen is RosterGauntletScreen);
                    ctx.Check(id + ".closed-clean", clear && (CompanionFixture.ReadLogSince(closeStart) ?? string.Empty).Contains("UI window: hero detail " + name + " closed"),
                        "Close shuts the window (no inquiry, no roster left) and the log records the end of the hero detail",
                        "inquiry " + InformationManager.IsAnyInquiryActive() + ", top " + ScreenManager.TopScreen);
                }
            }
        }

        private static int CountOf(string text, string part)
        {
            int count = 0;
            for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        /// <summary>Tile sizes never grow with the count, and 1 companion's tile is larger than 30's unless both sit at the maximum.</summary>
        private static void CheckTileSizesShrink(IScenarioContext ctx, Dictionary<int, int> tileWidths)
        {
            bool all = tileWidths.ContainsKey(1) && tileWidths.ContainsKey(6) && tileWidths.ContainsKey(16) && tileWidths.ContainsKey(30);
            bool ordered = all && tileWidths[1] >= tileWidths[6] && tileWidths[6] >= tileWidths[16] && tileWidths[16] >= tileWidths[30];
            bool smaller = all && (tileWidths[1] > tileWidths[30] || (tileWidths[1] == tileWidths[30] && tileWidths[1] == TileGridLayout.MaxTileWidth));
            ctx.Check("grid.tile-size-shrinks", ordered && smaller, "tile width: 1 >= 6 >= 16 >= 30 companions, and 1 > 30 (equal only at the maximum)",
                string.Join(", ", tileWidths.OrderBy(k => k.Key).Select(k => k.Key + " -> " + k.Value)));
        }

        /// <summary>
        /// Per tile: exactly one name text per mode is visible and it matches the VM; the visible corner icons are exactly
        /// the ones the VM flags ask for. With roles given, at least one combat icon and one party icon are on screen;
        /// without, only the "no role -> no icon" half is proven.
        /// </summary>
        private static void CheckTileDecorations(IScenarioContext ctx, string tag, Opened o, List<Widget> tiles, bool rolesGiven)
        {
            int modeOk = 0;
            int iconOk = 0;
            int combatShown = 0;
            int partyShown = 0;
            string firstBad = null;
            for (int i = 0; i < tiles.Count && i < o.Vm.Heroes.Count; i++)
            {
                RosterItemVM vm = o.Vm.Heroes[i];
                Widget tile = tiles[i];
                int modeFlags = (vm.IsAutoMode ? 1 : 0) + (vm.IsMixedMode ? 1 : 0) + (vm.IsManualMode ? 1 : 0);
                int visibleNames = tile.GetAllChildrenOfTypeRecursive<TextWidget>(x => x.Text == vm.NameText && x.IsRecursivelyVisible()).Count();
                if (modeFlags == 1 && visibleNames == 1)
                {
                    modeOk++;
                }
                else if (firstBad == null)
                {
                    firstBad = "tile " + i + " mode flags " + modeFlags + ", visible name texts " + visibleNames;
                }

                var expectedIcons = new List<string>();
                if (vm.ShowCombatInfantry) expectedIcons.Add(CombatIconSprites[0]);
                if (vm.ShowCombatBow) expectedIcons.Add(CombatIconSprites[1]);
                if (vm.ShowCombatCavalry) expectedIcons.Add(CombatIconSprites[2]);
                if (vm.ShowCombatHorseArcher) expectedIcons.Add(CombatIconSprites[3]);
                if (vm.ShowRoleScout) expectedIcons.Add(PartyIconSprites[0]);
                if (vm.ShowRoleQuartermaster) expectedIcons.Add(PartyIconSprites[1]);
                if (vm.ShowRoleEngineer) expectedIcons.Add(PartyIconSprites[2]);
                if (vm.ShowRoleSurgeon) expectedIcons.Add(PartyIconSprites[3]);
                combatShown += expectedIcons.Count(n => CombatIconSprites.Contains(n));
                partyShown += expectedIcons.Count(n => PartyIconSprites.Contains(n));

                var shown = new List<string>();
                foreach (Widget w in tile.GetAllChildrenRecursive(x => x != null))
                {
                    string name = SpriteNameOf(w);
                    if (name != null && (CombatIconSprites.Contains(name) || PartyIconSprites.Contains(name)) && w.IsRecursivelyVisible() && Width(w) > 0f && Height(w) > 0f)
                    {
                        shown.Add(name);
                    }
                }

                if (shown.OrderBy(n => n).SequenceEqual(expectedIcons.OrderBy(n => n)))
                {
                    iconOk++;
                }
                else if (firstBad == null)
                {
                    firstBad = "tile " + i + " icons shown [" + string.Join("; ", shown) + "] vs VM [" + string.Join("; ", expectedIcons) + "]";
                }
            }

            ctx.Check(tag + ".mode-colour", modeOk == tiles.Count && tiles.Count > 0, "every tile has exactly one mode flag and one visible name text",
                modeOk + " of " + tiles.Count + (firstBad == null ? string.Empty : "; " + firstBad));
            ctx.Check(tag + ".role-icons", iconOk == tiles.Count && tiles.Count > 0,
                "the visible corner icon widgets on every tile are exactly the ones the VM flags ask for (none for a hero without a role)",
                iconOk + " of " + tiles.Count + (firstBad == null ? string.Empty : "; " + firstBad));
            if (rolesGiven)
            {
                ctx.Check(tag + ".role-icons-present", combatShown > 0 && partyShown > 0,
                    "with roles given, at least one combat icon and one party icon are shown", "combat " + combatShown + ", party " + partyShown);
            }
        }

        /// <summary>The container is there and sized, and the popup canvas and frame sprites resolved (the original defect).</summary>
        private static void CheckFrame(IScenarioContext ctx, string tag, Widget root)
        {
            Widget container = FindVisible(root, "RosterContainer");
            ctx.Check(tag + ".container", container != null && Width(container) > 0f && Height(container) > 0f,
                "widget RosterContainer exists, is visible and has a size",
                container == null ? "missing or hidden" : "size " + Width(container) + "x" + Height(container));
            if (container == null)
            {
                return;
            }

            // Read each widget's sprite once (own sprite, else its brush's default layer): the getter is not stable
            // enough to call twice in separate lambdas (the first rig run hit a NullReferenceException there).
            List<string> visibleSprites = new List<string>();
            foreach (Widget w in container.GetAllChildrenRecursive(x => x != null))
            {
                string name = SpriteNameOf(w);
                if (name != null && w.IsVisible)
                {
                    visibleSprites.Add(name);
                }
            }

            string names = string.Join(", ", visibleSprites.Distinct());
            bool canvas = visibleSprites.Any(n => n.IndexOf("canvas", StringComparison.OrdinalIgnoreCase) >= 0
                && n.IndexOf("gradient", StringComparison.OrdinalIgnoreCase) < 0);
            bool frame = visibleSprites.Any(n => n.IndexOf("frame", StringComparison.OrdinalIgnoreCase) >= 0);
            ctx.Check(tag + ".canvas-sprite", canvas, "a visible widget with the native popup canvas sprite resolved (not null)", "sprites: " + names);
            ctx.Check(tag + ".frame-sprite", frame, "a visible widget with the native frame_9 sprite resolved (not null)", "sprites: " + names);
        }

        /// <summary>True when no loading window is up and the top screen is the map screen reporting IsReady.</summary>
        internal static bool IsMapReady()
        {
            if (Campaign.Current == null || LoadingWindow.IsLoadingWindowActive)
            {
                return false;
            }

            ScreenBase top = ScreenManager.TopScreen;
            PropertyInfo isReady = top == null || top.GetType().Name.IndexOf("MapScreen", StringComparison.Ordinal) < 0
                ? null
                : top.GetType().GetProperty("IsReady", BindingFlags.Public | BindingFlags.Instance);
            return isReady != null && isReady.PropertyType == typeof(bool) && (bool)isReady.GetValue(top, null);
        }

        private static string SpriteNameOf(Widget w)
        {
            try
            {
                // BrushWidget hides Widget.Sprite with "new": an ImageWidget's Sprite attribute lives in the default
                // layer of its brush's default style, so it must be read through the BrushWidget type.
                BrushWidget brushWidget = w as BrushWidget;
                TaleWorlds.TwoDimension.Sprite sprite = brushWidget != null ? brushWidget.Sprite : (w == null ? null : w.Sprite);
                return sprite == null ? null : sprite.Name;
            }
            catch (NullReferenceException)
            {
                return null;
            }
        }

        internal static float Width(Widget w)
        {
            return w.Right - w.Left;
        }

        internal static float Height(Widget w)
        {
            return w.Bottom - w.Top;
        }

        /// <summary>The row button of the hero list whose name text matches.</summary>
        private static ButtonWidget FindHeroRow(Widget root, string nameText)
        {
            foreach (Widget widget in TileWidgets(root))
            {
                ButtonWidget row = widget as ButtonWidget;
                if (row != null && row.GetAllChildrenOfTypeRecursive<TextWidget>(t => t.Text == nameText).Any())
                {
                    return row;
                }
            }

            return null;
        }

        /// <summary>
        /// geometry.*: the visible controls column of the hero detail view (the ListPanel with MarginLeft 270 under "HeroDetail")
        /// must end above RosterCloseFooter. Walks only visible widgets (IsVisible chain); a ScrollablePanel counts with its own
        /// bounds (its content may scroll; <see cref="CheckDetailReachable"/> covers what is inside). That includes the column's
        /// own scroll area "DetailControlsScroll" when there is one, which must then really clip its content. Text widgets
        /// without text are ignored. Returns null when it fits, else the problem
        /// (offending widget Id/type/text start and the two y values).
        /// </summary>
        internal static string DetailContentFitsAboveFooter(Widget root)
        {
            Widget detail = FindVisible(root, "HeroDetail");
            Widget footer = root == null ? null : root.FindChild("RosterCloseFooter", true);
            if (detail == null || footer == null)
            {
                return "HeroDetail visible " + (detail != null) + ", RosterCloseFooter present " + (footer != null);
            }

            Widget column = detail.FindChild("DetailControls", true);
            if (column == null)
            {
                return "controls column (DetailControls) not found under HeroDetail";
            }

            float footerTop = footer.GlobalPosition.Y;
            float footerBottom = footerTop + footer.Size.Y;
            float footerLeft = footer.GlobalPosition.X;
            float footerRight = footerLeft + footer.Size.X;
            var problems = new List<string>();
            float maxBottom = float.MinValue;
            Widget maxWidget = null;
            var stack = new Stack<Widget>();
            var columnScroll = detail.FindChild("DetailControlsScroll", true) as ScrollablePanel;
            if (columnScroll != null)
            {
                Widget clip = columnScroll.ClipRect;
                if (clip == null || !clip.ClipContents || !IsInside(clip, columnScroll))
                {
                    problems.Add("DetailControlsScroll does not clip its content to its own bounds");
                }
            }

            stack.Push(columnScroll ?? column);
            while (stack.Count > 0)
            {
                Widget w = stack.Pop();
                if (!w.IsVisible)
                {
                    continue;
                }

                var text = w as TextWidget;
                var button = w as ButtonWidget;
                if ((text != null && !string.IsNullOrEmpty(text.Text)) || button != null)
                {
                    float top = w.GlobalPosition.Y;
                    float bottom = top + w.Size.Y;
                    if (bottom > maxBottom)
                    {
                        maxBottom = bottom;
                        maxWidget = w;
                    }

                    bool overlap = button != null && bottom > footerTop + 0.5f && top < footerBottom
                        && w.GlobalPosition.X < footerRight && w.GlobalPosition.X + w.Size.X > footerLeft;
                    if (overlap)
                    {
                        problems.Add("button overlaps footer: " + DescribeWidget(w) + " y " + top + ".." + bottom + ", footer top " + footerTop);
                    }
                }

                if (w is ScrollablePanel)
                {
                    float top = w.GlobalPosition.Y;
                    float bottom = top + w.Size.Y;
                    if (bottom > maxBottom)
                    {
                        maxBottom = bottom;
                        maxWidget = w;
                    }

                    continue;
                }

                for (int i = 0; i < w.ChildCount; i++)
                {
                    stack.Push(w.GetChild(i));
                }
            }

            if (maxWidget != null && maxBottom > footerTop + 0.5f)
            {
                problems.Insert(0, "lowest visible widget " + DescribeWidget(maxWidget) + " bottom y " + maxBottom + " > footer top y " + footerTop);
            }

            return problems.Count == 0 ? null : string.Join("; ", problems.ToArray());
        }

        /// <summary>
        /// geometry.*: every visible text, button and scroll area of the hero detail view (both columns) must lie inside the
        /// window frame "RosterContainer", and the frame inside the screen. Catches content that leaves the panel at other
        /// aspect ratios (32:9). A ScrollablePanel counts with its own bounds. Returns null when all lie inside, else the problems.
        /// </summary>
        internal static string DetailInsideWindowFrame(Widget root)
        {
            Widget detail = FindVisible(root, "HeroDetail");
            Widget frame = root == null ? null : root.FindChild("RosterContainer", true);
            if (detail == null || frame == null)
            {
                return "HeroDetail visible " + (detail != null) + ", RosterContainer present " + (frame != null);
            }

            var problems = new List<string>();
            // The screen is the render size (the root's suggested size); root.Size is that value times the UI scale.
            if (frame.GlobalPosition.X < -0.5f || frame.GlobalPosition.Y < -0.5f
                || frame.GlobalPosition.X + frame.Size.X > root.SuggestedWidth + 0.5f
                || frame.GlobalPosition.Y + frame.Size.Y > root.SuggestedHeight + 0.5f)
            {
                problems.Add("frame " + DescribeBounds(frame) + " leaves the screen " + root.SuggestedWidth + "x" + root.SuggestedHeight);
            }

            int seen = 0;
            var stack = new Stack<Widget>();
            stack.Push(detail);
            while (stack.Count > 0)
            {
                Widget w = stack.Pop();
                if (!w.IsVisible)
                {
                    continue;
                }

                var text = w as TextWidget;
                if ((text != null && !string.IsNullOrEmpty(text.Text)) || w is ButtonWidget || w is ScrollablePanel)
                {
                    seen++;
                    if (!IsInside(w, frame))
                    {
                        problems.Add(DescribeWidget(w) + " " + DescribeBounds(w) + " leaves the frame " + DescribeBounds(frame));
                    }
                }

                if (w is ScrollablePanel)
                {
                    continue;
                }

                for (int i = 0; i < w.ChildCount; i++)
                {
                    stack.Push(w.GetChild(i));
                }
            }

            if (seen == 0)
            {
                problems.Add("no visible text or button found under HeroDetail");
            }

            return problems.Count == 0 ? null : string.Join("; ", problems.ToArray());
        }

        /// <summary>
        /// geometry.*: every visible text and button of the controls column can be brought into view. With the column's scroll
        /// area each one is scrolled to and must then lie inside its clip rectangle; without one it must lie above
        /// RosterCloseFooter as it is. A nested ScrollablePanel counts with its own bounds. Scrolls back to the top at the end.
        /// </summary>
        internal static IEnumerable<ScenarioStep> CheckDetailReachable(IScenarioContext ctx, string name, Widget root)
        {
            const string Expected = "every visible text/button of the detail controls column can be brought fully into view";
            Widget detail = FindVisible(root, "HeroDetail");
            Widget column = detail == null ? null : detail.FindChild("DetailControls", true);
            Widget footer = root == null ? null : root.FindChild("RosterCloseFooter", true);
            if (column == null || footer == null)
            {
                ctx.Check(name, false, Expected, "controls column " + (column != null) + ", footer " + (footer != null));
                yield break;
            }

            var scroll = detail.FindChild("DetailControlsScroll", true) as ScrollablePanel;
            List<Widget> controls = ColumnControls(column);

            var problems = new List<string>();
            // Content taller than the clip (same rounding as ScrollablePanel): the player needs a scrollbar to see it.
            if (scroll != null && (float)Math.Floor(column.Size.Y) > (float)Math.Ceiling(scroll.ClipRect.Size.Y))
            {
                ScrollbarWidget bar = scroll.VerticalScrollbar;
                bool usable = bar != null && bar.Handle != null && bar.IsRecursivelyVisible() && bar.Handle.IsRecursivelyVisible()
                    && bar.Size.X > 0f && bar.Size.Y > 0f && bar.Handle.Size.X > 0f && bar.Handle.Size.Y > 0f && bar.MaxValue > bar.MinValue;
                if (!usable)
                {
                    problems.Add("content overflows but the scrollbar is not usable: " + (bar == null || bar.Handle == null ? "scrollbar or handle missing"
                        : "visible " + bar.IsRecursivelyVisible() + "/" + bar.Handle.IsRecursivelyVisible() + ", bar " + DescribeBounds(bar)
                        + ", handle " + DescribeBounds(bar.Handle) + ", value range " + bar.MinValue + ".." + bar.MaxValue));
                }
            }

            foreach (Widget control in controls)
            {
                if (scroll != null && !IsInside(control, scroll.ClipRect))
                {
                    scroll.ScrollToChild(control);
                    yield return ScenarioStep.Ticks(8);
                }

                bool reached = scroll != null
                    ? IsInside(control, scroll.ClipRect)
                    : control.GlobalPosition.Y + control.Size.Y <= footer.GlobalPosition.Y + 0.5f;
                if (!reached)
                {
                    problems.Add(DescribeWidget(control) + " " + DescribeBounds(control));
                }
            }

            if (scroll != null)
            {
                scroll.VerticalScrollbar.ValueFloat = scroll.VerticalScrollbar.MinValue;
                yield return ScenarioStep.Ticks(3);
            }

            ctx.Check(name, controls.Count > 0 && problems.Count == 0, Expected,
                problems.Count == 0 ? controls.Count + " controls, scroll area " + (scroll != null) : "out of reach: " + string.Join("; ", problems.ToArray()));
        }

        /// <summary>The visible texts, buttons and nested scroll areas of the controls column, top to bottom.</summary>
        private static List<Widget> ColumnControls(Widget column)
        {
            var controls = new List<Widget>();
            var stack = new Stack<Widget>();
            stack.Push(column);
            while (stack.Count > 0)
            {
                Widget w = stack.Pop();
                if (!w.IsVisible)
                {
                    continue;
                }

                var text = w as TextWidget;
                if ((text != null && !string.IsNullOrEmpty(text.Text)) || w is ButtonWidget || w is ScrollablePanel)
                {
                    controls.Add(w);
                }

                if (w is ScrollablePanel)
                {
                    continue;
                }

                // Pushed in reverse so the controls are visited top to bottom.
                for (int i = w.ChildCount - 1; i >= 0; i--)
                {
                    stack.Push(w.GetChild(i));
                }
            }

            return controls;
        }

        /// <summary>Returns null when every control of the column is inside its clip rectangle as it stands, else the ones that are not.</summary>
        private static string DetailColumnVisibleUnscrolled(Widget root)
        {
            Widget detail = FindVisible(root, "HeroDetail");
            Widget column = detail == null ? null : detail.FindChild("DetailControls", true);
            var scroll = detail == null ? null : detail.FindChild("DetailControlsScroll", true) as ScrollablePanel;
            if (column == null || scroll == null || scroll.ClipRect == null)
            {
                return "controls column " + (column != null) + ", scroll area " + (scroll != null && scroll.ClipRect != null);
            }

            List<Widget> controls = ColumnControls(column);
            string[] cut = controls.Where(c => !IsInside(c, scroll.ClipRect))
                .Select(c => DescribeWidget(c) + " " + DescribeBounds(c)).ToArray();
            if (controls.Count > 0 && cut.Length == 0)
            {
                return null;
            }

            return controls.Count == 0 ? "no visible control in the column"
                : "outside " + DescribeBounds(scroll.ClipRect) + ": " + string.Join("; ", cut);
        }

        internal static bool IsInside(Widget inner, Widget outer)
        {
            return inner.GlobalPosition.X >= outer.GlobalPosition.X - 0.5f
                && inner.GlobalPosition.Y >= outer.GlobalPosition.Y - 0.5f
                && inner.GlobalPosition.X + inner.Size.X <= outer.GlobalPosition.X + outer.Size.X + 0.5f
                && inner.GlobalPosition.Y + inner.Size.Y <= outer.GlobalPosition.Y + outer.Size.Y + 0.5f;
        }

        private static string DescribeBounds(Widget w)
        {
            return "x " + w.GlobalPosition.X + ".." + (w.GlobalPosition.X + w.Size.X) + " y " + w.GlobalPosition.Y + ".." + (w.GlobalPosition.Y + w.Size.Y);
        }

        /// <summary>
        /// T-0670 R2: the skills overview and the three-column layout of the open hero detail. Ids are &lt;prefix&gt;.panel, .rows,
        /// .groups, .highlight, .columns, .inside, .names-fit and .role-one-line. The skill count is taken from the game's own
        /// object lists, so skills added by a DLC (War Sails) are expected too.
        /// </summary>
        internal static void CheckSkillSheet(IScenarioContext ctx, string prefix, Widget root, HeroDetailVM vm)
        {
            Widget detail = FindVisible(root, "HeroDetail");
            Widget skills = detail == null ? null : FindVisible(detail, "DetailSkills");
            Widget left = detail == null ? null : FindVisible(detail, "DetailLeftColumn");
            // The middle column is what is on screen: its scroll area, whose content may be taller.
            Widget middle = detail == null ? null : FindVisible(detail, "DetailControlsArea") ?? FindVisible(detail, "DetailControls");
            Widget window = root == null ? null : root.FindChild("RosterContainer", true);
            Widget footer = root == null ? null : root.FindChild("RosterCloseFooter", true);
            bool panel = skills != null && skills.Size.X > 0f && skills.Size.Y > 0f && left != null && middle != null;
            ctx.Check(prefix + ".panel", panel, "the detail view shows the left column, the controls column and the skills panel",
                "skills " + (skills != null) + ", left " + (left != null) + ", controls " + (middle != null));
            if (!panel || window == null || footer == null)
            {
                return;
            }

            List<Widget> tiles = skills.GetAllChildrenOfTypeRecursive<Widget>(w => w.Id == "DetailSkillTile" && w.IsRecursivelyVisible()).ToList();
            List<SkillObject> gameSkills = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<SkillObject>().ToList();
            int vmTiles = vm.SkillRows.Sum(row => row.Skills.Count);
            ctx.Check(prefix + ".rows", tiles.Count == gameSkills.Count && vmTiles == gameSkills.Count && gameSkills.Count > 0,
                "one visible skill card per skill of the game (" + gameSkills.Count + ")",
                "cards " + tiles.Count + ", view model " + vmTiles + ", game " + gameSkills.Count);

            // Skills that are not vanilla DefaultSkills (War Sails) get one card-less row of their own, even when the game lists them under an attribute.
            var baseSkills = new HashSet<SkillObject>();
            foreach (PropertyInfo property in typeof(DefaultSkills).GetProperties(BindingFlags.Public | BindingFlags.Static))
            {
                SkillObject baseSkill = property.PropertyType == typeof(SkillObject) ? property.GetValue(null, null) as SkillObject : null;
                if (baseSkill != null)
                {
                    baseSkills.Add(baseSkill);
                }
            }

            bool extraSkills = gameSkills.Any(s => !baseSkills.Contains(s));
            List<CharacterAttribute> attributes = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObjectTypeList<CharacterAttribute>()
                .Where(a => gameSkills.Any(s => baseSkills.Contains(s) && s.Attributes != null && s.Attributes.Contains(a))).ToList();
            int expectedRows = attributes.Count + (extraSkills ? 1 : 0);
            List<Widget> rows = skills.GetAllChildrenOfTypeRecursive<Widget>(w => w.Id == "DetailSkillRow" && w.IsRecursivelyVisible()).ToList();
            List<Widget> cards = skills.GetAllChildrenOfTypeRecursive<Widget>(w => w.Id == "DetailAttributeCard" && w.IsRecursivelyVisible()).ToList();
            ctx.Check(prefix + ".groups", rows.Count == expectedRows && cards.Count == expectedRows,
                "every attribute shows one row with its card (" + attributes.Count + "), plus one tagged card for the extra (DLC) skills row: " + extraSkills,
                "rows " + rows.Count + " (expected " + expectedRows + "), cards " + cards.Count + " (expected " + expectedRows + ")");
            if (extraSkills && vm.SkillRows.Count > 0)
            {
                ctx.Log(prefix + ": extra row = " + string.Join(", ", vm.SkillRows[vm.SkillRows.Count - 1].Skills.Select(t => t.NameText).ToArray()));
            }

            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            string driverId = null;
            if (behavior != null && vm.Hero != null)
            {
                string driver = behavior.SuggestArchetype(vm.Hero).SkillId;
                SkillObject driverSkill = HeroStatsAdapter.SkillFor(driver);
                driverId = driverSkill == null ? null : driverSkill.StringId;
            }

            List<SkillTileVM> lit = vm.SkillRows.SelectMany(row => row.Skills).Where(t => t.IsHighlighted).ToList();
            int litWidgets = tiles.Count(t => t.ChildCount > 0 && t.GetChild(0) is ButtonWidget && ((ButtonWidget)t.GetChild(0)).IsSelected);
            bool driverLit = driverId == null || lit.Any(t => t.SkillId == driverId);
            ctx.Check(prefix + ".highlight", lit.Count > 0 && driverLit && litWidgets == lit.Count,
                "the suggestion's skill (" + (driverId ?? "none: no weapon skills") + ") and the role's development skills are highlighted",
                "highlighted in view model " + lit.Count + " [" + string.Join(", ", lit.Select(t => t.SkillId).ToArray()) + "], selected card frames " + litWidgets);

            // Geometry: the three columns side by side, everything inside the window, the skills clear of the Close footer.
            Rect l = RectOf(left), m = RectOf(middle), s2 = RectOf(skills), w2 = RectOf(window);
            var problems = new List<string>();
            if (l.Right > m.Left + 0.5f)
            {
                problems.Add("left column ends x " + l.Right + " > controls start x " + m.Left);
            }

            if (m.Right > s2.Left + 0.5f)
            {
                problems.Add("controls column ends x " + m.Right + " > skills start x " + s2.Left);
            }

            ctx.Check(prefix + ".columns", problems.Count == 0,
                "left, controls and skills columns do not overlap (left " + l.Describe() + ", controls " + m.Describe() + ", skills " + s2.Describe() + ")",
                problems.Count == 0 ? "ok" : string.Join("; ", problems.ToArray()));

            float footerTop = footer.GlobalPosition.Y;
            foreach (Widget tile in tiles)
            {
                Rect t = RectOf(tile);
                if (t.Left < s2.Left - 0.5f || t.Right > s2.Right + 0.5f || t.Left < w2.Left || t.Right > w2.Right || t.Top < w2.Top || t.Bottom > footerTop + 0.5f)
                {
                    problems.Add("card outside: " + t.Describe() + " (skills " + s2.Describe() + ", footer top " + footerTop + ")");
                    break;
                }
            }

            foreach (Rect c in new[] { l, m, s2 })
            {
                if (c.Left < w2.Left || c.Right > w2.Right || c.Top < w2.Top || c.Bottom > w2.Bottom)
                {
                    problems.Add("column outside the window " + w2.Describe() + ": " + c.Describe());
                }
            }

            if (s2.Bottom > footerTop + 0.5f)
            {
                problems.Add("skills panel bottom y " + s2.Bottom + " > footer top y " + footerTop);
            }

            ctx.Check(prefix + ".inside", problems.Count == 0, "all skill cards and the three columns lie inside the window and above the Close footer",
                problems.Count == 0 ? "ok" : string.Join("; ", problems.ToArray()));

            var nameProblems = new List<string>();
            foreach (Widget tile in tiles)
            {
                TextWidget name = tile.GetAllChildrenOfTypeRecursive<TextWidget>(t => !string.IsNullOrEmpty(t.Text) && t.IntText == 0 && t.Brush != null).FirstOrDefault();
                string fit = name == null ? null : DetailDeScenario.TextFitProblem(name);
                if (fit != null)
                {
                    nameProblems.Add("'" + name.Text + "' " + fit);
                }
            }

            ctx.Check(prefix + ".names-fit", nameProblems.Count == 0, "every skill name is one line inside its card",
                nameProblems.Count == 0 ? "ok" : string.Join("; ", nameProblems.ToArray()));

            var roleProblems = new List<string>();
            Widget roleGrid = middle.FindChild("DetailRoleGrid", true);
            for (int i = 0; roleGrid != null && i < roleGrid.ChildCount; i++)
            {
                TextWidget label = roleGrid.GetChild(i).GetAllChildrenOfTypeRecursive<TextWidget>().FirstOrDefault();
                string fit = label == null ? "label missing" : DetailDeScenario.TextFitProblem(label);
                if (fit != null)
                {
                    roleProblems.Add((label == null ? "button " + i : "'" + label.Text + "'") + " " + fit);
                }
            }

            TextWidget leftRole = left.FindChild("DetailRole", true) as TextWidget;
            string leftFit = leftRole == null ? "left role label missing" : DetailDeScenario.TextFitProblem(leftRole);
            if (leftFit != null)
            {
                roleProblems.Add("left column role '" + (leftRole == null ? string.Empty : leftRole.Text) + "' " + leftFit);
            }

            ctx.Check(prefix + ".role-one-line", roleProblems.Count == 0 && roleGrid != null,
                "every role button label and the role line in the left column are one line and not wider than their widget",
                roleGrid == null ? "role grid missing" : roleProblems.Count == 0 ? "ok" : string.Join("; ", roleProblems.ToArray()));
        }

        private static Rect RectOf(Widget w)
        {
            return new Rect { Left = w.GlobalPosition.X, Top = w.GlobalPosition.Y, Right = w.GlobalPosition.X + w.Size.X, Bottom = w.GlobalPosition.Y + w.Size.Y };
        }

        private struct Rect
        {
            public float Left, Top, Right, Bottom;

            public string Describe()
            {
                return "x " + Left + ".." + Right + ", y " + Top + ".." + Bottom;
            }
        }

        private static string DescribeWidget(Widget w)
        {
            string text = w is TextWidget ? ((TextWidget)w).Text : null;
            if (text != null && text.Length > 30)
            {
                text = text.Substring(0, 30);
            }

            return (string.IsNullOrEmpty(w.Id) ? "(no id)" : w.Id) + " [" + w.GetType().Name + "]" + (text == null ? string.Empty : " '" + text.Replace("\n", " ") + "'");
        }

        /// <summary>
        /// Reports geometry.&lt;state&gt; for the open detail view. With <paramref name="fitsUnscrolled"/> the state is one that
        /// must show the whole controls column at once, reported as &lt;name&gt;-unscrolled.
        /// </summary>
        internal static void CheckDetailGeometry(IScenarioContext ctx, string name, Widget root, string state, bool fitsUnscrolled = false)
        {
            if (fitsUnscrolled)
            {
                string cut = DetailColumnVisibleUnscrolled(root);
                ctx.Check(name + "-unscrolled", cut == null,
                    "every visible text/button of the detail controls column lies inside its scroll area without scrolling (" + state + ")",
                    cut ?? "ok");
            }

            string problem = DetailContentFitsAboveFooter(root);
            ctx.Check(name, problem == null, "every visible text/button of the detail controls column ends above RosterCloseFooter and no button overlaps it (" + state + ")",
                problem ?? "ok");

            string outside = DetailInsideWindowFrame(root);
            ctx.Check(name + "-inside-frame", outside == null,
                "every visible text/button of the detail view lies inside the window frame, the frame inside the screen (" + state + ")",
                (outside ?? "ok") + "; screen " + (root == null ? "n/a" : root.Size.X + "x" + root.Size.Y));
        }

        internal static Widget FindVisible(Widget root, string id)
        {
            Widget widget = root == null ? null : root.FindChild(id, true);
            return widget != null && widget.IsVisible ? widget : null;
        }

        internal static IEnumerable<ScenarioStep> OpenWindow(Opened result)
        {
            RosterGauntletScreen.Open();
            for (int tick = 0; tick < ScreenWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                RosterGauntletScreen screen = ScreenManager.TopScreen as RosterGauntletScreen;
                if (screen == null)
                {
                    continue;
                }

                FieldInfo field = typeof(RosterGauntletScreen).GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
                RosterVM vm = field == null ? null : field.GetValue(screen) as RosterVM;
                Widget root = null;
                for (int i = 0; i < screen.Layers.Count; i++)
                {
                    GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                    if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                    {
                        root = layer.UIContext.Root;
                        break;
                    }
                }

                if (vm != null && root != null && root.FindChild("RosterContainer", true) != null)
                {
                    result.Vm = vm;
                    result.Root = root;
                    yield break;
                }
            }
        }

        internal static IEnumerable<ScenarioStep> WaitClosed(Action<bool> report)
        {
            for (int tick = 0; tick < CloseWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                if (!(ScreenManager.TopScreen is RosterGauntletScreen))
                {
                    report(true);
                    yield break;
                }
            }

            report(false);
        }
    }
}
