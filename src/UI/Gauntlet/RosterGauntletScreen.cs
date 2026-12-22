using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using TaleWorlds.TwoDimension;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// The suite's own screen, replacing the inquiry chain that stood in for it while there was no
    /// working prefab to build on. The screen of <see cref="RosterState"/>: opening pushes that state on top of the
    /// map (like the vanilla inventory/Clan panels), so the campaign stops ticking while the window is open
    /// (<c>MapState.OnTick</c> only runs for the active state) and the map gets no input; closing pops back to the
    /// map with the time mode untouched. The hero detail views live inside this one window, so they are covered too.
    /// </summary>
    [GameStateScreen(typeof(RosterState))]
    public sealed class RosterGauntletScreen : ScreenBase, IGameStateListener
    {
        // The hero tiles use the Clan screen tuple sprite (Clan.Item.Tuple) and portrait frame, which live in this category.
        private const string ClanSpriteCategory = "ui_clan";
        private const string DeveloperSpriteCategory = "ui_characterdeveloper";

        private readonly RosterState _state;
        private GauntletLayer _layer;
        private RosterVM _dataSource;
        private SpriteCategory _clanCategory;
        private bool _loadedClanCategory;
        private SpriteCategory _developerCategory;
        private bool _loadedDeveloperCategory;
        private bool _layerAdded;
        private bool _failed;
        private bool _windowClosingDone;
        private Widget _clipRect;
        private Widget _sections;
        private int _appliedLayoutVersion = -1;
        private ScrollablePanel _detailScroll;
        private Hero _detailScrollHero;

        /// <summary>True once the movie is on a layer; a screen that is not has nothing to show and must not block the hotkey.</summary>
        private bool IsHealthy
        {
            get { return _layerAdded && !_failed; }
        }

        /// <summary>Created by the game's state screen manager when a <see cref="RosterState"/> is created.</summary>
        public RosterGauntletScreen(RosterState state)
        {
            _state = state;
        }

        /// <summary>
        /// Whether Alt+A may act now: a roster window is open (the press closes it) or the campaign map is the
        /// active state (a mission is its own state, so battles and scenes are excluded) and nothing that vanilla
        /// blocks its panel hotkeys for is going on: no loading window, saving, map conversation, battle simulation,
        /// dead hero, open escape menu, or an overlay holding the time lock (army management, heir popup, cheats,
        /// map incident). Other vanilla map overlays (for example the recruitment or town management overlays) are
        /// not detected here.
        /// </summary>
        public static bool IsHotkeyContext()
        {
            GameStateManager states = Game.Current?.GameStateManager;
            Campaign campaign = Campaign.Current;
            if (states == null || campaign == null)
            {
                return false;
            }

            if (states.ActiveState is RosterState)
            {
                return true;
            }

            MapState map = states.ActiveState as MapState;
            return map != null
                && !TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive
                && !campaign.SaveHandler.IsSaving
                && !map.MapConversationActive
                && !campaign.ConversationManager.IsConversationInProgress
                && PlayerEncounter.CurrentBattleSimulation == null
                && !states.ActiveStateDisabledByUser
                && !campaign.TimeControlModeLock
                && Hero.MainHero != null && !Hero.MainHero.IsDead;
        }

        /// <summary>
        /// Open the roster, only where <see cref="IsHotkeyContext"/> allows it. Pressing the hotkey again while it is
        /// open closes it. Never throws: a failure is logged, the player is told and no half-built window stays on the
        /// state stack.
        /// </summary>
        public static void Open()
        {
            GameStateManager states = Game.Current?.GameStateManager;
            if (states == null || !IsHotkeyContext())
            {
                return;
            }

            var openState = states.ActiveState as RosterState;
            if (openState != null)
            {
                RosterGauntletScreen top = openState.GetListenerOfType<RosterGauntletScreen>();
                if (top != null && top.IsHealthy)
                {
                    top.Close();
                    return;
                }

                // Stale invisible screen (the movie never made it onto a layer): drop it and open a fresh one.
                SuiteLog.Line("dropping stale roster screen");
                if (top != null)
                {
                    top.Close();
                }
                else
                {
                    states.PopState();
                }

                if (!IsHotkeyContext())
                {
                    return;
                }
            }

            try
            {
                CampaignTimeControlMode mode = Campaign.Current.TimeControlMode;
                RosterState state = states.CreateState<RosterState>();
                state.TimeModeAtOpen = mode;
                if (state.GetListenerOfType<RosterGauntletScreen>() == null)
                {
                    // Without it (screen type not collected) pushing would hide the map and fail on a missing listener.
                    SuiteLog.Warn("roster window open: no screen registered for the roster state");
                    ReportOpenFailure();
                    return;
                }

                SuiteLog.Line("opening companion roster screen");
                states.PushState(state);
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("roster screen open", ex);
                ReportOpenFailure();
                try
                {
                    // Only pop when our screen made it onto the stack: the state pop pops one screen blindly.
                    if (states.ActiveState is RosterState && ScreenManager.TopScreen is RosterGauntletScreen)
                    {
                        states.PopState();
                    }
                }
                catch (System.Exception popEx)
                {
                    SuiteLog.Error("roster screen open cleanup", popEx);
                }
            }
        }

        protected override void OnInitialize()
        {
            base.OnInitialize();

            try
            {
                // The category is shared with the Clan screen and not reference counted: only unload what this
                // screen loaded itself, or the Clan screen underneath would lose its sprites.
                _clanCategory = UIResourceManager.GetSpriteCategory(ClanSpriteCategory);
                if (_clanCategory != null && !_clanCategory.IsLoaded)
                {
                    _clanCategory = UIResourceManager.LoadSpriteCategory(ClanSpriteCategory);
                    _loadedClanCategory = true;
                }

                // Skill cards, attribute cards and the perk badge of the hero detail's skills overview (same rule: only unload what this screen loaded).
                _developerCategory = UIResourceManager.GetSpriteCategory(DeveloperSpriteCategory);
                if (_developerCategory != null && !_developerCategory.IsLoaded)
                {
                    _developerCategory = UIResourceManager.LoadSpriteCategory(DeveloperSpriteCategory);
                    _loadedDeveloperCategory = true;
                }

                _dataSource = new RosterVM(Close, OnMusterSelected, OpenCharacterScreen);

                _layer = new GauntletLayer("GauntletLayer", 4000, false);
                _layer.LoadMovie("CompanionSuiteRoster", _dataSource);

                // Without the generic panel category the Escape key is not delivered as a hotkey, and the
                // screen could only be left through the button.
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.IsFocusLayer = true;

                AddLayer(_layer);
                _layerAdded = true;
                ScreenManager.TrySetFocus(_layer);
                SuiteLog.Line("UI window: roster opened (time paused, was " + _state.TimeModeAtOpen + ")");
            }
            catch (System.Exception ex)
            {
                // Popping from inside the push is not safe: the first frame tick closes the screen, OnFinalize cleans up.
                SuiteLog.Error("roster screen init", ex);
                _failed = true;
                ReportOpenFailure();
            }
        }

        protected override void OnFrameTick(float dt)
        {
            base.OnFrameTick(dt);

            if (_failed)
            {
                Close();
                return;
            }

            UpdateGridLayout();
            ResetDetailScrollOnHeroChange();

            if (_layer != null && _layer.Input.IsHotKeyReleased("Exit"))
            {
                SuiteLog.UiClick("roster", "Esc");
                // With a detail view open (player or companion), Esc steps back to the grid; the window closes on the next press.
                if (_dataSource != null && _dataSource.IsHeroDetailOpen)
                {
                    _dataSource.CloseHeroDetail();
                }
                else if (_dataSource != null && _dataSource.IsPlayerDetailOpen)
                {
                    _dataSource.ExecuteBackToList();
                }
                else
                {
                    Close();
                }
            }
        }

        /// <summary>
        /// Feeds the live size of the tile scroll area into the VM (which recomputes the layout only when it changed)
        /// and copies the result onto every section's grid widget. The scroll area stretches to its parent, so it does not
        /// depend on the grid content; widget sizes are scaled pixels, the layout works in unscaled units.
        /// </summary>
        private void UpdateGridLayout()
        {
            if (_layer == null || _dataSource == null || _layer.UIContext == null || _layer.UIContext.Root == null)
            {
                return;
            }

            Widget root = _layer.UIContext.Root;
            _clipRect = _clipRect ?? root.FindChild("ClipRect", true);
            _sections = _sections ?? root.FindChild("HeroSections", true);
            if (_clipRect == null || _sections == null)
            {
                return;
            }

            float inverse = _layer.UIContext.InverseScale;
            _dataSource.SetAvailableArea((_clipRect.Right - _clipRect.Left) * inverse, (_clipRect.Bottom - _clipRect.Top) * inverse);

            if (_appliedLayoutVersion != _dataSource.LayoutVersion)
            {
                TileGridLayoutResult layout = _dataSource.Layout;
                // The grids are rebuilt with the sections, so they are looked up per layout, never cached.
                for (int i = 0; i < _sections.ChildCount; i++)
                {
                    if (_sections.GetChild(i).FindChild("HeroList", true) is GridWidget grid)
                    {
                        grid.ColumnCount = layout.Columns;
                        grid.DefaultCellWidth = layout.CellWidth;
                        grid.DefaultCellHeight = layout.CellHeight;
                    }
                }

                _appliedLayoutVersion = _dataSource.LayoutVersion;
            }
        }

        /// <summary>
        /// The hero detail's controls column is one scroll area for all heroes and keeps its position while hidden: put it
        /// back to the top whenever another hero is shown (a closed detail view counts as no hero).
        /// </summary>
        private void ResetDetailScrollOnHeroChange()
        {
            if (_dataSource == null)
            {
                return;
            }

            Hero shown = _dataSource.IsHeroDetailOpen ? _dataSource.HeroDetail.Hero : null;
            if (shown == _detailScrollHero)
            {
                return;
            }

            _detailScroll = _detailScroll
                ?? _layer?.UIContext?.Root?.FindChild("DetailControlsScroll", true) as ScrollablePanel;
            if (_detailScroll?.VerticalScrollbar == null)
            {
                return;
            }

            _detailScroll.ResetTweenSpeed();
            _detailScroll.VerticalScrollbar.ValueFloat = _detailScroll.VerticalScrollbar.MinValue;
            _detailScrollHero = shown;
        }

        protected override void OnFinalize()
        {
            // Also reached when the state is popped from outside (game end, PopState elsewhere), not only via Close().
            if (!_windowClosingDone)
            {
                _windowClosingDone = true;
                _dataSource?.OnWindowClosing();
                if (_layerAdded)
                {
                    // Pairs with the "opened" line, which is only written for a window that really initialized.
                    Campaign current = Campaign.Current;
                    SuiteLog.Line("UI window: roster closed (time mode "
                        + (current == null ? "n/a" : current.TimeControlMode.ToString()) + ", was " + _state.TimeModeAtOpen + " at open)");
                }
            }

            if (_layer != null)
            {
                if (_layerAdded)
                {
                    RemoveLayer(_layer);
                }

                _layer = null;
            }

            _dataSource?.OnFinalize();
            _dataSource = null;

            if (_loadedClanCategory && _clanCategory != null)
            {
                _clanCategory.Unload();
            }

            _clanCategory = null;

            if (_loadedDeveloperCategory && _developerCategory != null)
            {
                _developerCategory.Unload();
            }

            _developerCategory = null;

            base.OnFinalize();
        }

        private static void ReportOpenFailure()
        {
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=CMS_Roster_MsgOpenFailed}The companion window could not be opened. See the mod log: {PATH}")
                    .SetTextVariable("PATH", SuiteLog.LogPath ?? string.Empty)
                    .ToString()));
        }

        private void Close()
        {
            GameStateManager states = Game.Current?.GameStateManager;
            if (states != null && states.ActiveState == _state)
            {
                states.PopState();
            }
        }

        // The layer lives with the screen (OnInitialize / OnFinalize); the state callbacks have nothing to add.
        void IGameStateListener.OnActivate()
        {
        }

        void IGameStateListener.OnDeactivate()
        {
        }

        void IGameStateListener.OnInitialize()
        {
        }

        void IGameStateListener.OnFinalize()
        {
        }

        /// <summary>The Muster plan button of the hero detail: leave the roster, then open that leader's Muster window.</summary>
        private bool OnMusterSelected(Hero hero)
        {
            Close();
            if (MusterGauntletScreen.Open(hero))
            {
                return true;
            }

            // Refused after the roster was closed (state changed meanwhile): bring the roster back so the player
            // is not dropped onto the map with nothing visible.
            SuiteLog.Line("muster hand-off refused after closing the roster: reopening the roster");
            Open();
            return false;
        }

        /// <summary>
        /// "Open character screen" in the player detail: close this screen first (a game state pushed under a focus
        /// layer would leave the input restrictions in place), then push the vanilla character screen like the
        /// C key does - only from the map, where that key works. Otherwise the player is told.
        /// </summary>
        private void OpenCharacterScreen()
        {
            Close();

            try
            {
                if (Hero.MainHero != null && !Hero.MainHero.IsDead && Game.Current != null
                    && Game.Current.GameStateManager.ActiveState is MapState)
                {
                    GameStateManager states = Game.Current.GameStateManager;
                    states.PushState(states.CreateState<CharacterDeveloperState>());
                    SuiteLog.UiResult("roster", "Open character screen", "character screen opened");
                    return;
                }

                SuiteLog.UiResult("roster", "Open character screen", "not opened: not on the map or hero dead");
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("roster open character screen", ex);
            }

            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=CMS_Roster_MsgCharacterScreenFailed}The character screen cannot be opened right now.").ToString()));
        }
    }
}
