using System;
using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Integration;
using CompanionSuite.Muster;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>Shared setup of the Mode-1 (composition shares) phases of the muster upgrade and recruit scenarios.</summary>
    internal static class MusterSharesRig
    {
        /// <summary>A troop with a branch that leads to <see cref="WantedClass"/> and one that does not.</summary>
        internal sealed class SplitTroop
        {
            public string CultureId;
            public TroopNode Source;
            public TroopNode Wanted;
            public TroopNode Unwanted;
            public TroopClass WantedClass;
        }

        /// <summary>The first such troop, preferring one whose wanted branch is itself fully trained; null when there is none.</summary>
        internal static SplitTroop FindSplit(MusterService service, IEnumerable<string> cultureIds)
        {
            SplitTroop fallback = null;
            foreach (string culture in cultureIds)
            {
                foreach (TroopNode source in TroopLines.Collect(service.Tree, culture)
                    .Where(n => n.UpgradeTargetIds.Count >= 2)
                    .OrderBy(n => n.Tier).ThenBy(n => n.Id, StringComparer.Ordinal))
                {
                    List<TroopNode> branches = source.UpgradeTargetIds.Select(id => service.Tree.Get(id)).Where(n => n != null).ToList();
                    foreach (TroopClass troopClass in ClassShares.ClassOrder)
                    {
                        TroopNode unwanted = branches.FirstOrDefault(b => !LeadsTo(service.Tree, b, troopClass));
                        TroopNode wanted = branches.Where(b => LeadsTo(service.Tree, b, troopClass))
                            .OrderBy(b => b.UpgradeTargetIds.Count).FirstOrDefault();
                        if (unwanted == null || wanted == null)
                        {
                            continue;
                        }

                        var split = new SplitTroop
                        {
                            CultureId = culture, Source = source, Wanted = wanted, Unwanted = unwanted, WantedClass = troopClass
                        };
                        if (wanted.UpgradeTargetIds.Count == 0)
                        {
                            return split;
                        }

                        fallback = fallback ?? split;
                    }
                }
            }

            return fallback;
        }

        /// <summary>A class the root leads to and the lowest-tier troop of the culture that does not lead to it.</summary>
        internal static bool TryFindOffClass(MusterService service, string cultureId, string rootId,
            out TroopClass wantedClass, out string unwantedId)
        {
            TroopNode root = service.Tree.Get(rootId);
            foreach (TroopClass troopClass in ClassShares.ClassOrder)
            {
                if (root == null || !LeadsTo(service.Tree, root, troopClass))
                {
                    continue;
                }

                TroopNode off = TroopLines.Collect(service.Tree, cultureId)
                    .Where(n => !LeadsTo(service.Tree, n, troopClass))
                    .OrderBy(n => n.Tier).ThenBy(n => n.Id, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (off != null)
                {
                    wantedClass = troopClass;
                    unwantedId = off.Id;
                    return true;
                }
            }

            wantedClass = TroopClass.Infantry;
            unwantedId = null;
            return false;
        }

        /// <summary>
        /// Stores one class at full weight through <c>SetSharesPlan</c> with an empty snapshot (so only live resolution can
        /// give targets) and checks that <c>TryGetPlan</c> equals the resolver on the live tree and plan size, names only
        /// fully trained troops of that class and wrote its proof line since <paramref name="logOffset"/>.
        /// </summary>
        internal static bool SetAndCheckPlan(IScenarioContext ctx, MusterService service, Hero leader, string cultureId,
            TroopClass troopClass, long logOffset)
        {
            var shares = new ClassShares(new[] { new KeyValuePair<TroopClass, int>(troopClass, ClassShares.MaxWeight) });
            bool stored = service.SetSharesPlan(leader, cultureId, shares, new MusterPlan(cultureId, null));
            MusterPlan plan;
            bool have = service.TryGetPlan(leader, out plan) && plan != null;
            PartyBase party = leader.PartyBelongedTo.Party;
            int size = ShareResolver.PlanSize(party.PartySizeLimit, party.MemberRoster.TotalHeroes);
            MusterPlan expected = ShareResolver.Resolve(service.Tree, cultureId, shares, size).Plan;
            bool same = have && MusterPlanCodec.EncodeTargets(plan) == MusterPlanCodec.EncodeTargets(expected);
            bool onlyClass = have && plan.Targets.Keys.All(id => service.Tree.Get(id).TroopClass == troopClass
                && service.Tree.Get(id).UpgradeTargetIds.Count == 0);
            int total = have ? plan.Targets.Values.Sum() : 0;
            bool ok = stored && same && onlyClass && size > 0 && total == size;
            ctx.Check("shares.plan-resolved", ok,
                "TryGetPlan gives " + size + " fully trained " + troopClass + " troops, as the resolver on the live tree",
                "stored " + stored + ", total " + total + ", " + (have ? MusterPlanCodec.EncodeTargets(plan) : "no plan"));

            string appended = CompanionFixture.ReadLogSince(logOffset);
            bool logged = appended != null && appended.Split('\n').Any(l => l.Contains("muster shares resolved: " + leader.Name + " "));
            ctx.Check("shares.log-resolved", logged, "a 'muster shares resolved: <leader>' proof line",
                appended == null ? "no mod log file" : (logged ? "ok" : "not found"));
            return ok;
        }

        /// <summary>Removes all non-hero troops, so earlier phases' units do not fill the targets or take the room.</summary>
        internal static void ClearTroops(MobileParty party)
        {
            foreach (TroopRosterElement element in party.MemberRoster.GetTroopRoster().ToList())
            {
                if (element.Character != null && !element.Character.IsHero && element.Number > 0)
                {
                    party.MemberRoster.AddToCounts(element.Character, -element.Number, false, -element.WoundedNumber);
                }
            }
        }

        private static bool LeadsTo(ITroopTree tree, TroopNode start, TroopClass troopClass)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var open = new Stack<TroopNode>();
            open.Push(start);
            while (open.Count > 0)
            {
                TroopNode node = open.Pop();
                if (node == null || !seen.Add(node.Id))
                {
                    continue;
                }

                if (node.UpgradeTargetIds.Count == 0 && node.TroopClass == troopClass)
                {
                    return true;
                }

                foreach (string id in node.UpgradeTargetIds)
                {
                    open.Push(tree.Get(id));
                }
            }

            return false;
        }
    }
}
