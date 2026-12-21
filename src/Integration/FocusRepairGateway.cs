using System;
using System.Collections.Generic;
using System.Reflection;
using CompanionSuite.Core;
using CompanionSuite.Diagnostics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// T-0692 save repair, engine part. Before the fix the suite booked focus and attributes through
    /// objects of an earlier game, which left the points on a second dictionary key (same StringId, not the
    /// registered object) that the game never reads. This removes those keys from the player-clan heroes and
    /// gives the points back as unspent points. The decision is <see cref="OrphanKeyRepair"/>; any doubt
    /// skips the hero (or the whole repair) and changes nothing.
    /// </summary>
    public static class FocusRepairGateway
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>Runs the repair once; writes one summary line, plus one line per orphan or skip.</summary>
        public static void Run()
        {
            if (!TryResolveFields(out FieldInfo focusField, out FieldInfo attributeField))
            {
                return;
            }

            // Own skill ids and the attributes they map to, from the live game objects.
            var skillIds = new HashSet<string>();
            var attributeIds = new HashSet<string>();
            foreach (string id in HeroStatsAdapter.KnownSkillIds())
            {
                SkillObject skill = HeroStatsAdapter.SkillFor(id);
                if (skill == null)
                {
                    continue;
                }

                // Game guard: a mod that replaced a vanilla skill object means we cannot judge keys safely.
                if (!ReferenceEquals(MBObjectManager.Instance.GetObject<SkillObject>(skill.StringId), skill))
                {
                    SuiteLog.Warn("focus repair: skipped - skill '" + skill.StringId + "' is not the vanilla object");
                    return;
                }

                skillIds.Add(skill.StringId);
                if (skill.Attributes != null)
                {
                    foreach (CharacterAttribute attribute in skill.Attributes)
                    {
                        attributeIds.Add(attribute.StringId);
                    }
                }
            }

            int checkedHeroes = 0;
            int repairedHeroes = 0;
            int focusRefunded = 0;
            int attributeRefunded = 0;
            foreach (Hero hero in PlayerClanHeroes())
            {
                checkedHeroes++;
                string name = hero.Name.ToString();
                try
                {
                    int focus;
                    int attributes;
                    if (RepairHero(hero, name, focusField, attributeField, skillIds, attributeIds, out focus, out attributes))
                    {
                        repairedHeroes++;
                        focusRefunded += focus;
                        attributeRefunded += attributes;
                    }
                }
                catch (Exception ex)
                {
                    SuiteLog.Warn("focus repair: " + name + " skipped - " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            SuiteLog.Notice("focus repair: " + checkedHeroes + " heroes checked, " + repairedHeroes + " repaired, "
                + focusRefunded + " focus + " + attributeRefunded + " attribute points refunded");
        }

        private static bool RepairHero(
            Hero hero,
            string name,
            FieldInfo focusField,
            FieldInfo attributeField,
            ISet<string> skillIds,
            ISet<string> attributeIds,
            out int focusRefund,
            out int attributeRefund)
        {
            focusRefund = 0;
            attributeRefund = 0;

            HeroDeveloper developer = hero.HeroDeveloper;
            Dictionary<SkillObject, int> focusDict = DictionaryOf<SkillObject>(developer != null ? focusField.GetValue(developer) : null);
            Dictionary<CharacterAttribute, int> attributeDict = DictionaryOf<CharacterAttribute>(attributeField.GetValue(hero));
            if (focusDict == null || attributeDict == null)
            {
                SuiteLog.Warn("focus repair: " + name + " skipped - focus or attribute dictionary not readable");
                return false;
            }

            MBObjectManager manager = MBObjectManager.Instance;
            OrphanKeyPlan<SkillObject> focusPlan = OrphanKeyRepair.Plan(
                focusDict, k => k.StringId, id => manager.GetObject<SkillObject>(id), skillIds);
            OrphanKeyPlan<CharacterAttribute> attributePlan = OrphanKeyRepair.Plan(
                attributeDict, k => k.StringId, id => manager.GetObject<CharacterAttribute>(id), attributeIds);

            string reason = focusPlan.SkipReason ?? attributePlan.SkipReason;
            if (reason != null)
            {
                SuiteLog.Warn("focus repair: " + name + " skipped - " + reason);
                return false;
            }

            if (focusPlan.Orphans.Count == 0 && attributePlan.Orphans.Count == 0)
            {
                return false;
            }

            foreach (OrphanEntry<SkillObject> orphan in focusPlan.Orphans)
            {
                focusDict.Remove(orphan.Key);
                SuiteLog.Notice("focus repair: " + name + " " + orphan.Id + " +" + orphan.Value + " refunded (orphan key)");
            }

            foreach (OrphanEntry<CharacterAttribute> orphan in attributePlan.Orphans)
            {
                attributeDict.Remove(orphan.Key);
                SuiteLog.Notice("attribute repair: " + name + " " + orphan.Id + " +" + orphan.Value + " refunded (orphan key)");
            }

            developer.UnspentFocusPoints += focusPlan.Refund;
            developer.UnspentAttributePoints += attributePlan.Refund;
            focusRefund = focusPlan.Refund;
            attributeRefund = attributePlan.Refund;
            return true;
        }

        /// <summary>Resolves the two private fields once; a missing or differently typed one skips the whole repair.</summary>
        private static bool TryResolveFields(out FieldInfo focusField, out FieldInfo attributeField)
        {
            focusField = typeof(HeroDeveloper).GetField("_newFocuses", Instance);
            attributeField = typeof(Hero).GetField("_characterAttributes", Instance);
            if (focusField == null || FindDictionaryField(focusField.FieldType, typeof(SkillObject)) == null)
            {
                SuiteLog.Warn("focus repair: skipped - HeroDeveloper._newFocuses not found or not a property owner of skills");
                return false;
            }

            if (attributeField == null || FindDictionaryField(attributeField.FieldType, typeof(CharacterAttribute)) == null)
            {
                SuiteLog.Warn("focus repair: skipped - Hero._characterAttributes not found or not a property owner of attributes");
                return false;
            }

            return true;
        }

        private static FieldInfo FindDictionaryField(Type ownerType, Type keyType)
        {
            for (Type t = ownerType; t != null; t = t.BaseType)
            {
                FieldInfo field = t.GetField("_attributes", Instance | BindingFlags.DeclaredOnly);
                if (field != null && field.FieldType == typeof(Dictionary<,>).MakeGenericType(keyType, typeof(int)))
                {
                    return field;
                }
            }

            return null;
        }

        private static Dictionary<TKey, int> DictionaryOf<TKey>(object owner)
        {
            if (owner == null)
            {
                return null;
            }

            FieldInfo field = FindDictionaryField(owner.GetType(), typeof(TKey));
            return field != null ? field.GetValue(owner) as Dictionary<TKey, int> : null;
        }

        /// <summary>Alive, adult heroes of the player clan except the main hero.</summary>
        private static IEnumerable<Hero> PlayerClanHeroes()
        {
            Clan clan = Clan.PlayerClan;
            if (clan == null)
            {
                yield break;
            }

            var seen = new HashSet<Hero>();
            foreach (Hero hero in clan.Heroes)
            {
                if (IsInScope(hero) && seen.Add(hero))
                {
                    yield return hero;
                }
            }

            foreach (Hero hero in clan.Companions)
            {
                if (IsInScope(hero) && seen.Add(hero))
                {
                    yield return hero;
                }
            }
        }

        private static bool IsInScope(Hero hero)
        {
            return hero != null && hero.IsAlive && !hero.IsChild && hero != Hero.MainHero;
        }
    }
}
