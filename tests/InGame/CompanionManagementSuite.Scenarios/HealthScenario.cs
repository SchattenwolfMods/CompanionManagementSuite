using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Text;
using CompanionSuite.Diagnostics;
using CompanionSuite.Integration;
using CompanionSuite.Persistence;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TestRig.Harness.Logic;

namespace CompanionManagementSuite.Scenarios
{
    /// <summary>
    /// Health check: every campaign behavior and GameModel that CompanionSuiteSubModule registers
    /// is live in a running campaign. Game time stays stopped, there are no Days steps.
    /// </summary>
    public sealed class HealthScenario : IScenario
    {
        private const string ErrorMarker = "ERROR ";

        // focus repair: H heroes checked, R repaired, S skipped, F focus + A attribute points refunded[ (skipped - reason)]
        private static readonly Regex SummaryPattern = new Regex(
            @"focus repair: (\d+) heroes checked, (\d+) repaired, (\d+) skipped, (\d+) focus \+ (\d+) attribute points refunded( \(skipped - .*\))?",
            RegexOptions.CultureInvariant);

        // State from the first (pre-soak) call, kept for the second one on the same instance.
        private bool _baselineTaken;
        private string _logPath;
        private long _baselineLength;

        public string Id => "companionsuite.health";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            CheckBehavior<CompanionSuiteBehavior>(ctx);
            CheckBehavior<AutoBuildBehavior>(ctx);

            // The mod's model derives from DefaultEquipmentSelectionModel and does not wrap a
            // previously registered model, so it replaces the slot. Another mod may legitimately
            // chain on top of it, so the check is "is" (type or subclass), not exact type equality.
            // A model from a mod that replaces the slot without chaining still fails it, which is
            // exactly the conflict this check should expose.
            EquipmentSelectionModel active = Campaign.Current.Models.EquipmentSelectionModel;
            string activeName = active == null ? "null" : active.GetType().FullName;
            ctx.Check("model.equipment-selection", active is RoleAwareEquipmentSelectionModel,
                "Models.EquipmentSelectionModel is " + typeof(RoleAwareEquipmentSelectionModel).FullName,
                activeName);

            // The harness calls a health scenario twice on this instance: before the soak and after
            // it. The first call is told apart by the missing baseline, not by Day == 0.
            if (!_baselineTaken)
            {
                CheckSkillReads(ctx);
                TakeLogBaseline(ctx);
            }
            else
            {
                CheckLogSinceBaseline(ctx);
            }

            yield break;
        }

        private void TakeLogBaseline(IScenarioContext ctx)
        {
            _logPath = SuiteLog.LogPath;
            _baselineLength = GetLength(_logPath);
            _baselineTaken = true;
            ctx.Log("mod log baseline: " + (_logPath ?? "(log not open)") + " at " + _baselineLength + " bytes (day " + ctx.Day + ")");
        }

        private void CheckLogSinceBaseline(IScenarioContext ctx)
        {
            if (_logPath == null || !File.Exists(_logPath))
            {
                ctx.Log("mod log check skipped: no mod log file (path " + (_logPath ?? "unknown") + ")");
                return;
            }

            string appended;
            try
            {
                appended = ReadFrom(_logPath, _baselineLength);
            }
            catch (IOException ex)
            {
                ctx.Check("log.no-errors", false, "mod log readable", ex.Message);
                return;
            }

            // SuiteLog.Error writes "ERROR <context>: ..." (after the section indent); Warn writes
            // "WARN  ..." and is deliberately not counted. A stack trace line never starts with "ERROR ".
            var errors = new List<string>();
            foreach (string line in appended.Split('\n'))
            {
                if (line.TrimStart().StartsWith(ErrorMarker, StringComparison.Ordinal))
                {
                    errors.Add(line.Trim());
                }
            }

            ctx.Check("log.no-errors", errors.Count == 0,
                "no '" + ErrorMarker.Trim() + "' lines in the " + appended.Length + " chars appended since day-0 baseline",
                errors.Count == 0 ? "none" : errors.Count + ", first: " + errors[0]);

            CheckSessionStart(ctx);
            CheckSkillReadLine(ctx);
            CheckFocusRepairLine(ctx);
            CheckRepairRoundtrip(ctx);
        }

