using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>All river tiles take the direction of their rivers from one map of the way to the sea.</summary>
    public class SharedDrainageTests
    {
        private const int CoastX = 700000;

        [Fact]
        public void FlatGroundDrainsToTheOutletNearestTheSea()
        {
            const int Width = 21;
            var outlets = new bool[Width * 5];
            var costs = new float[outlets.Length];
            outlets[2 * Width] = outlets[3 * Width - 1] = true;
            costs[2 * Width] = 100;
            SeawardRouting routing = SeawardRouting.Route(new SeawardRouting.Land(Width, new float[outlets.Length], Ones(outlets.Length), 1), outlets, null, costs);
            Assert.Equal(3 * Width - 1, EndOf(routing.Receivers, 2 * Width + 1));
        }

        [Fact]
        public void WaterLeavesAHollowOverItsLowestRimAndGoesRoundHills()
        {
            // A plain with a hill in the middle of the straight way to the outlet on the right.
            const int Width = 21;
            var heights = new float[Width * Width];
            Array.Fill(heights, 5);
            for (int z = 5; z < 16; z++)
            {
                heights[z * Width + 10] = 4;
                heights[z * Width + 11] = 5;
            }

            heights[10 * Width + 5] = 0;
            var outlets = new bool[heights.Length];
            outlets[10 * Width + 20] = true;
            SeawardRouting routing = SeawardRouting.Route(new SeawardRouting.Land(Width, heights, Ones(heights.Length), 100), outlets);
            Assert.Equal(5, routing.Levels[10 * Width + 5]);
            for (int cell = 10 * Width + 9; cell != FlowRouting.NoReceiver; cell = routing.Receivers[cell])
            {
                Assert.NotEqual(4, heights[cell]);
            }
        }

        [Fact]
        public void EveryCellComesAfterItsReceiver()
        {
            const int Width = 40;
            var random = new Random(5);
            float[] heights = Enumerable.Range(0, Width * Width).Select(_ => (float)random.Next(6)).ToArray();
            bool[] lakes = heights.Select(h => h == 3).ToArray();
            var outlets = new bool[heights.Length];
            outlets[0] = true;
            SeawardRouting routing = SeawardRouting.Route(new SeawardRouting.Land(Width, heights, Ones(heights.Length), 10, lakes, 5), outlets);
            var place = new int[heights.Length];
            for (int i = 0; i < place.Length; i++)
            {
                place[routing.Order[i]] = i;
            }

            Assert.All(Enumerable.Range(1, heights.Length - 1), cell => Assert.True(place[routing.Receivers[cell]] < place[cell]));
        }

        [Theory]
        [InlineData(0f, 5)]
        [InlineData(10f, 15)]
        public void WaterTakesASomewhatHigherWayRatherThanRunUpIntoALake(float lakeRise, int end)
        {
            // Low ground with a lake above it on the left (outlet beyond) and a slightly higher rim on the right.
            float[] heights = { 0, 0, 0, 0, 0, 0, 20, 20, 5, 5, 5, 5, 24, 24, 0, 0 };
            var outlets = new bool[heights.Length];
            outlets[5] = outlets[15] = true;
            var lakes = new bool[heights.Length];
            lakes[6] = lakes[7] = true;
            SeawardRouting routing = SeawardRouting.Route(new SeawardRouting.Land(heights.Length, heights, Ones(heights.Length), 1, lakes, lakeRise), outlets);
            Assert.Equal(end, EndOf(routing.Receivers, 10));
        }

        [Fact]
        public void EveryTileOfAPlainSendsItsWaterToTheSameSea()
        {
            var ground = new Plain();
            foreach ((int x, int z) in new[] { (31, 31), (32, 32), (34, 31) })
            {
                Assert.InRange(ShareLeavingEast(RiverTilePlanner.Build(ground, Settings(true), 7, x, z, 2, CancellationToken.None)), 0.98, 1);
            }

            // Alone, the tile sends water off every edge.
            Assert.True(ShareLeavingEast(RiverTilePlanner.Build(ground, Settings(false), 7, 31, 31, 2, CancellationToken.None)) < 0.6);
        }

        [Fact]
        public void WaterFromOutsideEntersWithItsWholeBasin()
        {
            SharedDrainage.Crossings crossings = new Plain(simulated: ValleyToTheEast).FindCrossings(503808, 503808, 528384, 528384, 2, CancellationToken.None);
            Assert.All(crossings.Entries, entry => Assert.True(entry.X < 528000, $"enters at {entry.X}"));
            Assert.True(crossings.Entries.Sum(entry => entry.AreaKm2) > 500);
            Assert.Contains(crossings.Entries, entry => entry.Course.Count > 5);
        }

        [Fact]
        public void ARiverEntersAsLowAsTheValleyItCrossedButNotAsAPondBesideIt()
        {
            var course = Enumerable.Range(0, 20).Select(i => (100000.0 + i * 384, 100000.0)).ToList();
            var valley = new Plain((x, z) => x > 102000 && x < 104000 ? 180 : 200);
            var pond = new Plain((x, z) => Math.Abs(x - 103000) < 90 && Math.Abs(z - 100000) < 90 ? 170 : 200);
            Assert.Equal(180, InflowLevels.LowestValley(valley, course));
            Assert.Equal(200, InflowLevels.LowestValley(pond, course));
        }

        [Fact]
        public void WorldsLockedEarlierKeepEachTilesOwnWays()
        {
            var old = new WorldRiverSettings { Version = 70 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.SharedFlow);
            Assert.True(old.LevelShores);
            Assert.True(new WorldRiverSettings().SharedFlow);
        }

        private static double ValleyToTheEast(double x, double z)
        {
            return x < CoastX ? 10 + Math.Min(5, Math.Abs(z - 516096) / 5000) : -10;
        }

        private static WorldRiverSettings Settings(bool sharedFlow)
        {
            return new WorldRiverSettings { OwnTerrain = true, ErosionStrength = 0, CarveRivers = false, SharedFlow = sharedFlow };
        }

        private static double ShareLeavingEast(RiverTile tile)
        {
            PlanningGrid grid = tile.Grid;
            int count = grid.Width * grid.Height;
            return Enumerable.Range(0, count).Count(cell => EndOf(grid.Receivers, cell) % grid.Width == grid.Width - 1) / (double)count;
        }

        private static int EndOf(int[] receivers, int cell)
        {
            while (receivers[cell] != FlowRouting.NoReceiver)
            {
                cell = receivers[cell];
            }

            return cell;
        }

        private static float[] Ones(int count)
        {
            var ones = new float[count];
            Array.Fill(ones, 1);
            return ones;
        }

        /// <summary>A plain without end, 10 blocks above a sea far to its east, unless given other heights.</summary>
        private sealed class Plain : IGround, IDrainedGround
        {
            private readonly Func<int, int, int> height;
            private readonly SharedDrainage drainage;

            public Plain(Func<int, int, int> height = null, Func<double, double, double> simulated = null)
            {
                simulated ??= (x, _) => x < CoastX ? 10 : -10;
                drainage = new SharedDrainage(simulated, simulated, null, RiverTilePlanner.MinOceanKm2);
                this.height = height ?? ((x, _) => x < CoastX ? 175 : 150);
            }

            public int SeaLevel => 165;

            public int MapSizeX => 1024000;

            public int MapSizeZ => 1024000;

            public bool Erodible => false;

            public GroundColumn At(int x, int z) => new GroundColumn(height(x, z), height(x, z) < SeaLevel, 128);

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain) => true;

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
            }

            public SharedDrainage.Crossings FindCrossings(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel)
            {
                return drainage.Find(originX, originZ, endX, endZ, threads, cancel);
            }

            public double GroundY(double simulatedHeight) => SeaLevel + simulatedHeight;
        }
    }
}
