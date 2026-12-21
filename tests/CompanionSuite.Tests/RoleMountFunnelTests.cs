using System;
using System.IO;
using CompanionSuite.Core;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>T-0705: every player role write passes the funnel, and the MCM switch starts on.</summary>
    public class RoleMountFunnelTests
    {
        [Fact]
        public void McmSwitchDefaultsToOn()
        {
            Assert.True(RoleMountSettings.Enabled);
        }

        [Fact]
        public void OnlyTheSetupServiceWritesAPlayerRole()
        {
            string root = RepoRoot();
            string allowed = Path.Combine("src", "Integration", "LeaderSetupService.cs");
            string profile = Path.Combine("src", "Core", "CompanionProfile.cs");
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (relative.EndsWith(allowed, StringComparison.Ordinal) || relative.EndsWith(profile, StringComparison.Ordinal)
                    || relative.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || relative.StartsWith("src" + Path.DirectorySeparatorChar + "obj", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                Assert.False(text.Contains("SetManualArchetype(") || text.Contains("ResetArchetypeToAuto("), relative + " writes a role past LeaderSetupService.SetArchetype");
            }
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

            throw new InvalidOperationException("Repo root not found above " + AppContext.BaseDirectory);
        }
    }
}
