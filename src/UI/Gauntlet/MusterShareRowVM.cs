using System;
using CompanionSuite.Muster;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// One class row of the shares panel: class name, weight with -10 / - / + / +10 steppers, effective
    /// percentage, troops of the class in the party and the troops the companion will aim for.
    /// </summary>
    public sealed class MusterShareRowVM : ViewModel
    {
        private readonly Action<MusterShareRowVM, int> _onChanged;
        private int _weight;
        private string _percentText = string.Empty;
        private string _linesText = string.Empty;
        private HintViewModel _linesHint = new HintViewModel();

        public MusterShareRowVM(TroopClass troopClass, string name, int partyCount, Action<MusterShareRowVM, int> onChanged)
        {
            TroopClass = troopClass;
            NameText = name;
            PartyCountText = partyCount.ToString();
            _onChanged = onChanged;
        }

        public TroopClass TroopClass { get; }

        /// <summary>Relative weight, 0..<see cref="ClassShares.MaxWeight"/>.</summary>
        public int Weight
        {
            get { return _weight; }
        }

        /// <summary>True when the shown culture has no fully trained troop of this class.</summary>
        public bool IsUnavailable { get; private set; }

        /// <summary>Effective percentage of the last resolution (0 for unavailable or unweighted classes).</summary>
        public int Percent { get; private set; }

        [DataSourceProperty]
        public string NameText { get; }

        [DataSourceProperty]
        public string PartyCountText { get; }

        [DataSourceProperty]
        public string WeightText
        {
            get { return _weight.ToString(); }
        }

        [DataSourceProperty]
        public string PercentText
        {
            get { return _percentText; }
        }

        [DataSourceProperty]
        public string LinesText
        {
            get { return _linesText; }
        }

        [DataSourceProperty]
        public HintViewModel LinesHint
        {
            get { return _linesHint; }
        }

        public void ExecuteDecreaseTen()
        {
            Change(_weight - 10);
        }

        public void ExecuteDecrease()
        {
            Change(_weight - 1);
        }

        public void ExecuteIncrease()
        {
            Change(_weight + 1);
        }

        public void ExecuteIncreaseTen()
        {
            Change(_weight + 10);
        }

        /// <summary>Sets the weight without reporting an edit (stored plan, preset, conversion).</summary>
        public void SetWeight(int value)
        {
            int clamped = Math.Max(0, Math.Min(value, ClassShares.MaxWeight));
            if (clamped == _weight)
            {
                return;
            }

            _weight = clamped;
            OnPropertyChangedWithValue(WeightText, nameof(WeightText));
        }

        /// <summary>Shows the outcome of a resolution for this class.</summary>
        public void SetResult(bool unavailable, int percent, string percentText, string linesText, HintViewModel linesHint)
        {
            IsUnavailable = unavailable;
            Percent = percent;
            _percentText = percentText;
            _linesText = linesText;
            _linesHint = linesHint;
            OnPropertyChangedWithValue(_percentText, nameof(PercentText));
            OnPropertyChangedWithValue(_linesText, nameof(LinesText));
            OnPropertyChangedWithValue(_linesHint, nameof(LinesHint));
        }

        private void Change(int value)
        {
            int before = _weight;
            SetWeight(value);
            if (_weight != before)
            {
                _onChanged?.Invoke(this, before);
            }
        }
    }
}
