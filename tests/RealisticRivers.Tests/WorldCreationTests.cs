using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The mod's choices on the game's world creation screen.</summary>
    public class WorldCreationTests
    {
        private static WorldRiverSettings With(RiversConfig config, params (string Code, string Value)[] choices)
        {
            WorldRiverSettings settings = WorldRiverSettings.FromConfig(config);
            WorldCreationChoices.Apply(settings, code => choices.FirstOrDefault(choice => choice.Code == code).Value);
            return settings;
        }

        [Fact]
        public void ChoicesLeftAloneKeepTheSettingsFile()
        {
            var config = new RiversConfig { OwnTerrain = true, RiverMinDrainageKm2 = 1.3, VolcanoAmount = 0.7, CarveRivers = false };
            foreach (string value in new[] { null, "file", "something newer" })
            {
                WorldRiverSettings settings = With(config, (WorldCreationChoices.Land, value), (WorldCreationChoices.Amount, value), (WorldCreationChoices.Volcanoes, value));
                Assert.True(settings.OwnTerrain);
                Assert.False(settings.CarveRivers);
                Assert.Equal(1.3, settings.MinDrainageKm2);
                Assert.Equal(0.7, settings.VolcanoAmount);
            }
        }

        [Fact]
        public void ChoicesWinOverTheSettingsFile()
        {
            var config = new RiversConfig { OwnTerrain = false, CarveRivers = false, VolcanoAmount = 3 };
            WorldRiverSettings settings = With(config, (WorldCreationChoices.Land, "own"), (WorldCreationChoices.Amount, "many"), (WorldCreationChoices.Volcanoes, "none"));
            Assert.True(settings.OwnTerrain);
            Assert.True(settings.CarveRivers);
            Assert.True(settings.MinDrainageKm2 < new RiversConfig().RiverMinDrainageKm2);
            Assert.Equal(0, settings.VolcanoAmount);
            Assert.False(With(config, (WorldCreationChoices.Amount, "none")).CarveRivers);
        }

        [Fact]
        public void EveryChoiceHasItsText()
        {
            string resources = Path.Combine(Path.GetDirectoryName(Here()), "..", "..", "resources");
            JObject screen = JObject.Parse(File.ReadAllText(Path.Combine(resources, "worldconfig.json")));
            JObject text = JObject.Parse(File.ReadAllText(Path.Combine(resources, "assets", "game", "lang", "worldconfig-en.json")));

            // The game reads the list of play styles of every mod with such a file and stops on a missing one.
            Assert.NotNull(screen["playStyles"]);
            var expected = new List<string>();
            foreach (JToken setting in screen["worldConfigAttributes"])
            {
                string code = (string)setting["code"];
                expected.Add($"worldattribute-{code}");
                expected.Add($"worldattribute-{code}-desc");
                expected.AddRange(setting["names"].Select(name => $"worldconfig-{code}-{name}"));
                Assert.Contains((string)setting["default"], setting["values"].Select(value => (string)value));
                Assert.Equal(setting["values"].Count(), setting["names"].Count());
            }

            Assert.Equal(new[] { WorldCreationChoices.Land, WorldCreationChoices.Amount, WorldCreationChoices.Volcanoes }, screen["worldConfigAttributes"].Select(setting => (string)setting["code"]));
            Assert.Equal(expected.OrderBy(key => key, StringComparer.Ordinal), text.Properties().Select(property => property.Name).OrderBy(key => key, StringComparer.Ordinal));
        }

        private static string Here([CallerFilePath] string path = null)
        {
            return path;
        }
    }
}
