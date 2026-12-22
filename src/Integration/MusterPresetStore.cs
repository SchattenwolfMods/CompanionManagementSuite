using System;
using System.Collections.Generic;
using System.IO;
using Path = System.IO.Path;
using System.Text;
using CompanionSuite.Diagnostics;
using CompanionSuite.Muster;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CompanionSuite.Integration
{
    /// <summary>
    /// Reads and writes the muster presets file (D13) in the Bannerlord <c>Configs</c> folder, so presets
    /// outlive single saves. <see cref="Load"/> filters unknown troops for display only; writes edit the raw text. No method throws; failures are logged and reported through the return value.
    /// </summary>
    public sealed class MusterPresetStore
    {
        public const string FileName = "MusterPresets.txt";

        private readonly ITroopTree _tree;
        private readonly string _pathOverride;

        /// <param name="tree">Used to drop troop ids that no longer exist (e.g. a removed mod).</param>
        /// <param name="pathOverride">Full file path; null resolves the game's Configs folder.</param>
        public MusterPresetStore(ITroopTree tree, string pathOverride = null)
        {
            _tree = tree;
            _pathOverride = pathOverride;
        }

        /// <summary>The stored presets with unknown troop ids removed; empty when the file is missing or unreadable.</summary>
        public IReadOnlyList<MusterPreset> Load()
        {
            try
            {
                string path = ResolvePath();
                if (!File.Exists(path))
                {
                    return new List<MusterPreset>();
                }

                string text = File.ReadAllText(path, Encoding.UTF8);
                Func<string, bool> known = _tree == null ? (Func<string, bool>)null : id => _tree.Get(id) != null;
                MusterPresetParseResult result = MusterPresetFormat.Parse(text, known);
                if (result.RejectedLines > 0)
                {
                    SuiteLog.Warn("muster presets: skipped " + result.RejectedLines + " malformed line(s) in " + path);
                }

                return result.Presets;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster presets load", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
                return new List<MusterPreset>();
            }
        }

        /// <summary>
        /// Adds the preset or replaces the one with the same name. Edits the raw file text, so other presets,
        /// troop ids of mods that are not loaded and malformed lines survive unchanged. False on failure, and for a
        /// shares preset without any weight (its line would be rejected when read back).
        /// </summary>
        public bool Upsert(MusterPreset preset)
        {
            if (preset == null || string.IsNullOrWhiteSpace(preset.Name)
                || (preset.Shares != null && preset.Shares.IsEmpty))
            {
                return false;
            }

            string text;
            return TryReadRaw(out text) && WriteText(MusterPresetFile.Upsert(text, preset));
        }

        /// <summary>Removes the preset with that name (raw text edit, see <see cref="Upsert"/>). False when it does not exist or saving failed.</summary>
        public bool Delete(string name)
        {
            string text;
            string result;
            return TryReadRaw(out text) && MusterPresetFile.Delete(text, name, out result) && WriteText(result);
        }

        /// <summary>The file text, empty when the file does not exist. False when it exists but cannot be read (never overwrite then).</summary>
        private bool TryReadRaw(out string text)
        {
            text = string.Empty;
            try
            {
                string path = ResolvePath();
                if (File.Exists(path))
                {
                    text = File.ReadAllText(path, Encoding.UTF8);
                }

                return true;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster presets read", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
                return false;
            }
        }

        private bool WriteText(string content)
        {
            string temp = null;
            try
            {
                string path = ResolvePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                temp = path + ".tmp";
                File.WriteAllText(temp, content, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }

                return true;
            }
            catch (Exception ex)
            {
                SuiteLog.Error("muster presets save", ex);
                SuiteLog.Count("muster", ProofOutcome.Failed);
                TryDelete(temp);
                return false;
            }
        }

        private string ResolvePath()
        {
            if (!string.IsNullOrEmpty(_pathOverride))
            {
                return _pathOverride;
            }

            // O6: the game's own Configs folder (PlatformFileType.User, "Configs") resolved to a real directory.
            try
            {
                string full = new PlatformFilePath(EngineFilePaths.ConfigsPath, FileName).FileFullPath;
                if (!string.IsNullOrEmpty(full))
                {
                    return full;
                }
            }
            catch (Exception ex)
            {
                SuiteLog.Warn("muster presets: game Configs path unavailable (" + ex.GetType().Name + "), using Documents");
            }

            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(documents, "Mount and Blade II Bannerlord", "Configs", "CompanionSuite", FileName);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (path != null && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // Best effort: a stale temp file is overwritten by the next save.
            }
        }
    }
}
