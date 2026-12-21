using System;
using CompanionSuite.Muster;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>Hints shared by all rows of the troop table (one instance per window).</summary>
    public sealed class MusterRowHints
    {
        public HintViewModel Target;
        public HintViewModel Bar;
    }

    /// <summary>
    /// One troop row of the Muster table: portrait, name, tier, class, in-party count, target with
    /// -10 / - / + / +10 steppers and a current-vs-target fill bar. Display values are snapshotted;
    /// only the target changes while the window is open.
    /// </summary>
    public sealed class MusterTroopRowVM : ViewModel
    {
        private readonly Action<MusterTroopRowVM> _onChanged;
        private readonly int _partyCount;
        private int _target;

        public MusterTroopRowVM(
            TroopNode node,
            string name,
            string classText,
            CharacterImageIdentifierVM portrait,
            int partyCount,
            int target,
            MusterRowHints hints,
            Action<MusterTroopRowVM> onChanged)
        {
            TroopId = node.Id;
            TroopClass = node.TroopClass;
            NameText = name;
            TierText = node.Tier.ToString();
            ClassText = classText;
            Portrait = portrait;
            _partyCount = partyCount;
            _target = Clamp(target);
            TargetHint = hints.Target;
            BarHint = hints.Bar;
            _onChanged = onChanged;
        }

        public string TroopId { get; }

        public TroopClass TroopClass { get; }

        /// <summary>Planned count, 0..<see cref="MusterPlan.MaxTarget"/>.</summary>
        public int Target
        {
            get { return _target; }
        }

        /// <summary>Troops of exactly this type in the party now.</summary>
        public int PartyCount
        {
            get { return _partyCount; }
        }

        [DataSourceProperty]
        public string NameText { get; }

        [DataSourceProperty]
        public string TierText { get; }

        [DataSourceProperty]
        public string ClassText { get; }

        /// <summary>Never null: an empty identifier (blank portrait) when the character could not be resolved.</summary>
        [DataSourceProperty]
        public CharacterImageIdentifierVM Portrait { get; }

        [DataSourceProperty]
        public string PartyCountText
        {
            get { return _partyCount.ToString(); }
        }

        [DataSourceProperty]
        public string TargetText
        {
            get { return _target.ToString(); }
        }

        /// <summary>Fill bar value (troops in the party now).</summary>
        [DataSourceProperty]
        public int BarCurrent
        {
            get { return _partyCount; }
        }

        /// <summary>Fill bar maximum (the target); the bar is hidden while it is 0 (see <see cref="HasTarget"/>).</summary>
        [DataSourceProperty]
        public int BarMax
        {
            get { return _target; }
        }

        /// <summary>True when a target is set; the fill bar is only shown then (a bar with maximum 0 renders as a broken empty frame).</summary>
        [DataSourceProperty]
        public bool HasTarget
        {
            get { return _target > 0; }
        }

        /// <summary>"12 / 20", or "-" while no target is set.</summary>
        [DataSourceProperty]
        public string BarText
        {
            get { return _target > 0 ? _partyCount + " / " + _target : "-"; }
        }

        [DataSourceProperty]
        public HintViewModel TargetHint { get; }

        [DataSourceProperty]
        public HintViewModel BarHint { get; }

        // Row buttons edit the draft only (the plan is stored by Done, which logs it); one line per click is trace level.
        public void ExecuteDecreaseTen()
        {
            Diagnostics.SuiteLog.Trace(Diagnostics.ProofFormat.UiClick("muster window", "troop " + TroopId + " -10"));
            SetTarget(_target - 10);
        }

        public void ExecuteDecrease()
        {
            Diagnostics.SuiteLog.Trace(Diagnostics.ProofFormat.UiClick("muster window", "troop " + TroopId + " -1"));
            SetTarget(_target - 1);
        }

        public void ExecuteIncrease()
        {
            Diagnostics.SuiteLog.Trace(Diagnostics.ProofFormat.UiClick("muster window", "troop " + TroopId + " +1"));
            SetTarget(_target + 1);
        }

        public void ExecuteIncreaseTen()
        {
            Diagnostics.SuiteLog.Trace(Diagnostics.ProofFormat.UiClick("muster window", "troop " + TroopId + " +10"));
            SetTarget(_target + 10);
        }

        /// <summary>Sets the target (clamped) and tells the window; no-op when unchanged.</summary>
        public void SetTarget(int value)
        {
            int clamped = Clamp(value);
            if (clamped == _target)
            {
                return;
            }

            _target = clamped;
            Refresh();
            _onChanged?.Invoke(this);
        }

        private void Refresh()
        {
            OnPropertyChangedWithValue(TargetText, nameof(TargetText));
            OnPropertyChangedWithValue(BarMax, nameof(BarMax));
            OnPropertyChangedWithValue(BarText, nameof(BarText));
            OnPropertyChangedWithValue(HasTarget, nameof(HasTarget));
        }

        private static int Clamp(int value)
        {
            return value < 0 ? 0 : (value > MusterPlan.MaxTarget ? MusterPlan.MaxTarget : value);
        }
    }
}
