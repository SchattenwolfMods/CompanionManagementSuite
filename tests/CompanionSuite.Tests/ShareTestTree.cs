using System.Collections.Generic;
using CompanionSuite.Muster;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// Configurable fake tree for the share tests: each culture has one root that upgrades to every given
    /// leaf (so a leaf's class is independent of the line it sits on), plus optional extra nodes.
    /// </summary>
    internal sealed class ShareTestTree : ITroopTree
    {
        private readonly Dictionary<string, TroopNode> _nodes = new Dictionary<string, TroopNode>();
        private readonly Dictionary<string, List<string>> _roots = new Dictionary<string, List<string>>();

        public ShareTestTree AddCulture(string cultureId, params object[] leaves)
        {
            // leaves: id, tier, class triples
            var ids = new List<string>();
            for (int i = 0; i < leaves.Length; i += 3)
            {
                string id = (string)leaves[i];
                _nodes[id] = new TroopNode(id, (int)leaves[i + 1], (TroopClass)leaves[i + 2], null);
                ids.Add(id);
            }
            string root = cultureId + "_root";
            _nodes[root] = new TroopNode(root, 1, TroopClass.Infantry, ids);
            _roots[cultureId] = new List<string> { root };
            return this;
        }

        /// <summary>A root that is itself a leaf (one-troop culture).</summary>
        public ShareTestTree AddLeafRoot(string cultureId, string id, int tier, TroopClass troopClass)
        {
            _nodes[id] = new TroopNode(id, tier, troopClass, null);
            _roots[cultureId] = new List<string> { id };
            return this;
        }

        public TroopNode Get(string troopId)
        {
            TroopNode n;
            return troopId != null && _nodes.TryGetValue(troopId, out n) ? n : null;
        }

        public IReadOnlyList<string> GetRoots(string cultureId)
        {
            List<string> r;
            return cultureId != null && _roots.TryGetValue(cultureId, out r) ? r : new List<string>();
        }

        public static ShareTestTree Cultures()
        {
            var i = TroopClass.Infantry;
            var r = TroopClass.Ranged;
            var c = TroopClass.Cavalry;
            var h = TroopClass.HorseArcher;
            return new ShareTestTree()
                .AddCulture("empire", "e_inf_a", 6, i, "e_inf_b", 5, i, "e_marine", 5, i, "e_rng_a", 5, r, "e_rng_b", 5, r, "e_cav", 6, c, "e_ha", 5, h)
                .AddCulture("battania", "b_inf_a", 6, i, "b_inf_b", 5, i, "b_inf_c", 5, i, "b_inf_d", 5, i, "b_rng", 5, r, "b_cav_a", 6, c, "b_cav_b", 5, c)
                .AddCulture("solo", "solo_cav", 5, c)
                .AddLeafRoot("rootleaf", "rl_inf", 3, i);
        }
    }
}
