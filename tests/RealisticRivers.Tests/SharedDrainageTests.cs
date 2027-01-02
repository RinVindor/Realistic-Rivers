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
            SharedDrainage.Crossings crossings = new Plain(simulated: ValleyToTheEast).FindCrossings(503808, 503808, 528384, 528384, 2, CancellationToken.None, false);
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

        /// <summary>
        /// A ridge the shared map does not see bars the river's way. It has a gap in the north and a lower one in the south,
        /// too far south for the lead tile to see. Each tile alone leads the river through the lowest gap it sees.
        /// </summary>
        [Fact]
        public void ATilesLargeRiverComesToTheOneItsNeighbourPlanned()
        {
            var ground = new Plain(Barred, ValleyAcrossTheJoin);
            WorldRiverSettings settings = Settings(true);
            RiverTile lead = RiverTilePlanner.Build(ground, settings, 7, 31, 31, 2, CancellationToken.None);
            var neighbours = new[] { null, null, lead, null };
            Assert.True(RiverCellsLeftByTheNeighbour(Plan(neighbours), lead) > 0.6);
            Assert.InRange(RiverCellsLeftByTheNeighbour(Plan(neighbours, true), lead), 0, 0.3);

            PlanningGrid Plan(RiverTile[] beside, bool shared = false)
            {
                settings.SharedCourses = shared;
                return RiverTilePlanner.Build(ground, settings, 7, 31, 32, 2, CancellationToken.None, beside).Grid;
            }
        }

        [Fact]
        public void WaterStillRunsInNoRingWhereRiversAreTakenOver()
        {
            var ground = new Plain(Barred, ValleyAcrossTheJoin);
            RiverTile lead = RiverTilePlanner.Build(ground, Settings(true), 7, 31, 31, 2, CancellationToken.None);
            PlanningGrid grid = RiverTilePlanner.Build(ground, Settings(true), 7, 31, 32, 2, CancellationToken.None, new[] { null, null, lead, null }).Grid;
            for (int cell = 0; cell < grid.Receivers.Length; cell++)
            {
                int steps = 0;
                for (int at = cell; grid.Receivers[at] != FlowRouting.NoReceiver; at = grid.Receivers[at])
                {
                    Assert.True(++steps < grid.Receivers.Length, "water runs in a ring");
                }
            }
        }

        [Fact]
        public void CoursesRunUpstreamFromWhereTheWaterLeavesToWhereItCameIn()
        {
            SharedDrainage.Crossings crossings = new Plain(simulated: ValleyToTheEast).FindCrossings(503808, 503808, 528384, 528384, 2, CancellationToken.None, true);
            SharedDrainage.Course main = crossings.Courses[0];
            Assert.False(main.Joins);
            Assert.True(main.Entered);
            Assert.Contains(crossings.Entries, entry => entry.X == main.Entry.X && entry.Z == main.Entry.Z);
            Assert.True(main.Points[0].X > 527000 && main.Points[main.Points.Count - 1].X < 504500);
        }

        [Fact]
        public void ARiverThatLeavesAndComesBackCountsOnce()
        {
            // The valley bends out over the rectangle's north edge and back in.
            double Valley(double x, double z) => x < CoastX ? 10 + Math.Min(5, Math.Abs(z - (504200 - 3000 * Math.Exp(-Math.Pow((x - 516000) / 2500, 2)))) / 5000) : -10;
            var ground = new Plain(simulated: Valley);
            double once = ground.FindCrossings(503808, 503808, 528384, 528384, 2, CancellationToken.None, true).Entries.Sum(entry => entry.AreaKm2);
            double twice = ground.FindCrossings(503808, 503808, 528384, 528384, 2, CancellationToken.None, false).Entries.Sum(entry => entry.AreaKm2);
            Assert.True(once < twice * 0.8, $"{once} and {twice} km²");
        }

        [Fact]
        public void WorldsLockedBeforeCoursesWereSharedKeepTheirRivers()
        {
            var old = new WorldRiverSettings { Version = 83 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.SharedCourses);
            Assert.True(old.SharedFlow);
            Assert.True(new WorldRiverSettings().SharedCourses);
        }

        private static int Barred(int x, int z)
        {
            bool ridge = x > 516000 && x < 516400;
            return !ridge || Math.Abs(z - 529500) < 300 ? 175 : Math.Abs(z - 521000) < 300 ? 177 : 190;
        }

        /// <summary>
        /// Share of the cells of a neighbour's large rivers, where they are used, in which a tile has no large river. On land as
        /// flat as this, some of the smaller ones stay apart.
        /// </summary>
        private static double RiverCellsLeftByTheNeighbour(PlanningGrid grid, RiverTile neighbour)
        {
            NeighbourRivers rivers = NeighbourRivers.Of(grid, new[] { neighbour }, 31, 32, 16384);
            int[] cells = Enumerable.Range(0, grid.Receivers.Length).Where(cell => rivers.Theirs[cell] && rivers.RiverIn(cell)).ToArray();
            Assert.True(cells.Length > 50, $"{cells.Length} cells");
            return cells.Count(cell => grid.DrainageKm2[cell] < SharedDrainage.SharedCourseKm2) / (double)cells.Length;
        }

        private static double ValleyAcrossTheJoin(double x, double z)
        {
            return ValleyToTheEast(x, z - 8200);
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

            public SharedDrainage.Crossings FindCrossings(int originX, int originZ, int endX, int endZ, int threads, CancellationToken cancel, bool courses)
            {
                return drainage.Find(originX, originZ, endX, endZ, threads, cancel, courses);
            }

            public double GroundY(double simulatedHeight) => SeaLevel + simulatedHeight;
        }
    }
}
