using System;
using System.Collections.Generic;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;

namespace CompanionSuite.Integration
{
    /// <summary>Gives the Muster window access to the troop tree, the leaders' plans, party counts and presets.</summary>
    public sealed class MusterService
    {
        private readonly AllowanceBehavior _behavior;
        private readonly CultureTroopTree _tree;
        private readonly MusterPresetStore _presets;
        // Last share resolution per leader, so the hot callers of TryGetPlan pay a key comparison.
        private readonly ShareResolutionCache _shareCache = new ShareResolutionCache();

        public MusterService(AllowanceBehavior behavior, CultureTroopTree tree, MusterPresetStore presets)
        {
            _behavior = behavior;
            _tree = tree;
            _presets = presets;
        }

        public ITroopTree Tree
        {
            get { return _tree; }
        }

        /// <summary>Ids of all cultures with troops, in game order.</summary>
        public IReadOnlyList<string> CultureIds
        {
            get { return _tree.GetCultureIds(); }
        }

        public bool IsEligible(Hero hero)
        {
            return HeroEligibility.IsOwnPartyLeader(hero);
        }

        /// <summary>The hero's own culture when it has a troop tree, else the first culture; empty if none.</summary>
        public string DefaultCultureId(Hero hero)
        {
            string own = hero != null && hero.Culture != null ? hero.Culture.StringId : null;
            if (own != null && _tree.GetRoots(own).Count > 0)
            {
                return own;
            }

            IReadOnlyList<string> all = _tree.GetCultureIds();
            return all.Count > 0 ? all[0] : string.Empty;
        }

        /// <summary>
        /// The plan the leader's party follows; false if none is stored or not eligible. A per-troop plan is the stored
        /// targets with troop ids that are not in the tree dropped. A shares plan is resolved against the party's current
        /// size limit and hero count (its stored targets are never read here); it may be empty, which means unmanaged.
        /// </summary>
        public bool TryGetPlan(Hero hero, out MusterPlan plan)
        {
            plan = null;
            if (!IsEligible(hero))
            {
                return false;
            }

            string cultureId;
            string shares;
            if (_behavior.TryGetSharesFields(hero, out cultureId, out shares))
            {
                return TryResolveShares(hero, cultureId, shares, out plan);
            }

            MusterPlan stored;
            if (!_behavior.TryGetPlan(hero, out stored))
            {
                return false;
            }

            plan = MusterPlanCodec.Decode(stored.CultureId, MusterPlanCodec.EncodeTargets(stored), id => _tree.Get(id) != null);
            return true;
        }

        /// <summary>The leader's stored plan as saved (unknown troop ids kept); false if none is stored or not eligible.</summary>
        public bool TryGetStoredPlan(Hero hero, out MusterPlan plan)
        {
            plan = null;
            return IsEligible(hero) && _behavior.TryGetPlan(hero, out plan);
        }

        /// <summary>
        /// The stored mode (<see cref="MusterPlanCodec.ModeShares"/> or <see cref="MusterPlanCodec.ModeTroops"/>; an
        /// unknown value reads as per-troop), culture and class weights (kept in per-troop mode too); false if no plan is
        /// stored or the hero is not eligible.
        /// </summary>
        public bool TryGetStoredShares(Hero hero, out int mode, out string cultureId, out ClassShares shares)
        {
            mode = MusterPlanCodec.ModeTroops;
            cultureId = null;
            shares = ClassShares.Empty;
            int version;
            string targets;
            int storedMode;
            string text;
            if (!IsEligible(hero) || !_behavior.TryGetPlanData(hero, out version, out cultureId, out targets, out storedMode, out text))
            {
                return false;
            }

            mode = storedMode == MusterPlanCodec.ModeShares ? MusterPlanCodec.ModeShares : MusterPlanCodec.ModeTroops;
            shares = ClassSharesCodec.Decode(text);
            return true;
        }

        /// <summary>True when the troop id exists in the current troop tree.</summary>
        public bool IsKnownTroop(string troopId)
        {
            return _tree.Get(troopId) != null;
        }

        /// <summary>Stores the plan for an eligible leader. False if not eligible.</summary>
        public bool SetPlan(Hero hero, MusterPlan plan)
        {
            if (plan == null || !IsEligible(hero))
            {
                return false;
            }

            _behavior.SetPlan(hero, plan);
            ForgetResolution(hero);
            return true;
        }

        /// <summary>
        /// Stores a shares plan for an eligible leader; <paramref name="snapshot"/> is what the shares resolve to now
        /// (kept only as a fallback for builds without shares). False if not eligible or the weights are all zero.
        /// </summary>
        public bool SetSharesPlan(Hero hero, string cultureId, ClassShares shares, MusterPlan snapshot)
        {
            if (shares == null || shares.IsEmpty || !IsEligible(hero))
            {
                return false;
            }

            _behavior.SetSharesPlan(hero, cultureId, shares, snapshot);
            return true;
        }

        public bool RemovePlan(Hero hero)
        {
            ForgetResolution(hero);
            return _behavior.RemovePlan(hero);
        }

        /// <summary>Current non-hero troop counts (wounded included) of the leader's party by troop id; empty if none.</summary>
        public IReadOnlyDictionary<string, int> GetPartyCounts(Hero hero)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                MobileParty party = hero != null ? hero.PartyBelongedTo : null;
                if (party == null || party.MemberRoster == null)
                {
                    return counts;
                }

                foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster())
                {
                    if (element.Character == null || element.Character.IsHero || element.Number <= 0)
                    {
                        continue;
                    }

                    int existing;
                    counts.TryGetValue(element.Character.StringId, out existing);
                    counts[element.Character.StringId] = existing + element.Number;
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster party counts", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
            }

            return counts;
        }

        public IReadOnlyList<MusterPreset> LoadPresets()
        {
            return _presets.Load();
        }

        /// <summary>Saves the plan as a named preset (replaces one with the same name). False on failure.</summary>
        public bool SavePreset(string name, MusterPlan plan)
        {
            return plan != null && _presets.Upsert(new MusterPreset(name, plan));
        }

        /// <summary>Saves the class weights as a named shares preset (replaces one with the same name). False on failure.</summary>
        public bool SaveSharesPreset(string name, string cultureId, ClassShares shares)
        {
            return shares != null && _presets.Upsert(new MusterPreset(name, cultureId, shares));
        }

        public bool DeletePreset(string name)
        {
            return _presets.Delete(name);
        }

        private bool TryResolveShares(Hero hero, string cultureId, string shares, out MusterPlan plan)
        {
            plan = null;
            MobileParty party = hero.PartyBelongedTo;
            if (party == null || party.Party == null || party.MemberRoster == null)
            {
                return false;
            }

            // Both are engine properties (the limit is engine-cached), read on every call.
            int limit = party.Party.PartySizeLimit;
            int heroes = party.MemberRoster.TotalHeroes;
            ShareResolveChange change;
            ShareResolution resolution = _shareCache.Resolve(hero.StringId, _tree, cultureId, shares,
                ShareResolver.PlanSize(limit, heroes), out change);
            if (change != ShareResolveChange.None)
            {
                foreach (string line in ShareLogLine.ForResolution(hero.Name.ToString(), shares, limit, heroes, change, resolution))
                {
                    SuiteLog.Line(line);
                }
            }

            plan = resolution.Plan;
            return true;
        }

        private void ForgetResolution(Hero hero)
        {
            if (hero != null)
            {
                _shareCache.Forget(hero.StringId);
            }
        }
    }
}
