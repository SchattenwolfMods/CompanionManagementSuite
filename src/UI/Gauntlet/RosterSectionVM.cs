using CompanionSuite.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>One block of the roster overview: a heading (none for the player's tile) over its own tile grid.</summary>
    public sealed class RosterSectionVM : ViewModel
    {
        public RosterSectionVM(RosterSection section)
        {
            Section = section;
            TitleText = Title(section);
            Heroes = new MBBindingList<RosterItemVM>();
        }

        public RosterSection Section { get; }

        [DataSourceProperty]
        public string TitleText { get; }

        [DataSourceProperty]
        public bool HasTitle
        {
            get { return Section != RosterSection.Player; }
        }

        /// <summary>The tiles of this block; the items belong to (and are finalized by) <see cref="RosterVM"/>.</summary>
        [DataSourceProperty]
        public MBBindingList<RosterItemVM> Heroes { get; }

        private static string Title(RosterSection section)
        {
            switch (section)
            {
                case RosterSection.LeadingParty: return new TextObject("{=CMS_Roster_SectionLeading}Leading a party").ToString();
                case RosterSection.Governor: return new TextObject("{=CMS_Roster_SectionGovernor}Governor").ToString();
                case RosterSection.InMyParty: return new TextObject("{=CMS_Roster_SectionInParty}In my party").ToString();
                case RosterSection.Elsewhere: return new TextObject("{=CMS_Roster_SectionElsewhere}Elsewhere").ToString();
                default: return string.Empty;
            }
        }
    }
}
