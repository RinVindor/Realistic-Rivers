using System;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The edges of river valleys in dry land, at a place where rock steps and dunes used to leave a wall 19 blocks high.</summary>
    public class DryValleyEdgeTests
    {
        private const int Seed = 141009142;
        private const double OceanBlocksPerUnit = 0.33333;

        [Fact]
        public void RockStepsAndDunesLeaveNoWallBesideARiver()
        {
            var plates = new Plates(Seed, 1, true);
            var continents = new Continents(plates, Seed, 0.6, 5, null, true, true);
            var rainfall = new Rainfall(plates, continents, Seed, 0.6, 1, true);
            var bedrock = new Bedrock(plates, continents, Seed, true);
            LandOptions options = new WorldRiverSettings().LandOptions(true, true, 1);
            var world = new LandscapeWorld(
                Seed,
                1,
                (originX, originZ, step, size) => Sea(continents, originX, originZ, step, size),
                options,
                continents,
                bedrock,
                new Glaciers((x, z) => 29, 1.5, true, true, true),
                new Aridity((x, z) => (rainfall.RainAt(x, z), 29), bedrock, Seed),
                new Scarps(Seed, plates, continents, bedrock, true));
            var dry = new DryLand(world, Seed, 1.5, height => Relief.Fit(height, true, 384, 110, options.KeenPeaks, true));

            Assert.True(HighestStep(world, dry, false) > 10);
            Assert.True(HighestStep(world, dry, true) < 2);
        }

        /// <summary>The largest difference between neighbouring columns that dry land's forms add, around the place.</summary>
        private static double HighestStep(LandscapeWorld world, DryLand dry, bool seamless)
        {
            const int Side = 80;
            const int WestEdge = 495641;
            const int NorthEdge = 523056;
            var added = new double[Side, Side];
            double highest = 0;
            for (int z = 0; z < Side; z++)
            {
                for (int x = 0; x < Side; x++)
                {
                    int blockX = WestEdge + x;
                    int blockZ = NorthEdge + z;
                    (double ground, double lake, double relief, _, _, double aboveWater) = world.ShapedWithShores(blockX, blockZ);
                    double fitted = Relief.Fit(Math.Max(ground, 0), true, 384, 110, true, true);
                    added[x, z] = dry.At(blockX, blockZ, ground, lake, relief, fitted, 0, seamless ? aboveWater : double.NaN).Height - fitted;
                    highest = Math.Max(highest, x > 0 ? Math.Abs(added[x, z] - added[x - 1, z]) : 0);
                    highest = Math.Max(highest, z > 0 ? Math.Abs(added[x, z] - added[x, z - 1]) : 0);
                }
            }

            return highest;
        }

        private static bool[] Sea(Continents continents, double originX, double originZ, int step, int size)
        {
            var sea = new bool[size * size];
            for (int i = 0; i < sea.Length; i++)
            {
                double cellX = Math.Floor((originX + (double)(i % size) * step) / 32) * 32;
                double cellZ = Math.Floor((originZ + (double)(i / size) * step) / 32) * 32;
                sea[i] = continents.SeaValueAt(cellX, cellZ) * OceanBlocksPerUnit > 6;
            }

            return sea;
        }
    }
}
