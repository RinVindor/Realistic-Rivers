using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Fault scarps, cuestas and escarpments: where they stand, how they raise a tile, and how their faces are drawn together.</summary>
    public class ScarpTests
    {
        private const int N = 320;
        private const int Cell = 64;

        private static Scarps Make(int seed)
        {
            var plates = new Plates(seed, 1);
            var continents = new Continents(plates, seed, 0.6, 1, null);
            return new Scarps(seed, plates, continents, new Bedrock(plates, continents, seed));
        }

        private static string Name(Scarps.Scarp s) => $"{s.Kind} {s.X:R} {s.Z:R} {s.Height:R}";

        [Fact]
        public void WorldsLockedEarlierHaveNoScarps()
        {
            var old = new WorldRiverSettings { Version = 53 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.Escarpments);
            var fresh = new WorldRiverSettings();
            WorldRiverSettings.Migrate(fresh);
            Assert.True(fresh.Escarpments);
        }

        [Fact]
        public void EveryKindStandsAndTheOrderAskedDoesNotMatter()
        {
            List<Scarps.Scarp> all = Make(4242).Near(512000, 512000, 60000);
            foreach (Scarps.Kind kind in new[] { Scarps.Kind.Fault, Scarps.Kind.Cuesta, Scarps.Kind.Escarpment })
            {
                Assert.Contains(all, s => s.Kind == kind);
            }

            Scarps shuffled = Make(4242);
            shuffled.Near(540000, 480000, 9000);
            shuffled.Shift(500000, 530000);
            Assert.Equal(all.Select(Name), shuffled.Near(512000, 512000, 60000).Select(Name));
        }

        [Theory]
        [InlineData(Scarps.Kind.Fault)]
        [InlineData(Scarps.Kind.Cuesta)]
        public void DrawingAFaceTogetherKeepsTheLandInOrder(Scarps.Kind kind)
        {
            double previous = Scarps.Drawn(-Scarps.ShiftReach, 20, kind);
            Assert.Equal(-Scarps.ShiftReach, previous, 6);
            for (double s = -Scarps.ShiftReach + 0.5; s <= Scarps.ShiftReach; s += 0.5)
            {
                double read = Scarps.Drawn(s, 20, kind);
                Assert.True(read > previous && read - previous < 40, $"read {previous} then {read} at {s}");
                previous = read;
            }

            Assert.Equal(Scarps.ShiftReach, previous, 6);
        }

        [Fact]
        public void ShiftLeavesLandAwayFromFacesAlone()
        {
            Scarps scarps = Make(4242);
            Scarps.Scarp scarp = scarps.Near(512000, 512000, 60000).First();
            (double x, double z) = scarp.At(0, 0.5 * Scarps.ShiftReach);
            Assert.NotEqual((x, z), scarps.Shift(x, z));
            int still = 0;
            for (int i = 0; i < 2000; i++)
            {
                double px = 480000 + 31.7 * i;
                double pz = 505000 + 11.3 * i;
                if (scarps.At(px, pz).Scarp == null)
                {
                    still++;
                    Assert.Equal((px, pz), scarps.Shift(px, pz));
                }
            }

            Assert.True(still > 1000);
        }

        [Fact]
        public void AScarpRaisesItsHighSideAndLeavesGapsForStreams()
        {
            // A plain falling towards the scarp's low side, with one stream crossing the face at its middle.
            Scarps scarps = Make(4242);
            Scarps.Scarp scarp = scarps.Near(512000, 512000, 60000).First(s => s.Kind == Scarps.Kind.Fault);
            double originX = scarp.X - N / 2 * Cell;
            double originZ = scarp.Z - N / 2 * Cell;
            var heights = new float[N * N];
            var outlet = new bool[N * N];
            for (int i = 0; i < heights.Length; i++)
            {
                int x = i % N;
                int z = i / N;
                (double along, double across) = scarp.Place(originX + x * Cell, originZ + z * Cell);
                heights[i] = (float)(20 + 0.0005 * across + 0.002 * Math.Min(Math.Abs(along), 1500));
                outlet[i] = x == 0 || z == 0 || x == N - 1 || z == N - 1;
            }

            float[] before = (float[])heights.Clone();
            float[] rock = Enumerable.Repeat(1f, heights.Length).ToArray();
            bool[] clear = scarps.Raise(N, originX, originZ, Cell, heights, outlet, new bool[heights.Length], rock);

            float Rise(double along, double across)
            {
                (double x, double z) = scarp.At(along, across);
                int i = (int)Math.Round((z - originZ) / Cell) * N + (int)Math.Round((x - originX) / Cell);
                Assert.True(clear[i]);
                return heights[i] - before[i];
            }

            Assert.Equal(0, Rise(1200, -200));
            Assert.True(Rise(1200, 150) > 2, $"lip rose {Rise(1200, 150)}");
            Assert.True(Rise(0, 150) < 0.5 * Rise(1200, 150), "the stream's gap closed");
            Assert.All(rock, k => Assert.InRange(k, Scarps.CapErodibility - 1e-3f, 1f));
            Assert.Contains(rock, k => k < 0.5f);
        }

        [Fact]
        public void FacesStandSteepInTheBuiltLand()
        {
            const int seed = 4242;
            var plates = new Plates(seed, 1);
            var continents = new Continents(plates, seed, 0.6, 1, null);
            var bedrock = new Bedrock(plates, continents, seed);
            LandscapeWorld.SeaMask sea = (originX, originZ, step, size) =>
            {
                var result = new bool[size * size];
                for (int i = 0; i < result.Length; i++)
                {
                    result[i] = continents.SeaValueAt(originX + (double)(i % size) * step, originZ + (double)(i / size) * step) > Continents.OpenSeaValue;
                }

                return result;
            };
            LandscapeWorld Build(Scarps scarps) => new LandscapeWorld(seed, 1, sea, new LandOptions { Pace = 6, WidePace = 6, OceanCoasts = true, ValleyFloors = true, Sediment = true, Lakes = true, DeepWater = true, LakeBowls = true }, continents, bedrock, scarps: scarps);

            LandscapeWorld world = Build(new Scarps(seed, plates, continents, bedrock));
            LandscapeWorld plain = Build(null);
            Scarps.Scarp scarp = world.Scarps.Near(516434, 511706, 500).First();
            double drop = 0;
            double before = 0;
            for (int k = -5; k <= 5; k++)
            {
                double along = k * 0.1 * scarp.HalfLength;
                (double footX, double footZ) = world.OnScarp(scarp, along, -scarp.FaceHalf - 2);
                (double lipX, double lipZ) = world.OnScarp(scarp, along, scarp.FaceHalf + 2);
                Assert.InRange(world.ScarpAt(lipX, lipZ).Across, scarp.FaceHalf + 1, scarp.FaceHalf + 3);
                drop += world.At(lipX, lipZ).Ground - world.At(footX, footZ).Ground;
                before += plain.At(lipX, lipZ).Ground - plain.At(footX, footZ).Ground;
            }

            Assert.True(drop > 33, $"mean face {drop / 11:0.0} simulated blocks");
            Assert.True(drop > 5 * Math.Abs(before), $"without the scarp {before / 11:0.0}");
        }
    }
}
