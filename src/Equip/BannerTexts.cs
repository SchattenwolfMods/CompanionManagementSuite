using System;
using System.Globalization;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// T-0706: the mod's own effect texts for the banner hint. Vanilla's effect descriptions are wrong or missing for some
    /// banners, so they are not used. {PERCENT} is the size of the bonus; the sign is part of the text.
    /// </summary>
    public static class BannerTexts
    {
        /// <summary>Keyed English template (<see cref="BannerRule.TextKeyOf"/>) with {PERCENT}; null for Unknown.</summary>
        public static string EffectTemplateOf(BannerEffectKind kind)
        {
            switch (kind)
            {
                case BannerEffectKind.IncreasedMeleeDamage:
                    return "{=CMS_Banner_Effect_IncreasedMeleeDamage}Melee damage dealt: +{PERCENT}%.";
                case BannerEffectKind.IncreasedMeleeDamageAgainstMountedTroops:
                    return "{=CMS_Banner_Effect_IncreasedMeleeDamageAgainstMountedTroops}Melee damage against riders: +{PERCENT}%.";
                case BannerEffectKind.IncreasedRangedDamage:
                    return "{=CMS_Banner_Effect_IncreasedRangedDamage}Ranged damage dealt: +{PERCENT}%.";
                case BannerEffectKind.DecreasedRangedAccuracyPenalty:
                    return "{=CMS_Banner_Effect_DecreasedRangedAccuracyPenalty}Spread of ranged and thrown weapons: -{PERCENT}%.";
                case BannerEffectKind.IncreasedChargeDamage:
                    return "{=CMS_Banner_Effect_IncreasedChargeDamage}Damage from riding into the enemy: +{PERCENT}%.";
                case BannerEffectKind.DecreasedChargeDamage:
                    return "{=CMS_Banner_Effect_DecreasedChargeDamage}Damage taken from charging horses: -{PERCENT}%.";
                case BannerEffectKind.DecreasedMoraleShock:
                    return "{=CMS_Banner_Effect_DecreasedMoraleShock}Morale shock caused by this troop's own losses (fallen or fleeing): -{PERCENT}%.";
                case BannerEffectKind.IncreasedMoraleShockByMeleeTroops:
                    return "{=CMS_Banner_Effect_IncreasedMoraleShockByMeleeTroops}Morale gained by your side from melee kills of this troop's infantry: +{PERCENT}%.";
                case BannerEffectKind.DecreasedMeleeAttackDamage:
                    return "{=CMS_Banner_Effect_DecreasedMeleeAttackDamage}Melee damage taken: -{PERCENT}%.";
                case BannerEffectKind.DecreasedRangedAttackDamage:
                    return "{=CMS_Banner_Effect_DecreasedRangedAttackDamage}Ranged damage taken: -{PERCENT}%.";
                case BannerEffectKind.DecreasedShieldDamage:
                    return "{=CMS_Banner_Effect_DecreasedShieldDamage}Damage to shields: -{PERCENT}%.";
                case BannerEffectKind.IncreasedTroopMovementSpeed:
                    return "{=CMS_Banner_Effect_IncreasedTroopMovementSpeed}Movement speed on foot: +{PERCENT}%.";
                case BannerEffectKind.IncreasedMountMovementSpeed:
                    return "{=CMS_Banner_Effect_IncreasedMountMovementSpeed}Riding speed: +{PERCENT}%.";
                default:
                    return null;
            }
        }

        /// <summary>Signed vanilla bonus (-0.1) as the unsigned percent number of the text ("10").</summary>
        public static string PercentOf(float bonus, CultureInfo culture)
        {
            return Math.Round(Math.Abs(bonus) * 100.0, 1).ToString("0.#", culture);
        }
    }
}
