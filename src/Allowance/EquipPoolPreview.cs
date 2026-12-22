namespace CompanionSuite.Allowance
{
    /// <summary>What the live line of the equipment pool says (T-0707 S4).</summary>
    public enum PoolLineKind
    {
        /// <summary>The pool is off (P = 0): nothing is credited and old non-leader balances are not spent.</summary>
        Off = 0,

        /// <summary>The pool is on but nobody is a recipient: no division, the line reads "0 heroes".</summary>
        NoHeroes,

        /// <summary>"N heroes x M gold per week".</summary>
        PerWeek,
    }

    /// <summary>
    /// The current pool numbers for the roster header and the hero detail, engine-free: the engine layer supplies the
    /// setting, the income basis and the head count, this class derives pool, share and the kind of the live line.
    /// </summary>
    public sealed class EquipPoolPreview
    {
        public EquipPoolPreview(int percent, int weeklyBasis, int recipients)
        {
            Percent = EquipPool.ClampPercent(percent);
            Recipients = recipients < 0 ? 0 : recipients;
            Pool = EquipPool.Pool(Percent, weeklyBasis);
            Share = EquipPool.Share(Pool, Recipients);
        }

        public int Percent { get; }

        /// <summary>N, the number of recipients.</summary>
        public int Recipients { get; }

        public int Pool { get; }

        /// <summary>M, gold per recipient and week.</summary>
        public int Share { get; }

        /// <summary>P = 0 reads "off" whatever N is; N = 0 reads "0 heroes"; else "N heroes x M gold per week".</summary>
        public PoolLineKind Kind
        {
            get { return Percent <= 0 ? PoolLineKind.Off : Recipients <= 0 ? PoolLineKind.NoHeroes : PoolLineKind.PerWeek; }
        }
    }
}