        /// <summary>
        /// T-0692: what the suite reads for skills and focus (through <see cref="HeroStatsAdapter"/>, the path
        /// every pass uses) equals the game's own values read with the CURRENT game's registered skill
        /// objects, for every player-clan hero. A static cache of an earlier save's skills reads 0 here.
        /// </summary>
        private static void CheckSkillReads(IScenarioContext ctx)
        {
            var heroes = new HashSet<Hero>();
            if (Clan.PlayerClan != null)
            {
                heroes.UnionWith(Clan.PlayerClan.Heroes.Where(h => h.IsAlive));
                heroes.UnionWith(Clan.PlayerClan.Companions.Where(h => h.IsAlive));
            }

            int stale = 0, skillMismatch = 0, focusMismatch = 0, compared = 0;
            string firstSkill = null, firstFocus = null;
            foreach (string id in HeroStatsAdapter.KnownSkillIds())
            {
                SkillObject current = Game.Current.ObjectManager.GetObject<SkillObject>(id);
                SkillObject used = HeroStatsAdapter.SkillFor(id);
                if (!ReferenceEquals(current, used))
                {
                    stale++;
                }

                foreach (Hero hero in heroes)
                {
                    compared++;
                    int suite = new HeroStatsAdapter(hero).GetSkill(id);
                    int game = current != null ? hero.GetSkillValue(current) : -1;
                    if (suite != game)
                    {
                        skillMismatch++;
                        firstSkill = firstSkill ?? hero.StringId + " " + id + " suite " + suite + " game " + game;
                    }

                    if (hero.HeroDeveloper != null && used != null && current != null)
                    {
                        int suiteFocus = hero.HeroDeveloper.GetFocus(used);
                        int gameFocus = hero.HeroDeveloper.GetFocus(current);
                        if (suiteFocus != gameFocus)
                        {
                            focusMismatch++;
                            firstFocus = firstFocus ?? hero.StringId + " " + id + " suite " + suiteFocus + " game " + gameFocus;
                        }
                    }
                }
            }

            ctx.Log("skill read check: " + heroes.Count + " player-clan hero(es), " + compared + " hero-skill pair(s)");
            ctx.Check("skills.current-objects", stale == 0,
                "every skill the suite resolves is the current game's registered SkillObject", stale + " stale");
            ctx.Check("skills.read-match", heroes.Count > 0 && skillMismatch == 0,
                "suite skill reads == hero.GetSkillValue(current skill) for every player-clan hero",
                heroes.Count == 0 ? "no player-clan hero" : skillMismatch == 0 ? "0 mismatches" : skillMismatch + " mismatches, first: " + firstSkill);
            ctx.Check("focus.read-match", heroes.Count > 0 && focusMismatch == 0,
                "suite focus reads == HeroDeveloper.GetFocus(current skill) for every player-clan hero",
                heroes.Count == 0 ? "no player-clan hero" : focusMismatch == 0 ? "0 mismatches" : focusMismatch + " mismatches, first: " + firstFocus);
        }

        /// <summary>T-0692: the load-time "skills read:" line is written exactly once since the load, with no all-zero hero.</summary>
        private void CheckSkillReadLine(IScenarioContext ctx)
        {
            string whole;
            try
            {
                whole = ReadFrom(_logPath, 0);
            }
            catch (IOException ex)
            {
                ctx.Check("skills.read-line", false, "mod log readable", ex.Message);
                return;
            }

            int from = whole.LastIndexOf("=== Game initialization finished ===", StringComparison.Ordinal);
            string[] lines = (from >= 0 ? whole.Substring(from) : whole).Split('\n')
                .Where(l => l.Contains("skills read: ")).ToArray();
            bool clean = lines.Length == 1 && lines[0].Contains(" 0 heroes all-zero");
            ctx.Check("skills.read-line", clean,
                "exactly 1 'skills read:' line since the load, reporting 0 heroes all-zero",
                lines.Length == 1 ? (clean ? "1 line, 0 all-zero" : lines[0].Trim()) : lines.Length + " line(s)");
        }

