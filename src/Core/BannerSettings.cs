namespace CompanionSuite.Core
{
    /// <summary>
    /// T-0706: switch for the banner step of auto-equip. Bridged from the MCM setting in
    /// <c>CompanionSuiteMcmSettings.Apply</c>, default ON. Off = auto-equip never touches a banner slot.
    /// </summary>
    public static class BannerSettings
    {
        public static bool Enabled { get; set; } = true;
    }
}
