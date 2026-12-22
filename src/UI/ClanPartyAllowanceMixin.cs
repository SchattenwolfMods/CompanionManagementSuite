using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using CompanionSuite.Allowance;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Trips;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.ClanManagement;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI
{
    /// <summary>
    /// Data behind the allowance panel that <see cref="ClanPartyAllowancePanelPatch"/> adds to the
    /// Clan > Parties right panel. The panel's binding context is the selected party row, so this mixin
    /// extends the abstract <c>ClanPartyItemVM</c> (hence <c>handleDerived</c>).
    ///
    /// Every getter reads the live state: nothing is cached, and no account is created just by showing the
    /// panel. An account is created and saved only when the player actually changes a value.
    /// </summary>
    [ViewModelMixin(handleDerived: true)]
    internal sealed class ClanPartyAllowanceMixin : BaseViewModelMixin<ClanPartyItemVM>, ISetupChangeListener
    {
        /// <summary>Shared by the reservation line, its hint and the hints of the shopping toggles (rule D1, T-0682 design B).</summary>
        internal const string PurseHintText =
            "{=CMS_Allowance_HintPurse}The reserved gold stays in your purse. Money only leaves your purse when the leader buys something; releasing the reservation moves no gold.";

        private readonly HintViewModel _amountHint = new HintViewModel();
        private readonly HintViewModel _balanceHint;
        private readonly HintViewModel _releaseHint = new HintViewModel();
        private readonly HintViewModel _unlimitedHint;
        private readonly HintViewModel _shopsHint;
        private readonly HintViewModel _sendHint = new HintViewModel();
        private readonly HintViewModel _autonomousHint = new HintViewModel();

        public ClanPartyAllowanceMixin(ClanPartyItemVM vm)
            : base(vm)
        {
            _balanceHint = new HintViewModel(new TextObject(PurseHintText));
            _unlimitedHint = new HintViewModel(new TextObject(
                "{=CMS_Allowance_HintUnlimited}The leader buys from the clan treasury without a weekly amount, still never below your reserve."));
            _shopsHint = new HintViewModel();
            LeaderSetupService.Register(this);
        }

        /// <summary>Weekly amount before the first slider move of this panel session; the slider fires per step, so only the net change is logged (on close).</summary>
        private int? _sliderFromAmount;

        // Last slider write and its leader, remembered per write so the close line does not read the (possibly
        // already torn down) view model.
        private int _sliderLastAmount;
        private string _sliderLeaderName;

        public override void OnFinalize()
        {
            LogSliderResult();
            LeaderSetupService.Unregister(this);
            base.OnFinalize();
        }

        /// <summary>The Muster window (or another screen) changed this leader's setup or allowance: re-read everything bound here.</summary>
        public void OnSetupChanged(Hero hero)
        {
            try
            {
                if (hero == null || hero != ViewModel?.Leader)
                {
                    return;
                }

                OnPropertyChangedWithValue(CmsAllowanceStep, nameof(CmsAllowanceStep));
                OnPropertyChangedWithValue(CmsAllowanceAmountText, nameof(CmsAllowanceAmountText));
                OnPropertyChangedWithValue(CmsAllowanceBalanceText, nameof(CmsAllowanceBalanceText));
                RefreshTreasuryState();
                OnPropertyChangedWithValue(CmsAllowanceShopsOnOwn, nameof(CmsAllowanceShopsOnOwn));
                OnPropertyChangedWithValue(CmsAllowanceShopsHint, nameof(CmsAllowanceShopsHint));
                RefreshAutonomous();
                RefreshSendButton();
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("clan panel: refresh after a setup change", ex);
                SuiteLog.Count("setup", ProofOutcome.Failed);
            }
        }

        [DataSourceProperty]
        public bool CmsAllowanceVisible
        {
            get
            {
                AllowanceService service = SuiteServices.AllowanceService;
                Hero leader = ViewModel?.Leader;
                return service != null && leader != null
                    && AllowanceSettings.Current.Enabled && service.IsEligible(leader);
            }
        }

        /// <summary>
        /// The Muster button: for leaders the Muster window accepts. Independent of the allowance master switch
        /// (plans work without allowances).
        /// </summary>
        [DataSourceProperty]
        public bool CmsMusterVisible
        {
            get
            {
                MusterService service = SuiteServices.MusterService;
                Hero leader = ViewModel?.Leader;
                return service != null && leader != null && service.IsEligible(leader);
            }
        }

        /// <summary>The panel container shows when either of its two blocks (allowance, Muster button) does.</summary>
        [DataSourceProperty]
        public bool CmsPanelVisible => CmsAllowanceVisible || CmsMusterVisible;

        [DataSourceProperty]
        public string CmsMusterButtonText => new TextObject("{=CMS_Muster_ButtonOpen}Muster plan...").ToString();

        [DataSourceProperty]
        public HintViewModel CmsMusterHint { get; } = new HintViewModel(new TextObject(
            "{=CMS_Muster_HintOpen}Open the troop plan of this leader: which troops they should keep in the party."));

        /// <summary>Opens the leader's Muster window (bound to the panel button).</summary>
        [DataSourceMethod]
        public void ExecuteCmsOpenMuster()
        {
            SuiteLog.UiClick("clan panel", "Muster plan button of " + LeaderName());
            Gauntlet.MusterGauntletScreen.Open(ViewModel?.Leader);
        }

        /// <summary>True while the leader's party is on a market trip (travelling or shopping).</summary>
        private bool OnTrip()
        {
            TripService trips = SuiteServices.TripService;
            Hero leader = ViewModel?.Leader;
            if (trips == null || leader == null)
            {
                return false;
            }

            TripPhase phase = trips.GetTrip(leader).Phase;
            return phase == TripPhase.Travelling || phase == TripPhase.Arrived;
        }

        /// <summary>Why the market button is off right now; <see cref="TripRefusal.None"/> when the order can be sent.</summary>
        private TripRefusal SendBlocked()
        {
            if (OnTrip())
            {
                return TripRefusal.AlreadyOnTrip;
            }

            AllowanceService service = SuiteServices.AllowanceService;
            Hero leader = ViewModel?.Leader;
            if (service == null || leader == null || !service.TryGetAccount(leader, out AllowanceAccount account))
            {
                return TripRefusal.NoAccount;
            }

            return account.ShopsOnOwn ? TripRefusal.None : TripRefusal.ShoppingOff;
        }

        private void RefreshSendButton()
        {
            OnPropertyChangedWithValue(CmsSendToMarketEnabled, nameof(CmsSendToMarketEnabled));
            OnPropertyChangedWithValue(CmsSendToMarketText, nameof(CmsSendToMarketText));
            OnPropertyChangedWithValue(CmsSendToMarketHint, nameof(CmsSendToMarketHint));
        }

        /// <summary>The "Send to market" button shows for leaders the allowance panel shows for.</summary>
        [DataSourceProperty]
        public bool CmsSendToMarketVisible => CmsAllowanceVisible;

        /// <summary>Off while a trip runs, without an allowance account, or with shopping on their own switched off.</summary>
        [DataSourceProperty]
        public bool CmsSendToMarketEnabled => SendBlocked() == TripRefusal.None;

        [DataSourceProperty]
        public string CmsSendToMarketText => OnTrip()
            ? new TextObject("{=CMS_Trip_ButtonOnTrip}On a market trip").ToString()
            : new TextObject("{=CMS_Trip_ButtonSend}Send to market").ToString();

        /// <summary>The normal hint, or the reason the button is off.</summary>
        [DataSourceProperty]
        public HintViewModel CmsSendToMarketHint
        {
            get
            {
                TripRefusal blocked = SendBlocked();
                _sendHint.HintText = blocked == TripRefusal.None || blocked == TripRefusal.AlreadyOnTrip
                    ? new TextObject("{=CMS_Trip_HintSend}Send this leader's party to the nearest friendly town to buy better gear with the allowance.")
                    : new TextObject("{=CMS_Trip_HintBlocked}Not possible: {REASON}.")
                        .SetTextVariable("REASON", PlayerMessages.TripRefusalText(blocked, null));
                return _sendHint;
            }
        }

        /// <summary>Sends the leader's party to a market (bound to the panel button) and reports a refusal.</summary>
        [DataSourceMethod]
        public void ExecuteCmsSendToMarket()
        {
            Hero leader = ViewModel?.Leader;
            TripService trips = SuiteServices.TripService;
            SuiteLog.UiClick("clan panel", "Send to market button of " + LeaderName());
            if (trips == null || leader == null)
            {
                SuiteLog.UiResult("clan panel", "send to market " + LeaderName(), "trip service unavailable");
                return;
            }

            TripResult result = trips.SendToMarket(leader);
            SuiteLog.UiResult("clan panel", "send to market " + LeaderName(),
                result.Started ? (result.ArrivedAtOnce ? "already in " + result.TownName + ", shopping now" : "started, travelling to " + result.TownName)
                    : "refused: " + result.Refusal);
            if (result.Started)
            {
                if (result.ArrivedAtOnce)
                {
                    PlayerMessages.Info(
                        new TextObject("{=CMS_Trip_MsgAtOnce}{LEADER} is already in {TOWN} and goes shopping now.")
                            .SetTextVariable("LEADER", leader.Name)
                            .SetTextVariable("TOWN", result.TownName ?? string.Empty),
                        true);

                    // The shopping visit ran at once: the balance changed.
                    RefreshReservation();
                }
                // A trip that has to travel is announced by the trip service itself.
            }
            else
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    new TextObject("{=CMS_Trip_MsgRefused}{LEADER} cannot go to the market: {REASON}.")
                        .SetTextVariable("LEADER", leader.Name)
                        .SetTextVariable("REASON", PlayerMessages.TripRefusalText(result.Refusal, result.TownName))
                        .ToString(),
                    Colors.Red));
            }

            RefreshSendButton();
        }

        [DataSourceProperty]
        public string CmsAllowanceTitleText => new TextObject("{=CMS_Allowance_Title}Shopping allowance").ToString();

        /// <summary>
        /// "10 % = 420 per week", or "(no surplus)" while the clan's weekly net income is 0 or less. Shorter than the Muster
        /// window's line: it shares its row with the treasury checkbox label (AllowancePanelWidthTests).
        /// </summary>
        [DataSourceProperty]
        public string CmsAllowanceAmountText => PanelAmountText(Read().Percent, SuiteServices.AllowanceService?.WeeklyIncomeBasis ?? 0);

        private static string PanelAmountText(int percent, int weeklyBasis)
        {
            return weeklyBasis > 0
                ? new TextObject("{=CMS_Allowance_PanelAmount}{PERCENT} % \u2248 {AMOUNT} per week")
                    .SetTextVariable("PERCENT", percent)
                    .SetTextVariable("AMOUNT", AllowanceIncome.AmountFor(percent, weeklyBasis))
                    .ToString()
                : new TextObject("{=CMS_Allowance_PanelNoSurplus}{PERCENT} % (no surplus)")
                    .SetTextVariable("PERCENT", percent)
                    .ToString();
        }

        /// <summary>The amount line of the Muster window.</summary>
        internal static string AmountText(int percent, int weeklyBasis)
        {
            return weeklyBasis > 0
                ? new TextObject("{=CMS_Allowance_PercentOfIncome}{PERCENT} % of income \u2248 {AMOUNT} per week")
                    .SetTextVariable("PERCENT", percent)
                    .SetTextVariable("AMOUNT", AllowanceIncome.AmountFor(percent, weeklyBasis))
                    .ToString()
                : new TextObject("{=CMS_Allowance_PercentNoSurplus}{PERCENT} % of income (no surplus)")
                    .SetTextVariable("PERCENT", percent)
                    .ToString();
        }

        /// <summary>"Reserved: X (still in your purse)"; shown only while the treasury option is off (with it on, its checkbox row says it all).</summary>
        [DataSourceProperty]
        public string CmsAllowanceBalanceText =>
            new TextObject("{=CMS_Allowance_Reserved}Reserved: {BALANCE} (still in your purse)")
                .SetTextVariable("BALANCE", Read().Balance)
                .ToString();

        [DataSourceProperty]
        public string CmsReleaseText => new TextObject("{=CMS_Allowance_ReleaseButton}Release reservation").ToString();

        /// <summary>Only with a stored account that has something reserved.</summary>
        [DataSourceProperty]
        public bool CmsReleaseEnabled
        {
            get
            {
                AllowanceService service = SuiteServices.AllowanceService;
                Hero leader = ViewModel?.Leader;
                return service != null && leader != null && service.TryGetAccount(leader, out AllowanceAccount account) && account.Balance > 0;
            }
        }

        [DataSourceProperty]
        public HintViewModel CmsReleaseHint
        {
            get
            {
                int balance = Read().Balance;
                _releaseHint.HintText = balance > 0
                    ? new TextObject("{=CMS_Allowance_HintRelease}Sets the reservation of {AMOUNT} back to 0. No gold moves: it never left your purse.")
                        .SetTextVariable("AMOUNT", balance)
                    : new TextObject("{=CMS_Allowance_HintReleaseNone}Nothing is reserved for this leader.");
                return _releaseHint;
            }
        }

        /// <summary>Releases the leader's reservation (bound to the panel button): balance to 0, no gold moves.</summary>
        [DataSourceMethod]
        public void ExecuteCmsReleaseReservation()
        {
            Hero leader = ViewModel?.Leader;
            AllowanceService service = SuiteServices.AllowanceService;
            SuiteLog.UiClick("clan panel", "Release reservation button of " + LeaderName());
            if (service == null || leader == null)
            {
                SuiteLog.UiResult("clan panel", "release reservation " + LeaderName(), "allowance service unavailable");
                return;
            }

            int released = service.ReleaseReservation(leader);
            SuiteLog.UiResult("clan panel", "release reservation " + LeaderName(), released > 0 ? "released " + released : "nothing reserved");
            if (released > 0)
            {
                PlayerMessages.Info(
                    new TextObject("{=CMS_Allowance_MsgReleased}The reservation of {AMOUNT} for {LEADER} is released. The gold stays in your purse.")
                        .SetTextVariable("AMOUNT", released)
                        .SetTextVariable("LEADER", leader.Name),
                    true);
                LeaderSetupService.NotifyChanged(leader);
            }

            RefreshReservation();
        }

        [DataSourceProperty]
        public bool CmsAllowanceBalanceVisible => !Read().Unlimited;

        /// <summary>The slider is disabled while the treasury option is on (prefab); the amount text is dimmed with it.</summary>
        [DataSourceProperty]
        public float CmsAllowanceAmountAlpha => Read().Unlimited ? 0.45f : 1f;

        [DataSourceProperty]
        public string CmsAllowanceUnlimitedLabel => new TextObject("{=CMS_Allowance_TreasuryLabel}Clan treasury").ToString();

        [DataSourceProperty]
        public string CmsAllowanceShopsLabel => new TextObject("{=CMS_Allowance_ShopsLabel}Shops on their own").ToString();

        [DataSourceProperty]
        public int CmsAllowanceMaxStep => AllowanceAccount.MaxPercent;

        /// <summary>Slider position = the income percentage, 0..<see cref="AllowanceAccount.MaxPercent"/> in steps of 1.</summary>
        [DataSourceProperty]
        public int CmsAllowanceStep
        {
            get => Read().Percent;
            set
            {
                int step = value < 0 ? 0 : (value > CmsAllowanceMaxStep ? CmsAllowanceMaxStep : value);
                // Equal position = no change: this also keeps an amount between two steps (set elsewhere) untouched
                // when the slider echoes its first bound value.
                if (step == CmsAllowanceStep)
                {
                    return;
                }

                if (_sliderFromAmount == null)
                {
                    _sliderFromAmount = Read().Percent;
                }

                int amount = step;
                Change(account => account.SetPercent(amount));
                _sliderLastAmount = amount;
                _sliderLeaderName = ViewModel?.Leader != null ? ViewModel.Leader.Name.ToString() : _sliderLeaderName;
                OnPropertyChangedWithValue(CmsAllowanceStep, nameof(CmsAllowanceStep));
                OnPropertyChangedWithValue(CmsAllowanceAmountText, nameof(CmsAllowanceAmountText));
                RefreshAutonomous();
            }
        }

        [DataSourceProperty]
        public bool CmsAllowanceUnlimited
        {
            get => Read().Unlimited;
            set
            {
                if (value == CmsAllowanceUnlimited)
                {
                    return;
                }

                SuiteLog.UiClick("clan panel", "Draw from the treasury checkbox of " + LeaderName() + " -> " + (value ? "on" : "off"));
                Change(account => account.SetUnlimited(value));
                RefreshTreasuryState();
                RefreshAutonomous();
            }
        }

        [DataSourceProperty]
        public bool CmsAllowanceShopsOnOwn
        {
            get => Read().ShopsOnOwn;
            set
            {
                if (value == CmsAllowanceShopsOnOwn)
                {
                    return;
                }

                SuiteLog.UiClick("clan panel", "Shops on their own checkbox of " + LeaderName() + " -> " + (value ? "on" : "off"));
                Change(account => account.SetShopsOnOwn(value));
                OnPropertyChangedWithValue(CmsAllowanceShopsOnOwn, nameof(CmsAllowanceShopsOnOwn));
                RefreshAutonomous();
                RefreshSendButton();
            }
        }

        [DataSourceProperty]
        public string CmsAutonomousLabel => new TextObject("{=CMS_Allowance_AutonomousLabel}Fully autonomous").ToString();

        /// <summary>Allowance, development Auto and shopping on their own all set; writing applies all of them (or none).</summary>
        [DataSourceProperty]
        public bool CmsAutonomous
        {
            get
            {
                LeaderSetupService setup = SuiteServices.LeaderSetupService;
                Hero leader = ViewModel?.Leader;
                return setup != null && leader != null && setup.IsAutonomous(leader);
            }
            set
            {
                if (value == CmsAutonomous)
                {
                    return;
                }

                // May ask first (irreversible Auto level); the answer arrives later, so the checkbox is put back there.
                AutonomousToggle.Apply(ViewModel?.Leader, value, applied =>
                {
                    if (applied)
                    {
                        OnSetupChanged(ViewModel?.Leader);
                    }
                    else
                    {
                        OnPropertyChangedWithValue(CmsAutonomous, nameof(CmsAutonomous));
                    }
                });
            }
        }

        /// <summary>Shown while development is Auto but the global irreversible-automation switch is off.</summary>
        [DataSourceProperty]
        public bool CmsAutonomousGlobalOff
        {
            get
            {
                LeaderSetupService setup = SuiteServices.LeaderSetupService;
                Hero leader = ViewModel?.Leader;
                return setup != null && leader != null && setup.ShowGlobalSwitchHint(leader);
            }
        }

        [DataSourceProperty]
        public string CmsAutonomousGlobalOffText =>
            new TextObject("{=CMS_Setup_GlobalOff}Auto development is off in the mod options").ToString();

        [DataSourceProperty]
        public HintViewModel CmsAutonomousHint
        {
            get
            {
                _autonomousHint.HintText = WithPurseNote(CmsAutonomous, new TextObject(
                    "{=CMS_Setup_HintAutonomous}One step: sets a weekly allowance (an amount you already set is kept), development to Auto and shopping on their own. Turning it off sets development to Off and stops the shopping; the allowance balance stays. Changes apply at once."));
                return _autonomousHint;
            }
        }

        private string LeaderName()
        {
            Hero leader = ViewModel?.Leader;
            return leader != null ? leader.Name.ToString() : "(no leader)";
        }

        private void LogSliderResult()
        {
            try
            {
                if (_sliderFromAmount.HasValue && _sliderLeaderName != null && _sliderFromAmount.Value != _sliderLastAmount)
                {
                    SuiteLog.UiResult("clan panel", "income percentage of " + _sliderLeaderName,
                        _sliderFromAmount.Value + " % -> " + _sliderLastAmount + " %");
                }

                _sliderFromAmount = null;
            }
            catch (System.Exception ex)
            {
                SuiteLog.Error("clan panel: slider result", ex);
            }
        }

        /// <summary>Everything that follows the treasury option: its checkbox, the balance line, the dimmed amount and (through the checkbox binding) the slider state.</summary>
        private void RefreshTreasuryState()
        {
            OnPropertyChangedWithValue(CmsAllowanceUnlimited, nameof(CmsAllowanceUnlimited));
            OnPropertyChangedWithValue(CmsAllowanceBalanceVisible, nameof(CmsAllowanceBalanceVisible));
            OnPropertyChangedWithValue(CmsAllowanceAmountAlpha, nameof(CmsAllowanceAmountAlpha));
            RefreshReservation();
        }

        /// <summary>The reservation line and the release button follow the balance.</summary>
        private void RefreshReservation()
        {
            OnPropertyChangedWithValue(CmsAllowanceBalanceText, nameof(CmsAllowanceBalanceText));
            OnPropertyChangedWithValue(CmsReleaseEnabled, nameof(CmsReleaseEnabled));
            OnPropertyChangedWithValue(CmsReleaseHint, nameof(CmsReleaseHint));
        }

        /// <summary>Adds the purse note (same text as the reservation hint) while the toggle is on.</summary>
        private static TextObject WithPurseNote(bool on, TextObject text)
        {
            return on
                ? new TextObject("{=CMS_Allowance_HintWithPurse}{TEXT} {PURSE}")
                    .SetTextVariable("TEXT", text)
                    .SetTextVariable("PURSE", new TextObject(PurseHintText))
                : text;
        }

        /// <summary>The computed toggle depends on the amount and the shopping toggle too, so every edit refreshes it.</summary>
        private void RefreshAutonomous()
        {
            OnPropertyChangedWithValue(CmsAutonomous, nameof(CmsAutonomous));
            OnPropertyChangedWithValue(CmsAutonomousGlobalOff, nameof(CmsAutonomousGlobalOff));
            OnPropertyChangedWithValue(CmsAutonomousHint, nameof(CmsAutonomousHint));
            OnPropertyChangedWithValue(CmsAllowanceShopsHint, nameof(CmsAllowanceShopsHint));
            OnPropertyChangedWithValue(CmsAllowanceAmountHint, nameof(CmsAllowanceAmountHint));
        }

        /// <summary>What the percentage means, plus the clan-wide sum of all allowance percentages.</summary>
        [DataSourceProperty]
        public HintViewModel CmsAllowanceAmountHint
        {
            get
            {
                _amountHint.HintText = new TextObject(
                    "{=CMS_Allowance_HintPercent}Share of the clan's weekly net income (average of the last 21 days) set aside for this leader each week. Nothing is set aside while there is no surplus. The leader never spends below your reserve (see the mod options). 0 turns shopping off. All allowances together: {TOTAL} % of income.")
                    .SetTextVariable("TOTAL", SuiteServices.AllowanceService?.ClanTotalPercent() ?? 0);
                return _amountHint;
            }
        }

        [DataSourceProperty]
        public HintViewModel CmsAllowanceBalanceHint => _balanceHint;

        [DataSourceProperty]
        public HintViewModel CmsAllowanceUnlimitedHint => _unlimitedHint;

        [DataSourceProperty]
        public HintViewModel CmsAllowanceShopsHint
        {
            get
            {
                _shopsHint.HintText = WithPurseNote(Read().ShopsOnOwn,
                    new TextObject("{=CMS_Allowance_HintShops}The leader shops for gear on their own when entering a town."));
                return _shopsHint;
            }
        }

        /// <summary>The stored account, or a throwaway copy of the defaults when none exists yet (nothing is created).</summary>
        private AllowanceAccount Read()
        {
            AllowanceService service = SuiteServices.AllowanceService;
            Hero leader = ViewModel?.Leader;
            if (service != null && leader != null && service.TryGetAccount(leader, out AllowanceAccount account))
            {
                return account;
            }

            // Mirrors the defaults of a freshly created account (AllowanceBehavior.GetOrCreateAccount).
            return new AllowanceAccount(AllowanceSettings.Current.DefaultPercent, false, 0, true);
        }

        /// <summary>Creates the account if needed, applies the change and writes it back (accounts are value copies).</summary>
        private void Change(System.Action<AllowanceAccount> edit)
        {
            AllowanceService service = SuiteServices.AllowanceService;
            Hero leader = ViewModel?.Leader;
            AllowanceAccount account = service?.GetOrCreate(leader);
            if (account == null)
            {
                return;
            }

            edit(account);
            service.Save(leader, account);
            LeaderSetupService.NotifyChanged(leader);
        }
    }
}
