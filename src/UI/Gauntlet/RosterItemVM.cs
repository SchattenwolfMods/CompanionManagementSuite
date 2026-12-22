using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Integration;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CompanionSuite.UI.Gauntlet
{
    /// <summary>
    /// One portrait tile in the roster grid: the player (first tile) or a companion. Values are snapshotted into
    /// plain strings when the tile is built: Gauntlet re-reads bound properties often, and reaching into campaign
    /// objects on every read would put game lookups on the render path.
    /// </summary>
    public sealed class RosterItemVM : ViewModel
    {
        private readonly Action<Hero> _onSelected;
        private string _nameText;
        private string _statusText;
        private float _tileWidth;
        private float _tileHeight;
        private float _portraitWidth;
        private float _portraitHeight;

        /// <summary>A companion tile: combat and party role icons, automation summary and mode colour, full hint.</summary>
        public RosterItemVM(Hero hero, CompanionProfile profile, string suggestionReason, Action<Hero> onSelected)
        {
            Hero = hero;
            _onSelected = onSelected;
            Visual = BuildVisual(hero);

            _nameText = hero.Name?.ToString() ?? string.Empty;
            AutomationSummaryKind summary = AutomationSummary.Of(profile.EquipAutomation, profile.DevelopmentAutomation, profile.PartyRoleAutomation);
            _statusText = new TextObject("{=CMS_Roster_TileStatus}{ROLE} - {AUTOMATION}")
                .SetTextVariable("ROLE", ArchetypeDisplay.Label(profile.Archetype))
                .SetTextVariable("AUTOMATION", SummaryLabel(summary))
                .ToString();
            IsAutoMode = summary == AutomationSummaryKind.Auto;
            IsMixedMode = summary == AutomationSummaryKind.Mixed;
            IsManualMode = summary == AutomationSummaryKind.Manual;

            CombatIcon icon = TileRoleIcons.CombatIconOf(profile.Archetype);
            ShowCombatInfantry = icon == CombatIcon.Infantry;
            ShowCombatBow = icon == CombatIcon.Bow;
            ShowCombatCavalry = icon == CombatIcon.Cavalry;
            ShowCombatHorseArcher = icon == CombatIcon.HorseArcher;

            List<PartySupportRole> jobs = PartyJobs(hero);
            Section = SectionOf(hero);
            RoleRank = RosterSections.RoleRank(jobs);
            ShowRoleScout = jobs.Contains(PartySupportRole.Scout);
            ShowRoleQuartermaster = jobs.Contains(PartySupportRole.Quartermaster);
            ShowRoleEngineer = jobs.Contains(PartySupportRole.Engineer);
            ShowRoleSurgeon = jobs.Contains(PartySupportRole.Surgeon);
            Hint = new HintViewModel(new TextObject(BuildHint(hero, profile, summary, suggestionReason, jobs)));
        }

        /// <summary>
        /// The player's tile: the "You" marker on the status line (the long player status stays in the hint and the
        /// detail view), no role icons, and the neutral mode colour since the player manages himself.
        /// </summary>
        public RosterItemVM(Hero player, string playerStatusText, Action<Hero> onSelected)
        {
            Hero = player;
            IsPlayer = true;
            Section = RosterSection.Player;
            _onSelected = onSelected;
            Visual = BuildVisual(player);
            _nameText = player.Name?.ToString() ?? string.Empty;
            PlayerTagText = new TextObject("{=CMS_Roster_PlayerTag}You").ToString();
            _statusText = PlayerTagText;
            IsManualMode = true;
            Hint = new HintViewModel(new TextObject(_nameText + "\n" + playerStatusText));
        }

        public Hero Hero { get; }

        /// <summary>The overview block this tile sits in, and its sort rank inside it.</summary>
        public RosterSection Section { get; }

        public int RoleRank { get; }

        /// <summary>True for the player's own tile (first in the grid, drawn selected).</summary>
        [DataSourceProperty]
        public bool IsPlayer { get; }

        /// <summary>The vanilla bust render of the hero (ImageIdentifierWidget DataSource).</summary>
        [DataSourceProperty]
        public CharacterImageIdentifierVM Visual { get; }

        [DataSourceProperty]
        public string PlayerTagText { get; }

        [DataSourceProperty]
        public HintViewModel Hint { get; }

        [DataSourceProperty]
        public string NameText
        {
            get { return _nameText; }
            set
            {
                if (value != _nameText)
                {
                    _nameText = value;
                    OnPropertyChangedWithValue(value, "NameText");
                }
            }
        }

        [DataSourceProperty]
        public string StatusText
        {
            get { return _statusText; }
            set
            {
                if (value != _statusText)
                {
                    _statusText = value;
                    OnPropertyChangedWithValue(value, "StatusText");
                }
            }
        }

        /// <summary>Name colour: every automation facet is Auto (the default and best-looking state).</summary>
        [DataSourceProperty]
        public bool IsAutoMode { get; }

        /// <summary>Name colour: some facets differ or one is only Suggest.</summary>
        [DataSourceProperty]
        public bool IsMixedMode { get; }

        /// <summary>Name colour: every facet is Off, the player does everything by hand (also the player's own tile).</summary>
        [DataSourceProperty]
        public bool IsManualMode { get; }

        /// <summary>Combat role corner icon (top-left): vanilla formation icons, at most one is visible.</summary>
        [DataSourceProperty]
        public bool ShowCombatInfantry { get; }

        [DataSourceProperty]
        public bool ShowCombatBow { get; }

        [DataSourceProperty]
        public bool ShowCombatCavalry { get; }

        [DataSourceProperty]
        public bool ShowCombatHorseArcher { get; }

        /// <summary>Party role corner icons (top-right, stacked): one per role the hero holds in his party.</summary>
        [DataSourceProperty]
        public bool ShowRoleScout { get; }

        [DataSourceProperty]
        public bool ShowRoleQuartermaster { get; }

        [DataSourceProperty]
        public bool ShowRoleEngineer { get; }

        [DataSourceProperty]
        public bool ShowRoleSurgeon { get; }

        [DataSourceProperty]
        public float TileWidth
        {
            get { return _tileWidth; }
            private set { Set(ref _tileWidth, value, "TileWidth"); }
        }

        [DataSourceProperty]
        public float TileHeight
        {
            get { return _tileHeight; }
            private set { Set(ref _tileHeight, value, "TileHeight"); }
        }

        [DataSourceProperty]
        public float PortraitWidth
        {
            get { return _portraitWidth; }
            private set { Set(ref _portraitWidth, value, "PortraitWidth"); }
        }

        [DataSourceProperty]
        public float PortraitHeight
        {
            get { return _portraitHeight; }
            private set { Set(ref _portraitHeight, value, "PortraitHeight"); }
        }

        /// <summary>Take the tile and portrait size the grid layout computed for the current width and count.</summary>
        public void ApplyLayout(TileGridLayoutResult layout)
        {
            TileWidth = layout.TileWidth;
            TileHeight = layout.TileHeight;
            PortraitWidth = layout.PortraitWidth;
            PortraitHeight = layout.PortraitHeight;
        }

        private void Set(ref float field, float value, string name)
        {
            if (field != value)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }

        /// <summary>Bound to the tile's Command.Click.</summary>
        public void ExecuteSelect()
        {
            _onSelected?.Invoke(Hero);
        }

        public override void OnFinalize()
        {
            base.OnFinalize();
            Visual?.OnFinalize();
        }

        private static CharacterImageIdentifierVM BuildVisual(Hero hero)
        {
            return hero.CharacterObject == null
                ? null
                : new CharacterImageIdentifierVM(CampaignUIHelper.GetCharacterCode(hero.CharacterObject, false));
        }

        private static string SummaryLabel(AutomationSummaryKind summary)
        {
            switch (summary)
            {
                case AutomationSummaryKind.Auto: return new TextObject("{=CMS_Roster_SummaryAuto}Auto").ToString();
                case AutomationSummaryKind.Manual: return new TextObject("{=CMS_Roster_SummaryManual}Manual").ToString();
                default: return new TextObject("{=CMS_Roster_SummaryMixed}Mixed").ToString();
            }
        }

        private static string LevelLabel(AutomationLevel level)
        {
            switch (level)
            {
                case AutomationLevel.Auto: return new TextObject("{=CMS_Roster_LevelAuto}Auto").ToString();
                case AutomationLevel.Suggest: return new TextObject("{=CMS_Roster_LevelSuggest}Suggest").ToString();
                default: return new TextObject("{=CMS_Roster_LevelManual}Manual").ToString();
            }
        }

        /// <summary>
        /// The party jobs the hero explicitly holds in the party he travels with. The explicit holder is used on
        /// purpose: vanilla's "effective" holder falls back to the party leader, which would tag every leader.
        /// </summary>
        internal static List<PartySupportRole> PartyJobs(Hero hero)
        {
            var jobs = new List<PartySupportRole>();
            MobileParty party = hero.PartyBelongedTo;
            if (party == null)
            {
                return jobs;
            }

            foreach (PartySupportRole role in new[] { PartySupportRole.Scout, PartySupportRole.Quartermaster, PartySupportRole.Engineer, PartySupportRole.Surgeon })
            {
                if (party.GetRoleHolder(PartyRoleGateway.ToVanilla(role)) == hero)
                {
                    jobs.Add(role);
                }
            }

            return jobs;
        }

        /// <summary>
        /// Read from the same <see cref="Hero.PartyBelongedTo"/> as the party role icons (<see cref="PartyJobs"/>), so
        /// icon and section cannot disagree. Priority: <see cref="RosterSections.Classify"/>.
        /// </summary>
        public static RosterSection SectionOf(Hero hero)
        {
            MobileParty party = hero.PartyBelongedTo;
            bool inPlayerParty = party != null && party == MobileParty.MainParty;
            bool leadsOwnParty = party != null && !inPlayerParty && party.LeaderHero == hero;
            return RosterSections.Classify(hero.IsPrisoner, leadsOwnParty, hero.GovernorOf != null, inPlayerParty);
        }

        internal static string JobLabel(PartySupportRole role)
        {
            switch (role)
            {
                case PartySupportRole.Scout: return new TextObject("{=CMS_Roster_JobScout}Scout").ToString();
                case PartySupportRole.Quartermaster: return new TextObject("{=CMS_Roster_JobQuartermaster}Quartermaster").ToString();
                case PartySupportRole.Engineer: return new TextObject("{=CMS_Roster_JobEngineer}Engineer").ToString();
                default: return new TextObject("{=CMS_Roster_JobSurgeon}Surgeon").ToString();
            }
        }

        /// <summary>
        /// The hover text: name, one line per facet spelled out, the party jobs held and why the role was suggested -
        /// the question a player has when looking at a tile.
        /// </summary>
        private static string BuildHint(Hero hero, CompanionProfile profile, AutomationSummaryKind summary, string suggestionReason, List<PartySupportRole> jobs)
        {
            string role = ArchetypeDisplay.Label(profile.Archetype);
            if (profile.ArchetypeSource == ValueSource.ManualOverride)
            {
                role = new TextObject("{=CMS_Roster_RolePinned}{ROLE} (pinned)").SetTextVariable("ROLE", role).ToString();
            }

            var lines = new List<string>
            {
                hero.Name?.ToString() ?? string.Empty,
                new TextObject("{=CMS_Roster_HintRole}Combat role: {VALUE}").SetTextVariable("VALUE", role).ToString(),
                new TextObject("{=CMS_Roster_HintMode}Mode: {VALUE}").SetTextVariable("VALUE", SummaryLabel(summary)).ToString(),
                new TextObject("{=CMS_Roster_HintEquip}Equipment: {VALUE}").SetTextVariable("VALUE", LevelLabel(profile.EquipAutomation)).ToString(),
                new TextObject("{=CMS_Roster_HintDev}Development: {VALUE}").SetTextVariable("VALUE", LevelLabel(profile.DevelopmentAutomation)).ToString(),
                new TextObject("{=CMS_Roster_HintPartyRole}Party role: {VALUE}").SetTextVariable("VALUE", LevelLabel(profile.PartyRoleAutomation)).ToString(),
            };

            if (jobs.Count > 0)
            {
                lines.Add(new TextObject("{=CMS_Roster_HintJobs}Holds: {VALUE}").SetTextVariable("VALUE", string.Join(", ", jobs.Select(JobLabel))).ToString());
            }

            if (!string.IsNullOrEmpty(suggestionReason))
            {
                lines.Add(suggestionReason);
            }

            return string.Join("\n", lines);
        }
    }
}
