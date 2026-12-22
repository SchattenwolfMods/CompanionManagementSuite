using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// The shares side of the Muster window: the working class weights and their live preview (what they
    /// resolve to for the shown culture and the leader's party size). Nothing is stored here.
    /// </summary>
    public sealed class MusterSharesVM : ViewModel
    {
        private const int ShownNames = 3;

        private readonly Hero _leader;
        private readonly MusterService _service;
        private readonly Func<string, string> _troopName;
        private readonly Action _onEdited;
        private readonly MBBindingList<MusterShareRowVM> _rows = new MBBindingList<MusterShareRowVM>();
        private string _cultureId = string.Empty;
        private string _noteText = string.Empty;

        public MusterSharesVM(
            Hero leader,
            MusterService service,
            IReadOnlyDictionary<string, int> partyCounts,
            Func<TroopClass, string> className,
            Func<string, string> troopName,
            Action onEdited)
        {
            _leader = leader;
            _service = service;
            _troopName = troopName;
            _onEdited = onEdited;

            foreach (TroopClass troopClass in ClassShares.ClassOrder)
            {
                int inParty = 0;
                foreach (KeyValuePair<string, int> count in partyCounts)
                {
                    TroopNode node = service.Tree.Get(count.Key);
                    if (node != null && node.TroopClass == troopClass)
                    {
                        inParty += count.Value;
                    }
                }

                _rows.Add(new MusterShareRowVM(troopClass, className(troopClass), inParty, OnRowChanged));
            }

            HeaderText = new TextObject("{=CMS_Muster_SharesHeader}Share of each troop class: weight, effective share, in party, troops trained").ToString();
        }

        [DataSourceProperty]
        public string HeaderText { get; }

        [DataSourceProperty]
        public MBBindingList<MusterShareRowVM> Rows
        {
            get { return _rows; }
        }

        [DataSourceProperty]
        public string NoteText
        {
            get { return _noteText; }
        }

        /// <summary>Preview of the current weights for the shown culture; null before the first <see cref="Refresh"/>.</summary>
        public ShareResolution Resolution { get; private set; }

        /// <summary>The working weights.</summary>
        public ClassShares Weights
        {
            get { return new ClassShares(_rows.Select(r => new KeyValuePair<TroopClass, int>(r.TroopClass, r.Weight))); }
        }

        /// <summary>Replaces the working weights (not an edit of the player).</summary>
        public void SetWeights(ClassShares shares)
        {
            foreach (MusterShareRowVM row in _rows)
            {
                row.SetWeight(shares.Weight(row.TroopClass));
            }
        }

        /// <summary>Re-resolves the weights for the culture and updates rows and note.</summary>
        public void Refresh(string cultureId)
        {
            _cultureId = cultureId ?? string.Empty;
            PartyBase party = _leader?.PartyBelongedTo?.Party;
            int limit = party == null ? 0 : party.PartySizeLimit;
            int heroes = party == null ? 0 : party.MemberRoster.TotalHeroes;
            int size = party == null ? 0 : ShareResolver.PlanSize(limit, heroes);
            Resolution = ShareResolver.Resolve(_service.Tree, _cultureId, Weights, size);

            // With every class weighted the resolver lists the leaves of each class the culture has.
            var all = new ClassShares(ClassShares.ClassOrder.Select(c => new KeyValuePair<TroopClass, int>(c, 1)));
            IReadOnlyList<ShareLine>[] available = ShareResolver.Resolve(_service.Tree, _cultureId, all, 0).Lines;

            foreach (MusterShareRowVM row in _rows)
            {
                int index = ShareResolution.IndexOf(row.TroopClass);
                bool unavailable = available[index].Count == 0;
                int percent = Resolution.EffectivePercent[index];
                string percentText = unavailable
                    ? new TextObject("{=CMS_Muster_ShareNone}none in this culture").ToString()
                    : percent + " %";
                List<string> names = Resolution.Lines[index].Where(l => l.Target > 0).Select(l => _troopName(l.TroopId)).ToList();
                row.SetResult(unavailable, percent, percentText, LinesText(names),
                    names.Count == 0 ? new HintViewModel() : new HintViewModel(new TextObject("{=!}" + string.Join(", ", names))));
            }

            _noteText = Note(limit, heroes, size);
            OnPropertyChangedWithValue(_noteText, nameof(NoteText));
        }

        private static string LinesText(List<string> names)
        {
            if (names.Count == 0)
            {
                return "-";
            }

            string list = string.Join(", ", names.Take(ShownNames));
            if (names.Count > ShownNames)
            {
                list += " " + new TextObject("{=CMS_Muster_ShareMore}+{COUNT} more")
                    .SetTextVariable("COUNT", names.Count - ShownNames)
                    .ToString();
            }

            return new TextObject("{=CMS_Muster_ShareLines}Trains: {LINES}").SetTextVariable("LINES", list).ToString();
        }

        private string Note(int limit, int heroes, int size)
        {
            var parts = new List<string>
            {
                new TextObject("{=CMS_Muster_SharesNote}Plan size {SIZE} = party limit {LIMIT}; heroes in the party: {HEROES}.")
                    .SetTextVariable("SIZE", size)
                    .SetTextVariable("LIMIT", limit)
                    .SetTextVariable("HEROES", heroes)
                    .ToString()
            };

            if (Resolution.DroppedClasses.Count > 0)
            {
                string classes = string.Join(", ", _rows.Where(r => Resolution.DroppedClasses.Contains(r.TroopClass)).Select(r => r.NameText));
                parts.Add(new TextObject("{=CMS_Muster_SharesNoteDropped}Not in this culture: {CLASSES}. Their share goes to the other classes.")
                    .SetTextVariable("CLASSES", classes)
                    .ToString());
            }

            if (Resolution.EmptyReason != ShareEmptyReason.None)
            {
                parts.Add(new TextObject("{=CMS_Muster_SharesNoteEmpty}Nothing to plan yet: give a class of this culture a weight above 0.").ToString());
            }

            return string.Join(" ", parts);
        }

        private void OnRowChanged(MusterShareRowVM row, int before)
        {
            SuiteLog.UiResult("muster window", "share " + row.TroopClass, "weight " + before + " -> " + row.Weight + ", culture " + _cultureId);
            _onEdited?.Invoke();
        }
    }
}
