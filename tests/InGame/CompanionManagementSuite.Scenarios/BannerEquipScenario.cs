using System.Collections.Generic;
using System.Linq;
using CompanionSuite.Core;
using CompanionSuite.Equip;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using CompanionSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// T-0706 S2: banners for companions. An infantry companion on Auto gets the infantry-fit banner (the charge banner in the
    /// same inventory is no fit and stays); a strictly better banner added later is swapped in and the old one returns to the
    /// inventory (+1); a second pass changes nothing; the proof line names the formation and the captain estimate; an Off
    /// companion (automatic pass, "Equip now", "equip everyone") and the player are untouched; with the MCM switch off
    /// nothing happens. The fill runs with a banners-only inventory. Non-battle, no screenshots. Other managed heroes are
    /// parked on Off; gear and banners already in the inventory are parked and put back, as are profiles and the player's
    /// banner slot.
    /// </summary>
    public sealed class BannerEquipScenario : IScenario
    {
        // Verified in SandBoxCore/ModuleData/items/banners.xml; the effect and level are re-checked at runtime through ToBannerView.
        private const string FuryId = "standard_of_fury_t1";      // IncreasedMeleeDamage, level 1
        private const string RageId = "standard_of_rage_t2";      // IncreasedMeleeDamage, level 2
        private const string WrathId = "standard_of_wrath_t3";    // IncreasedMeleeDamage, level 3
        private const string ChargeId = "banner_of_the_horseman_t1"; // IncreasedChargeDamage, level 1: no fit for infantry
        private const string SwordId = "empire_sword_2_t3";       // added after the fill so later passes also run the weapon path

        public string Id => "companion.banner-equip";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            if (!CompanionFixture.CommonSetup(ctx))
            {
                yield break;
            }

            string[] ids = { FuryId, RageId, WrathId, ChargeId, SwordId };
            string missing = string.Join(", ", ids.Where(id => MBObjectManager.Instance.GetObject<ItemObject>(id) == null));
            ctx.Check("setup.items", missing.Length == 0, "all " + ids.Length + " item ids exist", missing.Length == 0 ? "ok" : "missing: " + missing);
            if (missing.Length > 0)
            {
                yield break;
            }

            bool effectsOk = Effect(FuryId) == "IncreasedMeleeDamage" && Level(FuryId) == 1
                && Effect(RageId) == "IncreasedMeleeDamage" && Level(RageId) == 2
                && Effect(WrathId) == "IncreasedMeleeDamage" && Level(WrathId) == 3
                && Effect(ChargeId) == "IncreasedChargeDamage" && Level(ChargeId) == 1
                && Item(FuryId).IsBannerItem;
            ctx.Check("setup.banner-effects", effectsOk, "fury/rage/wrath = melee damage L1/L2/L3, horseman = charge damage L1",
                string.Join(", ", ids.Take(4).Select(id => id + "=" + Effect(id) + " L" + Level(id))));
            if (!effectsOk)
            {
                yield break;
            }

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            List<KeyValuePair<EquipmentElement, int>> parkedGear = null;
            List<KeyValuePair<EquipmentElement, int>> parkedBanners = null;
            var originalProfiles = new Dictionary<Hero, CompanionProfile>();
            Hero hero = null;
            bool switchBefore = BannerSettings.Enabled;
            EquipmentElement playerBanner = Hero.MainHero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.ExtraWeaponSlot);
            bool playerArmorBefore = PlayerArmorSettings.Enabled;
            CompanionSuiteBehavior behavior = Campaign.Current.GetCampaignBehavior<CompanionSuiteBehavior>();
            try
            {
                parkedGear = CompanionFixture.ParkGear(roster);
                ctx.Log("setup: parked gear " + CompanionFixture.DescribeParked(parkedGear));
                parkedBanners = ParkBanners(roster);
                ctx.Log("setup: parked banners " + CompanionFixture.DescribeParked(parkedBanners));
                foreach (Hero other in behavior.ManagedHeroes().ToList())
                {
                    originalProfiles[other] = behavior.HasProfile(other) ? behavior.GetProfile(other) : null;
                    CompanionProfile parked = behavior.GetProfile(other);
                    parked.DefaultsApplied = true;
                    parked.EquipAutomation = AutomationLevel.Off;
                    behavior.SetProfile(other, parked);
                }

                hero = CompanionFixture.Hire(ctx, "BN");
                if (!CompanionFixture.CheckJoined(ctx, hero, "BN"))
                {
                    yield break;
                }

                CompanionFixture.ClearBattleEquipment(hero);
                BannerSettings.Enabled = true;
                SetRole(behavior, hero, CombatArchetype.Infantry, AutomationLevel.Auto);
                Give(roster, FuryId, 1);
                Give(roster, ChargeId, 1);
                yield return ScenarioStep.Ticks(1);
                string name = hero.Name.ToString();

                // 1. Fill: the infantry-fit banner, not the charge banner.
                long fillOffset = CompanionFixture.LogLength();
                int changed = SuiteServices.EquipService.EquipNow(hero);
                string fillLog = CompanionFixture.ReadLogSince(fillOffset);
                ctx.Log("fill: EquipNow changed " + changed + ", banner slot " + Slot(hero));
                ctx.Check("fill.slot", Slot(hero) == FuryId, "banner slot holds " + FuryId + " (infantry fit, not " + ChargeId + ")", Slot(hero));
                ctx.Check("fill.roster", CountOf(roster, Item(FuryId)) == 0 && CountOf(roster, Item(ChargeId)) == 1,
                    FuryId + " 1 -> 0, " + ChargeId + " stays 1",
                    FuryId + " " + CountOf(roster, Item(FuryId)) + ", " + ChargeId + " " + CountOf(roster, Item(ChargeId)));
                string fillLine = Line(fillLog, "banner " + name + ": fill banner slot");
                ctx.Check("fill.proof-line", fillLine != null && HasCaptainEstimate(fillLine)
                    && fillLine.Contains("IncreasedMeleeDamage L1") && fillLine.Contains(FuryId),
                    "mod log line 'banner <hero>: fill banner slot [... IncreasedMeleeDamage L1 ..., captain of Infantry: <estimate>]'",
                    fillLog == null ? "no mod log file" : fillLine ?? "not found in " + fillLog.Length + " appended chars");
                yield return ScenarioStep.Ticks(1);

                // 2. Upgrade: a strictly better banner swaps in, the old one goes back.
                Give(roster, SwordId, 1);
                Give(roster, RageId, 1);
                long swapOffset = CompanionFixture.LogLength();
                SuiteServices.EquipService.EquipNow(hero);
                string swapLog = CompanionFixture.ReadLogSince(swapOffset);
                ctx.Check("swap.slot", Slot(hero) == RageId, "banner slot holds " + RageId, Slot(hero));
                ctx.Check("swap.roster", CountOf(roster, Item(RageId)) == 0 && CountOf(roster, Item(FuryId)) == 1,
                    RageId + " 1 -> 0, " + FuryId + " back to 1",
                    RageId + " " + CountOf(roster, Item(RageId)) + ", " + FuryId + " " + CountOf(roster, Item(FuryId)));
                string swapLine = Line(swapLog, "banner " + name + ": swap banner slot");
                ctx.Check("swap.proof-line", swapLine != null && HasCaptainEstimate(swapLine)
                    && swapLine.Contains(FuryId) && swapLine.Contains(RageId),
                    "mod log line 'banner <hero>: swap banner slot [..., captain of Infantry: <estimate>] (old -> new)'",
                    swapLog == null ? "no mod log file" : swapLine ?? "not found in " + swapLog.Length + " appended chars");
                yield return ScenarioStep.Ticks(1);

                // 3. Second pass: nothing moves, no decision line.
                string before = Slot(hero) + "|" + CountOf(roster, Item(FuryId)) + "|" + CountOf(roster, Item(RageId)) + "|" + CountOf(roster, Item(ChargeId));
                long idleOffset = CompanionFixture.LogLength();
                SuiteServices.EquipService.EquipNow(hero);
                string idleLog = CompanionFixture.ReadLogSince(idleOffset);
                string after = Slot(hero) + "|" + CountOf(roster, Item(FuryId)) + "|" + CountOf(roster, Item(RageId)) + "|" + CountOf(roster, Item(ChargeId));
                ctx.Check("idle.no-change", before == after, "second pass leaves slot and roster counts as they were", before + " -> " + after);
                bool idleQuiet = idleLog != null && Line(idleLog, "banner " + name + ":") == null;
                ctx.Check("idle.no-proof-line", idleQuiet, "no 'banner <hero>:' decision line for a no-op pass",
                    idleLog == null ? "no mod log file" : idleQuiet ? "ok" : Line(idleLog, "banner " + name + ":"));
                yield return ScenarioStep.Ticks(1);

                // 4. Off hero and the player: the automatic pass and both buttons leave the banner slots alone. The player
                // wears a weaker banner than the one in stock and his own (armor-only) path is switched on.
                SetRole(behavior, hero, CombatArchetype.Infantry, AutomationLevel.Off);
                Give(roster, WrathId, 1);
                PlayerArmorSettings.Enabled = true;
                Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, new EquipmentElement(Item(FuryId)));
                long offOffset = CompanionFixture.LogLength();
                SuiteServices.EquipService.RunAutomaticPass();
                SuiteServices.EquipService.EquipNow(hero);
                SuiteServices.EquipService.EquipAllNow();
                string offLog = CompanionFixture.ReadLogSince(offOffset);
                ctx.Check("off.slot", Slot(hero) == RageId, "Off hero keeps " + RageId, Slot(hero));
                ctx.Check("off.roster", CountOf(roster, Item(WrathId)) == 1, WrathId + " still in the inventory", CountOf(roster, Item(WrathId)).ToString());
                bool offQuiet = offLog != null && Line(offLog, "banner " + name + ":") == null;
                ctx.Check("off.no-proof-line", offQuiet, "no 'banner <hero>:' line for the Off hero",
                    offLog == null ? "no mod log file" : offQuiet ? "ok" : Line(offLog, "banner " + name + ":"));
                ctx.Check("player.slot-unchanged", Slot(Hero.MainHero) == FuryId,
                    "the player keeps " + FuryId + " although " + WrathId + " is in stock", Slot(Hero.MainHero));
                Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, playerBanner);
                PlayerArmorSettings.Enabled = playerArmorBefore;
                yield return ScenarioStep.Ticks(1);

                // 5. MCM switch off: an Auto hero with a better banner in stock stays as it is.
                SetRole(behavior, hero, CombatArchetype.Infantry, AutomationLevel.Auto);
                BannerSettings.Enabled = false;
                long switchOffset = CompanionFixture.LogLength();
                SuiteServices.EquipService.EquipNow(hero);
                string switchLog = CompanionFixture.ReadLogSince(switchOffset);
                ctx.Check("switch.slot", Slot(hero) == RageId && CountOf(roster, Item(WrathId)) == 1,
                    "switch off: slot keeps " + RageId + ", " + WrathId + " stays in the inventory", Slot(hero) + ", wrath " + CountOf(roster, Item(WrathId)));
                bool switchQuiet = switchLog != null && Line(switchLog, "banner " + name + ":") == null;
                ctx.Check("switch.no-proof-line", switchQuiet, "no 'banner <hero>:' line while the switch is off",
                    switchLog == null ? "no mod log file" : switchQuiet ? "ok" : Line(switchLog, "banner " + name + ":"));
                BannerSettings.Enabled = true;
                yield return ScenarioStep.Ticks(1);
            }
            finally
            {
                BannerSettings.Enabled = switchBefore;
                PlayerArmorSettings.Enabled = playerArmorBefore;
                Hero.MainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(EquipmentIndex.ExtraWeaponSlot, playerBanner);
                if (hero != null && hero.Clan == Clan.PlayerClan)
                {
                    RemoveCompanionAction.ApplyByFire(Clan.PlayerClan, hero);
                }

                // Whatever of the added items still lies in the inventory goes; what the hero wore left with him. Only after
                // parking: before that the rows belong to the campaign.
                if (parkedBanners != null)
                {
                    foreach (string id in new[] { FuryId, RageId, WrathId, ChargeId, SwordId })
                    {
                        int left = CountOf(roster, Item(id));
                        if (left > 0)
                        {
                            roster.AddToCounts(Item(id), -left);
                        }
                    }
                }

                foreach (KeyValuePair<Hero, CompanionProfile> entry in originalProfiles)
                {
                    if (entry.Value != null)
                    {
                        behavior.SetProfile(entry.Key, entry.Value);
                    }
                    else
                    {
                        behavior.RemoveProfile(entry.Key);
                    }
                }

                if (parkedGear != null)
                {
                    CompanionFixture.UnparkGear(roster, parkedGear);
                }
            }

            // Checked before the parked banners go back: here only scenario banners could be left.
            bool bannersGone = new[] { FuryId, RageId, WrathId, ChargeId }.All(id => CountOf(roster, Item(id)) == 0);
            ctx.Check("cleanup.no-banners", bannersGone, "no scenario banner left in the inventory", bannersGone ? "ok" : "a banner is left");
            bool restored = parkedGear != null && CompanionFixture.ParkedRestored(roster, parkedGear);
            ctx.Check("cleanup.inventory", restored, "parked rows restored and own items removed",
                parkedGear == null ? "nothing parked" : restored ? "ok" : "counts differ (" + CompanionFixture.CountGearRows(roster) + " gear rows, " + parkedGear.Count + " parked)");
            if (parkedBanners != null)
            {
                CompanionFixture.UnparkGear(roster, parkedBanners);
                bool bannersBack = parkedBanners.All(p => CountOf(roster, p.Key.Item) == p.Value);
                ctx.Check("cleanup.banners-restored", bannersBack, "banners that were in the inventory before are back",
                    bannersBack ? "ok" : "counts differ: " + CompanionFixture.DescribeParked(parkedBanners));
            }

            if (hero != null)
            {
                bool gone = hero.Clan != Clan.PlayerClan && !behavior.ManagedHeroes().Contains(hero);
                ctx.Check("cleanup.companion-removed", gone, "the hired companion is no longer in the clan or managed", gone ? "ok" : "still there");
            }
        }

        /// <summary>Removes every banner row (not gear for ParkGear); put back with UnparkGear.</summary>
        private static List<KeyValuePair<EquipmentElement, int>> ParkBanners(ItemRoster roster)
        {
            var parked = new List<KeyValuePair<EquipmentElement, int>>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item != null && row.EquipmentElement.Item.IsBannerItem)
                {
                    parked.Add(new KeyValuePair<EquipmentElement, int>(row.EquipmentElement, row.Amount));
                }
            }

            foreach (KeyValuePair<EquipmentElement, int> entry in parked)
            {
                roster.AddToCounts(entry.Key, -entry.Value);
            }

            return parked;
        }

        private static bool HasCaptainEstimate(string line)
        {
            return new[] { CaptainEstimate.LikelyYes, CaptainEstimate.LikelyNo, CaptainEstimate.UnknownOrderOfBattle }
                .Any(estimate => line.Contains("captain of Infantry: " + estimate));
        }

        private static void SetRole(CompanionSuiteBehavior behavior, Hero hero, CombatArchetype role, AutomationLevel equip)
        {
            CompanionProfile profile = behavior.GetProfile(hero);
            profile.DefaultsApplied = true;
            profile.SetManualArchetype(role);
            profile.EquipAutomation = equip;
            behavior.SetProfile(hero, profile);
        }

        private static void Give(ItemRoster roster, string id, int count)
        {
            roster.AddToCounts(Item(id), count);
        }

        private static ItemObject Item(string id)
        {
            return MBObjectManager.Instance.GetObject<ItemObject>(id);
        }

        private static string Effect(string id)
        {
            BannerView view = ItemViewMapper.ToBannerView(Item(id));
            return view == null ? "(none)" : view.EffectId;
        }

        private static int Level(string id)
        {
            BannerView view = ItemViewMapper.ToBannerView(Item(id));
            return view == null ? 0 : view.Level;
        }

        private static string Slot(Hero hero)
        {
            ItemObject item = hero.BattleEquipment.GetEquipmentFromSlot(EquipmentIndex.ExtraWeaponSlot).Item;
            return item == null ? "(empty)" : item.StringId;
        }

        /// <summary>First log line containing <paramref name="marker"/>, or null.</summary>
        private static string Line(string log, string marker)
        {
            return log == null ? null : log.Split('\n').FirstOrDefault(l => l.Contains(marker));
        }

        private static int CountOf(ItemRoster roster, ItemObject item)
        {
            int total = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement row = roster.GetElementCopyAtIndex(i);
                if (row.EquipmentElement.Item == item)
                {
                    total += row.Amount;
                }
            }

            return total;
        }
    }
}
