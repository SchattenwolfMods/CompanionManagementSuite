using System;
using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Steers the AI troop upgrades of plan-managed parties toward the leader's muster plan (D7).
    ///
    /// Decorator over whatever <see cref="PartyTroopUpgradeModel"/> was registered before it (vanilla, or NavalDLC's):
    /// every member delegates to <c>BaseModel</c>, and only two of them are bent for a plan-managed party. Vanilla's
    /// <c>PartyUpgraderCampaignBehavior.UpgradeReadyTroops</c> asks <see cref="IsTroopUpgradeable"/>, collects one
    /// candidate per upgrade target that survives its experience / wage-limit / trade-gold filters and draws one
    /// weighted by <see cref="GetUpgradeChanceForTroopUpgrade"/> (a single candidate always wins; all-zero weights
    /// pick the first). So the planned branch keeps its chance and every other branch gets 0; and a troop whose
    /// planned branch the filters would drop is blocked, because an unplanned sibling would otherwise win by default.
    ///
    /// A party is plan-managed when its leader is an own-party leader of the player clan (not the player) with a
    /// non-empty plan; the main party, garrisons and parties without a plan pass through unchanged, as does
    /// <see cref="CanPartyUpgradeTroopToTarget"/> (the player's party screen also uses it).
    /// Never throws into the engine: a fault is logged (once per party and day) and the base answer is used.
    /// </summary>
    public sealed class PlanAwareTroopUpgradeModel : PartyTroopUpgradeModel
    {
        /// <summary>Chance given to the planned branch when the base model rates it 0, so it still beats zero-weight siblings.</summary>
        private const float MinPlannedChance = 0.01f;

        private const int MaxRememberedLines = 2000;

        private readonly HashSet<string> _loggedDecisions = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.Ordinal);
        // Last blocked reason per leader+troop: a blocked line is written only when this changes.
        private readonly Dictionary<string, string> _blocked = new Dictionary<string, string>(StringComparer.Ordinal);

        [ThreadStatic]
        private static bool _inUpgradeCheck;

        private MusterPlanner _planner;
        private ITroopTree _plannerTree;

        /// <summary>Full type name of the model this one wraps (null before registration); proof of the load order.</summary>
        public string WrappedModelTypeName
        {
            get { return BaseModel != null ? BaseModel.GetType().FullName : null; }
        }

        // ---- bent members ----

        public override float GetUpgradeChanceForTroopUpgrade(PartyBase party, CharacterObject character, int upgradeTargetIndex)
        {
            float baseChance = BaseModel.GetUpgradeChanceForTroopUpgrade(party, character, upgradeTargetIndex);
            try
            {
                MusterPlan plan;
                Hero leader;
                if (!TryGetManaged(party, out plan, out leader))
                {
                    return baseChance;
                }

                CharacterObject[] targets = character != null ? character.UpgradeTargets : null;
                if (targets == null || upgradeTargetIndex < 0 || upgradeTargetIndex >= targets.Length || targets[upgradeTargetIndex] == null)
                {
                    return baseChance;
                }

                string planned = ChoosePlanned(plan, leader, character);
                if (planned == null || IndexOf(targets, planned) < 0)
                {
                    return baseChance; // no preference (or a planned id that is no branch: IsTroopUpgradeable blocks that case)
                }

                CharacterObject target = targets[upgradeTargetIndex];
                if (target.StringId != planned)
                {
                    return 0f;
                }

                if (targets.Length > 1)
                {
                    if (LogOnce("redirect", leader, character, target, "upgrade to the planned branch", character.StringId, target.StringId))
                    {
                        SuiteLog.Count("muster", ProofOutcome.Changed);
                    }
                }

                return baseChance > 0f ? baseChance : MinPlannedChance;
            }
            catch (Exception ex)
            {
                Fault("upgrade chance", party, ex);
                return baseChance;
            }
        }

        public override bool IsTroopUpgradeable(PartyBase party, CharacterObject character)
        {
            // Safety net: a re-entrant call (something below us asking the model chain again) gets the plain base answer.
            if (_inUpgradeCheck)
            {
                return BaseModel.IsTroopUpgradeable(party, character);
            }

            _inUpgradeCheck = true;
            try
            {
                return CheckUpgradeable(party, character);
            }
            finally
            {
                _inUpgradeCheck = false;
            }
        }

        private bool CheckUpgradeable(PartyBase party, CharacterObject character)
        {
            bool upgradeable = BaseModel.IsTroopUpgradeable(party, character);
            if (!upgradeable)
            {
                return false;
            }

            try
            {
                MusterPlan plan;
                Hero leader;
                if (!TryGetManaged(party, out plan, out leader))
                {
                    return true;
                }

                CharacterObject[] targets = character != null ? character.UpgradeTargets : null;
                if (targets == null || targets.Length == 0 || PlannerFor(plan) == null || PlannerFor(plan).Tree.Get(character.StringId) == null)
                {
                    ClearBlocked(leader, character);
                    return true; // not a tree troop: nothing the plan can say about it
                }

                string planned = ChoosePlanned(plan, leader, character);
                if (planned == null)
                {
                    LogBlocked(plan, leader, character, null, "no upgrade branch leads to the plan");
                    return false;
                }

                int plannedIndex = IndexOf(targets, planned);
                if (plannedIndex < 0)
                {
                    LogBlocked(plan, leader, character, null, "planned troop " + planned + " is no upgrade branch of it");
                    return false;
                }

                if (targets.Length < 2)
                {
                    ClearBlocked(leader, character);
                    return true; // a single candidate is always taken by vanilla, whatever the filters say
                }

                if (FeasibleUnits(party, character, targets[plannedIndex], plannedIndex) == 0)
                {
                    LogBlocked(plan, leader, character, targets[plannedIndex], "planned branch not affordable now (xp, wage limit or gold)");
                    return false;
                }

                ClearBlocked(leader, character);
                return true;
            }
            catch (Exception ex)
            {
                Fault("upgrade check", party, ex);
                return upgradeable;
            }
        }

        // ---- pass-through members ----

        public override bool CanPartyUpgradeTroopToTarget(PartyBase party, CharacterObject character, CharacterObject target)
        {
            return BaseModel.CanPartyUpgradeTroopToTarget(party, character, target);
        }

        public override bool DoesPartyHaveRequiredItemsForUpgrade(PartyBase party, CharacterObject upgradeTarget)
        {
            return BaseModel.DoesPartyHaveRequiredItemsForUpgrade(party, upgradeTarget);
        }

        public override bool DoesPartyHaveRequiredPerksForUpgrade(PartyBase party, CharacterObject character, CharacterObject upgradeTarget, out PerkObject requiredPerk)
        {
            return BaseModel.DoesPartyHaveRequiredPerksForUpgrade(party, character, upgradeTarget, out requiredPerk);
        }

        public override ExplainedNumber GetGoldCostForUpgrade(PartyBase party, CharacterObject characterObject, CharacterObject upgradeTarget)
        {
            return BaseModel.GetGoldCostForUpgrade(party, characterObject, upgradeTarget);
        }

        public override int GetXpCostForUpgrade(PartyBase party, CharacterObject characterObject, CharacterObject upgradeTarget)
        {
            return BaseModel.GetXpCostForUpgrade(party, characterObject, upgradeTarget);
        }

        public override int GetSkillXpFromUpgradingTroops(PartyBase party, CharacterObject troop, int numberOfTroops)
        {
            return BaseModel.GetSkillXpFromUpgradingTroops(party, troop, numberOfTroops);
        }

        // ---- helpers ----

        /// <summary>
        /// Cheap checks first (no allocation for the many non-player parties), then the plan lookup.
        /// </summary>
        private static bool TryGetManaged(PartyBase party, out MusterPlan plan, out Hero leader)
        {
            plan = null;
            leader = null;
            if (party == null || party == PartyBase.MainParty)
            {
                return false;
            }

            MobileParty mobile = party.MobileParty;
            if (mobile == null || mobile.IsGarrison)
            {
                return false;
            }

            Hero hero = party.LeaderHero;
            if (hero == null || hero == Hero.MainHero || hero.Clan == null || hero.Clan != Clan.PlayerClan)
            {
                return false;
            }

            MusterService service = SuiteServices.MusterService;
            if (service == null || !service.TryGetPlan(hero, out plan) || plan == null || plan.IsEmpty)
            {
                plan = null;
                return false;
            }

            leader = hero;
            return true;
        }

        private MusterPlanner PlannerFor(MusterPlan plan)
        {
            // The troop tree is built once per campaign and shared; the planner is a stateless wrapper around it.
            ITroopTree tree = SuiteServices.MusterService != null ? SuiteServices.MusterService.Tree : null;
            if (tree == null)
            {
                return null;
            }

            if (_planner == null || !ReferenceEquals(_plannerTree, tree))
            {
                _planner = new MusterPlanner(tree);
                _plannerTree = tree;
            }

            return _planner;
        }

        private string ChoosePlanned(MusterPlan plan, Hero leader, CharacterObject character)
        {
            MusterPlanner planner = PlannerFor(plan);
            if (planner == null)
            {
                return null;
            }

            IReadOnlyDictionary<string, int> counts = SuiteServices.MusterService.GetPartyCounts(leader);
            return planner.ChooseUpgradeTarget(plan, counts, character.StringId);
        }

        private static int IndexOf(CharacterObject[] targets, string id)
        {
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null && targets[i].StringId == id)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>How many units vanilla would upgrade to the target (0 = candidate dropped). Mirrors the AI filters; public so the rig can compare it with vanilla.</summary>
        public int FeasibleUnits(PartyBase party, CharacterObject character, CharacterObject target, int targetIndex)
        {
            TroopRosterElement element = default(TroopRosterElement);
            bool found = false;
            var roster = party.MemberRoster;
            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement candidate = roster.GetElementCopyAtIndex(i);
                if (candidate.Character == character)
                {
                    element = candidate;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return int.MaxValue; // not in the roster (a probe): no basis to block
            }

            MobileParty mobile = party.MobileParty;
            // Vanilla's fourth filter, same expression: bandit parties stay bandit, bandit troops need permission.
            bool allowed = (!party.Culture.IsBandit || target.Culture.IsBandit)
                && (character.Occupation != Occupation.Bandit || BaseAllowsUpgrade(party, character, target));
            var wageModel = Campaign.Current.Models.PartyWageModel;
            return UpgradeFeasibility.MaxUpgradable(
                element.Number,
                element.WoundedNumber,
                element.Xp,
                character.GetUpgradeXpCost(party, targetIndex),
                target.Tier > character.Tier,
                mobile.HasLimitedWage(),
                mobile.TotalWage,
                mobile.PaymentLimit,
                wageModel.GetCharacterWage(character),
                wageModel.GetCharacterWage(target),
                party.LeaderHero != null,
                character.GetUpgradeGoldCost(party, targetIndex),
                mobile.PartyTradeGold,
                allowed);
        }

        /// <summary>
        /// What <c>CanPartyUpgradeTroopToTarget</c> decides in vanilla, evaluated on BaseModel's members one by one.
        /// Calling the model chain instead would re-enter this decorator (vanilla's version asks
        /// <c>Models.PartyTroopUpgradeModel.IsTroopUpgradeable</c>, which asks <see cref="FeasibleUnits"/> again).
        /// </summary>
        private bool BaseAllowsUpgrade(PartyBase party, CharacterObject character, CharacterObject target)
        {
            PerkObject requiredPerk;
            return BaseModel.DoesPartyHaveRequiredItemsForUpgrade(party, target)
                && BaseModel.DoesPartyHaveRequiredPerksForUpgrade(party, character, target, out requiredPerk)
                && BaseModel.IsTroopUpgradeable(party, character)
                && IndexOf(character.UpgradeTargets, target.StringId) >= 0;
        }

        /// <summary>A blocked line is written when the reason or the plan for (leader, troop) differs from the last one written.</summary>
        private void LogBlocked(MusterPlan plan, Hero leader, CharacterObject character, CharacterObject target, string reason)
        {
            string key = leader.StringId + "|" + character.StringId;
            string stamp = MusterPlanCodec.EncodeTargets(plan) + "#" + reason;
            string last;
            if (_blocked.TryGetValue(key, out last) && last == stamp)
            {
                return;
            }

            if (_blocked.Count >= MaxRememberedLines)
            {
                _blocked.Clear();
            }

            _blocked[key] = stamp;
            SuiteLog.Decision("muster", leader.Name != null ? leader.Name.ToString() : leader.StringId,
                "troop " + character.StringId, reason, character.StringId, "blocked");
            SuiteLog.Count("muster", ProofOutcome.Skipped);
        }

        /// <summary>The troop is no longer blocked: forget the reason so a later block is written again.</summary>
        private void ClearBlocked(Hero leader, CharacterObject character)
        {
            if (_blocked.Count > 0)
            {
                _blocked.Remove(leader.StringId + "|" + character.StringId);
            }
        }

        /// <summary>
        /// One proof line per redirect decision, party+troop and campaign day; a re-check the same day stays silent.
        /// Returns true when the line was written (the caller counts only then).
        /// </summary>
        private bool LogOnce(string kind, Hero leader, CharacterObject character, CharacterObject target, string decision, string before, string after)
        {
            string key = (int)CampaignTime.Now.ToDays + "|" + kind + "|" + leader.StringId + "|" + character.StringId + "|" + (target != null ? target.StringId : "-") + "|" + decision;
            if (_loggedDecisions.Count >= MaxRememberedLines)
            {
                _loggedDecisions.Clear();
            }

            if (!_loggedDecisions.Add(key))
            {
                return false;
            }

            SuiteLog.Decision("muster", leader.Name != null ? leader.Name.ToString() : leader.StringId,
                "troop " + character.StringId, decision, before, after);
            return true;
        }

        private void Fault(string what, PartyBase party, Exception ex)
        {
            string key = (party != null && party.MobileParty != null ? party.MobileParty.StringId : "?") + "|" + (int)CampaignTime.Now.ToDays;
            if (_warned.Count >= MaxRememberedLines)
            {
                _warned.Clear();
            }

            if (_warned.Add(key))
            {
                SuiteLog.Error("plan-aware troop upgrade " + what, ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }
        }
    }
}
