using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.PartyRoles;
using CompanionSuite.Persistence;
using CompanionSuite.Shopping;
using CompanionSuite.Suitability;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// The per-hero detail view ("view C") inside the Alt+A window: combat role, equipment, development (with a
    /// two-step confirm for the irreversible part), party job and the Muster plan shortcut. It replaces the inquiry
    /// editor. Decisions stay in the services and in <see cref="HeroDetailRules"/>; this class only reads state into
    /// texts and flags and forwards clicks. Every click and result goes to the proof log.
    /// </summary>
    public sealed class HeroDetailVM : ViewModel
    {
        private const string Surface = "hero detail";

        private readonly Func<Hero, bool> _onOpenMuster;
        private readonly Action _onBack;
        private readonly TwoStepConfirm _confirm = new TwoStepConfirm();
        private Hero _hero;
        private List<string> _preview = new List<string>();

        private string _titleText = string.Empty;
        private string _roleText = string.Empty;
        private string _suggestionText = string.Empty;
        private string _partyJobText = string.Empty;
        private string _partyRoleLinesText = string.Empty;
        private string _partyReasonText = string.Empty;
        private string _resultText = string.Empty;
        private string _autoEquipText = string.Empty;
        private string _equipNote = string.Empty;
        private bool _equipNowEnabled;
        private bool _shoppingEligible;
        private bool _isShoppingOn;
        private string _shoppingText = string.Empty;
        private string _allowanceText = string.Empty;
        private string _shoppingNote = string.Empty;
        private string _developHint = string.Empty;
        private bool _developEnabled;
        private bool _cycleEnabled;
        private string _cycleText = string.Empty;
        private string _autoNoteText = string.Empty;
        private string _previewText = string.Empty;
        private bool _isDevelopArmed;
        private string _partyAutoText = string.Empty;
        private bool _canMuster;
        private string _developText = string.Empty;
        private string _developConfirmText = string.Empty;
        private bool _isAutoEquipOn;
        private bool _isDevelopmentAutomationOn;
        private bool _isPartyRoleAutomationOn;
        private CharacterImageIdentifierVM _visual;
        private MBBindingList<HeroRoleOptionVM> _roleOptions = new MBBindingList<HeroRoleOptionVM>();
        private MBBindingList<SkillRowVM> _skillRows = new MBBindingList<SkillRowVM>();
        private string _levelText = string.Empty;
        private string _roleStateText = string.Empty;
        private string _bannerText = string.Empty;
        private bool _partyReasonBlocks;
        private string _loadoutMeleeText = string.Empty;
        private string _loadoutPolearmText = string.Empty;
        private string _loadoutArmorText = string.Empty;
        private bool _isLoadoutMeleeSet;
        private bool _isLoadoutPolearmSet;
        private bool _isLoadoutArmorSet;

        public HeroDetailVM(Func<Hero, bool> onOpenMuster, Action onBack)
        {
            _onOpenMuster = onOpenMuster;
            _onBack = onBack;
            SectionRoleText = new TextObject("{=CMS_Detail_SectionRole}Combat role").ToString();
            SectionEquipText = new TextObject("{=CMS_Detail_SectionEquip}Equipment").ToString();
            SectionDevText = new TextObject("{=CMS_Detail_SectionDev}Development").ToString();
            SectionPartyText = new TextObject("{=CMS_Detail_SectionParty}Party job").ToString();
            SectionSkillsText = new TextObject("{=CMS_Detail_SectionSkills}Skills").ToString();
            EquipNowText = new TextObject("{=CMS_Detail_EquipNow}Equip now").ToString();
            DevelopWarningText = new TextObject("{=CMS_Detail_DevWarning}This cannot be undone in a save. The suite will apply:").ToString();
            DevelopCancelText = new TextObject("{=CMS_Detail_DevCancel}Cancel").ToString();
            CycleHint = new HintViewModel(new TextObject("{=CMS_Detail_DevCycleHint}Off: never. Suggest: proposals go to the log only. Auto: spends points, cannot be undone."));
            PartyAutoHint = new HintViewModel(new TextObject("{=CMS_Detail_PartyAutoHint}Auto: the daily pass may give this hero a free party role. Off: this hero's party roles are left untouched."));
            MusterText = new TextObject("{=CMS_Muster_ButtonOpen}Muster plan...").ToString();
            BackText = new TextObject("{=CMS_Roster_PlayerBack}Back").ToString();
        }

        public Hero Hero
        {
            get { return _hero; }
        }

        public bool IsArmed
        {
            get { return _confirm.IsArmed; }
        }

        [DataSourceProperty] public string SectionRoleText { get; }
        [DataSourceProperty] public string SectionEquipText { get; }
        [DataSourceProperty] public string SectionDevText { get; }
        [DataSourceProperty] public string SectionPartyText { get; }
        [DataSourceProperty] public string SectionSkillsText { get; }
        [DataSourceProperty] public string EquipNowText { get; }
        [DataSourceProperty] public string DevelopWarningText { get; }
        [DataSourceProperty] public string DevelopCancelText { get; }

        // Help sentences as hover tooltips (vanilla HintWidget overlay on the button). The text is set in Rebuild where it varies.
        [DataSourceProperty] public HintViewModel EquipHint { get; } = new HintViewModel();
        [DataSourceProperty] public HintViewModel ShoppingHint { get; } = new HintViewModel();
        [DataSourceProperty] public HintViewModel CycleHint { get; }
        [DataSourceProperty] public HintViewModel PartyAutoHint { get; }

        /// <summary>The former help lines, now tooltips: the suggestion behind the role, what is ready to develop (the party button's tooltip also carries the plan).</summary>
        [DataSourceProperty] public HintViewModel RoleStateHint { get; } = new HintViewModel();
        [DataSourceProperty] public HintViewModel BannerHint { get; } = new HintViewModel();

        /// <summary>Tooltip of the role section title: foot roles put the horse down, mounted roles take it up (T-0705).</summary>
        [DataSourceProperty] public HintViewModel RoleMountHint { get; } = new HintViewModel(new TextObject(
            "{=CMS_Detail_HintRoleMount}Foot roles (Infantry, Archer, Crossbow, Skirmisher) put the horse and its harness into the party inventory; a hero leading their own party keeps them worn, because towns sell horses stored there. Your own character's horse moves only when 'Auto-equip armor for the player' is on. Picking a foot role again also takes off a horse you put on by hand. Mounted roles take the best horse from the inventory again. Nothing is sold or lost."));
        [DataSourceProperty] public HintViewModel DevelopReadyHint { get; } = new HintViewModel();
        [DataSourceProperty] public string MusterText { get; }
        [DataSourceProperty] public string BackText { get; }

        [DataSourceProperty]
        public CharacterImageIdentifierVM Visual
        {
            get { return _visual; }
            private set
            {
                if (value != _visual)
                {
                    _visual = value;
                    OnPropertyChangedWithValue(value, "Visual");
                }
            }
        }

        /// <summary>Skills overview: one row per attribute (plus the attribute-less skills), built from the game's own lists.</summary>
        [DataSourceProperty]
        public MBBindingList<SkillRowVM> SkillRows
        {
            get { return _skillRows; }
            private set
            {
                if (value != _skillRows)
                {
                    _skillRows = value;
                    OnPropertyChangedWithValue(value, "SkillRows");
                }
            }
        }

        [DataSourceProperty] public string LevelText { get { return _levelText; } private set { SetText(ref _levelText, value, "LevelText"); } }
        [DataSourceProperty] public string RoleStateText { get { return _roleStateText; } private set { SetText(ref _roleStateText, value, "RoleStateText"); } }
        [DataSourceProperty] public string BannerText { get { return _bannerText; } private set { SetText(ref _bannerText, value, "BannerText"); } }

        [DataSourceProperty]
        public MBBindingList<HeroRoleOptionVM> RoleOptions
        {
            get { return _roleOptions; }
            private set
            {
                if (value != _roleOptions)
                {
                    _roleOptions = value;
                    OnPropertyChangedWithValue(value, "RoleOptions");
                }
            }
        }

        [DataSourceProperty] public string TitleText { get { return _titleText; } private set { SetText(ref _titleText, value, "TitleText"); } }
        [DataSourceProperty] public string RoleText { get { return _roleText; } private set { SetText(ref _roleText, value, "RoleText"); } }
        [DataSourceProperty] public string SuggestionText { get { return _suggestionText; } private set { SetText(ref _suggestionText, value, "SuggestionText"); } }
        [DataSourceProperty] public string PartyJobText { get { return _partyJobText; } private set { SetText(ref _partyJobText, value, "PartyJobText"); } }
        [DataSourceProperty] public string PartyRoleLinesText { get { return _partyRoleLinesText; } private set { SetText(ref _partyRoleLinesText, value, "PartyRoleLinesText"); } }
        [DataSourceProperty] public string PartyReasonText { get { return _partyReasonText; } private set { SetText(ref _partyReasonText, value, "PartyReasonText"); } }

        /// <summary>The reason line is a Party-section widget: hidden with the section while the development is armed.</summary>
        [DataSourceProperty] public bool ShowPartyReason { get { return _partyReasonBlocks && _partyReasonText.Length > 0 && !_isDevelopArmed; } }
        [DataSourceProperty] public string ResultText { get { return _resultText; } private set { SetText(ref _resultText, value, "ResultText"); } }
        [DataSourceProperty] public string AutoEquipText { get { return _autoEquipText; } private set { SetText(ref _autoEquipText, value, "AutoEquipText"); } }
        [DataSourceProperty] public string EquipNote { get { return _equipNote; } private set { SetText(ref _equipNote, value, "EquipNote"); } }
        [DataSourceProperty] public bool HasEquipNote { get { return _equipNote.Length > 0; } }

        // D19 shopping row (pool-funded heroes: main-party companions, governors, idle heroes): toggle, weekly pool share with the saved balance, note. Hidden while the development is armed.
        [DataSourceProperty] public string ShoppingText { get { return _shoppingText; } private set { SetText(ref _shoppingText, value, "ShoppingText"); } }
        [DataSourceProperty] public string AllowanceText { get { return _allowanceText; } private set { SetText(ref _allowanceText, value, "AllowanceText"); } }
        [DataSourceProperty] public string ShoppingNoteText { get { return _shoppingNote; } private set { SetText(ref _shoppingNote, value, "ShoppingNoteText"); } }
        [DataSourceProperty] public bool ShowShoppingRow { get { return _shoppingEligible && !_isDevelopArmed; } }
        [DataSourceProperty] public bool ShowShoppingNote { get { return _shoppingEligible && !_isDevelopArmed && _shoppingNote.Length > 0; } }
        [DataSourceProperty] public bool IsShoppingOn { get { return _isShoppingOn; } private set { SetFlag(ref _isShoppingOn, value, "IsShoppingOn"); } }

        // G3 loadout preferences: three cycle buttons (axis over value) under the equipment buttons, highlighted when not Auto.
        [DataSourceProperty] public string LoadoutMeleeAxisText { get; } = new TextObject("{=CMS_Loadout_AxisMelee}Melee").ToString();
        [DataSourceProperty] public string LoadoutPolearmAxisText { get; } = new TextObject("{=CMS_Loadout_AxisPolearm}Polearm").ToString();
        [DataSourceProperty] public string LoadoutArmorAxisText { get; } = new TextObject("{=CMS_Loadout_AxisArmor}Armor").ToString();
        [DataSourceProperty] public string LoadoutMeleeText { get { return _loadoutMeleeText; } private set { SetText(ref _loadoutMeleeText, value, "LoadoutMeleeText"); } }
        [DataSourceProperty] public string LoadoutPolearmText { get { return _loadoutPolearmText; } private set { SetText(ref _loadoutPolearmText, value, "LoadoutPolearmText"); } }
        [DataSourceProperty] public string LoadoutArmorText { get { return _loadoutArmorText; } private set { SetText(ref _loadoutArmorText, value, "LoadoutArmorText"); } }
        [DataSourceProperty] public bool IsLoadoutMeleeSet { get { return _isLoadoutMeleeSet; } private set { SetFlag(ref _isLoadoutMeleeSet, value, "IsLoadoutMeleeSet"); } }
        [DataSourceProperty] public bool IsLoadoutPolearmSet { get { return _isLoadoutPolearmSet; } private set { SetFlag(ref _isLoadoutPolearmSet, value, "IsLoadoutPolearmSet"); } }
        [DataSourceProperty] public bool IsLoadoutArmorSet { get { return _isLoadoutArmorSet; } private set { SetFlag(ref _isLoadoutArmorSet, value, "IsLoadoutArmorSet"); } }

        [DataSourceProperty] public HintViewModel LoadoutMeleeHint { get; } = new HintViewModel(new TextObject(
            "{=CMS_Loadout_HintMelee}Close combat: one-handed with a shield, or two-handed. Applies at the next equip or town visit and may sell the replaced piece, but never one worth more than its replacement. Ignored while no matching weapon is usable."));
        [DataSourceProperty] public HintViewModel LoadoutPolearmHint { get; } = new HintViewModel(new TextObject(
            "{=CMS_Loadout_HintPolearm}Whether this hero carries a polearm. Applies at the next equip or town visit and may sell the replaced piece, but never one worth more than its replacement."));
        [DataSourceProperty] public HintViewModel LoadoutArmorHint { get; } = new HintViewModel(new TextObject(
            "{=CMS_Loadout_HintArmor}Armor weight. The closest available weight wins. Applies at the next equip or town visit and may sell the replaced piece, but never one worth more than its replacement."));

        [DataSourceProperty] public string DevelopHint { get { return _developHint; } private set { SetText(ref _developHint, value, "DevelopHint"); } }
        [DataSourceProperty] public string CycleText { get { return _cycleText; } private set { SetText(ref _cycleText, value, "CycleText"); } }
        [DataSourceProperty] public string AutoNoteText { get { return _autoNoteText; } private set { SetText(ref _autoNoteText, value, "AutoNoteText"); } }
        [DataSourceProperty] public string PreviewText { get { return _previewText; } private set { SetText(ref _previewText, value, "PreviewText"); } }
        [DataSourceProperty] public string PartyAutoText { get { return _partyAutoText; } private set { SetText(ref _partyAutoText, value, "PartyAutoText"); } }

        [DataSourceProperty] public string DevelopText { get { return _developText; } private set { SetText(ref _developText, value, "DevelopText"); } }
        [DataSourceProperty] public string DevelopConfirmText { get { return _developConfirmText; } private set { SetText(ref _developConfirmText, value, "DevelopConfirmText"); } }

        /// <summary>Toggle state for the button brush: selected = On (highlighted), unselected = Off (dark).</summary>
        [DataSourceProperty] public bool IsAutoEquipOn { get { return _isAutoEquipOn; } private set { SetFlag(ref _isAutoEquipOn, value, "IsAutoEquipOn"); } }
        [DataSourceProperty] public bool IsDevelopmentAutomationOn { get { return _isDevelopmentAutomationOn; } private set { SetFlag(ref _isDevelopmentAutomationOn, value, "IsDevelopmentAutomationOn"); } }
        [DataSourceProperty] public bool IsPartyRoleAutomationOn { get { return _isPartyRoleAutomationOn; } private set { SetFlag(ref _isPartyRoleAutomationOn, value, "IsPartyRoleAutomationOn"); } }
        [DataSourceProperty] public bool EquipNowEnabled { get { return _equipNowEnabled; } private set { SetFlag(ref _equipNowEnabled, value, "EquipNowEnabled"); } }
        [DataSourceProperty] public bool DevelopEnabled { get { return _developEnabled; } private set { SetFlag(ref _developEnabled, value, "DevelopEnabled"); } }
        [DataSourceProperty] public bool CycleEnabled { get { return _cycleEnabled; } private set { SetFlag(ref _cycleEnabled, value, "CycleEnabled"); } }
        [DataSourceProperty] public bool CanMuster { get { return _canMuster; } private set { SetFlag(ref _canMuster, value, "CanMuster"); } }

        /// <summary>Armed: the preview, the warning and Confirm/Cancel replace the Develop now button.</summary>
        [DataSourceProperty]
        public bool IsDevelopArmed
        {
            get { return _isDevelopArmed; }
            private set
            {
                if (value != _isDevelopArmed)
                {
                    _isDevelopArmed = value;
                    OnPropertyChangedWithValue(value, "IsDevelopArmed");
                    OnPropertyChanged("IsDevelopNotArmed");
                    OnPropertyChanged("ShowPartyReason");
                    OnPropertyChanged("ShowShoppingRow");
                    OnPropertyChanged("ShowShoppingNote");
                }
            }
        }

        [DataSourceProperty]
        public bool IsDevelopNotArmed
        {
            get { return !_isDevelopArmed; }
        }

        [DataSourceProperty]
        public bool HasAutoNote
        {
            get { return _autoNoteText.Length > 0; }
        }

        [DataSourceProperty]
        public bool HasResult
        {
            get { return _resultText.Length > 0; }
        }

        private void SetText(ref string field, string value, string name)
        {
            value = value ?? string.Empty;
            if (value != field)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
                if (name == "AutoNoteText")
                {
                    OnPropertyChanged("HasAutoNote");
                }
                else if (name == "ResultText")
                {
                    OnPropertyChanged("HasResult");
                }
                else if (name == "EquipNote")
                {
                    OnPropertyChanged("HasEquipNote");
                }
                else if (name == "ShoppingNoteText")
                {
                    OnPropertyChanged("ShowShoppingNote");
                }
                else if (name == "PartyReasonText")
                {
                    OnPropertyChanged("ShowPartyReason");
                }
            }
        }

        private void SetFlag(ref bool field, bool value, string name)
        {
            if (value != field)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }

        private string HeroName
        {
            get { return _hero?.Name?.ToString() ?? string.Empty; }
        }

        /// <summary>Show this hero: fresh portrait, role grid and texts; nothing armed, no old result line.</summary>
        public void Load(Hero hero)
        {
            if (hero != null && hero == Hero.MainHero)
            {
                SuiteLog.Line("hero detail load refused for the main hero");
                Unload();
                ClearTexts();
                return;
            }

            _hero = hero;
            _confirm.Disarm();
            IsDevelopArmed = false;
            ResultText = string.Empty;

            Visual?.OnFinalize();
            Visual = hero?.CharacterObject == null
                ? null
                : new CharacterImageIdentifierVM(CampaignUIHelper.GetCharacterCode(hero.CharacterObject, false));

            foreach (HeroRoleOptionVM old in RoleOptions)
            {
                old.OnFinalize();
            }

            RoleOptions.Clear();
            foreach (CombatArchetype archetype in HeroDetailRules.AssignableArchetypes)
            {
                RoleOptions.Add(new HeroRoleOptionVM(archetype, false, ArchetypeDisplay.Label(archetype), false, OnRolePicked));
            }

            RoleOptions.Add(new HeroRoleOptionVM(CombatArchetype.Undefined, true,
                new TextObject("{=CMS_Detail_RoleReset}Automatic").ToString(), false, OnRolePicked));
            Rebuild();
        }

        /// <summary>The window closes or leaves the detail: release the portrait and drop an armed confirm.</summary>
        public void Unload()
        {
            _confirm.Disarm();
            Visual?.OnFinalize();
            Visual = null;
            _hero = null;
            FinalizeSkillRows();
        }

        public override void OnFinalize()
        {
            base.OnFinalize();
            foreach (HeroRoleOptionVM option in RoleOptions)
            {
                option.OnFinalize();
            }

            Visual?.OnFinalize();
            FinalizeSkillRows();
        }

        private void FinalizeSkillRows()
        {
            foreach (SkillRowVM row in SkillRows)
            {
                row.OnFinalize();
            }

            SkillRows.Clear();
        }

        /// <summary>Re-read the profile and services into texts and flags (after every action).</summary>
        private void Rebuild()
        {
            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            if (_hero == null || behavior == null)
            {
                ClearTexts();
                return;
            }

            CompanionProfile profile = behavior.GetProfile(_hero);
            TitleText = HeroName;

            // Role.
            bool pinned = profile.ArchetypeSource == ValueSource.ManualOverride;
            ArchetypeSuggestion suggestion = behavior.SuggestArchetype(_hero);
            RoleText = ArchetypeDisplay.Label(profile.Archetype);
            LevelText = new TextObject("{=CMS_Detail_Level}Level {LEVEL}").SetTextVariable("LEVEL", _hero.Level).ToString();
            RoleStateText = pinned
                ? new TextObject("{=CMS_Detail_RoleStatePinned}Pinned by you. The suggestion would be {ROLE}.")
                    .SetTextVariable("ROLE", ArchetypeDisplay.Label(suggestion.Archetype)).ToString()
                : new TextObject("{=CMS_Detail_RoleStateAuto}Automatic: follows the suggestion.").ToString();
            SuggestionText = SuggestionDisplay.Text(suggestion);
            RoleStateHint.HintText = new TextObject("{=!}" + SuggestionText);
            RebuildSkills(suggestion, profile.Archetype);
            foreach (HeroRoleOptionVM option in RoleOptions)
            {
                option.IsSelected = option.IsReset ? !pinned : pinned && option.Archetype == profile.Archetype;
            }

            // Equipment.
            EquipAvailability equip = HeroDetailRules.EquipOf(AutoEquipService.CanEquip(_hero));
            EquipNowEnabled = equip == EquipAvailability.Ready;

            // Ready: the explanation is a tooltip. Not in the party: the reason stays visible, it blocks Equip now.
            EquipHint.HintText = equip == EquipAvailability.Ready
                ? new TextObject("{=CMS_Detail_EquipReady}Fills battle gear from the party inventory. Auto-equip repeats it whenever you open the inventory.")
                : TextObject.GetEmpty();
            EquipNote = equip == EquipAvailability.Ready
                ? string.Empty
                : new TextObject("{=CMS_Detail_EquipNotInParty}Not travelling with your party: the party inventory cannot reach this hero.").ToString();
            IsAutoEquipOn = profile.EquipAutomation == AutomationLevel.Auto;
            AutoEquipText = profile.EquipAutomation == AutomationLevel.Auto
                ? new TextObject("{=CMS_Detail_AutoEquipOn}Auto-equip: On").ToString()
                : new TextObject("{=CMS_Detail_AutoEquipOff}Auto-equip: Off").ToString();

            RebuildLoadout(profile.Loadout);
            RebuildBanner();
            RebuildShopping(profile);

            // Development.
            _preview = DevelopmentService.CanDevelop(_hero) && SuiteServices.DevelopmentService != null
                ? SuiteServices.DevelopmentService.Preview(_hero).ToList()
                : new List<string>();
            DevelopAvailability dev = HeroDetailRules.DevelopOf(DevelopmentService.CanDevelop(_hero), _preview.Count);
            DevelopEnabled = HeroDetailRules.CanArm(dev);
            CycleEnabled = DevelopmentService.CanDevelop(_hero);
            DevelopText = DevelopEnabled
                ? new TextObject("{=CMS_Detail_DevReview}Review {COUNT} change(s)...").SetTextVariable("COUNT", _preview.Count).ToString()
                : new TextObject("{=CMS_Detail_DevReviewNone}Review changes...").ToString();
            DevelopConfirmText = new TextObject("{=CMS_Detail_DevApply}Apply {COUNT} change(s) - cannot be undone")
                .SetTextVariable("COUNT", _preview.Count).ToString();
            switch (dev)
            {
                case DevelopAvailability.NotManageable:
                    DevelopHint = new TextObject("{=CMS_Detail_DevPlayer}Your own hero is never developed by the suite - building your character is your call.").ToString();
                    break;
                case DevelopAvailability.NothingToDo:
                    DevelopHint = new TextObject("{=CMS_Detail_DevNothing}Nothing to do: no unspent points and no perks are due.").ToString();
                    break;
                default:
                    DevelopHint = new TextObject("{=CMS_Detail_DevReady}{COUNT} change(s) ready: points to spend and perks that are due.")
                        .SetTextVariable("COUNT", _preview.Count).ToString();
                    break;
            }

            DevelopReadyHint.HintText = new TextObject("{=!}" + DevelopHint);
            IsDevelopArmed = _confirm.IsArmed;
            PreviewText = _confirm.IsArmed ? string.Join("\n", _preview.Select(line => "- " + line).ToArray()) : string.Empty;
            IsDevelopmentAutomationOn = profile.DevelopmentAutomation != AutomationLevel.Off;
            CycleText = new TextObject("{=CMS_Detail_DevCycle}Development automation: {LEVEL}")
                .SetTextVariable("LEVEL", LevelLabel(profile.DevelopmentAutomation)).ToString();
            AutoNoteText = HeroDetailRules.NoteFor(profile.DevelopmentAutomation, DevelopmentService.AllowIrreversibleAutomation) == DevelopmentAutoNote.AutoDisabledGlobally
                ? new TextObject("{=CMS_Detail_DevAutoBlocked}Auto spends nothing while irreversible automation is switched off in the mod settings.").ToString()
                : string.Empty;

            // Party job.
            List<PartySupportRole> jobs = RosterItemVM.PartyJobs(_hero);
            PartyJobText = jobs.Count == 0
                ? new TextObject("{=CMS_Detail_PartyJobNone}Party role: none").ToString()
                : new TextObject("{=CMS_Detail_PartyJobs}Party role: {JOBS}")
                    .SetTextVariable("JOBS", string.Join(", ", jobs.Select(RosterItemVM.JobLabel).ToArray())).ToString();
            IsPartyRoleAutomationOn = profile.PartyRoleAutomation != AutomationLevel.Off;
            PartyAutoText = profile.PartyRoleAutomation == AutomationLevel.Auto
                ? new TextObject("{=CMS_Detail_PartyAutoOn}Party-role automation: On").ToString()
                : profile.PartyRoleAutomation == AutomationLevel.Suggest
                    ? new TextObject("{=CMS_Detail_PartyAutoSuggest}Party-role automation: Suggest").ToString()
                    : new TextObject("{=CMS_Detail_PartyAutoOff}Party-role automation: Off").ToString();

            BuildPartyTexts(profile, jobs);

            CanMuster = SuiteServices.MusterService != null && SuiteServices.MusterService.IsEligible(_hero);
        }

        /// <summary>
        /// The shopping row (D19, T-0707): shown for a pool-funded hero (main-party companion, governor, idle hero) while the
        /// allowance master switch is on; a party leader has his percent slider in the Clan panel instead. Reads the account
        /// only, never creates one; the note says what currently stops the hero from buying.
        /// </summary>
        private void RebuildShopping(CompanionProfile profile)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            if (!ShowsPoolRow())
            {
                ClearShopping();
                return;
            }

            AllowanceAccount account;
            bool hasAccount = service.TryGetAccount(_hero, out account);
            bool shops = HeroShoppingRules.PoolShopsOn(hasAccount, hasAccount && account.ShopsOnOwn);
            int saved = hasAccount ? account.Balance : 0;
            int reserve = PlayerReserve.Current();
            bool recipient;
            EquipPoolPreview pool = service.PreviewEquipPool(_hero, out recipient);
            int share = recipient ? pool.Share : 0;
            int next = EquipPool.NextCredit(share, AllowanceSettings.Current.AllowanceCap, saved);
            PoolShopPlace place = HeroShoppingRules.ShopPlaceFor(HeroEligibility.IsMainPartyCompanion(_hero),
                _hero.GovernorOf != null && _hero.GovernorOf.Settlement != null && _hero.GovernorOf.Settlement.IsCastle);
            SetShoppingEligible(true);
            IsShoppingOn = shops;
            ShoppingText = IsShoppingOn
                ? new TextObject("{=CMS_Detail_ShopOn}Shops in towns: On").ToString()
                : new TextObject("{=CMS_Detail_ShopOff}Shops in towns: Off").ToString();
            AllowanceText = pool.Percent <= 0
                ? new TextObject("{=CMS_Detail_PoolShareOff}Pool off. Saved: {SAVED} gold (not spent)").SetTextVariable("SAVED", saved).ToString()
                : share > 0 && next == 0
                    ? new TextObject("{=CMS_Detail_PoolShareFull}Saved amount is full: {SAVED} gold, nothing is added").SetTextVariable("SAVED", saved).ToString()
                    : new TextObject("{=CMS_Detail_PoolShare}Weekly pool share: {SHARE} gold. Saved: {SAVED} gold")
                        .SetTextVariable("SHARE", next).SetTextVariable("SAVED", saved).ToString();
            ShoppingHint.HintText = ShopHintFor(place, reserve);

            // Unlimited never counts for a pool-funded hero.
            MainPartyShoppingSkip skip = MainPartyShoppingRules.SkipFor(
                true, profile.EquipAutomation == AutomationLevel.Auto, true, shops,
                false, saved, Hero.MainHero != null ? Hero.MainHero.Gold : 0, reserve);
            switch (HeroShoppingRules.PoolNoteFor(skip, pool.Percent, next, place))
            {
                case ShoppingNote.CastleExcluded:
                    ShoppingNoteText = CastleExcludedText().ToString();
                    break;
                case ShoppingNote.PoolOff:
                    ShoppingNoteText = new TextObject("{=CMS_Detail_ShopNotePoolOff}The equipment pool is off: nothing is bought. Set it above the hero tiles.").ToString();
                    break;
                case ShoppingNote.AutoEquipOff:
                    ShoppingNoteText = new TextObject("{=CMS_Detail_ShopNoteAutoEquip}Auto-equip is off, so this hero does not shop.").ToString();
                    break;
                case ShoppingNote.ReserveReached:
                    ShoppingNoteText = new TextObject("{=CMS_Detail_ShopNoteReserve}Nothing is bought while your gold is at or below the reserve of {RESERVE}.")
                        .SetTextVariable("RESERVE", reserve).ToString();
                    break;
                case ShoppingNote.BalanceEmpty:
                    ShoppingNoteText = new TextObject("{=CMS_Detail_ShopNoteEmpty}Nothing saved yet: the next allowance day adds {AMOUNT} gold.")
                        .SetTextVariable("AMOUNT", next).ToString();
                    break;
                case ShoppingNote.WeeklyZero:
                    ShoppingNoteText = new TextObject("{=CMS_Detail_ShopNoteZero}Nothing saved yet: the weekly amount is 0, so nothing is added.").ToString();
                    break;
                default:
                    ShoppingNoteText = string.Empty;
                    break;
            }

            SuiteLog.Line("hero detail pool row " + HeroName + ": P " + pool.Percent + " %, heroes " + pool.Recipients + ", share " + share
                + " (recipient " + recipient + "), next " + next + ", place " + place + ", saved " + saved + ", shops " + shops);
        }

        private static TextObject CastleExcludedText()
        {
            return new TextObject("{=CMS_Detail_ShopNoteCastle}Heroes in castles are not included in the equipment pool.");
        }

        private static TextObject ShopHintFor(PoolShopPlace place, int reserve)
        {
            switch (place)
            {
                case PoolShopPlace.CastleExcluded:
                    return CastleExcludedText();
                case PoolShopPlace.DailyVisit:
                    return new TextObject("{=CMS_Detail_ShopHintDaily}Every {DAYS} days this hero buys at the market of the town they are in. The purchases are paid from your purse, up to the saved allowance. Nothing is bought while your gold is at or below the reserve of {RESERVE}.")
                        .SetTextVariable("DAYS", AwayCadence.GovernorIntervalDays).SetTextVariable("RESERVE", reserve);
                default:
                    return new TextObject("{=CMS_Detail_ShopHint}When you enter a town, this hero first takes better gear from your inventory, then buys at the market. The purchases are paid from your purse, up to the saved allowance. Nothing is bought while your gold is at or below the reserve of {RESERVE}.")
                        .SetTextVariable("RESERVE", reserve);
            }
        }

        private bool ShowsPoolRow()
        {
            AllowanceService service = SuiteServices.AllowanceService;
            return service != null && AllowanceSettings.Current.Enabled && _hero != null
                && HeroShoppingRules.ShowsPoolRow(service.IsEligible(_hero), HeroEligibility.IsOwnPartyLeader(_hero));
        }

        private void ClearShopping()
        {
            SetShoppingEligible(false);
            ShoppingText = string.Empty;
            AllowanceText = string.Empty;
            ShoppingNoteText = string.Empty;
            IsShoppingOn = false;
        }

        private void SetShoppingEligible(bool value)
        {
            if (value != _shoppingEligible)
            {
                _shoppingEligible = value;
                OnPropertyChanged("ShowShoppingRow");
                OnPropertyChanged("ShowShoppingNote");
            }
        }

        /// <summary>T-0706: the worn banner and, in the tooltip, what a banner does plus the own text for its effect.</summary>
        private void RebuildBanner()
        {
            ItemObject item = _hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.ExtraWeaponSlot).Item;
            BannerView banner = item == null ? null : ItemViewMapper.ToBannerView(item);
            BannerText = item == null
                ? new TextObject("{=CMS_Detail_Banner_None}No banner").ToString()
                : new TextObject("{=CMS_Detail_Banner_Line}Banner: {NAME}").SetTextVariable("NAME", item.Name).ToString();

            string template = banner == null ? null : BannerTexts.EffectTemplateOf(BannerRule.KindOf(banner.EffectId));
            TextObject effect = template == null
                ? TextObject.GetEmpty()
                : new TextObject(template).SetTextVariable("PERCENT", BannerTexts.PercentOf(banner.Bonus, CultureInfo.CurrentCulture));
            BannerHint.HintText = new TextObject("{=CMS_Detail_Banner_Hint}A banner strengthens the whole troop this companion leads in battle. One soldier of the troop carries it and fights with a simple replacement weapon. The effect ends when the bearer falls and nobody picks the banner up. {EFFECT}")
                .SetTextVariable("EFFECT", effect);
        }

        /// <summary>Re-read the skills overview (values, focus and the highlight follow the current and the suggested role).</summary>
        private void RebuildSkills(ArchetypeSuggestion suggestion, CombatArchetype current)
        {
            FinalizeSkillRows();
            foreach (SkillRowVM row in SkillSheetReader.Read(_hero, suggestion, current))
            {
                SkillRows.Add(row);
            }
        }

        /// <summary>The four per-role lines (what the automation would do now) and why this hero has or lacks a role.</summary>
        private void BuildPartyTexts(CompanionProfile profile, List<PartySupportRole> jobs)
        {
            try
            {
                PartyRolePreview preview = SuiteServices.RoleService != null ? SuiteServices.RoleService.PreviewPlan() : null;
                var lines = new List<string>();
                if (preview != null)
                {
                    foreach (RolePlanEntry entry in preview.Plan.Entries)
                    {
                        lines.Add(PartyRoleLine(entry, preview));
                    }
                }

                PartyRoleLinesText = string.Join("\n", lines.ToArray());
                PartyJobInfo info = PartyJobStatus.Evaluate(preview != null ? preview.Plan : null, _hero.StringId, HeroEligibility.IsInMainParty(_hero), profile.PartyRoleAutomation, jobs);
                PartyReasonText = PartyReason(info, preview);

                // Only "not travelling with the party" blocks something and stays a visible line; the plan and every other reason are a tooltip.
                _partyReasonBlocks = info.State == PartyJobState.NotInParty;
                OnPropertyChanged("ShowPartyReason");
                string plan = _partyReasonBlocks || PartyReasonText.Length == 0 ? PartyRoleLinesText : PartyRoleLinesText + "\n" + PartyReasonText;
                PartyAutoHint.HintText = new TextObject("{=!}" + new TextObject("{=CMS_Detail_PartyAutoHint}Auto: the daily pass may give this hero a free party role. Off: this hero's party roles are left untouched.")
                    + (plan.Length > 0 ? "\n\n" + plan : string.Empty));
            }
            catch (Exception ex)
            {
                SuiteLog.Error("hero detail party texts", ex);
                PartyRoleLinesText = string.Empty;
                PartyReasonText = string.Empty;
                _partyReasonBlocks = false;
            }
        }

        private static string PartyRoleLine(RolePlanEntry entry, PartyRolePreview preview)
        {
            string role = RosterItemVM.JobLabel(entry.Role);
            switch (entry.Action)
            {
                case RolePlanAction.KeptForPlayer:
                    // A companion holds it now but the automation releases it at the next daily pass.
                    return entry.Release && entry.LiveHolderId != null
                        ? new TextObject("{=CMS_Detail_PartyLineKeptRelease}{ROLE}: back to you at the next daily pass ({HOLDER} holds it now; you still gain XP)")
                            .SetTextVariable("ROLE", role).SetTextVariable("HOLDER", preview.NameOf(entry.LiveHolderId)).ToString()
                        : new TextObject("{=CMS_Detail_PartyLineKept}{ROLE}: kept for you (you still gain XP)")
                            .SetTextVariable("ROLE", role).ToString();
                case RolePlanAction.Assign:
                case RolePlanAction.Keep:
                    return new TextObject("{=CMS_Detail_PartyLineHolder}{ROLE}: {HOLDER} (you gain no XP here)")
                        .SetTextVariable("ROLE", role).SetTextVariable("HOLDER", preview.NameOf(entry.HeroId)).ToString();
                case RolePlanAction.LeftAlone:
                    return entry.LiveHolderId != null
                        ? new TextObject("{=CMS_Detail_PartyLineByYou}{ROLE}: {HOLDER} (set by you)")
                            .SetTextVariable("ROLE", role).SetTextVariable("HOLDER", preview.NameOf(entry.LiveHolderId)).ToString()
                        : new TextObject("{=CMS_Detail_PartyLineByYouNobody}{ROLE}: nobody (set by you)")
                            .SetTextVariable("ROLE", role).ToString();
                default:
                    return new TextObject("{=CMS_Detail_PartyLineNone}{ROLE}: nobody qualified")
                        .SetTextVariable("ROLE", role).ToString();
            }
        }

        private static string PartyReason(PartyJobInfo info, PartyRolePreview preview)
        {
            string role = info.Role.HasValue ? RosterItemVM.JobLabel(info.Role.Value) : string.Empty;
            string other = preview != null ? preview.NameOf(info.OtherHeroId) : info.OtherHeroId;
            switch (info.State)
            {
                case PartyJobState.NotInParty:
                    return new TextObject("{=CMS_Detail_PartyWhyNotInParty}Not travelling with your party, so no party role.").ToString();
                case PartyJobState.AutomationOff:
                    return new TextObject("{=CMS_Detail_PartyWhyOff}Party-role automation is not on Auto: this hero's party roles are left to you.").ToString();
                case PartyJobState.AtRoleCap:
                    return new TextObject("{=CMS_Detail_PartyWhyCap}{ROLE}: {OTHER} - this hero already holds {CAP} roles: {ROLES}")
                        .SetTextVariable("ROLE", role).SetTextVariable("OTHER", other)
                        .SetTextVariable("CAP", preview != null ? preview.RoleCap : info.HeldRoles.Count)
                        .SetTextVariable("ROLES", string.Join(", ", info.HeldRoles.Select(RosterItemVM.JobLabel).ToArray())).ToString();
                case PartyJobState.KeptForPlayer:
                    // The per-role lines already say it.
                    return string.Empty;
                case PartyJobState.OthersBetter:
                    return new TextObject("{=CMS_Detail_PartyWhyOthers}{ROLE}: {OTHER} fits better")
                        .SetTextVariable("ROLE", role).SetTextVariable("OTHER", other).ToString();
                case PartyJobState.AllTaken:
                    return new TextObject("{=CMS_Detail_PartyWhyTaken}{ROLE} is already taken (set by you, or held by a hero without automation).")
                        .SetTextVariable("ROLE", role).ToString();
                case PartyJobState.NoSkill:
                    return new TextObject("{=CMS_Detail_PartyWhyNoSkill}This hero has no skill for any party role.").ToString();
                default:
                    return string.Empty;
            }
        }

        /// <summary>No hero or no behavior: show nothing stale and keep the irreversible step unreachable.</summary>
        private void ClearTexts()
        {
            TitleText = string.Empty;
            RoleText = string.Empty;
            LevelText = string.Empty;
            RoleStateText = string.Empty;
            BannerText = string.Empty;
            _partyReasonBlocks = false;
            FinalizeSkillRows();
            SuggestionText = string.Empty;
            PartyJobText = string.Empty;
            PartyRoleLinesText = string.Empty;
            PartyReasonText = string.Empty;
            ResultText = string.Empty;
            AutoEquipText = string.Empty;
            EquipNote = string.Empty;
            ClearShopping();
            DevelopHint = string.Empty;
            CycleText = string.Empty;
            AutoNoteText = string.Empty;
            PreviewText = string.Empty;
            PartyAutoText = string.Empty;
            DevelopText = string.Empty;
            DevelopConfirmText = string.Empty;
            IsAutoEquipOn = false;
            IsDevelopmentAutomationOn = false;
            IsPartyRoleAutomationOn = false;
            _preview = new List<string>();
            EquipNowEnabled = false;
            DevelopEnabled = false;
            CycleEnabled = false;
            CanMuster = false;
            IsDevelopArmed = false;
        }

        private static string LevelLabel(AutomationLevel level)
        {
            switch (level)
            {
                case AutomationLevel.Auto: return new TextObject("{=CMS_Detail_LevelAuto}Auto").ToString();
                case AutomationLevel.Suggest: return new TextObject("{=CMS_Detail_LevelSuggest}Suggest").ToString();
                default: return new TextObject("{=CMS_Detail_LevelOff}Off").ToString();
            }
        }

        /// <summary>Logs the click and drops an armed confirm: any action other than Confirm leaves the irreversible step.</summary>
        private bool Begin(string button)
        {
            if (_hero == null || RosterContext.Behavior() == null)
            {
                return false;
            }

            SuiteLog.UiClick(Surface, button + " " + HeroName);
            _confirm.Disarm();
            return true;
        }

        private void Result(string action, string result)
        {
            SuiteLog.UiResult(Surface, action + " " + HeroName, result);
        }

        /// <summary>Bound to "Equip now".</summary>
        public void ExecuteEquipNow()
        {
            if (!Begin("equip now"))
            {
                return;
            }

            if (!EquipNowEnabled)
            {
                Result("equip now", "not available: hero is not in the main party");
                Rebuild();
                return;
            }

            int changed = SuiteServices.EquipService != null ? SuiteServices.EquipService.EquipNow(_hero) : 0;
            Result("equip now", changed + " slot(s) changed");
            Rebuild();
            ResultText = changed > 0
                ? new TextObject("{=CMS_Detail_ResEquipped}Updated {COUNT} equipment slot(s).").SetTextVariable("COUNT", changed).ToString()
                : new TextObject("{=CMS_Detail_ResEquipNothing}Nothing better found in the party inventory.").ToString();
        }

        /// <summary>Bound to the auto-equip On/Off button.</summary>
        public void ExecuteToggleAutoEquip()
        {
            if (!Begin("auto-equip"))
            {
                return;
            }

            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            CompanionProfile profile = behavior.GetProfile(_hero);
            AutomationLevel before = profile.EquipAutomation;
            profile.EquipAutomation = HeroDetailRules.Toggle(before);
            behavior.SetProfile(_hero, profile);
            SuiteLog.Line("player set auto-equip for " + HeroName + " to " + profile.EquipAutomation);
            Result("auto-equip", before + " -> " + profile.EquipAutomation);
            Rebuild();
            ResultText = string.Empty;
        }

        /// <summary>Bound to the melee-style button (G3).</summary>
        public void ExecuteCycleLoadoutMelee()
        {
            CycleLoadout("melee", p => p.Melee, p => new LoadoutPreference(Next(p.Melee), p.Polearm, p.Armor));
        }

        /// <summary>Bound to the polearm button (G3).</summary>
        public void ExecuteCycleLoadoutPolearm()
        {
            CycleLoadout("polearm", p => p.Polearm, p => new LoadoutPreference(p.Melee, Next(p.Polearm), p.Armor));
        }

        /// <summary>Bound to the armor button (G3).</summary>
        public void ExecuteCycleLoadoutArmor()
        {
            CycleLoadout("armor", p => p.Armor, p => new LoadoutPreference(p.Melee, p.Polearm, Next(p.Armor)));
        }

        /// <summary>Stores the next value of one axis. Moves no item: it acts at the next equip pass or town visit.</summary>
        private void CycleLoadout<T>(string axis, Func<LoadoutPreference, T> read, Func<LoadoutPreference, LoadoutPreference> next)
        {
            if (!Begin("loadout " + axis))
            {
                return;
            }

            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            CompanionProfile profile = behavior.GetProfile(_hero);
            T before = read(profile.Loadout);
            profile.Loadout = next(profile.Loadout);
            behavior.SetProfile(_hero, profile);
            string change = before + " -> " + read(profile.Loadout);
            SuiteLog.Line("loadout " + HeroName + ": " + axis + " " + change);
            Result("loadout " + axis, change);
            Rebuild();
            ResultText = string.Empty;
        }

        /// <summary>The next value in declaration order, wrapping to the first (Auto).</summary>
        private static T Next<T>(T value) where T : struct
        {
            var values = (T[])Enum.GetValues(typeof(T));
            return values[(Array.IndexOf(values, value) + 1) % values.Length];
        }

        private void RebuildLoadout(LoadoutPreference loadout)
        {
            string auto = new TextObject("{=CMS_Loadout_Auto}Auto").ToString();
            LoadoutMeleeText = loadout.Melee == MeleeStyle.OneHandedShield
                ? new TextObject("{=CMS_Loadout_OneHandShield}1H + shield").ToString()
                : loadout.Melee == MeleeStyle.TwoHanded ? new TextObject("{=CMS_Loadout_TwoHanded}Two-handed").ToString() : auto;
            LoadoutPolearmText = loadout.Polearm == PolearmPreference.Yes
                ? new TextObject("{=CMS_Loadout_Yes}Yes").ToString()
                : loadout.Polearm == PolearmPreference.No ? new TextObject("{=CMS_Loadout_No}No").ToString() : auto;
            LoadoutArmorText = loadout.Armor == ArmorWeight.Light
                ? new TextObject("{=CMS_Loadout_Light}Light").ToString()
                : loadout.Armor == ArmorWeight.Medium
                    ? new TextObject("{=CMS_Loadout_Medium}Medium").ToString()
                    : loadout.Armor == ArmorWeight.Heavy ? new TextObject("{=CMS_Loadout_Heavy}Heavy").ToString() : auto;
            IsLoadoutMeleeSet = loadout.Melee != MeleeStyle.Auto;
            IsLoadoutPolearmSet = loadout.Polearm != PolearmPreference.Auto;
            IsLoadoutArmorSet = loadout.Armor != ArmorWeight.Auto;
        }

        /// <summary>
        /// Start of a shopping-row click: logs it, then re-checks that the hero still qualifies (master switch, pool-funded)
        /// and that the service exists, as the Muster hand-off does; if not the row is rebuilt (hides) and the click is refused.
        /// </summary>
        private bool BeginShopping(string button)
        {
            if (!Begin(button))
            {
                return false;
            }

            if (!ShowsPoolRow())
            {
                Rebuild();
                ResultText = new TextObject("{=CMS_Detail_ShopNotAvailable}This hero cannot shop on their own any more.").ToString();
                Result(button, "refused: hero is not paid from the pool or the allowance is off");
                return false;
            }

            return true;
        }

        /// <summary>Bound to "Shops in towns": On/Off. A hero without an entry counts as On; the click opens the entry and switches it.</summary>
        public void ExecuteToggleShopping()
        {
            if (!BeginShopping("shopping"))
            {
                return;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            AllowanceAccount account;
            bool hasAccount = service.TryGetAccount(_hero, out account);
            string before = HeroShoppingRules.PoolShopsOn(hasAccount, hasAccount && account.ShopsOnOwn) ? "On" : "Off";
            bool after = HeroShoppingRules.ShopsAfterToggle(hasAccount, hasAccount && account.ShopsOnOwn);
            if (!hasAccount)
            {
                account = service.OpenDefaultAccount(_hero, "player switched shopping in the hero detail");
            }

            if (account != null)
            {
                account.SetShopsOnOwn(after);
                service.Save(_hero, account);
            }

            string result = after ? "On" : "Off";
            SuiteLog.Line("player set shopping on own for " + HeroName + " to " + result);
            Result("shopping", before + " -> " + result + (hasAccount ? string.Empty : " (entry opened)"));
            Rebuild();
            ResultText = string.Empty;
        }

        /// <summary>Bound to "Develop now": the first click only arms (shows the preview and the warning).</summary>
        public void ExecuteDevelop()
        {
            if (_hero == null)
            {
                return;
            }

            SuiteLog.UiClick(Surface, "develop now " + HeroName);
            if (!DevelopEnabled || !_confirm.Arm())
            {
                Result("develop now", "not armed: " + (DevelopEnabled ? "already armed" : "nothing to apply"));
                return;
            }

            Rebuild();
            ResultText = string.Empty;
            Result("develop now", "armed, " + _preview.Count + " change(s) previewed");
        }

        /// <summary>Bound to "Confirm: apply now": the second step; applies the development.</summary>
        public void ExecuteDevelopConfirm()
        {
            if (_hero == null)
            {
                return;
            }

            SuiteLog.UiClick(Surface, "develop confirm " + HeroName);
            if (!_confirm.Confirm() || SuiteServices.DevelopmentService == null)
            {
                Result("develop confirm", "nothing applied: not armed");
                Rebuild();
                return;
            }

            // DevelopNow recomputes from live state: apply only what the player was shown.
            List<string> fresh = DevelopmentService.CanDevelop(_hero)
                ? SuiteServices.DevelopmentService.Preview(_hero).ToList()
                : new List<string>();
            if (!HeroDetailRules.SamePreview(_preview, fresh))
            {
                if (fresh.Count > 0)
                {
                    _confirm.Arm();
                }

                Rebuild();
                ResultText = new TextObject("{=CMS_Detail_DevelopChanged}Changed in the meantime - please check the preview again.").ToString();
                Result("develop confirm", "nothing applied: preview changed (" + fresh.Count + " change(s) now)");
                return;
            }

            int changed = SuiteServices.DevelopmentService.DevelopNow(_hero);
            Result("develop now", changed + " change(s)");
            Rebuild();
            ResultText = new TextObject("{=CMS_Detail_ResDeveloped}{COUNT} development change(s) applied.").SetTextVariable("COUNT", changed).ToString();
        }

        /// <summary>Bound to "Cancel" in the armed block.</summary>
        public void ExecuteDevelopCancel()
        {
            if (_hero == null)
            {
                return;
            }

            SuiteLog.UiClick(Surface, "develop cancel " + HeroName);
            _confirm.Disarm();
            Result("develop now", "cancelled, nothing applied");
            Rebuild();
        }

        /// <summary>Bound to the development automation button: Off -> Suggest -> Auto -> Off.</summary>
        public void ExecuteCycleDevelopment()
        {
            if (!Begin("development automation"))
            {
                return;
            }

            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            CompanionProfile profile = behavior.GetProfile(_hero);
            AutomationLevel before = profile.DevelopmentAutomation;
            profile.DevelopmentAutomation = HeroDetailRules.NextDevelopmentLevel(before);
            behavior.SetProfile(_hero, profile);
            SuiteLog.Line("player set auto-development for " + HeroName + " to " + profile.DevelopmentAutomation);
            Result("development automation", before + " -> " + profile.DevelopmentAutomation
                + (HeroDetailRules.NoteFor(profile.DevelopmentAutomation, DevelopmentService.AllowIrreversibleAutomation) == DevelopmentAutoNote.AutoDisabledGlobally
                    ? " (global irreversible switch is off: nothing is spent)" : string.Empty));
            Rebuild();
            ResultText = string.Empty;
        }

        /// <summary>Bound to the party-role automation On/Off button.</summary>
        public void ExecuteTogglePartyRole()
        {
            if (!Begin("party-role automation"))
            {
                return;
            }

            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            CompanionProfile profile = behavior.GetProfile(_hero);
            AutomationLevel before = profile.PartyRoleAutomation;
            profile.PartyRoleAutomation = HeroDetailRules.Toggle(before);
            behavior.SetProfile(_hero, profile);
            SuiteLog.Line("player set party-role automation for " + HeroName + " to " + profile.PartyRoleAutomation);
            Result("party-role automation", before + " -> " + profile.PartyRoleAutomation);
            Rebuild();
            ResultText = string.Empty;
        }

        /// <summary>A role button (pin a role, or Automatic = drop the pin and apply the suggestion).</summary>
        private void OnRolePicked(HeroRoleOptionVM option)
        {
            if (!Begin(option.IsReset ? "role automatic" : "role " + option.Archetype))
            {
                return;
            }

            CompanionSuiteBehavior behavior = RosterContext.Behavior();
            CompanionProfile profile = behavior.GetProfile(_hero);
            CombatArchetype before = profile.Archetype;
            ValueSource beforeSource = profile.ArchetypeSource;
            // The one funnel: stores the role (Automatic drops the pin and re-applies the suggestion) and moves the horse.
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            RoleMountMove move = RoleMountMove.None;
            if (setup == null || !setup.SetArchetype(
                _hero,
                option.IsReset ? (CombatArchetype?)null : option.Archetype,
                option.IsReset ? RoleMountTrigger.PlayerAutomatic : RoleMountTrigger.PlayerDetail,
                out move))
            {
                Result("role", "not changed");
                return;
            }

            SuiteLog.Line(option.IsReset
                ? "player reset " + HeroName + " archetype to automatic (was " + before + "/" + beforeSource + ")"
                : "player set " + HeroName + " archetype to " + option.Archetype
                    + " (was " + before + "/" + beforeSource + ") - pinned as manual override");
            profile = behavior.GetProfile(_hero);
            Result(option.IsReset ? "role automatic" : "role", before + " -> " + profile.Archetype + " (" + profile.ArchetypeSource + ")");
            Rebuild();
            ResultText = option.IsReset
                ? new TextObject("{=CMS_Detail_ResRoleAuto}Combat role follows the suggestion again: {ROLE}.").SetTextVariable("ROLE", ArchetypeDisplay.Label(profile.Archetype)).ToString()
                : new TextObject("{=CMS_Detail_ResRole}Combat role set to {ROLE}.").SetTextVariable("ROLE", ArchetypeDisplay.Label(profile.Archetype)).ToString();
            if (move == RoleMountMove.ToInventory)
            {
                ResultText += " " + new TextObject("{=CMS_Detail_ResRoleHorseOut}Horse and harness moved to the party inventory.").ToString();
            }
            else if (move == RoleMountMove.FromInventory)
            {
                ResultText += " " + new TextObject("{=CMS_Detail_ResRoleHorseIn}A horse from the party inventory was put on.").ToString();
            }
        }

        /// <summary>Bound to "Muster plan...": the screen closes the roster, then opens the leader's Muster window.</summary>
        public void ExecuteMuster()
        {
            if (!Begin("muster plan"))
            {
                return;
            }

            // Re-check before the roster closes: the hero may have lost eligibility since the view was built.
            if (SuiteServices.MusterService == null || !SuiteServices.MusterService.IsEligible(_hero))
            {
                Rebuild();
                ResultText = new TextObject("{=CMS_Detail_MusterNotAvailable}This hero cannot use the Muster plan any more.").ToString();
                Result("muster plan", "refused: hero is not eligible");
                return;
            }

            // The hand-off closes the roster (and unloads this view), so read the name first.
            string name = HeroName;
            bool opened = _onOpenMuster != null && _onOpenMuster(_hero);
            SuiteLog.UiResult(Surface, "muster plan " + name, opened ? "opened" : "refused");
        }

        /// <summary>Bound to "Back".</summary>
        public void ExecuteBack()
        {
            if (_hero == null)
            {
                return;
            }

            SuiteLog.UiClick(Surface, "back " + HeroName);
            _onBack?.Invoke();
        }
    }
}
