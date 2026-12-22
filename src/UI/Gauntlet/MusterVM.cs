using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Allowance;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// Data source of the per-leader Muster window. Edits a working copy of the plan; nothing is stored
    /// until Done. The allowance block is read-only and never creates an account (viewing is free).
    /// </summary>
    public sealed class MusterVM : ViewModel
    {
        private readonly Hero _leader;

        // The role when the window opened: the stepper stores each step but moves no horse; Done moves once, for the final role.
        private readonly CombatArchetype? _roleAtOpen;
        private readonly bool _pinnedAtOpen;
        private bool _done;
        private readonly MusterService _service;
        private readonly MusterPlanner _planner;
        private readonly Action _onClose;
        private readonly MusterRowHints _rowHints = new MusterRowHints();
        private readonly IReadOnlyList<string> _cultureIds;
        private readonly IReadOnlyDictionary<string, int> _partyCounts;

        // Working targets for every troop id touched in this session, so switching the culture back and
        // forth does not lose edits. Only troops of the shown culture are stored on Done.
        private readonly Dictionary<string, int> _targets = new Dictionary<string, int>(StringComparer.Ordinal);

        // The plan as stored when the window opened (unknown troop ids kept), null if none. Done merges back the
        // targets of troops the current tree does not know, so a mod that is not loaded now loses nothing.
        private MusterPlan _storedPlan;

        // Set by any real edit (stepper, weight, preset load). Done without an edit is Cancel (see HasChanges).
        private bool _edited;

        // Which side changed since shares and per-troop counts were last converted into each other. Only a changed
        // side overwrites the other, so switching there and back without an edit changes nothing.
        private bool _troopsChanged;
        private bool _sharesChanged;

        private bool _isSharesMode = true;
        private bool _openedInSharesMode = true;
        private string _openedCultureId = string.Empty;

        private IReadOnlyList<MusterPreset> _presets = new List<MusterPreset>();
        private int _cultureIndex;
        private int _presetIndex;
        private MBBindingList<MusterTroopRowVM> _rows = new MBBindingList<MusterTroopRowVM>();
        private MBBindingList<CompositionBarVM> _compositionBars = new MBBindingList<CompositionBarVM>();
        private string _cultureNameText = string.Empty;
        private string _summaryText = string.Empty;
        private string _presetNameText = string.Empty;
        private bool _hasRows;
        private bool _hasPresets;
        private bool _canSavePreset;

        // Setup row (archetype, development level, Autonomous). Mirrors of the stored values, refreshed after every change.
        private string _archetypeNameText = string.Empty;
        private string _developmentNameText = string.Empty;
        private bool _isAutonomous;
        private bool _globalSwitchHintVisible;

        public MusterVM(Hero leader, Action onClose)
        {
            _leader = leader;
            _onClose = onClose;
            _roleAtOpen = CurrentRole(out _pinnedAtOpen);
            _service = SuiteServices.MusterService;
            _planner = new MusterPlanner(_service.Tree);
            _cultureIds = _service.CultureIds;
            _partyCounts = _service.GetPartyCounts(leader);

            _rowHints.Target = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintTarget}How many troops of this type the leader should keep in the party (0 to 9999). 0 means this type is not planned."));
            _rowHints.Bar = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintBar}Troops in the party now compared with the target."));
            HintAllowance = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintAllowance}Gold the leader may spend on gear. Change it in Clan > Parties."));
            HintArchetype = new HintViewModel(new TextObject(
                "{=CMS_Setup_HintArchetype}Combat role of this leader: it steers equipment and training. Automatic follows the suggestion. Changes apply at once and are shared with the roster. A leader of their own party keeps the horse worn for foot roles (Infantry, Archer, Crossbow, Skirmisher), because towns sell horses stored there. A mounted role takes the best horse from the party inventory when you press Done. Cancel and Esc restore the role you opened the window with. Nothing is sold or lost."));
            HintDevelopment = new HintViewModel(new TextObject(
                "{=CMS_Setup_HintDevelopment}Off: untouched. Suggest: proposals only. Auto: focus and attribute points are spent automatically, which cannot be undone in a save. Changes apply at once."));
            HintAutonomous = new HintViewModel(new TextObject(
                "{=CMS_Setup_HintAutonomous}One step: sets a weekly allowance (an amount you already set is kept), development to Auto and shopping on their own. Turning it off sets development to Off and stops the shopping; the allowance balance stays. Changes apply at once."));
            HintCulture = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintCulture}The culture whose troop tree is shown. The plan is stored for one culture."));
            HintComposition = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintComposition}Share of each troop class: what your targets add up to compared with the party now."));
            HintPresets = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintPresets}Presets are stored outside your saves and can be used for any leader."));
            HintLoad = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintLoad}Replace the targets in this window with the chosen preset."));
            HintSaveNew = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintSaveNew}Store the targets in this window as a preset under a name you choose."));
            HintDelete = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintDelete}Remove the chosen preset for good. You will be asked first."));
            HintDone = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintDone}Store this plan for the leader. A plan without targets is removed."));
            HintCancel = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintCancel}Close the window and drop your changes."));
            HintClose = new HintViewModel(new TextObject(
                "{=CMS_Muster_HintClose}Close the window and drop your changes."));

            TitleText = new TextObject("{=CMS_Muster_Title}Muster plan: {LEADER}")
                .SetTextVariable("LEADER", leader != null && leader.Name != null ? leader.Name.ToString() : string.Empty)
                .ToString();
            SubtitleText = new TextObject("{=CMS_Muster_Subtitle}Troop composition this leader works towards when recruiting and upgrading.").ToString();
            AllowanceHeaderText = new TextObject("{=CMS_Muster_SectionAllowance}Shopping allowance").ToString();
            CultureHeaderText = new TextObject("{=CMS_Muster_SectionCulture}Troop culture").ToString();
            CompositionHeaderText = new TextObject("{=CMS_Muster_SectionComposition}Composition").ToString();
            PresetsHeaderText = new TextObject("{=CMS_Muster_SectionPresets}Presets").ToString();
            ColumnTroopText = new TextObject("{=CMS_Muster_ColTroop}Troop").ToString();
            ColumnTierText = new TextObject("{=CMS_Muster_ColTier}Tier").ToString();
            ColumnClassText = new TextObject("{=CMS_Muster_ColClass}Class").ToString();
            ColumnPartyText = new TextObject("{=CMS_Muster_ColParty}In party").ToString();
            ColumnTargetText = new TextObject("{=CMS_Muster_ColTarget}Target").ToString();
            ColumnProgressText = new TextObject("{=CMS_Muster_ColProgress}Party / target").ToString();
            LegendTargetText = new TextObject("{=CMS_Muster_LegendTarget}Target").ToString();
            LegendCurrentText = new TextObject("{=CMS_Muster_LegendCurrent}In party now").ToString();
            EmptyText = new TextObject("{=CMS_Muster_Empty}No troop tree is available for this culture.").ToString();
            LoadText = new TextObject("{=CMS_Muster_ButtonLoad}Load").ToString();
            SaveNewText = new TextObject("{=CMS_Muster_ButtonSaveNew}Save as new").ToString();
            DeleteText = new TextObject("{=CMS_Muster_ButtonDelete}Delete").ToString();
            DoneText = new TextObject("{=CMS_Muster_ButtonDone}Done").ToString();
            CancelText = new TextObject("{=CMS_Muster_ButtonCancel}Cancel").ToString();

            foreach (TroopClass troopClass in Enum.GetValues(typeof(TroopClass)))
            {
                _compositionBars.Add(new CompositionBarVM(ClassName(troopClass)));
            }

            ArchetypeHeaderText = new TextObject("{=CMS_Setup_ArchetypeHeader}Combat role").ToString();
            DevelopmentHeaderText = new TextObject("{=CMS_Setup_DevelopmentHeader}Development").ToString();
            AutonomousLabelText = new TextObject("{=CMS_Setup_AutonomousLabel}Autonomous").ToString();
            GlobalSwitchHintText = new TextObject("{=CMS_Setup_GlobalOff}Automatic development is disabled globally in the mod options").ToString();

            BuildAllowance();
            try
            {
                RefreshSetup();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: initial setup row", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }

            ModeSharesText = new TextObject("{=CMS_Muster_ModeShares}Shares").ToString();
            ModeAdvancedText = new TextObject("{=CMS_Muster_ModeAdvanced}Per troop").ToString();
            HintModeShares = ModeHint(
                "{=CMS_Muster_ModeSharesHint}Say how much of each troop class you want; the companion picks the troops.",
                "{=CMS_Muster_SwitchToSharesHint}Switching from Per troop turns your counts into class weights; the choice of single troops is lost.");
            HintModeAdvanced = ModeHint(
                "{=CMS_Muster_ModeAdvancedHint}Set the number of every single troop type yourself.",
                "{=CMS_Muster_SwitchToAdvancedHint}Switching from Shares starts with the counts your weights stand for now.");
            Shares = new MusterSharesVM(leader, _service, _partyCounts, ClassName, TroopName, OnSharesEdited);

            LoadStoredPlan();
            ReloadPresets(null);
            RebuildRows();
        }

        [DataSourceProperty]
        public string TitleText { get; }

        [DataSourceProperty]
        public string SubtitleText { get; }

        [DataSourceProperty]
        public string AllowanceHeaderText { get; }

        [DataSourceProperty]
        public string CultureHeaderText { get; }

        [DataSourceProperty]
        public string CompositionHeaderText { get; }

        [DataSourceProperty]
        public string PresetsHeaderText { get; }

        [DataSourceProperty]
        public string ColumnTroopText { get; }

        [DataSourceProperty]
        public string ColumnTierText { get; }

        [DataSourceProperty]
        public string ColumnClassText { get; }

        [DataSourceProperty]
        public string ColumnPartyText { get; }

        [DataSourceProperty]
        public string ColumnTargetText { get; }

        [DataSourceProperty]
        public string ColumnProgressText { get; }

        [DataSourceProperty]
        public string LegendTargetText { get; }

        [DataSourceProperty]
        public string LegendCurrentText { get; }

        [DataSourceProperty]
        public string EmptyText { get; }

        [DataSourceProperty]
        public string LoadText { get; }

        [DataSourceProperty]
        public string SaveNewText { get; }

        [DataSourceProperty]
        public string DeleteText { get; }

        [DataSourceProperty]
        public string DoneText { get; }

        [DataSourceProperty]
        public string CancelText { get; }

        // Mode: composition shares or per-troop counts.

        /// <summary>Working weights and their preview.</summary>
        [DataSourceProperty]
        public MusterSharesVM Shares { get; }

        [DataSourceProperty]
        public string ModeSharesText { get; }

        [DataSourceProperty]
        public string ModeAdvancedText { get; }

        [DataSourceProperty]
        public HintViewModel HintModeShares { get; }

        [DataSourceProperty]
        public HintViewModel HintModeAdvanced { get; }

        [DataSourceProperty]
        public bool IsSharesMode
        {
            get { return _isSharesMode; }
            set { SelectMode(true, value); }
        }

        [DataSourceProperty]
        public bool IsAdvancedMode
        {
            get { return !_isSharesMode; }
            set { SelectMode(false, value); }
        }

        [DataSourceProperty]
        public bool SharesPanelVisible
        {
            get { return _isSharesMode && _hasRows; }
        }

        [DataSourceProperty]
        public bool TroopTableVisible
        {
            get { return !_isSharesMode && _hasRows; }
        }

        // Allowance block (read-only).

        /// <summary>True when the leader has an allowance account; false shows <see cref="AllowanceNoneText"/>.</summary>
        [DataSourceProperty]
        public bool HasAllowance { get; private set; }

        [DataSourceProperty]
        public bool HasNoAllowance
        {
            get { return !HasAllowance; }
        }

        [DataSourceProperty]
        public string AllowanceNoneText { get; private set; }

        [DataSourceProperty]
        public string AllowanceAmountText { get; private set; }

        [DataSourceProperty]
        public string AllowanceBalanceText { get; private set; }

        [DataSourceProperty]
        public string AllowanceShopsText { get; private set; }

        // Setup row: combat role and development level selectors and the Autonomous toggle. They read and write the
        // stored profile and allowance at once (the roster edits the same values); Done/Cancel only concern the plan.

        /// <summary>The row shows for heroes the suite may set up (never the player).</summary>
        [DataSourceProperty]
        public bool SetupVisible { get; private set; }

        [DataSourceProperty]
        public string ArchetypeHeaderText { get; }

        [DataSourceProperty]
        public string DevelopmentHeaderText { get; }

        [DataSourceProperty]
        public string AutonomousLabelText { get; }

        [DataSourceProperty]
        public string GlobalSwitchHintText { get; }

        [DataSourceProperty]
        public HintViewModel HintArchetype { get; }

        [DataSourceProperty]
        public HintViewModel HintDevelopment { get; }

        [DataSourceProperty]
        public HintViewModel HintAutonomous { get; }

        [DataSourceProperty]
        public string ArchetypeNameText
        {
            get { return _archetypeNameText; }
            private set
            {
                if (value != _archetypeNameText)
                {
                    _archetypeNameText = value;
                    OnPropertyChangedWithValue(value, "ArchetypeNameText");
                }
            }
        }

        [DataSourceProperty]
        public string DevelopmentNameText
        {
            get { return _developmentNameText; }
            private set
            {
                if (value != _developmentNameText)
                {
                    _developmentNameText = value;
                    OnPropertyChangedWithValue(value, "DevelopmentNameText");
                }
            }
        }

        /// <summary>True when allowance, development Auto and shopping on their own are all set; writing applies all of them (or none).</summary>
        [DataSourceProperty]
        public bool IsAutonomous
        {
            get { return _isAutonomous; }
            set
            {
                if (value == _isAutonomous)
                {
                    return;
                }

                // May ask first (irreversible Auto level); the answer arrives later, so the checkbox is put back there.
                AutonomousToggle.Apply(_leader, value, applied =>
                {
                    if (applied)
                    {
                        RefreshSetup();
                        RefreshAllowance();
                    }
                    else
                    {
                        OnPropertyChangedWithValue(_isAutonomous, "IsAutonomous");
                    }
                });
            }
        }

        /// <summary>The allowance block (read-only) shows only while the allowance feature is on.</summary>
        [DataSourceProperty]
        public bool AllowanceBlockVisible { get; private set; }

        /// <summary>The Autonomous toggle needs an allowance, so it shows only with the setup row and the allowance feature on.</summary>
        [DataSourceProperty]
        public bool AutonomousVisible { get; private set; }

        /// <summary>Shown while development is Auto but the global irreversible-automation switch is off.</summary>
        [DataSourceProperty]
        public bool GlobalSwitchHintVisible
        {
            get { return _globalSwitchHintVisible; }
            private set
            {
                if (value != _globalSwitchHintVisible)
                {
                    _globalSwitchHintVisible = value;
                    OnPropertyChangedWithValue(value, "GlobalSwitchHintVisible");
                }
            }
        }

        public void ExecutePreviousArchetype()
        {
            SuiteLog.UiClick(Surface(), "archetype previous");
            StepArchetype(-1);
        }

        public void ExecuteNextArchetype()
        {
            SuiteLog.UiClick(Surface(), "archetype next");
            StepArchetype(1);
        }

        public void ExecutePreviousDevelopment()
        {
            SuiteLog.UiClick(Surface(), "development previous");
            StepDevelopment(-1);
        }

        public void ExecuteNextDevelopment()
        {
            SuiteLog.UiClick(Surface(), "development next");
            StepDevelopment(1);
        }

        // Culture switch.

        [DataSourceProperty]
        public string CultureNameText
        {
            get { return _cultureNameText; }
            private set
            {
                if (value != _cultureNameText)
                {
                    _cultureNameText = value;
                    OnPropertyChangedWithValue(value, nameof(CultureNameText));
                }
            }
        }

        // Troop table.

        [DataSourceProperty]
        public MBBindingList<MusterTroopRowVM> Rows
        {
            get { return _rows; }
            private set
            {
                if (value != _rows)
                {
                    _rows = value;
                    OnPropertyChangedWithValue(value, nameof(Rows));
                }
            }
        }

        [DataSourceProperty]
        public bool HasRows
        {
            get { return _hasRows; }
            private set
            {
                if (value != _hasRows)
                {
                    _hasRows = value;
                    OnPropertyChangedWithValue(value, nameof(HasRows));
                    OnPropertyChangedWithValue(!value, nameof(HasNoRows));
                }
            }
        }

        [DataSourceProperty]
        public bool HasNoRows
        {
            get { return !_hasRows; }
        }

        [DataSourceProperty]
        public string SummaryText
        {
            get { return _summaryText; }
            private set
            {
                if (value != _summaryText)
                {
                    _summaryText = value;
                    OnPropertyChangedWithValue(value, nameof(SummaryText));
                }
            }
        }

        [DataSourceProperty]
        public MBBindingList<CompositionBarVM> CompositionBars
        {
            get { return _compositionBars; }
        }

        // Presets.

        [DataSourceProperty]
        public string PresetNameText
        {
            get { return _presetNameText; }
            private set
            {
                if (value != _presetNameText)
                {
                    _presetNameText = value;
                    OnPropertyChangedWithValue(value, nameof(PresetNameText));
                }
            }
        }

        [DataSourceProperty]
        public bool HasPresets
        {
            get { return _hasPresets; }
            private set
            {
                if (value != _hasPresets)
                {
                    _hasPresets = value;
                    OnPropertyChangedWithValue(value, nameof(HasPresets));
                }
            }
        }

        /// <summary>Save as new needs at least one target or weight; an empty plan has nothing worth a preset.</summary>
        [DataSourceProperty]
        public bool CanSavePreset
        {
            get { return _canSavePreset; }
            private set
            {
                if (value != _canSavePreset)
                {
                    _canSavePreset = value;
                    OnPropertyChangedWithValue(value, nameof(CanSavePreset));
                }
            }
        }

        // Hints.

        [DataSourceProperty]
        public HintViewModel HintAllowance { get; }

        [DataSourceProperty]
        public HintViewModel HintCulture { get; }

        [DataSourceProperty]
        public HintViewModel HintComposition { get; }

        [DataSourceProperty]
        public HintViewModel HintPresets { get; }

        [DataSourceProperty]
        public HintViewModel HintLoad { get; }

        [DataSourceProperty]
        public HintViewModel HintSaveNew { get; }

        [DataSourceProperty]
        public HintViewModel HintDelete { get; }

        [DataSourceProperty]
        public HintViewModel HintDone { get; }

        [DataSourceProperty]
        public HintViewModel HintCancel { get; }

        [DataSourceProperty]
        public HintViewModel HintClose { get; }

        /// <summary>Id of the culture currently shown; empty when there is none.</summary>
        public string CurrentCultureId
        {
            get { return _cultureIndex >= 0 && _cultureIndex < _cultureIds.Count ? _cultureIds[_cultureIndex] : string.Empty; }
        }

        // Commands.

        public void ExecuteNextCulture()
        {
            SuiteLog.UiClick(Surface(), "culture next");
            StepCulture(1);
        }

        public void ExecutePreviousCulture()
        {
            SuiteLog.UiClick(Surface(), "culture previous");
            StepCulture(-1);
        }

        public void ExecuteNextPreset()
        {
            SuiteLog.UiClick(Surface(), "preset next");
            StepPreset(1);
        }

        public void ExecutePreviousPreset()
        {
            SuiteLog.UiClick(Surface(), "preset previous");
            StepPreset(-1);
        }

        /// <summary>
        /// Replaces the working targets with the chosen preset and shows its culture. A preset of a culture that is
        /// not available here changes nothing (current culture and targets stay) and says so.
        /// </summary>
        public void ExecuteLoadPreset()
        {
            SuiteLog.UiClick(Surface(), "load preset");
            if (_presetIndex < 0 || _presetIndex >= _presets.Count)
            {
                return;
            }

            MusterPreset preset = _presets[_presetIndex];
            MusterPlan plan = preset.Plan;
            int index = IndexOfCulture(plan.CultureId);
            if (index < 0)
            {
                SuiteLog.UiResult(Surface(), "load preset " + preset.Name, "refused: culture " + plan.CultureId + " not available");
                ShowFailure(new TextObject("{=CMS_Muster_MsgPresetCultureMissing}This preset belongs to a culture that is not available. Nothing was loaded.").ToString());
                return;
            }

            // The preset keeps its own kind: no conversion.
            bool shares = preset.Shares != null;
            if (shares)
            {
                Shares.SetWeights(preset.Shares);
                _sharesChanged = true;
            }
            else
            {
                _targets.Clear();
                foreach (KeyValuePair<string, int> target in plan.Targets)
                {
                    _targets[target.Key] = target.Value;
                }

                _troopsChanged = true;
            }

            _cultureIndex = index;
            _edited = true;
            SetMode(shares);
            RebuildRows();
            SuiteLog.UiResult(Surface(), "load preset " + preset.Name, shares
                ? "kind=shares, culture " + plan.CultureId + ", weights " + ClassSharesCodec.Encode(preset.Shares)
                : "kind=troops, working plan now " + MusterPlan.Describe(plan));
        }

        /// <summary>Asks for a name through the vanilla text inquiry, then stores the current plan as a preset.</summary>
        public void ExecuteSavePresetAs()
        {
            SuiteLog.UiClick(Surface(), "save preset as");
            if (!CanSavePreset)
            {
                SuiteLog.UiResult(Surface(), "save preset as", "refused: nothing to save");
                return;
            }

            SuiteLog.UiWindow("muster save-preset name inquiry", true);
            InformationManager.ShowTextInquiry(new TextInquiryData(
                new TextObject("{=CMS_Muster_InquirySaveTitle}Save preset").ToString(),
                new TextObject("{=CMS_Muster_InquirySaveText}Name for the new preset:").ToString(),
                true,
                true,
                new TextObject("{=CMS_Muster_InquirySaveConfirm}Save").ToString(),
                CancelText,
                SavePresetNamed,
                null,
                false,
                name => new Tuple<bool, string>(!string.IsNullOrWhiteSpace(name), string.Empty)));
        }

        /// <summary>Asks for confirmation through the vanilla inquiry, then deletes the chosen preset.</summary>
        public void ExecuteDeletePreset()
        {
            if (_presetIndex < 0 || _presetIndex >= _presets.Count)
            {
                return;
            }

            string name = _presets[_presetIndex].Name;
            SuiteLog.UiClick(Surface(), "delete preset " + name);
            SuiteLog.UiWindow("muster delete-preset inquiry", true);
            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=CMS_Muster_InquiryDeleteTitle}Delete preset").ToString(),
                new TextObject("{=CMS_Muster_InquiryDeleteText}Delete the preset {NAME}? This cannot be undone.")
                    .SetTextVariable("NAME", name)
                    .ToString(),
                true,
                true,
                DeleteText,
                CancelText,
                () => DeletePresetNamed(name),
                null));
        }

        /// <summary>
        /// Stores the plan of the active mode (an empty one removes the stored plan) and closes the window. Without an
        /// edit, or without a troop tree to edit, nothing is written (same as Cancel). Targets of the stored per-troop
        /// plan for troops this session's tree does not know are kept when the plan is for the same culture. If the
        /// leader can no longer take a plan the player is told; the window closes either way.
        /// </summary>
        public void ExecuteDone()
        {
            SuiteLog.UiClick(Surface(), "Done");
            _done = true;
            ApplyRoleMount();
            if (!HasChanges() || !HasRows)
            {
                SuiteLog.UiResult(Surface(), "done", "no edit, nothing stored");
                _onClose?.Invoke();
                return;
            }

            ClassShares weights = Shares.Weights;
            MusterPlan plan = _isSharesMode
                ? BuildPlan()
                : MusterPlanCodec.KeepUnknownTargets(BuildPlan(), _storedPlan, _service.IsKnownTroop);
            bool remove = _isSharesMode ? weights.IsEmpty : plan.IsEmpty;
            bool stored = _service.IsEligible(_leader);
            if (stored)
            {
                if (remove)
                {
                    _service.RemovePlan(_leader);
                }
                else
                {
                    stored = _isSharesMode
                        ? _service.SetSharesPlan(_leader, CurrentCultureId, weights, plan)
                        : _service.SetPlan(_leader, plan);
                }
            }

            if (stored)
            {
                string mode = _isSharesMode ? " mode=shares weights " + ClassSharesCodec.Encode(weights) : " mode=troops";
                SuiteLog.Decision("muster", LeaderName(), "player edit in muster window" + mode, remove ? "remove plan" : "store plan",
                    MusterPlan.Describe(_storedPlan), MusterPlan.Describe(plan));
                SuiteLog.Count("muster", ProofOutcome.Changed);
            }
            else
            {
                SuiteLog.Warn("muster plan of " + LeaderName() + " not stored: "
                    + (_service.IsEligible(_leader) ? "the plan was refused" : "leader no longer leads a party of the clan"));
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }

            if (!stored)
            {
                ShowFailure(new TextObject("{=CMS_Muster_MsgPlanNotStored}The muster plan was not stored: {LEADER} no longer leads a party of your clan.")
                    .SetTextVariable("LEADER", LeaderName())
                    .ToString());
            }

            _onClose?.Invoke();
        }

        /// <summary>The effective role of the leader now, or null when it cannot be read (no setup service, not setup-able).</summary>
        private CombatArchetype? CurrentRole(out bool pinned)
        {
            pinned = false;
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            if (setup == null || _leader == null || !setup.CanSetup(_leader))
            {
                return null;
            }

            try
            {
                return setup.GetArchetype(_leader, out pinned);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: read the role of " + LeaderName(), ex);
                return null;
            }
        }

        /// <summary>
        /// Done: the role was stored step by step; the horse moves once now, from the opening role to the final one, and only
        /// when they differ. Cancel and the close button move nothing (the stepper moved nothing either).
        /// </summary>
        private void ApplyRoleMount()
        {
            try
            {
                bool pinnedNow;
                CombatArchetype? now = CurrentRole(out pinnedNow);
                if (!_roleAtOpen.HasValue || !now.HasValue || !RoleMountRule.MovesOnMusterDone(_roleAtOpen.Value, now.Value))
                {
                    return;
                }

                RoleMountMove move = RoleMountService.ApplyRoleChange(_leader, now.Value, _roleAtOpen.Value, RoleMountTrigger.PlayerMuster);
                SuiteLog.UiResult(Surface(), "role horse", _roleAtOpen.Value + " -> " + now.Value + ": " + move);
                if (move == RoleMountMove.ToInventory)
                {
                    InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=CMS_Detail_ResRoleHorseOut}Horse and harness moved to the party inventory.").ToString()));
                }
                else if (move == RoleMountMove.FromInventory)
                {
                    InformationManager.DisplayMessage(new InformationMessage(new TextObject("{=CMS_Detail_ResRoleHorseIn}A horse from the party inventory was put on.").ToString()));
                }

                LeaderSetupService.NotifyChanged(_leader);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: role horse on Done", ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
            }
        }

        public void ExecuteCancel()
        {
            SuiteLog.UiClick(Surface(), "Cancel");
            RestoreRole();
            _onClose?.Invoke();
        }

        /// <summary>
        /// Cancel and Esc: the role and its pin go back to the state of the opening, so role and horse cannot drift apart
        /// (the stepper stored every step but moved nothing). After Done nothing is restored. Safe to call twice.
        /// </summary>
        private void RestoreRole()
        {
            try
            {
                LeaderSetupService setup = SuiteServices.LeaderSetupService;
                bool pinnedNow;
                CombatArchetype? now = CurrentRole(out pinnedNow);
                if (_done || setup == null || !_roleAtOpen.HasValue || !now.HasValue
                    || !RoleMountRule.NeedsMusterRoleRestore(_roleAtOpen.Value, _pinnedAtOpen, now.Value, pinnedNow))
                {
                    return;
                }

                bool restored = setup.SetArchetype(_leader, _pinnedAtOpen ? _roleAtOpen : null, RoleMountTrigger.PlayerMusterStep);
                SuiteLog.UiResult(Surface(), "role restored", now.Value + (pinnedNow ? " (pinned)" : " (auto)") + " -> " + _roleAtOpen.Value
                    + (_pinnedAtOpen ? " (pinned)" : " (auto)") + ": " + (restored ? "ok" : "failed"));
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: restore the role on close", ex);
            }
        }

        /// <summary>The plan the window would store now: the resolved shares, or the troops of the shown culture with a target.</summary>
        public MusterPlan BuildPlan()
        {
            if (_isSharesMode && Shares.Resolution != null)
            {
                return Shares.Resolution.Plan;
            }

            return BuildTroopPlan();
        }

        private MusterPlan BuildTroopPlan()
        {
            var targets = new List<KeyValuePair<string, int>>();
            foreach (MusterTroopRowVM row in _rows)
            {
                if (row.Target > 0)
                {
                    targets.Add(new KeyValuePair<string, int>(row.TroopId, row.Target));
                }
            }

            return new MusterPlan(CurrentCultureId, targets);
        }

        public override void OnFinalize()
        {
            base.OnFinalize();
            RestoreRole();
            _rows.Clear();
        }

        // Internals.

        private void BuildAllowance()
        {
            AllowanceNoneText = new TextObject("{=CMS_Muster_AllowanceNone}No allowance set. Set one in Clan > Parties.").ToString();
            AllowanceAmountText = string.Empty;
            AllowanceBalanceText = string.Empty;
            AllowanceShopsText = string.Empty;

            AllowanceService service = SuiteServices.AllowanceService;
            AllowanceAccount account;
            if (service == null || !service.TryGetAccount(_leader, out account))
            {
                HasAllowance = false;
                return;
            }

            HasAllowance = true;
            AllowanceAmountText = new TextObject("{=CMS_Muster_AllowancePerWeek}{AMOUNT} per week")
                .SetTextVariable("AMOUNT", account.WeeklyAmount)
                .ToString();
            AllowanceBalanceText = account.Unlimited
                ? new TextObject("{=CMS_Muster_AllowanceUnlimited}Unlimited, from the clan treasury").ToString()
                : new TextObject("{=CMS_Muster_AllowanceBalance}Set aside: {BALANCE}")
                    .SetTextVariable("BALANCE", account.Balance)
                    .ToString();
            AllowanceShopsText = account.ShopsOnOwn
                ? new TextObject("{=CMS_Muster_ShopsOn}Shops on their own: on").ToString()
                : new TextObject("{=CMS_Muster_ShopsOff}Shops on their own: off").ToString();
        }

        private static readonly AutomationLevel[] DevelopmentLevels =
            { AutomationLevel.Off, AutomationLevel.Suggest, AutomationLevel.Auto };

        /// <summary>Choice 0 is "Automatic"; choices 1..n pin <see cref="LeaderSetupService.AssignableArchetypes"/>.</summary>
        private void StepArchetype(int delta)
        {
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            if (setup == null || !SetupVisible)
            {
                return;
            }

            bool pinned;
            try
            {
                int current = ArchetypeChoice(setup.GetArchetype(_leader, out pinned), pinned);
                int count = LeaderSetupService.AssignableArchetypes.Length + 1;
                int next = (current + delta + count) % count;
                if (!setup.SetArchetype(_leader, next == 0 ? (CombatArchetype?)null : LeaderSetupService.AssignableArchetypes[next - 1], RoleMountTrigger.PlayerMusterStep))
                {
                    ShowSetupFailed();
                }

                RefreshSetup();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: archetype stepper", ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
            }
        }

        private void StepDevelopment(int delta)
        {
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            if (setup == null || !SetupVisible)
            {
                return;
            }

            // No wrap: "previous" from Off must not jump to the irreversible Auto level.
            try
            {
                int current = Math.Max(0, Array.IndexOf(DevelopmentLevels, setup.GetDevelopment(_leader)));
                int next = Math.Max(0, Math.Min(DevelopmentLevels.Length - 1, current + delta));
                if (next != current)
                {
                    if (!setup.SetDevelopment(_leader, DevelopmentLevels[next]))
                    {
                        ShowSetupFailed();
                    }

                    RefreshSetup();
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster: development stepper", ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
            }
        }

        private void ShowSetupFailed()
        {
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=CMS_Setup_MsgStepFailed}The setup of {LEADER} could not be changed.")
                    .SetTextVariable("LEADER", _leader == null ? string.Empty : _leader.Name.ToString())
                    .ToString(),
                Colors.Red));
        }

        private static int ArchetypeChoice(CombatArchetype archetype, bool pinned)
        {
            int index = pinned ? Array.IndexOf(LeaderSetupService.AssignableArchetypes, archetype) : -1;
            return index + 1;
        }

        /// <summary>Re-reads the stored profile and allowance into the setup row.</summary>
        private void RefreshSetup()
        {
            LeaderSetupService setup = SuiteServices.LeaderSetupService;
            SetupVisible = setup != null && setup.CanSetup(_leader);
            AllowanceBlockVisible = AllowanceSettings.Current.Enabled;
            AutonomousVisible = SetupVisible && AllowanceBlockVisible;
            if (!SetupVisible)
            {
                return;
            }

            bool pinned;
            CombatArchetype archetype = setup.GetArchetype(_leader, out pinned);
            ArchetypeNameText = pinned
                ? ArchetypeLabel(archetype)
                : new TextObject("{=CMS_Setup_ArchAuto}Auto: {ARCHETYPE}")
                    .SetTextVariable("ARCHETYPE", ArchetypeLabel(archetype))
                    .ToString();
            DevelopmentNameText = DevelopmentLabel(setup.GetDevelopment(_leader));
            GlobalSwitchHintVisible = setup.ShowGlobalSwitchHint(_leader);

            bool autonomous = setup.IsAutonomous(_leader);
            if (autonomous != _isAutonomous)
            {
                _isAutonomous = autonomous;
                OnPropertyChangedWithValue(autonomous, "IsAutonomous");
            }
        }

        /// <summary>Rebuilds the read-only allowance block after the Autonomous toggle changed the account.</summary>
        private void RefreshAllowance()
        {
            BuildAllowance();
            OnPropertyChangedWithValue(HasAllowance, "HasAllowance");
            OnPropertyChangedWithValue(HasNoAllowance, "HasNoAllowance");
            OnPropertyChangedWithValue(AllowanceNoneText, "AllowanceNoneText");
            OnPropertyChangedWithValue(AllowanceAmountText, "AllowanceAmountText");
            OnPropertyChangedWithValue(AllowanceBalanceText, "AllowanceBalanceText");
            OnPropertyChangedWithValue(AllowanceShopsText, "AllowanceShopsText");
        }

        private static string ArchetypeLabel(CombatArchetype archetype)
        {
            switch (archetype)
            {
                case CombatArchetype.Infantry: return new TextObject("{=CMS_Setup_ArchInfantry}Infantry").ToString();
                case CombatArchetype.Bow: return new TextObject("{=CMS_Setup_ArchBow}Archer (Foot)").ToString();
                case CombatArchetype.Crossbow: return new TextObject("{=CMS_Setup_ArchCrossbow}Crossbow").ToString();
                case CombatArchetype.Cavalry: return new TextObject("{=CMS_Setup_ArchCavalry}Cavalry").ToString();
                case CombatArchetype.HorseArcher: return new TextObject("{=CMS_Setup_ArchHorseArcher}Horse Archer").ToString();
                case CombatArchetype.Skirmisher: return new TextObject("{=CMS_Setup_ArchSkirmisher}Skirmisher").ToString();
                case CombatArchetype.MountedSkirmisher: return new TextObject("{=CMS_Setup_ArchMountedSkirmisher}Mounted Skirmisher").ToString();
                default: return new TextObject("{=CMS_Setup_ArchUndefined}No role").ToString();
            }
        }

        private static string DevelopmentLabel(AutomationLevel level)
        {
            switch (level)
            {
                case AutomationLevel.Suggest: return new TextObject("{=CMS_Setup_DevSuggest}Suggest").ToString();
                case AutomationLevel.Auto: return new TextObject("{=CMS_Setup_DevAuto}Auto").ToString();
                default: return new TextObject("{=CMS_Setup_DevOff}Off").ToString();
            }
        }

        private void LoadStoredPlan()
        {
            _cultureIndex = IndexOfCulture(_service.DefaultCultureId(_leader));
            if (_cultureIndex < 0 && _cultureIds.Count > 0)
            {
                _cultureIndex = 0;
            }

            int mode;
            string sharesCulture;
            ClassShares shares;
            if (_service.TryGetStoredShares(_leader, out mode, out sharesCulture, out shares))
            {
                Shares.SetWeights(shares);
            }

            MusterPlan stored;
            if (_service.TryGetStoredPlan(_leader, out stored))
            {
                _storedPlan = stored;
                _isSharesMode = mode == MusterPlanCodec.ModeShares;
                _openedInSharesMode = _isSharesMode;
                _sharesChanged = _isSharesMode;
                _troopsChanged = !_isSharesMode;

                // A culture that is not available (removed mod) shows the default culture, not the foreign targets.
                int index = IndexOfCulture(stored.CultureId);
                if (index >= 0)
                {
                    _cultureIndex = index;
                    foreach (KeyValuePair<string, int> target in stored.Targets)
                    {
                        if (_service.IsKnownTroop(target.Key))
                        {
                            _targets[target.Key] = target.Value;
                        }
                    }
                }
            }

            _openedCultureId = CurrentCultureId;
        }

        /// <summary>True when Done has something to store.</summary>
        private bool HasChanges()
        {
            if (_edited)
            {
                return true;
            }

            bool hasContent = _isSharesMode ? !Shares.Weights.IsEmpty : !BuildTroopPlan().IsEmpty;
            if (!hasContent)
            {
                return false;
            }

            // Shares are stored with their culture, so another culture is a change there; browsing per troop is not.
            return _isSharesMode != _openedInSharesMode
                || (_isSharesMode && !string.Equals(CurrentCultureId, _openedCultureId, StringComparison.Ordinal));
        }

        private static HintViewModel ModeHint(string mode, string switching)
        {
            return new HintViewModel(new TextObject("{=!}" + new TextObject(mode) + " " + new TextObject(switching)));
        }

        /// <summary>One of the two mode toggles was clicked; unchecking the active one is put back.</summary>
        private void SelectMode(bool shares, bool selected)
        {
            if (!selected || _isSharesMode == shares)
            {
                NotifyMode();
                return;
            }

            SuiteLog.UiClick(Surface(), "mode " + (shares ? "shares" : "troops"));
            string result = shares ? DeriveShares() : CopyTroops();
            SetMode(shares);
            RebuildRows();
            SuiteLog.UiResult(Surface(), "mode switch to " + (shares ? "shares" : "troops"), result);
        }

        /// <summary>Per-troop counts into weights, when the counts changed since the last conversion.</summary>
        private string DeriveShares()
        {
            if (!_troopsChanged)
            {
                return "kept shares " + ClassSharesCodec.Encode(Shares.Weights);
            }

            ClassShares derived = ClassShares.FromTargets(_service.Tree, CurrentCultureId, BuildTroopPlan().Targets);
            if (derived.IsEmpty)
            {
                return "no per-troop counts, kept shares " + ClassSharesCodec.Encode(Shares.Weights);
            }

            Shares.SetWeights(derived);
            _troopsChanged = false;
            _sharesChanged = false;
            return "derived shares " + ClassSharesCodec.Encode(derived);
        }

        /// <summary>Resolved targets of the weights into per-troop counts, when the shares changed since the last conversion.</summary>
        private string CopyTroops()
        {
            MusterPlan resolved = Shares.Resolution == null ? null : Shares.Resolution.Plan;
            if (!_sharesChanged || resolved == null || resolved.IsEmpty)
            {
                return "kept per-troop counts";
            }

            _targets.Clear();
            int troops = 0;
            foreach (KeyValuePair<string, int> target in resolved.Targets)
            {
                _targets[target.Key] = target.Value;
                troops += target.Value;
            }

            _troopsChanged = false;
            _sharesChanged = false;
            return "copied " + troops + " troops";
        }

        private void SetMode(bool shares)
        {
            _isSharesMode = shares;
            NotifyMode();
        }

        private void NotifyMode()
        {
            OnPropertyChangedWithValue(IsSharesMode, nameof(IsSharesMode));
            OnPropertyChangedWithValue(IsAdvancedMode, nameof(IsAdvancedMode));
            OnPropertyChangedWithValue(SharesPanelVisible, nameof(SharesPanelVisible));
            OnPropertyChangedWithValue(TroopTableVisible, nameof(TroopTableVisible));
        }

        private void OnSharesEdited()
        {
            _sharesChanged = true;
            _edited = true;
            OnPlanChanged();
        }

        /// <summary>Position of the culture in the picker list, -1 when it is not there.</summary>
        private int IndexOfCulture(string cultureId)
        {
            for (int i = 0; i < _cultureIds.Count; i++)
            {
                if (string.Equals(_cultureIds[i], cultureId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private void StepCulture(int delta)
        {
            int count = _cultureIds.Count;
            if (count < 2)
            {
                return;
            }

            _cultureIndex = ((_cultureIndex + delta) % count + count) % count;
            // Per troop, browsing cultures alone is no edit (see HasChanges for shares).
            if (_isSharesMode)
            {
                _sharesChanged = true;
            }

            RebuildRows();
        }

        private void StepPreset(int delta)
        {
            int count = _presets.Count;
            if (count < 2)
            {
                return;
            }

            _presetIndex = ((_presetIndex + delta) % count + count) % count;
            PresetNameText = PresetLabel(_presets[_presetIndex]);
        }

        private static string PresetLabel(MusterPreset preset)
        {
            string kind = preset.Shares != null
                ? new TextObject("{=CMS_Muster_PresetTagShares}shares").ToString()
                : new TextObject("{=CMS_Muster_PresetTagTroops}per troop").ToString();
            return preset.Name + " (" + kind + ")";
        }

        private void ReloadPresets(string select)
        {
            try
            {
                _presets = _service.LoadPresets();
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster presets load", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
                _presets = new List<MusterPreset>();
            }

            _presetIndex = 0;
            for (int i = 0; select != null && i < _presets.Count; i++)
            {
                if (string.Equals(_presets[i].Name, select, StringComparison.Ordinal))
                {
                    _presetIndex = i;
                }
            }

            HasPresets = _presets.Count > 0;
            PresetNameText = _presets.Count > 0
                ? PresetLabel(_presets[_presetIndex])
                : new TextObject("{=CMS_Muster_PresetNone}No presets saved").ToString();
        }

        private void SavePresetNamed(string name)
        {
            SuiteLog.UiClick("muster save-preset name inquiry", "Save " + name);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // Both kinds are captured now: the overwrite inquiry answers later.
            MusterPlan plan = BuildPlan();
            ClassShares weights = _isSharesMode ? Shares.Weights : null;
            if (weights != null ? weights.IsEmpty : plan.IsEmpty)
            {
                return;
            }

            string stored = new MusterPreset(name, plan).Name;
            if (!HasPreset(stored))
            {
                StorePreset(stored, plan, weights);
                return;
            }

            InformationManager.ShowInquiry(new InquiryData(
                new TextObject("{=CMS_Muster_InquiryOverwriteTitle}Replace preset").ToString(),
                new TextObject("{=CMS_Muster_InquiryOverwriteText}A preset named {NAME} already exists. Replace it?")
                    .SetTextVariable("NAME", stored)
                    .ToString(),
                true,
                true,
                new TextObject("{=CMS_Muster_InquiryOverwriteConfirm}Replace").ToString(),
                CancelText,
                () =>
                {
                    SuiteLog.UiClick("muster overwrite-preset inquiry", "Replace " + stored);
                    StorePreset(stored, plan, weights);
                },
                null));
        }

        private bool HasPreset(string name)
        {
            foreach (MusterPreset preset in _service.LoadPresets())
            {
                if (string.Equals(preset.Name, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Stores a shares preset when <paramref name="weights"/> is given, else a per-troop preset.</summary>
        private void StorePreset(string name, MusterPlan plan, ClassShares weights)
        {
            bool saved = weights != null
                ? _service.SaveSharesPreset(name, plan.CultureId.Length > 0 ? plan.CultureId : CurrentCultureId, weights)
                : _service.SavePreset(name, plan);
            if (!saved)
            {
                SuiteLog.UiResult(Surface(), "save preset " + name, "failed");
                SuiteLog.Count("muster", ProofOutcome.Failed);
                ShowFailure(new TextObject("{=CMS_Muster_MsgPresetSaveFailed}The preset {NAME} could not be saved.")
                    .SetTextVariable("NAME", name)
                    .ToString());
                return;
            }

            SuiteLog.UiResult(Surface(), "save preset " + name, weights != null
                ? "stored, kind=shares, weights " + ClassSharesCodec.Encode(weights)
                : "stored, kind=troops, " + MusterPlan.Describe(plan));
            SuiteLog.Count("muster", ProofOutcome.Changed);
            ReloadPresets(name);
        }

        private void DeletePresetNamed(string name)
        {
            SuiteLog.UiClick("muster delete-preset inquiry", "Delete " + name);
            if (!_service.DeletePreset(name))
            {
                SuiteLog.UiResult(Surface(), "delete preset " + name, "failed");
                SuiteLog.Count("muster", ProofOutcome.Failed);
                ShowFailure(new TextObject("{=CMS_Muster_MsgPresetDeleteFailed}The preset {NAME} could not be deleted.")
                    .SetTextVariable("NAME", name)
                    .ToString());
            }
            else
            {
                SuiteLog.UiResult(Surface(), "delete preset " + name, "deleted");
                SuiteLog.Count("muster", ProofOutcome.Changed);
            }

            ReloadPresets(null);
        }

        private string Surface()
        {
            return "muster window";
        }

        private string LeaderName()
        {
            return _leader != null && _leader.Name != null ? _leader.Name.ToString() : string.Empty;
        }

        private static void ShowFailure(string text)
        {
            InformationManager.DisplayMessage(new InformationMessage(text));
        }

        /// <summary>Rebuilds the table for the shown culture from the working targets.</summary>
        private void RebuildRows()
        {
            string cultureId = CurrentCultureId;
            CultureNameText = CultureName(cultureId);

            var rows = new MBBindingList<MusterTroopRowVM>();
            foreach (TroopNode node in TroopLines.Collect(_service.Tree, cultureId))
            {
                int partyCount;
                _partyCounts.TryGetValue(node.Id, out partyCount);
                int target;
                _targets.TryGetValue(node.Id, out target);
                rows.Add(new MusterTroopRowVM(
                    node,
                    TroopName(node.Id),
                    ClassName(node.TroopClass),
                    Portrait(node.Id),
                    partyCount,
                    target,
                    _rowHints,
                    OnRowChanged));
            }

            Rows = rows;
            HasRows = rows.Count > 0;
            OnPropertyChangedWithValue(SharesPanelVisible, nameof(SharesPanelVisible));
            OnPropertyChangedWithValue(TroopTableVisible, nameof(TroopTableVisible));
            OnPlanChanged();
        }

        private void OnRowChanged(MusterTroopRowVM row)
        {
            _targets[row.TroopId] = row.Target;
            _troopsChanged = true;
            _edited = true;
            OnPlanChanged();
        }

        /// <summary>Refreshes the shares preview, the summary line, the composition bars and the preset button state.</summary>
        private void OnPlanChanged()
        {
            Shares.Refresh(CurrentCultureId);
            MusterPlan plan = BuildPlan();
            int planned = 0;
            foreach (KeyValuePair<string, int> target in plan.Targets)
            {
                planned += target.Value;
            }

            int inParty = 0;
            foreach (MusterTroopRowVM row in _rows)
            {
                inParty += row.PartyCount;
            }

            SummaryText = _isSharesMode
                ? new TextObject("{=CMS_Muster_SummaryShares}{PLANNED} troops planned in {LINES} troop types, {PARTY} of this culture in the party now")
                    .SetTextVariable("PLANNED", planned)
                    .SetTextVariable("LINES", plan.Targets.Count)
                    .SetTextVariable("PARTY", inParty)
                    .ToString()
                : plan.IsEmpty
                ? new TextObject("{=CMS_Muster_SummaryNone}No targets yet. Use + on a troop to plan it.").ToString()
                : new TextObject("{=CMS_Muster_Summary}{PLANNED} troops planned, {PARTY} of this culture in the party now")
                    .SetTextVariable("PLANNED", planned)
                    .SetTextVariable("PARTY", inParty)
                    .ToString();
            CanSavePreset = _isSharesMode ? !Shares.Weights.IsEmpty : !plan.IsEmpty;

            IReadOnlyDictionary<TroopClass, double> targetShares = _planner.CompositionShares(plan.Targets);
            IReadOnlyDictionary<TroopClass, double> currentShares = _planner.CompositionShares(_partyCounts);
            for (int i = 0; i < _compositionBars.Count; i++)
            {
                var troopClass = (TroopClass)i;
                double target;
                double current;
                targetShares.TryGetValue(troopClass, out target);
                currentShares.TryGetValue(troopClass, out current);
                _compositionBars[i].Set(target, current);
            }
        }

        private static string ClassName(TroopClass troopClass)
        {
            switch (troopClass)
            {
                case TroopClass.Infantry:
                    return new TextObject("{=CMS_Muster_ClassInfantry}Infantry").ToString();
                case TroopClass.Ranged:
                    return new TextObject("{=CMS_Muster_ClassRanged}Ranged").ToString();
                case TroopClass.Cavalry:
                    return new TextObject("{=CMS_Muster_ClassCavalry}Cavalry").ToString();
                default:
                    return new TextObject("{=CMS_Muster_ClassHorseArcher}Horse archers").ToString();
            }
        }

        private static string CultureName(string cultureId)
        {
            try
            {
                CultureObject culture = string.IsNullOrEmpty(cultureId)
                    ? null
                    : MBObjectManager.Instance.GetObject<CultureObject>(cultureId);
                if (culture != null && culture.Name != null)
                {
                    return culture.Name.ToString();
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster culture name", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }

            return cultureId ?? string.Empty;
        }

        private static string TroopName(string troopId)
        {
            CharacterObject character = Character(troopId);
            return character != null && character.Name != null ? character.Name.ToString() : troopId;
        }

        /// <summary>
        /// The troop portrait the way vanilla's encyclopedia unit list builds it: the character's
        /// CharacterCode wrapped in a CharacterImageIdentifierVM, bound to an ImageIdentifierWidget.
        /// </summary>
        private static CharacterImageIdentifierVM Portrait(string troopId)
        {
            try
            {
                CharacterObject character = Character(troopId);
                if (character != null)
                {
                    return new CharacterImageIdentifierVM(CharacterCode.CreateFrom(character));
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster portrait " + troopId, ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }

            return new CharacterImageIdentifierVM(CharacterCode.CreateEmpty());
        }

        private static CharacterObject Character(string troopId)
        {
            try
            {
                return MBObjectManager.Instance.GetObject<CharacterObject>(troopId);
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster troop lookup " + troopId, ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
                return null;
            }
        }
    }
}