        /// <summary>T-0692: the load-time "focus repair:" summary line is written exactly once since the load and refunds nothing on a fresh campaign.</summary>
        private void CheckFocusRepairLine(IScenarioContext ctx)
        {
            string whole;
            try
            {
                whole = ReadFrom(_logPath, 0);
            }
            catch (IOException ex)
            {
                ctx.Check("skills.repair-line", false, "mod log readable", ex.Message);
                return;
            }

            int from = whole.LastIndexOf("=== Game initialization finished ===", StringComparison.Ordinal);
            string[] since = (from >= 0 ? whole.Substring(from) : whole).Split('\n')
                .Where(l => l.Contains("focus repair: ")).ToArray();
            string[] lines = since.Where(l => l.Contains(" heroes checked, ")).ToArray();
            // Per-hero and global skip lines read "focus repair: <who> skipped - ..."; the summary line has no " skipped - " before its "(".
            string[] skipLines = since.Where(l => l.Contains(" skipped - ") && !l.Contains(" heroes checked, ")).ToArray();

            Match m = lines.Length == 1 ? SummaryPattern.Match(lines[0]) : null;
            bool parsed = m != null && m.Success;
            int checkedHeroes = parsed ? int.Parse(m.Groups[1].Value) : -1;
            int skipped = parsed ? int.Parse(m.Groups[3].Value) : -1;
            int focus = parsed ? int.Parse(m.Groups[4].Value) : -1;
            int attributes = parsed ? int.Parse(m.Groups[5].Value) : -1;
            bool globalSkip = parsed && m.Groups[6].Success;

            // The rig loads a fresh campaign without companions, so 0 heroes checked is expected here; the round trip
            // below proves a real hero is checked and not skipped.
            bool clean = parsed && !globalSkip && skipLines.Length == 0 && skipped == 0 && focus == 0 && attributes == 0;
            string detail = lines.Length != 1 ? lines.Length + " line(s)"
                : !parsed ? "unparsable: " + lines[0].Trim()
                : clean ? "1 line, " + checkedHeroes + " checked, 0 skipped, 0 refunded"
                : lines[0].Trim() + (skipLines.Length > 0 ? " | skip line: " + skipLines[0].Trim() : string.Empty);
            ctx.Check("skills.repair-line", clean,
                "exactly 1 'focus repair:' summary line since the load: 0 skipped (no skip line), no global skip, 0 points refunded (a fresh campaign has nothing to repair)",
                detail);
        }

        /// <summary>
        /// T-0692 W2: the repair works end to end on the live engine objects. An unregistered SkillObject with the
        /// id of a registered skill (as left behind by an earlier game) is put into a companion's focus dictionary;
        /// the repair must remove it, refund its points as unspent focus and leave the live focus alone.
        /// </summary>
        private static void CheckRepairRoundtrip(IScenarioContext ctx)
        {
            Hero hero = Clan.PlayerClan == null ? null : Clan.PlayerClan.Companions
                .FirstOrDefault(h => h != null && h != Hero.MainHero && h.IsAlive && !h.IsChild && h.HeroDeveloper != null);
            if (hero == null)
            {
                // A fresh rig campaign has no companion; hire one the way the other scenarios do (after the soak).
                hero = CompanionFixture.Hire(ctx, "R");
            }

            if (hero == null || hero.HeroDeveloper == null)
            {
                ctx.Check("skills.repair-roundtrip.refund", false, "a player-clan companion (alive, adult) exists for the round trip", "none");
                return;
            }

            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            HeroDeveloper developer = hero.HeroDeveloper;
            Dictionary<SkillObject, int> dict;
            try
            {
                object owner = typeof(HeroDeveloper).GetField("_newFocuses", any).GetValue(developer);
                FieldInfo field = null;
                for (Type t = owner.GetType(); t != null && field == null; t = t.BaseType)
                {
                    FieldInfo candidate = t.GetField("_attributes", any | BindingFlags.DeclaredOnly);
                    if (candidate != null && candidate.FieldType == typeof(Dictionary<SkillObject, int>))
                    {
                        field = candidate;
                    }
                }

                dict = (Dictionary<SkillObject, int>)field.GetValue(owner);
            }
            catch (Exception ex)
            {
                ctx.Check("skills.repair-roundtrip.refund", false, "focus dictionary of the companion is reachable by reflection", ex.GetType().Name + ": " + ex.Message);
                return;
            }

            // new SkillObject(id) only stores the StringId (MBObjectBase(string)); nothing registers it.
            var orphan = new SkillObject("Riding");
            bool unregistered = !ReferenceEquals(Game.Current.ObjectManager.GetObject<SkillObject>("Riding"), orphan);
            int unspentBefore = developer.UnspentFocusPoints;
            int liveBefore = developer.GetFocus(DefaultSkills.Riding);
            dict[orphan] = 2;

            FocusRepairGateway.RepairResult first = FocusRepairGateway.Run();
            ctx.Check("skills.repair-roundtrip.refund", unregistered && first.GlobalSkipReason == null && first.Checked > 0 && first.Skipped == 0
                    && first.FocusRefunded == 2 && first.Repaired == 1,
                "repair of one orphan key (value 2): heroes checked > 0, 0 skipped, 1 hero repaired, 2 focus points refunded",
                "unregistered " + unregistered + ", checked " + first.Checked + ", repaired " + first.Repaired + ", skipped " + first.Skipped + ", focus " + first.FocusRefunded
                + (first.GlobalSkipReason != null ? ", global skip: " + first.GlobalSkipReason : string.Empty));
            ctx.Check("skills.repair-roundtrip.key-removed", !dict.ContainsKey(orphan), "the orphan key is gone from the dictionary", dict.ContainsKey(orphan) ? "still there" : "removed");
            ctx.Check("skills.repair-roundtrip.unspent", developer.UnspentFocusPoints == unspentBefore + 2,
                "UnspentFocusPoints rose by 2", unspentBefore + " -> " + developer.UnspentFocusPoints);
            ctx.Check("skills.repair-roundtrip.live-focus", developer.GetFocus(DefaultSkills.Riding) == liveBefore,
                "the live focus of Riding is unchanged", liveBefore + " -> " + developer.GetFocus(DefaultSkills.Riding));

            FocusRepairGateway.RepairResult second = FocusRepairGateway.Run();
            ctx.Check("skills.repair-roundtrip.idempotent", second.FocusRefunded == 0 && second.Repaired == 0,
                "a second run refunds nothing", "repaired " + second.Repaired + ", focus " + second.FocusRefunded);
        }

