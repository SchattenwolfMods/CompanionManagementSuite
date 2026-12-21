using CompanionSuite.Equip;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Who each facet may act on. Being alive is not enough: a hero sitting in an enemy dungeon, a
    /// child, or a governor on the far side of Calradia must not be handed gear out of the main party's
    /// saddlebags or made its scout.
    /// </summary>
    public static class HeroEligibility
    {
        /// <summary>Baseline: a real, active adult clan hero the suite may consider at all.</summary>
        public static bool IsManageable(Hero hero)
        {
            return hero != null
                && hero.IsAlive
                && hero.IsActive
                && !hero.IsChild
                && !hero.IsPrisoner;
        }

        /// <summary>
        /// Equipment and party roles only make sense for heroes actually travelling with the player:
        /// gear comes out of the main party's inventory, and a role bonus applies to that party.
        /// </summary>
        public static bool IsInMainParty(Hero hero)
        {
            return IsManageable(hero) && hero.PartyBelongedTo == MobileParty.MainParty;
        }

        /// <summary>
        /// A companion or family member of the player clan who travels with the main party, never the player hero.
        /// The heroes that shop for themselves from their own allowance in a town (D19).
        /// </summary>
        public static bool IsMainPartyCompanion(Hero hero)
        {
            return hero != null
                && hero != Hero.MainHero
                && IsInMainParty(hero)
                && hero.Clan == Clan.PlayerClan;
        }

        /// <summary>
        /// A governor has to be free to travel and take up residence, and must not already be tied up
        /// leading a party.
        /// </summary>
        public static bool CanGovern(Hero hero)
        {
            return IsManageable(hero)
                && !hero.IsFugitive
                && hero.PartyBelongedTo?.LeaderHero != hero;
        }

        /// <summary>
        /// A non-player clan hero who currently leads an active lord party of their own - the heroes
        /// the allowance applies to.
        /// </summary>
        public static bool IsOwnPartyLeader(Hero hero)
        {
            if (hero == null || hero == Hero.MainHero || hero.Clan != Clan.PlayerClan || !hero.IsAlive)
            {
                return false;
            }

            MobileParty party = hero.PartyBelongedTo;
            return party != null
                && party.LeaderHero == hero
                && party.IsLordParty
                && party.IsActive
                && !party.IsDisbanding;
        }

        /// <summary>
        /// Where the hero is, for the away equip pass: no party, the main party, an active lord party of the
        /// player's clan (whose roster the hero may use), or any other party.
        /// </summary>
        public static AwayPartyKind PartyKindOf(Hero hero)
        {
            MobileParty party = hero?.PartyBelongedTo;
            if (party == null)
            {
                return AwayPartyKind.None;
            }

            if (party == MobileParty.MainParty)
            {
                return AwayPartyKind.Main;
            }

            return party.IsLordParty
                && party.IsActive
                && !party.IsDisbanding
                && party.LeaderHero != null
                && party.LeaderHero.Clan == Clan.PlayerClan
                    ? AwayPartyKind.OwnClanParty
                    : AwayPartyKind.Other;
        }

        /// <summary>
        /// A hero of the player clan with no party and no governor post who stays in a town of the player clan (T-0707): the
        /// heroes the equipment pool also pays. A hero in a castle, in transit or in a foreign town is not idle in this sense.
        /// </summary>
        public static bool IsIdleInPlayerTown(Hero hero)
        {
            Settlement here = hero?.CurrentSettlement;
            return IsManageable(hero)
                && hero != Hero.MainHero
                && hero.Clan == Clan.PlayerClan
                && hero.PartyBelongedTo == null
                && hero.GovernorOf == null
                && here != null
                && here.IsTown
                && here.Town != null
                && here.OwnerClan == Clan.PlayerClan;
        }

        /// <summary>
        /// A governor who has arrived in a town of the player's clan: appointed there, staying there, in no
        /// party. A governor still on the way (or tied to a party) is not "in place".
        /// </summary>
        public static bool IsGovernorInPlace(Hero hero)
        {
            Town town = hero?.GovernorOf;
            return town != null
                && town.Governor == hero
                && town.Settlement != null
                && town.Settlement.OwnerClan == Clan.PlayerClan
                && hero.CurrentSettlement == town.Settlement
                && hero.PartyBelongedTo == null;
        }
    }
}
