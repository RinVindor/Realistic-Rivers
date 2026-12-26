using System;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Lakes near the coast are held by land that stays above the sea (<see cref="CoastalRims"/>).</summary>
    public class CoastalRimsTests
    {
        private const int N = 40;

        /// <summary>A hollow 1 block above the sea behind a ridge at column 26, 8 blocks high, with higher land on its other sides.</summary>
        private static float[] Hollow()
        {
            var heights = new float[N * N];
            for (int i = 0; i < heights.Length; i++)
            {
                int x = i % N;
                int z = i / N;
                bool walled = z < 4 || z >= N - 4 || x < 4;
                heights[i] = walled ? 20 : x < 24 ? 1 : 8 - Math.Abs(x - 26);
            }

            return heights;
        }

        /// <summary>The filled levels with the sea lowering everything from a column on by 10 blocks; the east edge is open sea.</summary>
        private static float[] Levels(float[] heights, int coast, out bool[] outlet)
        {
            var left = (float[])heights.Clone();
            outlet = new bool[heights.Length];
            for (int i = 0; i < heights.Length; i++)
            {
                outlet[i] = i % N == N - 1;
                left[i] -= i % N >= coast ? 10 : 0;
            }

            float[] rims = CoastalRims.Open(N, heights, left, outlet);
            FlowRouting.Route(N, N, rims, outlet, false, null, out float[] filled, out _, out _);
            return filled;
        }

        [Fact]
        public void ALakeBehindADrownedRidgeRunsOut()
        {
            float[] heights = Hollow();
            float[] before = (float[])heights.Clone();
            float[] filled = Levels(heights, 20, out _);
            Assert.True(filled[20 * N + 10] < heights[20 * N + 10] + LandscapeWorld.LakeDepth);
            Assert.Equal(before, heights);
        }

        [Fact]
        public void ALakeBehindADryRidgeStays()
        {
            float[] filled = Levels(Hollow(), 32, out _);
            Assert.InRange(filled[20 * N + 10], 7.9, 8.2);
        }

        [Fact]
        public void GroundTheWavesReshapeHoldsNoLake()
        {
            // The ridge is dry but its foot is in the sea: beaches and cliffs would cut through it.
            float[] filled = Levels(Hollow(), 28, out bool[] outlet);
            Assert.True(outlet[20 * N + 28 - CoastalRims.ShoreCells]);
            Assert.False(outlet[20 * N + 28 - CoastalRims.ShoreCells - 1]);
            Assert.InRange(filled[20 * N + 10], 0, 7.2);
        }

        [Fact]
        public void WorldsLockedEarlierKeepTheirLakes()
        {
            var old = new RealisticRivers.Planner.WorldRiverSettings { Version = 68 };
            RealisticRivers.Planner.WorldRiverSettings.Migrate(old);
            Assert.False(old.CoastalRims);
            Assert.True(old.RegionalLand);
            Assert.True(new RealisticRivers.Planner.WorldRiverSettings().CoastalRims);
        }
    }
}
