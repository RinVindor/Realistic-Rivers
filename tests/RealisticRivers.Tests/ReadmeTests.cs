using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The README lists every setting and command, and the change log starts with the mod's version.</summary>
    public class ReadmeTests
    {
        [Fact]
        public void EverySettingIsListed()
        {
            string readme = Read("README.md");
            IEnumerable<string> settings = typeof(RiversConfig).GetProperties().Select(p => p.Name).Where(name => name != nameof(RiversConfig.ConfigVersion));
            Assert.Equal(string.Empty, string.Join(", ", settings.Where(name => !readme.Contains($"| `{name}` |"))));
        }

        [Fact]
        public void EveryCommandWithAFixedNameIsListed()
        {
            string readme = Read("README.md");
            string commands = Read("src", "Commands", "RiversCommands.cs");
            List<string> names = Regex.Matches(commands, "BeginSubCommand\\(\"(\\w+)\"\\)").Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(names);
            Assert.Equal(string.Empty, string.Join(", ", names.Where(name => !readme.Contains("`/realisticrivers " + name))));
        }

        [Fact]
        public void TheChangeLogStartsWithThisVersion()
        {
            string version = Regex.Match(Read("resources", "modinfo.json"), "\"version\": \"([^\"]+)\"").Groups[1].Value;
            Assert.StartsWith($"# Changelog\n\n## {version}\n", Read("CHANGELOG.md").Replace("\r\n", "\n"));
        }

        private static string Read(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(new[] { Root() }.Concat(parts).ToArray()));
        }

        /// <summary>The repository's folder, from where this file was compiled.</summary>
        private static string Root([CallerFilePath] string here = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", ".."));
        }
    }
}
