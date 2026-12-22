using System;
using CompanionSuite.Core;
using TaleWorlds.SaveSystem;

namespace CompanionSuite.Persistence
{
    /// <summary>
    /// Flat, save-friendly representation of a <see cref="CompanionProfile"/>. Only primitives are
    /// persisted (enums stored as int) to keep the save surface small and version-tolerant. Mapping
    /// to/from the rich domain object lives here so the Core assembly stays game-free.
    /// </summary>
    public sealed class CompanionProfileData
    {
        public const int CurrentVersion = 1;

        [SaveableField(1)] public int Version;
        [SaveableField(2)] public int Archetype;
        [SaveableField(3)] public int ArchetypeSource;
        [SaveableField(4)] public int EquipAutomation;
        [SaveableField(5)] public int DevelopmentAutomation;
        [SaveableField(6)] public int PartyRoleAutomation;
        [SaveableField(7)] public int TaskAutomation;
        [SaveableField(8)] public int TaskAssignment;

        /// <summary>1 once the auto defaults were considered for this hero; absent (0) in saves from before.</summary>
        [SaveableField(9)] public int DefaultsApplied;

        /// <summary>Loadout preference axes (G3); 0 = Auto, which is also what saves from before read.</summary>
        [SaveableField(10)] public int MeleeStyle;
        [SaveableField(11)] public int Polearm;
        [SaveableField(12)] public int ArmorWeight;

        public CompanionProfileData()
        {
            Version = CurrentVersion;
        }

        public static CompanionProfileData FromDomain(CompanionProfile profile)
        {
            return new CompanionProfileData
            {
                Version = CurrentVersion,
                Archetype = (int)profile.Archetype,
                ArchetypeSource = (int)profile.ArchetypeSource,
                EquipAutomation = (int)profile.EquipAutomation,
                DevelopmentAutomation = (int)profile.DevelopmentAutomation,
                PartyRoleAutomation = (int)profile.PartyRoleAutomation,
                TaskAutomation = (int)profile.TaskAutomation,
                TaskAssignment = (int)profile.TaskAssignment,
                DefaultsApplied = profile.DefaultsApplied ? 1 : 0,
                MeleeStyle = (int)profile.Loadout.Melee,
                Polearm = (int)profile.Loadout.Polearm,
                ArmorWeight = (int)profile.Loadout.Armor,
            };
        }

        /// <summary>An int from a save (possibly written by another version) that is no known role reads as Undefined.</summary>
        private static CombatArchetype ReadArchetype(int stored)
        {
            return Enum.IsDefined(typeof(CombatArchetype), stored)
                ? (CombatArchetype)stored
                : CombatArchetype.Undefined;
        }

        public CompanionProfile ToDomain()
        {
            // A role this version does not know cannot stay pinned: the UI would show a pinned "no role" with no button selected.
            bool known = Enum.IsDefined(typeof(CombatArchetype), Archetype);
            return CompanionProfile.Rehydrate(
                ReadArchetype(Archetype),
                known ? (ValueSource)ArchetypeSource : ValueSource.Suggested,
                (AutomationLevel)EquipAutomation,
                (AutomationLevel)DevelopmentAutomation,
                (AutomationLevel)PartyRoleAutomation,
                (AutomationLevel)TaskAutomation,
                (TaskAssignmentKind)TaskAssignment,
                DefaultsApplied != 0,
                LoadoutPreference.FromStored(MeleeStyle, Polearm, ArmorWeight));
        }
    }
}
