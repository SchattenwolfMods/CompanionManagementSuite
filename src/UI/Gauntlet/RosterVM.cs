using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// Data source for the companion roster screen. Holds only display state; every decision still
    /// belongs to the services, so this stays a view of the suite rather than a second brain.
    /// </summary>
    public sealed class RosterVM : ViewModel
    {
        private readonly Action _onClose;
        private readonly HeroDetailVM _heroDetail;
        private bool _isHeroDetailOpen;
        private string _openDetailName = string.Empty;
        private readonly MBBindingList<RosterItemVM> _heroes;
        private readonly MBBindingList<RosterSectionVM> _sections = new MBBindingList<RosterSectionVM>();
        private string _titleText;
        private string _subtitleText;
        private string _closeText;
        private string _emptyText;
        private bool _hasRows;

        private readonly Action _onOpenCharacterScreen;
        private bool _isPlayerDetailOpen;
        private string _playerDetailTitle;
        private string _playerOpenScreenText;
        private string _playerBackText;
        private string _playerName;
        private string _playerStatusText;
        private readonly PlayerArmorRowVM[] _armorRows;
        private readonly string _playerArmorHeaderText;
        private readonly string _playerReleaseAllText;
        private bool _showPlayerArmor;
        private bool _showReleaseAll;

        // Area the tile grid has to fill, in layout units; the screen replaces the defaults (about the window at 1200x860)
        // with the live size of the scroll area as soon as it has been laid out.
        private float _availableWidth = 1080f;
        private float _availableHeight = 560f;
        private string _legendColorText;
        private string _legendAutoText;
        private string _legendMixedText;
        private string _legendManualText;
        private string _legendIconsText;

        public RosterVM(Action onClose, Func<Hero, bool> onOpenMuster, Action onOpenCharacterScreen)
        {
            _onClose = onClose;
            _heroDetail = new HeroDetailVM(onOpenMuster, CloseHeroDetail);
            _onOpenCharacterScreen = onOpenCharacterScreen;
            _playerOpenScreenText = new TextObject("{=CMS_Roster_PlayerOpenScreen}Open character screen").ToString();
            _playerBackText = new TextObject("{=CMS_Roster_PlayerBack}Back").ToString();
            _playerDetailTitle = string.Empty;
            _playerName = string.Empty;
            _playerStatusText = string.Empty;
            _playerArmorHeaderText = new TextObject("{=CMS_Roster_PlayerArmorHeader}Armor slots").ToString();
            _playerReleaseAllText = new TextObject("{=CMS_Roster_PlayerArmorReleaseAll}Release all").ToString();
            string releaseText = new TextObject("{=CMS_Roster_PlayerArmorRelease}Release").ToString();
            _armorRows = new[]
            {
                new PlayerArmorRowVM(EquipSlot.Head, new TextObject("{=CMS_Roster_PlayerArmorHead}Head").ToString(), releaseText, ReleasePlayerArmorSlot),
                new PlayerArmorRowVM(EquipSlot.Body, new TextObject("{=CMS_Roster_PlayerArmorBody}Body").ToString(), releaseText, ReleasePlayerArmorSlot),
                new PlayerArmorRowVM(EquipSlot.Gloves, new TextObject("{=CMS_Roster_PlayerArmorGloves}Hands").ToString(), releaseText, ReleasePlayerArmorSlot),
                new PlayerArmorRowVM(EquipSlot.Leg, new TextObject("{=CMS_Roster_PlayerArmorLeg}Legs").ToString(), releaseText, ReleasePlayerArmorSlot),
                new PlayerArmorRowVM(EquipSlot.Cape, new TextObject("{=CMS_Roster_PlayerArmorCape}Cape").ToString(), releaseText, ReleasePlayerArmorSlot),
            };
            _heroes = new MBBindingList<RosterItemVM>();
            _titleText = new TextObject("{=CMS_Roster_Title}Companions").ToString();
            _closeText = new TextObject("{=CMS_Roster_Close}Close").ToString();
            _emptyText = new TextObject("{=CMS_Roster_Empty}No companions yet - recruit one in a tavern").ToString();
            _subtitleText = string.Empty;
            _legendColorText = new TextObject("{=CMS_Roster_LegendColor}Name colour:").ToString();
            _legendAutoText = new TextObject("{=CMS_Roster_SummaryAuto}Auto").ToString();
            _legendMixedText = new TextObject("{=CMS_Roster_SummaryMixed}Mixed").ToString();
            _legendManualText = new TextObject("{=CMS_Roster_SummaryManual}Manual").ToString();
            _legendIconsText = new TextObject("{=CMS_Roster_LegendIcons}Icons: combat role left, party role right").ToString();
            Layout = TileGridLayout.Compute(_availableWidth, _availableHeight, 1);

            Refresh();
            SuiteLog.Line(RosterSections.ProofLine(Sections.Select(s => new KeyValuePair<RosterSection, int>(s.Section, s.Heroes.Count))));
        }

        /// <summary>All tiles in display order (player first, then section by section). Owns the items; not bound itself.</summary>
        public MBBindingList<RosterItemVM> Heroes
        {
            get { return _heroes; }
        }

        /// <summary>The non-empty blocks of the overview, each with its heading and tiles.</summary>
        [DataSourceProperty]
        public MBBindingList<RosterSectionVM> Sections
        {
            get { return _sections; }
        }

        /// <summary>
        /// The grid sizing for the current width, height and tiles per section. The screen copies the column count and cell
        /// size onto every section's GridWidget (its attributes cannot be bound here: a widget with a DataSource binds that
        /// source, which is the tile list); the tile and portrait sizes reach each tile through RosterItemVM.
        /// </summary>
        public TileGridLayoutResult Layout { get; private set; }

        /// <summary>Raised on every layout recompute so the screen knows to copy it onto the grid widget.</summary>
        public int LayoutVersion { get; private set; }

        [DataSourceProperty]
        public string LegendColorText
        {
            get { return _legendColorText; }
        }

        [DataSourceProperty]
        public string LegendAutoText
        {
            get { return _legendAutoText; }
        }

        [DataSourceProperty]
        public string LegendMixedText
        {
            get { return _legendMixedText; }
        }

        [DataSourceProperty]
        public string LegendManualText
        {
            get { return _legendManualText; }
        }

        [DataSourceProperty]
        public string LegendIconsText
        {
            get { return _legendIconsText; }
        }

        /// <summary>
        /// The live size of the tile scroll area (layout units). Recomputes the grid only when the size changed by
        /// more than half a unit, so the per-frame call from the screen costs nothing while it is steady.
        /// </summary>
        public void SetAvailableArea(float width, float height)
        {
            if (width <= 0f || height <= 0f
                || (Math.Abs(width - _availableWidth) < 0.5f && Math.Abs(height - _availableHeight) < 0.5f))
            {
                return;
            }

            _availableWidth = width;
            _availableHeight = height;
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            Layout = TileGridLayout.ComputeSections(_availableWidth, _availableHeight, Sections.Select(s => s.Heroes.Count).ToList(),
                TileGridLayout.SectionHeaderHeight * Sections.Count(s => s.HasTitle));
            LayoutVersion++;
            foreach (RosterItemVM item in Heroes)
            {
                item.ApplyLayout(Layout);
            }

            OnPropertyChanged("EmptyTextTop");
        }

        [DataSourceProperty]
        public string TitleText
        {
            get { return _titleText; }
            set
            {
                if (value != _titleText)
                {
                    _titleText = value;
                    OnPropertyChangedWithValue(value, "TitleText");
                }
            }
        }

        [DataSourceProperty]
        public string SubtitleText
        {
            get { return _subtitleText; }
            set
            {
                if (value != _subtitleText)
                {
                    _subtitleText = value;
                    OnPropertyChangedWithValue(value, "SubtitleText");
                }
            }
        }

        [DataSourceProperty]
        public string CloseText
        {
            get { return _closeText; }
            set
            {
                if (value != _closeText)
                {
                    _closeText = value;
                    OnPropertyChangedWithValue(value, "CloseText");
                }
            }
        }

        /// <summary>Shown instead of the list while the clan has no companion to manage.</summary>
        [DataSourceProperty]
        public string EmptyText
        {
            get { return _emptyText; }
        }

        [DataSourceProperty]
        public bool HasRows
        {
            get { return _hasRows; }
            set
            {
                if (value != _hasRows)
                {
                    _hasRows = value;
                    OnPropertyChangedWithValue(value, "HasRows");
                    OnPropertyChanged("HasNoRows");
                    OnPropertyChanged("ShowRows");
                    OnPropertyChanged("ShowEmpty");
                }
            }
        }

        [DataSourceProperty]
        public bool HasNoRows
        {
            get { return !_hasRows; }
        }

        [DataSourceProperty]
        public string PlayerStatusText
        {
            get { return _playerStatusText; }
            set
            {
                if (value != _playerStatusText)
                {
                    _playerStatusText = value;
                    OnPropertyChangedWithValue(value, "PlayerStatusText");
                }
            }
        }

        [DataSourceProperty]
        public PlayerArmorRowVM PlayerArmorHead { get { return _armorRows[0]; } }

        [DataSourceProperty]
        public PlayerArmorRowVM PlayerArmorBody { get { return _armorRows[1]; } }

        [DataSourceProperty]
        public PlayerArmorRowVM PlayerArmorGloves { get { return _armorRows[2]; } }

        [DataSourceProperty]
        public PlayerArmorRowVM PlayerArmorLeg { get { return _armorRows[3]; } }

        [DataSourceProperty]
        public PlayerArmorRowVM PlayerArmorCape { get { return _armorRows[4]; } }

        [DataSourceProperty]
        public string PlayerArmorHeaderText
        {
            get { return _playerArmorHeaderText; }
        }

        [DataSourceProperty]
        public string PlayerReleaseAllText
        {
            get { return _playerReleaseAllText; }
        }

        /// <summary>The armor slot list of the player detail: shown only while the MCM switch is on.</summary>
        [DataSourceProperty]
        public bool ShowPlayerArmor
        {
            get { return _showPlayerArmor; }
            private set
            {
                if (value != _showPlayerArmor)
                {
                    _showPlayerArmor = value;
                    OnPropertyChangedWithValue(value, "ShowPlayerArmor");
                }
            }
        }

        /// <summary>"Release all": visible only while the switch is on and at least one slot is locked.</summary>
        [DataSourceProperty]
        public bool ShowReleaseAll
        {
            get { return _showReleaseAll; }
            private set
            {
                if (value != _showReleaseAll)
                {
                    _showReleaseAll = value;
                    OnPropertyChangedWithValue(value, "ShowReleaseAll");
                }
            }
        }

        [DataSourceProperty]
        public string PlayerDetailTitle
        {
            get { return _playerDetailTitle; }
            set
            {
                if (value != _playerDetailTitle)
                {
                    _playerDetailTitle = value;
                    OnPropertyChangedWithValue(value, "PlayerDetailTitle");
                }
            }
        }

        [DataSourceProperty]
        public string PlayerOpenScreenText
        {
            get { return _playerOpenScreenText; }
        }

        [DataSourceProperty]
        public string PlayerBackText
        {
            get { return _playerBackText; }
        }

        /// <summary>True while the player detail block replaces the list area.</summary>
        [DataSourceProperty]
        public bool IsPlayerDetailOpen
        {
            get { return _isPlayerDetailOpen; }
            set
            {
                if (value != _isPlayerDetailOpen)
                {
                    _isPlayerDetailOpen = value;
                    OnPropertyChangedWithValue(value, "IsPlayerDetailOpen");
                    OnPropertyChanged("ShowSubtitle");
                    OnPropertyChanged("ShowRows");
                    OnPropertyChanged("ShowEmpty");
                }
            }
        }

        /// <summary>The per-hero detail view (view C); bound as the DataSource of its prefab block.</summary>
        [DataSourceProperty]
        public HeroDetailVM HeroDetail
        {
            get { return _heroDetail; }
        }

        /// <summary>True while a companion's detail view replaces the tile grid.</summary>
        [DataSourceProperty]
        public bool IsHeroDetailOpen
        {
            get { return _isHeroDetailOpen; }
            private set
            {
                if (value != _isHeroDetailOpen)
                {
                    _isHeroDetailOpen = value;
                    OnPropertyChangedWithValue(value, "IsHeroDetailOpen");
                    OnPropertyChanged("ShowSubtitle");
                    OnPropertyChanged("ShowRows");
                    OnPropertyChanged("ShowEmpty");
                }
            }
        }

        /// <summary>The one-line context under the title: hidden in every detail view (it does not apply there).</summary>
        [DataSourceProperty]
        public bool ShowSubtitle
        {
            get { return !_isPlayerDetailOpen && !_isHeroDetailOpen; }
        }

        /// <summary>
        /// Top margin of the empty text: the grid's own top offset (the pool row), one tile row (the player tile is
        /// the only tile then) and a small gap, so the text sits below the grid at every tile size.
        /// </summary>
        [DataSourceProperty]
        public int EmptyTextTop
        {
            get { return GridTop + Layout.CellHeight + 12; }
        }

        /// <summary>The tile grid: it has tiles (the player's own counts) and no detail view is covering the grid area.</summary>
        [DataSourceProperty]
        public bool ShowRows
        {
            get { return _heroes.Count > 0 && !_isPlayerDetailOpen && !_isHeroDetailOpen; }
        }

        /// <summary>The empty text: no companions and no detail view is covering the list area.</summary>
        [DataSourceProperty]
        public bool ShowEmpty
        {
            get { return !_hasRows && !_isPlayerDetailOpen && !_isHeroDetailOpen; }
        }

        /// <summary>Bound to the close button.</summary>
        public void ExecuteClose()
        {
            SuiteLog.UiClick("roster", "Close");
            _onClose?.Invoke();
        }

        /// <summary>Bound to the player tile: shows the player detail block in place of the list.</summary>
        public void ExecuteSelectPlayer()
        {
            SuiteLog.UiClick("roster", "tile 'Your character' -> player detail");
            RefreshPlayerArmor();
            IsPlayerDetailOpen = true;
        }

        /// <summary>Bound to "Back" in the player detail block.</summary>
        public void ExecuteBackToList()
        {
            SuiteLog.UiClick("roster", "player detail Back -> list");
            IsPlayerDetailOpen = false;
        }

        /// <summary>A companion tile was clicked: show that hero's detail view in place of the grid.</summary>
        public void OpenHeroDetail(Hero hero)
        {
            if (hero == null)
            {
                return;
            }

            if (hero == Hero.MainHero)
            {
                SuiteLog.Line("hero detail refused for the main hero (the player has their own detail view)");
                return;
            }

            string name = hero.Name?.ToString() ?? string.Empty;
            SuiteLog.UiClick("roster", "tile " + name + " -> hero detail");
            _openDetailName = name;
            _heroDetail.Load(hero);
            IsHeroDetailOpen = true;
            SuiteLog.UiWindow("hero detail " + name, true);
        }

        /// <summary>
        /// Back (button or Esc) from the hero detail to the tile grid. The tiles are rebuilt so role icons and the
        /// mode colour show what the detail view changed.
        /// </summary>
        public void CloseHeroDetail()
        {
            if (!_isHeroDetailOpen)
            {
                return;
            }

            SuiteLog.UiWindow("hero detail " + _openDetailName, false);
            IsHeroDetailOpen = false;
            _heroDetail.Unload();
            Refresh();
        }

        /// <summary>The window is about to close: log the end of a hero detail view that is still showing.</summary>
        public void OnWindowClosing()
        {
            if (_isHeroDetailOpen)
            {
                SuiteLog.UiWindow("hero detail " + _openDetailName, false);
            }
        }

        /// <summary>Bound to "Open character screen": the screen closes itself and opens the vanilla character screen.</summary>
        public void ExecuteOpenCharacterScreen()
        {
            SuiteLog.UiClick("roster", "Open character screen");
            _onOpenCharacterScreen?.Invoke();
        }

        /// <summary>
        /// The one line of the player detail that shows the MCM switch for the player's armor auto-equip (T-0630)
        /// and where to change it; the one place this text is built.
        /// </summary>
        internal static string BuildPlayerStatusText()
        {
            return PlayerArmorSettings.Enabled
                ? new TextObject("{=CMS_Roster_PlayerStatusArmorOn}Armor auto-equip: On - change it in the mod options.").ToString()
                : new TextObject("{=CMS_Roster_PlayerStatusArmorOff}Armor auto-equip: Off - change it in the mod options.").ToString();
        }

        /// <summary>The short form for the player tile's tooltip.</summary>
        internal static string BuildPlayerTileText()
        {
            return PlayerArmorSettings.Enabled
                ? new TextObject("{=CMS_Roster_PlayerTileArmorOn}Armor auto-equip: on").ToString()
                : new TextObject("{=CMS_Roster_PlayerTileArmorOff}Armor auto-equip: off").ToString();
        }

        /// <summary>
        /// Fill the five armor rows from the player's current gear and the hand locks. Read-only: nothing is
        /// locked or released here. The list is shown only while the switch is on.
        /// </summary>
        private void RefreshPlayerArmor()
        {
            CompanionSuiteBehavior behavior = Campaign.Current?.GetCampaignBehavior<CompanionSuiteBehavior>();
            Hero player = Hero.MainHero;
            bool show = PlayerArmorSettings.Enabled && behavior != null && player != null;
            ShowPlayerArmor = show;
            bool anyLocked = false;
            if (show)
            {
                string auto = new TextObject("{=CMS_Roster_PlayerArmorAuto}auto").ToString();
                string locked = new TextObject("{=CMS_Roster_PlayerArmorLocked}locked (changed by hand)").ToString();
                string empty = new TextObject("{=CMS_Roster_PlayerArmorEmpty}(empty)").ToString();
                foreach (PlayerArmorRowVM row in _armorRows)
                {
                    EquipmentElement worn = player.BattleEquipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(row.Slot));
                    ArmorMark mark = worn.Item == null
                        ? ArmorMark.Empty
                        : new ArmorMark(worn.Item.StringId, worn.ItemModifier != null ? worn.ItemModifier.StringId : null);
                    bool isLocked = behavior.PlayerArmor.IsLockedFor(row.Slot, mark);
                    anyLocked |= isLocked;
                    row.Set(worn.Item == null ? empty : worn.GetModifiedItemName().ToString(), isLocked ? locked : auto, isLocked);
                }
            }

            ShowReleaseAll = show && anyLocked;
        }

        // Same notion as the slot rows: a slot counts as locked via IsLockedFor (hard lock or pending hand change).
        private static string DescribeLocks(PlayerArmorLocks locks)
        {
            var lockedSlots = new System.Collections.Generic.List<EquipSlot>();
            Hero player = Hero.MainHero;
            if (player != null && player.BattleEquipment != null)
            {
                foreach (EquipSlot slot in PlayerArmorLocks.Slots)
                {
                    EquipmentElement worn = player.BattleEquipment.GetEquipmentFromSlot(ItemViewMapper.ToEquipmentIndex(slot));
                    ArmorMark mark = worn.Item == null
                        ? ArmorMark.Empty
                        : new ArmorMark(worn.Item.StringId, worn.ItemModifier != null ? worn.ItemModifier.StringId : null);
                    if (locks.IsLockedFor(slot, mark))
                    {
                        lockedSlots.Add(slot);
                    }
                }
            }

            return lockedSlots.Count == 0 ? "none locked" : "locked " + string.Join(",", lockedSlots);
        }

        /// <summary>Bound (through the row) to a slot's Release button.</summary>
        private void ReleasePlayerArmorSlot(EquipSlot slot)
        {
            const string surface = "player detail";
            SuiteLog.UiClick(surface, "release " + slot);
            CompanionSuiteBehavior behavior = Campaign.Current?.GetCampaignBehavior<CompanionSuiteBehavior>();
            if (behavior == null)
            {
                SuiteLog.UiResult(surface, "release " + slot, "no campaign behavior");
                return;
            }

            string before = DescribeLocks(behavior.PlayerArmor);
            behavior.ReleasePlayerArmorLock(slot);
            RefreshPlayerArmor();
            SuiteLog.UiResult(surface, "release " + slot, before + " -> " + DescribeLocks(behavior.PlayerArmor));
        }

        /// <summary>Bound to "Release all" in the player detail block.</summary>
        public void ExecuteReleaseAllPlayerArmor()
        {
            const string surface = "player detail";
            SuiteLog.UiClick(surface, "release all");
            CompanionSuiteBehavior behavior = Campaign.Current?.GetCampaignBehavior<CompanionSuiteBehavior>();
            if (behavior == null)
            {
                SuiteLog.UiResult(surface, "release all", "no campaign behavior");
                return;
            }

            string before = DescribeLocks(behavior.PlayerArmor);
            behavior.ReleaseAllPlayerArmorLocks();
            RefreshPlayerArmor();
            SuiteLog.UiResult(surface, "release all", before + " -> " + DescribeLocks(behavior.PlayerArmor));
        }

        #region Equipment pool row (T-0707)

        private string _poolLineText = string.Empty;
        private string _poolValueText = string.Empty;
        private int _poolPercent;
        private bool _showPool;

        [DataSourceProperty] public string PoolTitleText { get; } = new TextObject("{=CMS_Pool_Title}Equipment pool").ToString();

        [DataSourceProperty] public string PoolPercentLabelText { get; } = new TextObject("{=CMS_Pool_Percent}% of average weekly net income (last 3 weeks)").ToString();

        [DataSourceProperty] public HintViewModel PoolHint { get; } = new HintViewModel(new TextObject("{=CMS_Pool_Hint}Split equally each week among the heroes who buy their own gear: companions in your party, governors in a town and idle heroes in a town. Heroes in other clan parties are not included yet. Heroes in castles are not included. Changes apply at the next allowance day. At 0 the pool is off and saved gold of these heroes is not spent."));

        [DataSourceProperty] public int PoolMaxPercent { get { return EquipPool.MaxPercent; } }

        [DataSourceProperty] public bool ShowPool { get { return _showPool; } }

        /// <summary>Top margin of the tile grid: the height of the pool row while it shows.</summary>
        [DataSourceProperty] public int GridTop { get { return _showPool ? 70 : 0; } }

        [DataSourceProperty] public string PoolLineText { get { return _poolLineText; } }

        [DataSourceProperty] public string PoolValueText { get { return _poolValueText; } }

        /// <summary>Bound to the slider. A change is stored at once (it applies at the next payday) and the live line follows.</summary>
        [DataSourceProperty]
        public int PoolPercent
        {
            get { return _poolPercent; }
            set
            {
                AllowanceService service = SuiteServices.AllowanceService;
                int percent = EquipPool.ClampPercent(value);
                if (service == null || !_showPool || percent == _poolPercent)
                {
                    return;
                }

                int before = _poolPercent;
                service.EquipPoolPercent = percent;
                RefreshPool();
                SuiteLog.UiResult("roster", "equipment pool", before + " % -> " + percent + " %, '" + _poolLineText + "'");
            }
        }

        /// <summary>Re-reads the setting and recounts the recipients; hidden while the allowance master switch is off.</summary>
        private void RefreshPool()
        {
            AllowanceService service = SuiteServices.AllowanceService;
            _showPool = service != null && AllowanceSettings.Current.Enabled && Campaign.Current != null;
            _poolPercent = 0;
            _poolLineText = string.Empty;
            _poolValueText = string.Empty;
            if (_showPool)
            {
                bool unused;
                EquipPoolPreview preview = service.PreviewEquipPool(null, out unused);
                _poolPercent = preview.Percent;
                _poolValueText = preview.Percent + " %";
                _poolLineText = PoolLine(preview);
                SuiteLog.Line("roster pool line: P " + preview.Percent + " %, pool " + preview.Pool + ", heroes " + preview.Recipients
                    + ", share " + preview.Share);
            }

            OnPropertyChanged("ShowPool");
            OnPropertyChanged("GridTop");
            OnPropertyChanged("EmptyTextTop");
            OnPropertyChangedWithValue(_poolPercent, "PoolPercent");
            OnPropertyChangedWithValue(_poolValueText, "PoolValueText");
            OnPropertyChangedWithValue(_poolLineText, "PoolLineText");
        }

        private static string PoolLine(EquipPoolPreview preview)
        {
            switch (preview.Kind)
            {
                case PoolLineKind.Off:
                    return new TextObject("{=CMS_Pool_LineOff}off").ToString();
                case PoolLineKind.NoHeroes:
                    return new TextObject("{=CMS_Pool_LineNone}0 heroes").ToString();
                default:
                    return new TextObject("{=CMS_Pool_Line}{N} heroes x {M} gold per week")
                        .SetTextVariable("N", preview.Recipients).SetTextVariable("M", preview.Share).ToString();
            }
        }

        #endregion

        /// <summary>Rebuild the tiles from the current campaign state: the player first, then every companion.</summary>
        public void Refresh()
        {
            Sections.Clear();

            // Clear() does not finalize the items; each tile owns a portrait image identifier that must be released.
            foreach (RosterItemVM old in Heroes)
            {
                old.OnFinalize();
            }

            Heroes.Clear();

            Hero player = Hero.MainHero;
            bool hasPlayer = player != null && !player.IsDead;
            _playerName = hasPlayer ? (player.Name?.ToString() ?? string.Empty) : string.Empty;
            PlayerStatusText = BuildPlayerStatusText();
            RefreshPlayerArmor();
            RefreshPool();
            PlayerDetailTitle = new TextObject("{=CMS_Roster_PlayerDetailTitle}Your character: {NAME}").SetTextVariable("NAME", _playerName).ToString();
            var tiles = new List<RosterItemVM>();
            if (hasPlayer)
            {
                tiles.Add(new RosterItemVM(player, BuildPlayerTileText(), hero => ExecuteSelectPlayer()));
            }

            CompanionSuiteBehavior behavior = Campaign.Current?.GetCampaignBehavior<CompanionSuiteBehavior>();
            if (behavior == null)
            {
                SubtitleText = new TextObject("{=CMS_Roster_NoCampaign}No campaign loaded.").ToString();
                AddSections(tiles);
                HasRows = false;
                OnPropertyChanged("ShowRows");
                ApplyLayout();
                return;
            }

            // The player is part of ManagedHeroes (the automatic passes skip him themselves), but he is
            // not a companion: his tile is the first one and is added above.
            int count = 0;
            foreach (Hero hero in behavior.ManagedHeroes())
            {
                if (hero == Hero.MainHero)
                {
                    continue;
                }

                CompanionProfile profile = behavior.GetProfile(hero);
                string reason = SuggestionDisplay.Text(behavior.SuggestArchetype(hero));
                tiles.Add(new RosterItemVM(hero, profile, reason, OpenHeroDetail));
                count++;
            }

            AddSections(tiles);
            ApplyLayout();
            HasRows = count > 0;
            OnPropertyChanged("ShowRows");
            SubtitleText = count == 0
                ? string.Empty
                : new TextObject("{=CMS_Roster_Subtitle}Select a companion or family member to manage.").ToString();

            SuiteLog.Trace("roster screen built with " + count + " companion tile(s)");
        }

        /// <summary>Put the tiles into their sections and into <see cref="Heroes"/> in the same order.</summary>
        private void AddSections(List<RosterItemVM> tiles)
        {
            foreach (KeyValuePair<RosterSection, List<RosterItemVM>> group in
                RosterSections.Group(tiles, t => t.Section, t => t.RoleRank, t => t.NameText))
            {
                var section = new RosterSectionVM(group.Key);
                foreach (RosterItemVM tile in group.Value)
                {
                    section.Heroes.Add(tile);
                    Heroes.Add(tile);
                }

                Sections.Add(section);
            }
        }

        public override void OnFinalize()
        {
            base.OnFinalize();
            _heroDetail.OnFinalize();
            foreach (RosterItemVM item in Heroes)
            {
                item.OnFinalize();
            }
        }
    }
}
