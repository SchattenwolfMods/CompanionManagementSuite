namespace CompanionSuite.Core
{
    /// <summary>
    /// The switch for the role-mount move (T-0705). A plain static like the other settings the MCM bridge fills;
    /// default ON. Off = a role change never touches the horse.
    /// </summary>
    public static class RoleMountSettings
    {
        public static bool Enabled { get; set; } = true;
    }
}
