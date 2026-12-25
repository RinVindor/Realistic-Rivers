using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class LightFloodTests
    {
        private const int Brightness = 11;

        private static Dictionary<(int X, int Y, int Z), int> Light(IReadOnlyList<(int X, int Y, int Z)> sources, LightFlood.Absorption absorption)
        {
            var lit = new Dictionary<(int X, int Y, int Z), int>();
            new LightFlood().Run(sources, Brightness, absorption, (x, y, z, level) => lit.Add((x, y, z), level));
            return lit;
        }

        [Fact]
        public void LightInOpenSpaceFallsByOneABlock()
        {
            Dictionary<(int X, int Y, int Z), int> lit = Light(new[] { (100, 11, 100) }, (_, _, _) => 0);
            Assert.All(lit, block => Assert.Equal(Brightness - Math.Abs(block.Key.X - 100) - Math.Abs(block.Key.Y - 11) - Math.Abs(block.Key.Z - 100), block.Value));
            Assert.Equal(1, lit[(100 + Brightness - 1, 11, 100)]);
            Assert.False(lit.ContainsKey((100 + Brightness, 11, 100)));
        }

        [Fact]
        public void ManySourcesTogetherGiveTheStrongestLightOfEachAlone()
        {
            // A cave: random walls that let no light through, a floor below which there is nothing.
            var random = new Random(5);
            var walls = new HashSet<(int X, int Y, int Z)>();
            for (int i = 0; i < 6000; i++)
            {
                walls.Add((random.Next(40), random.Next(8, 25), random.Next(40)));
            }

            LightFlood.Absorption absorption = (x, y, z) => y < 8 ? LightFlood.Nothing : walls.Contains((x, y, z)) ? 32 : (x + z) % 7 == 0 ? 2 : 0;
            var sources = Enumerable.Range(0, 120).Select(_ => (X: random.Next(8, 32), Y: 11, Z: random.Next(8, 32))).ToList();
            sources.AddRange(sources.Take(40).ToList());
            var expected = new Dictionary<(int X, int Y, int Z), int>();
            foreach ((int X, int Y, int Z) source in sources)
            {
                foreach (KeyValuePair<(int X, int Y, int Z), int> block in Light(new[] { source }, absorption))
                {
                    expected[block.Key] = Math.Max(block.Value, expected.GetValueOrDefault(block.Key));
                }
            }

            Assert.Equal(expected.OrderBy(block => block.Key), Light(sources, absorption).OrderBy(block => block.Key));
        }
    }
}