        /// <summary>
        /// S1: since this session was loaded, the session-start round ran exactly once and wrote its proof
        /// line and its chat decision line (also written when the clan has no companion). Reads the whole
        /// log from the last "Game initialization finished" section, because the round runs on the first
        /// map tick, before the day-0 baseline.
        /// </summary>
        private void CheckSessionStart(IScenarioContext ctx)
        {
            if (!SuiteLog.ProofLogging || _logPath == null || !File.Exists(_logPath))
            {
                ctx.Log("session-start check skipped: " + (!SuiteLog.ProofLogging
                    ? "proof logging (VerboseLog) is off, the proof lines are not written"
                    : "no mod log file (path " + (_logPath ?? "unknown") + ")"));
                return;
            }

            string whole;
            try
            {
                whole = ReadFrom(_logPath, 0);
            }
            catch (IOException ex)
            {
                ctx.Check("session-start.log-readable", false, "mod log readable", ex.Message);
                return;
            }

            int from = whole.LastIndexOf("=== Game initialization finished ===", StringComparison.Ordinal);
            string[] lines = (from >= 0 ? whole.Substring(from) : whole).Split('\n');
            int rounds = lines.Count(l => l.Contains("session-start round:"));
            int chats = lines.Count(l => l.Contains("session-chat clan:"));
            int sections = lines.Count(l => l.Contains("=== Session start ==="));
            ctx.Check("session-start.round-once", rounds == 1 && sections == 1,
                "exactly 1 'session-start round:' line and 1 Session start section since the load",
                rounds + " line(s), " + sections + " section(s)");
            ctx.Check("session-start.chat-decision-once", chats == 1,
                "exactly 1 'session-chat clan:' line since the load", chats.ToString());
        }

        private static long GetLength(string path)
        {
            return path != null && File.Exists(path) ? new FileInfo(path).Length : 0;
        }

        /// <summary>Reads only the bytes appended after <paramref name="offset"/>; the game keeps writing, hence ReadWrite sharing.</summary>
        private static string ReadFrom(string path, long offset)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                // A shorter file than the baseline means the log was recreated; read it all.
                stream.Seek(offset <= stream.Length ? offset : 0, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static void CheckBehavior<T>(IScenarioContext ctx) where T : class, ICampaignBehavior
        {
            T behavior = Campaign.Current.GetCampaignBehavior<T>();
            ctx.Check("behavior." + typeof(T).Name, behavior != null,
                typeof(T).FullName + " registered", behavior != null ? "ok" : "null");
        }
    }
}
