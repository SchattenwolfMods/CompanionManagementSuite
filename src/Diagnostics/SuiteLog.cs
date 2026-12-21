using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CompanionSuite.Diagnostics
{
    /// <summary>
    /// Writes a play-session log to a file so a playtest can be reviewed afterwards instead of being
    /// narrated live. The log is a proof log: it records what shows a feature works (decisions, results
    /// as before -> after, clicks, skips with their reason, daily summaries) - one line per real event,
    /// deduplicated, no filler. The raw per-candidate detail is a separate Debug trace, off by default.
    ///
    /// The file stays open with shared read access and flushes on every line, so it can be tailed while
    /// the game runs and survives a crash mid-pass.
    /// </summary>
    public static class SuiteLog
    {
        private const string FileName = "companion-suite.log";
        private const string PreviousFileName = "companion-suite.prev.log";

        /// <summary>Size cap of the log file; at the cap it rolls to the previous-file name and continues.</summary>
        public const long DefaultMaxBytes = 10L * 1024 * 1024;

        // Main-thread use is assumed: the quiet buffer and indent are global, not per thread.
        private static readonly object Gate = new object();
        private static RollingLogFile _file;
        private static int _indent;
        private static readonly QuietBuffer Quiet = new QuietBuffer(WriteToFile);
        private static readonly ProofCounters Counters = new ProofCounters();
        private static readonly SkipDedupe Skips = new SkipDedupe();
        private static string _quietTitle;
        private static int _skipsInPass;
        private static bool _settingsBlockWritten;

        public static string LogPath { get; private set; }

        /// <summary>
        /// Proof logging (MCM "Proof logging", ON by default): decisions, results, clicks, skip lines and
        /// pass sections are written. When off, only the header, warnings, errors and daily summaries are.
        /// </summary>
        public static bool ProofLogging { get; set; } = true;

        /// <summary>
        /// Debug trace (MCM "Debug trace", OFF by default): per-candidate tables, rejected alternatives
        /// and similar detail, plus every pass even when nothing changed. Independent of proof logging.
        /// </summary>
        public static bool DebugTrace { get; set; }

        /// <summary>
        /// Supplies the current in-game day (injected by the integration layer) for skip lines written
        /// by passes that have no day of their own. Null = day 0.
        /// </summary>
        public static Func<int> DayProvider { get; set; }

        public static bool IsEnabled
        {
            get { return _file != null; }
        }

        /// <summary>
        /// Open the log for this game session, rotating the previous run's file aside so the newest
        /// session is always the one in companion-suite.log. Writes the session header (version, build
        /// commit, loaded module ids); the MCM values follow with <see cref="WriteSettingsBlock"/> as soon
        /// as MCM can be read.
        /// </summary>
        public static void Start(string moduleVersion, string commit, IList<string> modules)
        {
            string directory;
            try
            {
                directory = ResolveDirectory();
                Directory.CreateDirectory(directory);
            }
            catch (Exception)
            {
                return; // Logging must never take the game down.
            }

            StartAt(directory, DefaultMaxBytes, moduleVersion, commit, modules);
        }

        internal static void StartAt(string directory, long maxBytes, string moduleVersion, string commit, IList<string> modules)
        {
            lock (Gate)
            {
                if (_file != null)
                {
                    return;
                }

                try
                {
                    string path = Path.Combine(directory, FileName);
                    string previous = Path.Combine(directory, PreviousFileName);
                    RotatePrevious(path, previous);

                    _file = new RollingLogFile(path, previous, maxBytes);
                    LogPath = path;
                    _indent = 0;
                    Quiet.Reset();
                    Counters.Flush("discarded");
                    Skips.Reset();
                    _quietTitle = null;
                    _skipsInPass = 0;
                    _settingsBlockWritten = false;

                    foreach (string line in ProofFormat.SessionHeader(
                        moduleVersion, commit, Now("yyyy-MM-dd HH:mm:ss"), FileName, modules))
                    {
                        WriteRaw(line);
                    }
                }
                catch (Exception)
                {
                    // Logging must never take the game down; if the file cannot be opened we stay silent.
                    _file = null;
                    LogPath = null;
                }
            }
        }

        /// <summary>
        /// The "all MCM values" block of the session header, written once per session at the first
        /// moment MCM can be read (it is not loaded yet when the log opens). Later calls do nothing.
        /// </summary>
        public static void WriteSettingsBlock(IList<KeyValuePair<string, string>> settings)
        {
            lock (Gate)
            {
                if (_file == null || _settingsBlockWritten)
                {
                    return;
                }

                _settingsBlockWritten = true;
                foreach (string line in ProofFormat.SettingsBlock(settings))
                {
                    WriteRaw(line);
                }
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                if (_file == null)
                {
                    return;
                }

                try
                {
                    Quiet.Reset();
                    WriteSummaries("session");
                    WriteRaw("--- log closed " + Now("yyyy-MM-dd HH:mm:ss") + " ---");
                    _file.Dispose();
                }
                catch (Exception)
                {
                    // Nothing useful to do while shutting down.
                }
                finally
                {
                    _file = null;
                }
            }
        }

        /// <summary>A titled block, e.g. one equip pass. Everything until <see cref="EndSection"/> is indented.</summary>
        public static void Section(string title)
        {
            lock (Gate)
            {
                if (_file == null)
                {
                    return;
                }

                if (ProofLogging)
                {
                    WriteRaw(string.Empty);
                    WriteRaw("[" + Timestamp() + "] === " + title + " ===");
                }

                _indent++;
            }
        }

        /// <summary>
        /// A section for an automatic pass that usually does nothing: everything written until the
        /// returned scope is disposed is held back and only emitted if the pass was marked changed or
        /// logged a warning or error, or Debug trace is on. A pass that is dropped leaves one
        /// deduplicated skip line instead of silence. With <paramref name="quiet"/> false it is a plain
        /// <see cref="Section"/>. Sections nest; inner ones join the outermost.
        /// </summary>
        public static PassScope Pass(string title, bool quiet)
        {
            if (quiet)
            {
                BeginQuietSection(title);
                return new PassScope(EndQuietSection);
            }

            Section(title);
            return new PassScope((changed, summary) => EndSection(summary));
        }

        /// <summary>Forces the open quiet section to be emitted, e.g. for Suggest previews that must reach the player.</summary>
        public static void Keep()
        {
            lock (Gate)
            {
                Quiet.Keep();
            }
        }

        private static void BeginQuietSection(string title)
        {
            lock (Gate)
            {
                if (Quiet.Depth == 0)
                {
                    _quietTitle = title;
                    _skipsInPass = 0;
                }

                Quiet.Begin(DebugTrace);
                Section(title);
            }
        }

        private static void EndQuietSection(bool changed, string summary)
        {
            lock (Gate)
            {
                if (Quiet.Depth == 0)
                {
                    return; // unbalanced End: ignore, leave indentation alone
                }

                EndSection(summary);
                if (Quiet.End(changed) == QuietEnd.Dropped && _skipsInPass == 0)
                {
                    // The pass logged no skip of its own: say it ran and why nothing happened.
                    Skip(_quietTitle, string.Empty, summary);
                }
            }
        }

        public static void EndSection(string summary = null)
        {
            lock (Gate)
            {
                if (_file == null)
                {
                    return;
                }

                if (!string.IsNullOrEmpty(summary) && ProofLogging)
                {
                    Write("-> " + summary);
                }

                if (_indent > 0)
                {
                    _indent--;
                }
            }
        }

        /// <summary>A proof line (only written while proof logging is on).</summary>
        public static void Line(string text)
        {
            lock (Gate)
            {
                if (ProofLogging)
                {
                    Write(text);
                }
            }
        }

        /// <summary>A line that is written whatever the switches say (e.g. the MCM change line).</summary>
        public static void Notice(string text)
        {
            lock (Gate)
            {
                Write(text);
            }
        }

        public static void Kv(string key, object value)
        {
            lock (Gate)
            {
                if (ProofLogging)
                {
                    Write(key.PadRight(22) + ": " + (value ?? "(null)"));
                }
            }
        }

        /// <summary>A nested detail line (before -> after etc.), one level deeper than the current block. Proof logging only.</summary>
        public static void Detail(string text)
        {
            lock (Gate)
            {
                if (ProofLogging)
                {
                    WriteNested(text);
                }
            }
        }

        /// <summary>A nested detail line that is only written when <see cref="DebugTrace"/> is on, whatever proof logging says.</summary>
        public static void Trace(string text)
        {
            if (!DebugTrace)
            {
                return;
            }

            lock (Gate)
            {
                WriteNested(text);
            }
        }

        public static void Warn(string text)
        {
            lock (Gate)
            {
                Quiet.Keep();
                Write("WARN  " + text);
            }
        }

        /// <summary>
        /// Record an exception with its context. Callers wrap their passes so a fault shows up here
        /// rather than as an unexplained crash during play.
        /// </summary>
        public static void Error(string context, Exception ex)
        {
            lock (Gate)
            {
                Quiet.Keep();
                Quiet.Flush(); // crash context: the lines before the fault go out with it
                Write("ERROR " + LogSanitizer.Clean(context) + ": "
                    + (ex != null ? ex.GetType().Name + " - " + LogSanitizer.Clean(ex.Message) : "(no exception)"));
                if (ex != null && ex.StackTrace != null)
                {
                    _indent++;
                    foreach (string line in ex.StackTrace.Split('\n'))
                    {
                        Write(LogSanitizer.Clean(line.TrimEnd()));
                    }

                    _indent--;
                }
            }
        }

        // --- Proof API ---------------------------------------------------------

        /// <summary>
        /// A feature decision: tag, who, key inputs, the decision, and the result as before -> after.
        /// Part of the pass it is written in (held back with a quiet pass that changes nothing).
        /// </summary>
        public static void Decision(string tag, string who, string inputs, string decision, string before, string after)
        {
            Line(ProofFormat.Decision(tag, who, inputs, decision, before, after));
        }

        /// <summary>
        /// A pass that did nothing for one hero. Always counted as skipped; the line "skip feature who:
        /// reason" is written only when the reason for (feature, who) differs from the last one written
        /// (a steady state shows up as counts only), and never inside a held-back pass buffer, so it
        /// survives when the pass is dropped.
        /// </summary>
        public static void Skip(string feature, string who, string reason)
        {
            lock (Gate)
            {
                Counters.Count(feature, ProofOutcome.Skipped);
                _skipsInPass++;
                if (_file != null && ProofLogging && Skips.ShouldLog(feature, who, reason))
                {
                    WriteToFile(ProofFormat.Skip(feature, who, reason));
                }
            }
        }

        /// <summary>
        /// A reason line for a slot that stays empty: deduped like <see cref="Skip"/> and written only with proof logging,
        /// but not counted, so it neither inflates the skip counters nor hides the "pass ran, nothing happened" line.
        /// </summary>
        public static void SkipReason(string feature, string who, string reason)
        {
            lock (Gate)
            {
                if (_file != null && ProofLogging && Skips.ShouldLog(feature, who, reason))
                {
                    WriteToFile(ProofFormat.Skip(feature, who, reason));
                }
            }
        }

        /// <summary>Forgets the last skip reasons, so a freshly loaded campaign logs its skips again.</summary>
        public static void ResetSkips()
        {
            lock (Gate)
            {
                Skips.Reset();
            }
        }

        /// <summary>Count one outcome for the feature's daily summary line.</summary>
        public static void Count(string feature, ProofOutcome outcome)
        {
            lock (Gate)
            {
                Counters.Count(feature, outcome);
            }
        }

        /// <summary>One summary line per feature with counts since the last flush, then reset. Written whatever the switches say.</summary>
        public static void FlushSummaries()
        {
            lock (Gate)
            {
                WriteSummaries("daily");
            }
        }

        /// <summary>UI event: a button or entry was clicked.</summary>
        public static void UiClick(string surface, string button)
        {
            Line(ProofFormat.UiClick(surface, button));
        }

        /// <summary>UI event: a window or panel opened or closed.</summary>
        public static void UiWindow(string surface, bool opened)
        {
            Line(ProofFormat.UiWindow(surface, opened));
        }

        /// <summary>UI event: what a click or action led to.</summary>
        public static void UiResult(string surface, string action, string result)
        {
            Line(ProofFormat.UiResult(surface, action, result));
        }

        private static void WriteSummaries(string scope)
        {
            foreach (string line in Counters.Flush(scope))
            {
                WriteToFile(line);
            }
        }

        private static void WriteNested(string text)
        {
            _indent++;
            Write(text);
            _indent--;
        }

        private static void Write(string text)
        {
            if (_file == null)
            {
                return;
            }

            WriteRaw(new string(' ', _indent * 2) + text);
        }

        private static void WriteRaw(string text)
        {
            Quiet.Write(text);
        }

        private static void WriteToFile(string text)
        {
            if (_file == null)
            {
                return;
            }

            try
            {
                _file.WriteLine(text);
            }
            catch (Exception)
            {
                // A failing log write must not disturb the game.
            }
        }

        private static string Timestamp()
        {
            return Now("HH:mm:ss");
        }

        private static string Now(string format)
        {
            return DateTime.Now.ToString(format, CultureInfo.InvariantCulture);
        }

        private static void RotatePrevious(string path, string previous)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                if (File.Exists(previous))
                {
                    File.Delete(previous);
                }

                File.Move(path, previous);
            }
            catch (Exception)
            {
                // If rotation fails the new file simply overwrites the old one.
            }
        }

        /// <summary>
        /// Prefer the game's own user folder under Documents so the log sits where a player would look
        /// for it; fall back to Documents itself if that folder is not present.
        /// </summary>
        private static string ResolveDirectory()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string gameFolder = Path.Combine(documents, "Mount and Blade II Bannerlord");
            string baseFolder = Directory.Exists(gameFolder) ? gameFolder : documents;
            return Path.Combine(baseFolder, "CompanionManagementSuite");
        }
    }
}
