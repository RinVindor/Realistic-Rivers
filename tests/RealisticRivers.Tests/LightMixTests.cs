using System;
using System.Collections.Generic;
using RealisticRivers.Core;
using Xunit;

namespace RealisticRivers.Tests
{
    public class LightMixTests
    {
        private const int Level = 9;

        private static readonly LightFlood.Absorption Open = (_, _, _) => 0;

        private static Dictionary<(int X, int Y, int Z), byte[]> Finish(LightMix mix)
        {
            var lit = new Dictionary<(int X, int Y, int Z), byte[]>();
            mix.Finish((x, y, z, lights) => lit.Add((x, y, z), lights.ToArray()));
            return lit;
        }

        private static int Away((int X, int Y, int Z) from, (int X, int Y, int Z) to)
        {
            return Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y) + Math.Abs(from.Z - to.Z);
        }

        [Fact]
        public void OneSourceAloneFallsByOneABlock()
        {
            var mix = new LightMix();
            mix.Start(50, 20, 50, Level);
            mix.Add(50, 20, 50, new byte[] { 4, 7, Level }, (_, _, _) => true, Open);
            Dictionary<(int X, int Y, int Z), byte[]> lit = Finish(mix);
            Assert.All(lit, block => Assert.Equal(new byte[] { 4, 7, (byte)(Level - Away(block.Key, (50, 20, 50))) }, block.Value));
            Assert.Contains((50 + Level - 1, 20, 50), lit.Keys);
            Assert.DoesNotContain((50 + Level, 20, 50), lit.Keys);
        }

        [Fact]
        public void EverySourceInReachIsKeptInTheOrderTheyCame()
        {
            var mix = new LightMix();
            mix.Start(50, 20, 50, Level);
            mix.Add(52, 20, 50, new byte[] { 1, 2, Level }, (_, _, _) => true, Open);
            mix.Add(50, 20, 50, new byte[] { 3, 4, Level }, (_, _, _) => true, Open);
            Assert.Equal(new byte[] { 1, 2, Level - 1, 3, 4, Level - 1 }, Finish(mix)[(51, 20, 50)]);
        }

        [Fact]
        public void OnlyTheFirstSourcesCount()
        {
            var mix = new LightMix();
            mix.Start(50, 20, 50, Level);
            for (int hue = 0; hue < LightMix.MostSources + 5; hue++)
            {
                mix.Add(50, 20, 50, new byte[] { (byte)hue, 0, Level }, (_, _, _) => true, Open);
            }

            byte[] lights = Finish(mix)[(50, 20, 50)];
            Assert.Equal(LightMix.MostSources * LightMix.BytesPerSource, lights.Length);
            Assert.Equal(LightMix.MostSources - 1, lights[^3]);
        }

        [Fact]
        public void WallsAndTheWorldsEdgeStopLight()
        {
            var mix = new LightMix();
            mix.Start(2, 20, 50, Level);
            mix.Add(2, 20, 50, new byte[] { 1, 1, Level }, (x, _, _) => x >= 0, (x, _, _) => x == 5 ? 32 : 0);
            Dictionary<(int X, int Y, int Z), byte[]> lit = Finish(mix);
            Assert.Contains((0, 20, 50), lit.Keys);
            Assert.Contains((5, 20, 50), lit.Keys);
            Assert.DoesNotContain(lit.Keys, block => block.X < 0 || block.X > 5);
        }

        [Fact]
        public void StartingAgainLeavesNothingOfTheLightBefore()
        {
            var mix = new LightMix();
            mix.Start(50, 20, 50, LightFlood.MaxLevel);
            mix.Add(50, 20, 50, new byte[] { 9, 7, LightFlood.MaxLevel }, (_, _, _) => true, Open);
            Assert.True(Finish(mix).Count > 1024);
            mix.Start(51, 20, 50, 2);
            mix.Add(51, 20, 50, new byte[] { 1, 1, 2 }, (_, _, _) => true, Open);
            Dictionary<(int X, int Y, int Z), byte[]> lit = Finish(mix);
            Assert.Equal(7, lit.Count);
            Assert.All(lit.Values, lights => Assert.Equal(LightMix.BytesPerSource, lights.Length));
        }
    }
}
