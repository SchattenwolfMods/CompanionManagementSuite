using System.Collections.Generic;

namespace CompanionSuite.Equip
{
    /// <summary>
    /// Maps a role weapon kit onto the hero's weapon slots (game-free). A kit item the hero already wears stays in its slot,
    /// the rest replaces the worn items the kit does not want first (an upgrade must not sit next to the old weapon) and then fills empty slots. Each kit item lands in
    /// exactly one slot, so one item is never placed into two slots; locked slots are never assigned.
    /// </summary>
    public static class WeaponSlotPlanner
    {
        /// <summary>The kit item per slot (null = no assignment), same length as <paramref name="wornIds"/>.</summary>
        public static ItemView[] Assign(IReadOnlyList<ItemView> kit, IReadOnlyList<string> wornIds, IReadOnlyList<bool> locked)
        {
            var result = new ItemView[wornIds.Count];
            var placed = new bool[kit.Count];

            for (int i = 0; i < kit.Count; i++)
            {
                for (int s = 0; s < wornIds.Count; s++)
                {
                    if (result[s] == null && wornIds[s] == kit[i].ItemId)
                    {
                        result[s] = kit[i];
                        placed[i] = true;
                        break;
                    }
                }
            }

            for (int i = 0; i < kit.Count; i++)
            {
                if (placed[i])
                {
                    continue;
                }

                int target = FreeSlot(result, wornIds, locked, false);
                if (target < 0)
                {
                    target = FreeSlot(result, wornIds, locked, true);
                }

                if (target >= 0)
                {
                    result[target] = kit[i];
                }
            }

            return result;
        }

        private static int FreeSlot(ItemView[] result, IReadOnlyList<string> wornIds, IReadOnlyList<bool> locked, bool empty)
        {
            for (int s = 0; s < result.Length; s++)
            {
                if (result[s] == null && !locked[s] && (wornIds[s] == null) == empty)
                {
                    return s;
                }
            }

            return -1;
        }
    }
}
