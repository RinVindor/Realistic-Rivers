using System;
using System.Collections.Generic;
using System.Linq;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Lakes above sea level: dug into the land, and rivers planned through them at their level.</summary>
    public class RaisedLakeTests
    {
        private const int NoLake = WaterProfile.NoLake;

        [Fact]
        public void RiverThroughALakeKeepsItsLevelAndLeavesOverTheOutlet()
        {
            // A valley falling to a lake whose floor lies at 120 and surface at 130; the outlet rim stands at 132, then
            // the land falls away again.
            int[] ground = { 150, 145, 140, 135, 131, 124, 120, 120, 122, 126, 132, 128, 124, 120 };
            int[] lake = { NoLake, NoLake, NoLake, NoLake, NoLake, 130, 130, 130, 130, 130, NoLake, NoLake, NoLake, NoLake };
            int[] depths = Enumerable.Repeat(2, ground.Length).ToArray();

            WaterProfile.Compute(ground, depths, 100, lake, out int[] water, out _);

            for (int i = 5; i <= 9; i++)
            {
                Assert.Equal(130, water[i]);
            }

            // Upstream never below the lake, the outlet leaves at the lake's level, and downstream it falls again.
            Assert.All(water.Take(5), w => Assert.True(w >= 130));
            Assert.Equal(130, water[10]);
            Assert.True(water[13] < 130);
            for (int i = 1; i < water.Length; i++)
            {
                Assert.True(water[i] <= water[i - 1]);
            }

            // Without the lake the river follows the floor and cuts the outlet down to it, draining the lake.
            WaterProfile.Compute(ground, depths, 100, out int[] blind, out _);
            Assert.True(blind[10] < 125);
        }

        /// <summary>A valley running down along x into a sea at the low end, with side slopes and a little roughness.</summary>
        private static float[] Valley(int n, out bool[] outlet, double fall = 0.5)
        {
            var heights = new float[n * n];
            outlet = new bool[n * n];
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    outlet[i] = x == 0;
                    heights[i] = outlet[i] ? -5 : (float)(2 + fall * x + 1.5 * Math.Abs(z - n / 2) + 0.3 * ValueNoise.Sample(7, x * 64, z * 64, 300));
                }
            }

            return heights;
        }

        [Fact]
        public void DugBasinsHoldLakesAboveSeaInsideTheOwnedArea()
        {
            const int n = 96;
            float[] heights = Valley(n, out bool[] outlet);
            float[] before = (float[])heights.Clone();
            float[] ice = new float[n * n];
            Array.Fill(ice, 10f);

            int dug = Lakes.Dig(n, 0, 0, 64, heights, outlet, ice, 4242, 16, 80);
            FlowRouting.Route(n, n, heights, outlet, false, null, out float[] filled, out _, out _);

            Assert.True(dug > 0);
            int lakeCells = 0;
            for (int i = 0; i < n * n; i++)
            {
                int x = i % n;
                int z = i / n;
                if (heights[i] != before[i])
                {
                    Assert.InRange(x, 16, 79);
                    Assert.InRange(z, 16, 79);
                    Assert.True(heights[i] < before[i]);
                    Assert.True(heights[i] >= Lakes.MinFloor);
                }

                if (filled[i] > heights[i] + LandscapeWorld.LakeDepth)
                {
                    lakeCells++;
                    Assert.True(filled[i] >= Lakes.MinLevel);
                }
            }

            Assert.True(lakeCells >= 3);

            // The same land gives the same lakes.
            float[] again = Valley(n, out _);
            Lakes.Dig(n, 0, 0, 64, again, outlet, ice, 4242, 16, 80);
            Assert.Equal(heights, again);
        }
    
        [Fact]
        public void RoundLakesKeepTheirMiddleAndLoseTheirCorners()
        {
            const int n = 64;
            const int side = 24;
            const int first = 20;
            var basin = new List<int>();
            var inBasin = new int[n * n];
            for (int z = first; z < first + side; z++)
            {
                for (int x = first; x < first + side; x++)
                {
                    basin.Add(z * n + x);
                    inBasin[z * n + x] = 1;
                }
            }

            // On open ground the corners are left standing and the middle is dug in full, whatever the noise does.
            var heights = new float[n * n];
            var edge = new Lakes.Edge(4242, 0, 0);
            float[] share = edge.Shallows(n, basin, heights, 10, inBasin, 1);
            foreach (int corner in new[] { 0, side - 1, side * (side - 1), side * side - 1 })
            {
                Assert.InRange(share[corner], 0, 0.35);
            }

            Assert.Equal(1, share[side / 2 * side + side / 2], 3);

            // Between banks that hold the water the shore follows the land, so everything is dug.
            for (int i = 0; i < heights.Length; i++)
            {
                heights[i] = inBasin[i] == 1 ? 0 : 20;
            }

            Assert.All(edge.Shallows(n, basin, heights, 10, inBasin, 1), s => Assert.Equal(1, s, 3));
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirLakes()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 64 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.RoundLakes);
            Assert.True(old.FullerRivers);
            Assert.True(new RealisticRivers.Planner.WorldRiverSettings().RoundLakes);
        }

        [Fact]
        public void DeepLakesAreDeeperForAboutTheSameShore()
        {
            const int n = 96;
            float[] ice = new float[n * n];
            Array.Fill(ice, 10f);
            float[] plain = Valley(n, out bool[] outlet);
            float[] deep = Valley(n, out _);
            Lakes.Dig(n, 0, 0, 64, plain, outlet, ice, 4242, 16, 80);
            Lakes.Dig(n, 0, 0, 64, deep, outlet, ice, 4242, 16, 80, Lakes.DeepGain);
            FlowRouting.Route(n, n, plain, outlet, false, null, out float[] plainFilled, out _, out _);
            FlowRouting.Route(n, n, deep, outlet, false, null, out float[] deepFilled, out _, out _);

            double plainMax = 0, deepMax = 0;
            int plainCells = 0, deepCells = 0;
            for (int i = 0; i < n * n; i++)
            {
                if (plainFilled[i] > plain[i] + LandscapeWorld.LakeDepth)
                {
                    plainCells++;
                    plainMax = Math.Max(plainMax, plainFilled[i] - plain[i]);
                }

                if (deepFilled[i] > deep[i] + LandscapeWorld.LakeDepth)
                {
                    deepCells++;
                    deepMax = Math.Max(deepMax, deepFilled[i] - deep[i]);
                }
            }

            Assert.True(deepMax > 1.25 * plainMax, $"deepest {deepMax} vs {plainMax}");
            Assert.InRange(deepCells, plainCells, 2 * plainCells + 4);
        }

        [Fact]
        public void DeepBasinsSlopeDownInsteadOfLyingFlatAboveTheSea()
        {
            const int n = 96;
            float[] ice = new float[n * n];
            Array.Fill(ice, 10f);
            // A gently falling valley, its lakes only a few blocks above the sea.
            float[] flat = Valley(n, out bool[] outlet, 0.2);
            float[] bowl = Valley(n, out _, 0.2);
            float[] before = Valley(n, out _, 0.2);
            Lakes.Dig(n, 0, 0, 64, flat, outlet, ice, 4242, 16, 80, Lakes.DeepGain);
            Lakes.Dig(n, 0, 0, 64, bowl, outlet, ice, 4242, 16, 80, Lakes.DeepGain, bowls: true);
            FlowRouting.Route(n, n, flat, outlet, false, null, out float[] flatFilled, out _, out _);
            FlowRouting.Route(n, n, bowl, outlet, false, null, out float[] bowlFilled, out _, out _);

            int flatFloor = 0, bowlFloor = 0, flatCells = 0, bowlCells = 0;
            for (int i = 0; i < n * n; i++)
            {
                Assert.True(bowl[i] == before[i] || bowl[i] >= Lakes.MinFloor);
                if (flatFilled[i] > flat[i] + LandscapeWorld.LakeDepth)
                {
                    flatCells++;
                    flatFloor += flat[i] <= Lakes.MinFloor + 0.01f ? 1 : 0;
                }

                if (bowlFilled[i] > bowl[i] + LandscapeWorld.LakeDepth)
                {
                    bowlCells++;
                    bowlFloor += bowl[i] <= Lakes.MinFloor + 0.01f ? 1 : 0;
                }
            }

            // The valley's lakes are deep enough to reach the floor; as bowls only their deepest points touch it, and
            // the shores stay where they were.
            Assert.True(flatFloor > 10, $"{flatFloor} of {flatCells} lake cells on the floor without bowls");
            Assert.True(bowlFloor * 4 < flatFloor, $"{bowlFloor} vs {flatFloor} cells on the floor");
            Assert.InRange(bowlCells, flatCells * 3 / 4, flatCells + 4);
        }

        [Fact]
        public void FlatLakeFloorsBecomeBowls()
        {
            // A round lake 10 blocks above the sea whose ground the land left flat at sea level, in land at 12.
            const int n = 40;
            var heights = new float[n * n];
            var filled = new float[n * n];
            for (int i = 0; i < n * n; i++)
            {
                double r = Math.Sqrt(Math.Pow(i % n - 20, 2) + Math.Pow(i / n - 20, 2));
                heights[i] = r < 15 ? 0 : 12;
                filled[i] = r < 15 ? 10 : 12;
            }

            int raised = Lakes.Bowl(n, heights, filled, LandscapeWorld.LakeDepth);

            Assert.True(raised > 100);
            int lakeCells = 0, flat = 0;
            for (int i = 0; i < n * n; i++)
            {
                if (filled[i] != 10)
                {
                    continue;
                }

                // Still lake everywhere, never above the water, and only the middle near the floor.
                Assert.True(heights[i] < 10 - LandscapeWorld.LakeDepth);
                lakeCells++;
                flat += heights[i] < 1 ? 1 : 0;
            }

            Assert.True(flat * 10 < lakeCells, $"{flat} of {lakeCells} cells within a block of the floor");

            // Deeper towards the middle along a line from the shore.
            for (int x = 6; x < 20; x++)
            {
                Assert.True(heights[20 * n + x + 1] <= heights[20 * n + x] + 1e-4f, $"x {x}");
            }

            Assert.True(heights[20 * n + 20] < 1);
        }
}
}
