using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CompanionSuite.Equip;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>
    /// Keeps the keyed texts (<c>{=CMS_...}English</c>, underscore form) in the source and in the prefabs in step
    /// with the German language file. Engine-free: it only reads files. The older keys without an underscore
    /// are converted to this form too: every keyed text in the source is covered.
    /// </summary>
    public class LocalizationKeysTests
    {
        private const string DeFolder = "ModuleData/Languages/DE";
        private const string DeStrings = "CompanionSuite_strings_de.xml";

        // A key and its English text up to the closing quote of the literal (or XML attribute).
        private static readonly Regex Keyed = new Regex("\\{=(CMS_[A-Za-z0-9_]+)\\}((?:[^\"\\\\\\r\\n]|\\\\.)*)", RegexOptions.Compiled);
        private static readonly Regex Variable = new Regex("\\{([A-Z][A-Z0-9_]*)\\}", RegexOptions.Compiled);

        private sealed class CodeText
        {
            public string Id;
            public string English;
            public string File;
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "src", "CompanionSuite.csproj")))
                {
                    return dir;
                }

                dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }

            Assert.Fail("Repo root (the folder holding src/CompanionSuite.csproj) not found above " + AppContext.BaseDirectory);
            return null;
        }

        private static IEnumerable<string> ScannedFiles()
        {
            string root = RepoRoot();
            string sep = Path.DirectorySeparatorChar.ToString();
            IEnumerable<string> code = Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep));
            IEnumerable<string> prefabs = Directory.Exists(Path.Combine(root, "GUI"))
                ? Directory.GetFiles(Path.Combine(root, "GUI"), "*.xml", SearchOption.AllDirectories)
                : new string[0];
            return code.Concat(prefabs).OrderBy(f => f, StringComparer.Ordinal);
        }

        private static List<CodeText> CodeTexts()
        {
            var result = new List<CodeText>();
            foreach (string file in ScannedFiles())
            {
                foreach (string line in File.ReadAllLines(file))
                {
                    foreach (Match m in Keyed.Matches(line))
                    {
                        result.Add(new CodeText { Id = m.Groups[1].Value, English = m.Groups[2].Value, File = file });
                    }
                }
            }

            return result;
        }

        private static List<(string Id, string Text)> GermanStrings()
        {
            string path = Path.Combine(RepoRoot(), DeFolder.Replace('/', Path.DirectorySeparatorChar), DeStrings);
            Assert.True(File.Exists(path), "German string file missing: " + path);
            return XDocument.Load(path).Descendants("string")
                .Select(e => ((string)e.Attribute("id") ?? string.Empty, (string)e.Attribute("text") ?? string.Empty))
                .ToList();
        }

        private static HashSet<string> Vars(string text)
        {
            return new HashSet<string>(Variable.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value));
        }

        [Fact]
        public void CodeHasKeyedTexts()
        {
            Assert.True(CodeTexts().Count > 20, "expected the Muster window texts; the scan found too few keyed texts");
        }

        [Fact]
        public void NoKeyWithoutUnderscoreForm()
        {
            var old = new Regex("\\{=CMS[A-Za-z0-9]", RegexOptions.Compiled);
            string[] files = ScannedFiles().Where(f => File.ReadAllLines(f).Any(l => old.IsMatch(l))).ToArray();
            Assert.True(files.Length == 0, "keys not in the {=CMS_<Area>_<Key>} form in: " + string.Join(", ", files));
        }

        [Fact]
        public void EveryKeyHasAGermanEntry()
        {
            var german = new HashSet<string>(GermanStrings().Select(s => s.Id));
            string[] missing = CodeTexts().Select(c => c.Id).Distinct().Where(id => !german.Contains(id)).OrderBy(i => i).ToArray();
            Assert.True(missing.Length == 0, "keys without German text: " + string.Join(", ", missing));
        }

        [Theory]
        [InlineData("CMS_Detail_HintRoleMount")]
        [InlineData("CMS_Detail_ResRoleHorseOut")]
        [InlineData("CMS_Detail_ResRoleHorseIn")]
        public void RoleMountKeysExistInEnglishAndGerman(string id)
        {
            Assert.Contains(CodeTexts(), c => c.Id == id && c.English.Length > 0);
            Assert.Contains(GermanStrings(), s => s.Id == id && s.Text.Length > 0);
        }

        [Fact]
        public void EveryBannerEffectKindHasItsOwnTextInEnglishAndGerman()
        {
            var german = GermanStrings().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Text);
            BannerEffectKind[] kinds = Enum.GetValues(typeof(BannerEffectKind)).Cast<BannerEffectKind>()
                .Where(k => k != BannerEffectKind.Unknown).ToArray();
            Assert.Equal(13, kinds.Length);
            var texts = new List<string>();
            foreach (BannerEffectKind kind in kinds)
            {
                string key = BannerRule.TextKeyOf(kind);
                string english = BannerTexts.EffectTemplateOf(kind);
                Assert.StartsWith("{=" + key + "}", english);
                Assert.Contains("{PERCENT}%", english);
                Assert.True(german.ContainsKey(key), "no German text for " + key);
                Assert.Contains("{PERCENT}%", german[key]);
                texts.Add(german[key]);
            }

            Assert.Equal(13, texts.Distinct().Count());
            Assert.Null(BannerTexts.EffectTemplateOf(BannerEffectKind.Unknown));
        }

        [Theory]
        [InlineData(0.15f, "15")]
        [InlineData(-0.1f, "10")]
        [InlineData(0.075f, "7.5")]
        public void BannerPercentIsUnsignedWithoutTrailingZeros(float bonus, string expected)
        {
            Assert.Equal(expected, BannerTexts.PercentOf(bonus, System.Globalization.CultureInfo.InvariantCulture));
        }

        [Fact]
        public void NoOrphanOrDuplicateGermanEntries()
        {
            var strings = GermanStrings();
            var used = new HashSet<string>(CodeTexts().Select(c => c.Id));
            string[] orphans = strings.Select(s => s.Id).Where(id => !used.Contains(id)).OrderBy(i => i).ToArray();
            Assert.True(orphans.Length == 0, "German ids not used in the code: " + string.Join(", ", orphans));

            string[] dupes = strings.GroupBy(s => s.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            Assert.True(dupes.Length == 0, "duplicate German ids: " + string.Join(", ", dupes));
        }

        [Fact]
        public void OneKeyHasOneEnglishText()
        {
            string[] clashes = CodeTexts().GroupBy(c => c.Id)
                .Where(g => g.Select(c => c.English).Distinct().Count() > 1)
                .Select(g => g.Key).ToArray();
            Assert.True(clashes.Length == 0, "keys with different English texts: " + string.Join(", ", clashes));
        }

        [Fact]
        public void GermanTextKeepsTheVariablesOfTheEnglishText()
        {
            var german = GermanStrings().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Text);
            var bad = new List<string>();
            foreach (CodeText c in CodeTexts().GroupBy(c => c.Id).Select(g => g.First()))
            {
                string de;
                if (german.TryGetValue(c.Id, out de) && !Vars(c.English).SetEquals(Vars(de)))
                {
                    bad.Add(c.Id + " (en: " + string.Join(",", Vars(c.English)) + " / de: " + string.Join(",", Vars(de)) + ")");
                }
            }

            Assert.True(bad.Count == 0, "variable sets differ: " + string.Join("; ", bad));
        }

        [Fact]
        public void LanguageDataListsTheStringFile()
        {
            string folder = Path.Combine(RepoRoot(), DeFolder.Replace('/', Path.DirectorySeparatorChar));
            XDocument data = XDocument.Load(Path.Combine(folder, "language_data.xml"));
            Assert.Equal("Deutsch", (string)data.Root.Attribute("id"));
            string[] listed = data.Root.Elements("LanguageFile").Select(e => (string)e.Attribute("xml_path")).ToArray();
            Assert.Contains("DE/" + DeStrings, listed);

            foreach (var s in GermanStrings())
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Text), "empty German text for " + s.Id);
            }
        }
    }
}
