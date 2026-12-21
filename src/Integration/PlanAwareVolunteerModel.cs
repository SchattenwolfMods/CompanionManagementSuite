using System;
using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Keeps vanilla's AI recruiting from taking volunteers for plan-managed parties (D8).
    ///
    /// Decorator over whatever <see cref="VolunteerModel"/> was registered before it: every member delegates to
    /// <c>BaseModel</c>. Vanilla's <c>RecruitmentCampaignBehavior.RecruitVolunteersFromNotable</c> asks
    /// <see cref="MaximumIndexHeroCanRecruitFromHero"/> for the party leader (the garrison owner for garrisons) and takes
    /// no volunteer from a notable when the answer is below the notable's first filled slot, so -1 for the leader of a
    /// plan-managed party means vanilla recruits nobody for it; <see cref="MusterRecruiter"/> then buys the planned
    /// troops itself. The player's recruitment screen asks with <c>Hero.MainHero</c> and is unaffected.
    ///
    /// A party is plan-managed when its leader is an own-party leader of the player clan (not the player, not a
    /// garrison) with a non-empty plan; everything else passes through. Tavern mercenaries are not gated by this model.
    /// Garrison recruiting (buyer = the garrison owner) is told apart by the party being in the notable's settlement. Never throws into the engine: a fault is logged (once per hero and day) and the base answer is used.
    /// </summary>
    public sealed class PlanAwareVolunteerModel : VolunteerModel
    {
        private const int MaxRememberedLines = 2000;

        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Full type name of the model this one wraps (null before registration); proof of the load order.</summary>
        public string WrappedModelTypeName
        {
            get { return BaseModel != null ? BaseModel.GetType().FullName : null; }
        }

        public override int MaxVolunteerTier
        {
            get { return BaseModel.MaxVolunteerTier; }
        }

        /// <summary>-1 for the leader of a plan-managed party (vanilla recruits nothing for it); the base answer for everyone else.</summary>
        public override int MaximumIndexHeroCanRecruitFromHero(Hero buyerHero, Hero sellerHero, int useValueAsRelation = -101)
        {
            int baseIndex = BaseModel.MaximumIndexHeroCanRecruitFromHero(buyerHero, sellerHero, useValueAsRelation);
            try
            {
                MobileParty party;
                MusterPlan plan;
                if (TryGetManaged(buyerHero, out party, out plan) && IsInSettlementOf(party, sellerHero))
                {
                    return -1;
                }
            }
            catch (Exception ex)
            {
                Fault("recruit index", buyerHero, ex);
            }

            return baseIndex;
        }

        /// <summary>
        /// Vanilla asks with the garrison's owner as buyer for garrison recruiting. A party recruits only while it is in the
        /// settlement of the notable, so the gate applies only then; a garrison owner who leads a plan-managed party
        /// sitting in that very settlement is the one theoretical case still gated (player-clan garrisons belong to the player).
        /// </summary>
        private static bool IsInSettlementOf(MobileParty party, Hero seller)
        {
            Settlement at = party.CurrentSettlement;
            return at != null && seller != null && seller.CurrentSettlement == at;
        }

        /// <summary>What the base model allows <paramref name="buyer"/>; the muster recruiter's own limit (the gate above does not apply to it).</summary>
        public int BaseMaximumIndex(Hero buyer, Hero seller)
        {
            return BaseModel.MaximumIndexHeroCanRecruitFromHero(buyer, seller);
        }

        public override int MaximumIndexGarrisonCanRecruitFromHero(Settlement settlement, Hero sellerHero)
        {
            return BaseModel.MaximumIndexGarrisonCanRecruitFromHero(settlement, sellerHero);
        }

        public override float GetDailyVolunteerProductionProbability(Hero hero, int index, Settlement settlement)
        {
            return BaseModel.GetDailyVolunteerProductionProbability(hero, index, settlement);
        }

        public override CharacterObject GetBasicVolunteer(Hero hero)
        {
            return BaseModel.GetBasicVolunteer(hero);
        }

        public override bool CanHaveRecruits(Hero hero)
        {
            return BaseModel.CanHaveRecruits(hero);
        }

        /// <summary>
        /// True when <paramref name="leader"/> leads a plan-managed party: not the player, a non-garrison lord party of the
        /// player clan, and a non-empty plan. Cheap checks first: this runs for every AI recruit decision of the game.
        /// </summary>
        public static bool TryGetManaged(Hero leader, out MobileParty party, out MusterPlan plan)
        {
            party = null;
            plan = null;
            if (leader == null || leader == Hero.MainHero || leader.Clan == null || leader.Clan != Clan.PlayerClan)
            {
                return false;
            }

            MobileParty mobile = leader.PartyBelongedTo;
            if (mobile == null || mobile == MobileParty.MainParty || mobile.IsGarrison || mobile.LeaderHero != leader)
            {
                return false;
            }

            MusterService service = SuiteServices.MusterService;
            if (service == null || !service.TryGetPlan(leader, out plan) || plan == null || plan.IsEmpty)
            {
                plan = null;
                return false;
            }

            party = mobile;
            return true;
        }

        private void Fault(string what, Hero hero, Exception ex)
        {
            string key = (hero != null ? hero.StringId : "?") + "|" + (int)CampaignTime.Now.ToDays;
            if (_warned.Count >= MaxRememberedLines)
            {
                _warned.Clear();
            }

            if (_warned.Add(key))
            {
                SuiteLog.Error("plan-aware volunteer " + what, ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }
        }
    }
}
