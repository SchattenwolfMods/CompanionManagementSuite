namespace CompanionSuite.Allowance
{
    /// <summary>
    /// Tunables for the leader allowance. Plain object so the logic stays game-free; the MCM layer
    /// writes into it. Defaults are the shipped behaviour.
    /// </summary>
    public sealed class AllowanceSettings
    {
        public static AllowanceSettings Current { get; set; } = new AllowanceSettings();

        /// <summary>Master switch for the weekly payday.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Income percentage given to the account of a newly seen party leader (0 = opt-in per leader).</summary>
        public int DefaultPercent { get; set; } = 0;

        /// <summary>Income percentage the "Autonomous" toggle sets for a leader who has no allowance yet.</summary>
        public int AutonomousDefaultPercent { get; set; } = 5;

        /// <summary>Highest balance the payday builds up to; 0 = no cap.</summary>
        public int AllowanceCap { get; set; } = 30000;

        /// <summary>Gold the player always keeps; nobody spends below it (see <see cref="AllowanceReserve"/>).</summary>
        public int PlayerMinimumReserve { get; set; } = 5000;

        /// <summary>Days of the main party's wages the player also keeps; the reserve is the larger of this and the minimum (see <see cref="AllowanceReserve"/>).</summary>
        public int WageDays { get; set; } = 3;

        /// <summary>Whether allowance messages are shown to the player.</summary>
        public bool ShowMessages { get; set; } = true;
    }
}
