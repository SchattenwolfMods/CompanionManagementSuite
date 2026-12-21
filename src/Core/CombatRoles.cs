namespace CompanionSuite.Core
{
    /// <summary>
    /// The one place that says which combat roles ride and which fight on foot. Vanilla derives a hero's
    /// formation from the worn horse, so every role-dependent mount decision must agree on this split.
    /// </summary>
    public static class CombatRoles
    {
        /// <summary>Cavalry, HorseArcher and MountedSkirmisher ride; every other value (including Undefined) does not.</summary>
        public static bool IsMountedRole(CombatArchetype role)
        {
            return role == CombatArchetype.Cavalry
                || role == CombatArchetype.HorseArcher
                || role == CombatArchetype.MountedSkirmisher;
        }

        /// <summary>
        /// Infantry, Bow, Crossbow and Skirmisher fight on foot and should not wear a horse. Undefined is
        /// neither foot nor mounted: no role is known yet, so nothing is decided from it.
        /// </summary>
        public static bool IsFootRole(CombatArchetype role)
        {
            return role == CombatArchetype.Infantry
                || role == CombatArchetype.Bow
                || role == CombatArchetype.Crossbow
                || role == CombatArchetype.Skirmisher;
        }
    }
}
