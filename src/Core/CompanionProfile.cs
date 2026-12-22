namespace CompanionSuite.Core
{
    /// <summary>
    /// The mod-owned "build" of a single hero. Four independent axes, each with its own
    /// automation level. Pure domain object with no game dependency, so the core rules
    /// (notably override-pinning) are unit-testable off the host.
    /// </summary>
    public sealed class CompanionProfile
    {
        /// <summary>Combat role driving equipment and development.</summary>
        public CombatArchetype Archetype { get; private set; } = CombatArchetype.Undefined;

        /// <summary>Whether <see cref="Archetype"/> is a live suggestion or a pinned manual choice.</summary>
        public ValueSource ArchetypeSource { get; private set; } = ValueSource.Suggested;

        /// <summary>Automation for equipping this hero from the party inventory.</summary>
        public AutomationLevel EquipAutomation { get; set; } = AutomationLevel.Off;

        /// <summary>Automation for spending unspent focus/attribute/perk points. Irreversible - defaults off.</summary>
        public AutomationLevel DevelopmentAutomation { get; set; } = AutomationLevel.Off;

        /// <summary>Automation for assigning party support roles (scout, quartermaster, ...).</summary>
        public AutomationLevel PartyRoleAutomation { get; set; } = AutomationLevel.Off;

        /// <summary>Automation for independent task assignments (governor, caravan, own party).</summary>
        public AutomationLevel TaskAutomation { get; set; } = AutomationLevel.Off;

        /// <summary>Gear wishes on top of the role (G3); never null.</summary>
        public LoadoutPreference Loadout
        {
            get { return _loadout; }
            set { _loadout = value ?? LoadoutPreference.Default; }
        }

        private LoadoutPreference _loadout = LoadoutPreference.Default;

        /// <summary>Current independent task assignment, if any.</summary>
        public TaskAssignmentKind TaskAssignment { get; set; } = TaskAssignmentKind.None;

        /// <summary>
        /// Set once the auto defaults were considered for this hero (applied, or skipped because the
        /// player had already touched the profile), so a later all-Off profile is not mistaken for a
        /// never-touched one and silently switched back on. See <see cref="AutoDefaults"/>.
        /// </summary>
        public bool DefaultsApplied { get; set; }

        /// <summary>
        /// Reconstruct a profile from persisted values, including the pinned-source state.
        /// Used by the persistence layer to rehydrate a saved profile without re-running suggestions.
        /// </summary>
        public static CompanionProfile Rehydrate(
            CombatArchetype archetype,
            ValueSource archetypeSource,
            AutomationLevel equipAutomation,
            AutomationLevel developmentAutomation,
            AutomationLevel partyRoleAutomation,
            AutomationLevel taskAutomation,
            TaskAssignmentKind taskAssignment,
            bool defaultsApplied = false,
            LoadoutPreference loadout = null)
        {
            return new CompanionProfile
            {
                Archetype = archetype,
                ArchetypeSource = archetypeSource,
                EquipAutomation = equipAutomation,
                DevelopmentAutomation = developmentAutomation,
                PartyRoleAutomation = partyRoleAutomation,
                TaskAutomation = taskAutomation,
                TaskAssignment = taskAssignment,
                DefaultsApplied = defaultsApplied,
                Loadout = loadout,
            };
        }

        /// <summary>
        /// Apply an archetype the suite computed. A manual override is never silently overwritten;
        /// the suggestion is dropped until the player resets the facet to automatic.
        /// </summary>
        public void ApplySuggestedArchetype(CombatArchetype archetype)
        {
            if (ArchetypeSource == ValueSource.ManualOverride)
            {
                return;
            }

            Archetype = archetype;
            ArchetypeSource = ValueSource.Suggested;
        }

        /// <summary>Set the archetype explicitly and pin it against future suggestions.</summary>
        public void SetManualArchetype(CombatArchetype archetype)
        {
            Archetype = archetype;
            ArchetypeSource = ValueSource.ManualOverride;
        }

        /// <summary>Release a manual override so suggestions drive the archetype again.</summary>
        public void ResetArchetypeToAuto()
        {
            ArchetypeSource = ValueSource.Suggested;
        }
    }
}
