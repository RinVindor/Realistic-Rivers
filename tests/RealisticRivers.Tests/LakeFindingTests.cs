using System;
using System.Threading;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>The routing grid finding ponds and lakes that miss its cells' centres.</summary>
    public class LakeFindingTests
    {
        private const int SeaLevel = 110;

        /// <summary>Flat land just above the sea with one pond filling the west half of the cell at 0, 0 (but not its centre).</summary>
        private sealed class HalfPond : IGround
        {
            public int SeaLevel => LakeFindingTests.SeaLevel;

            public int MapSizeX => 1024;

            public int MapSizeZ => 1024;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                bool pond = x < 28 && z < 64;
                return new GroundColumn(pond ? SeaLevel - 4 : SeaLevel + 2, false, 200);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain)
            {
                return groundY < SeaLevel - 1;
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
            }
        }

        private static PlanningGrid Sampled(bool findLakes)
        {
            var grid = new PlanningGrid(0, 0, 64, 4, 4);
            grid.Sample(new HalfPond(), 1, CancellationToken.None, findLakes: findLakes);
            return grid;
        }

        [Fact]
        public void APondOffTheCellCentreIsOnlySeenWhenLookedFor()
        {
            Assert.False(Sampled(findLakes: false).Sea[0]);
            Assert.True(Sampled(findLakes: true).Sea[0]);
        }

        [Fact]
        public void ARiverThroughALakeCellPassesItsWater()
        {
            PlanningGrid grid = Sampled(findLakes: true);

            Assert.True(grid.AnchorX[0] < 28, $"the cell's river spot is at x {grid.AnchorX[0]}, outside the pond");
            Assert.Equal(SeaLevel - 4, grid.Heights[0]);
            Assert.Equal(96, grid.AnchorX[1]);
        }

        [Fact]
        public void DryCellsStayDryAndKnowTheirWaterNeighbours()
        {
            PlanningGrid grid = Sampled(findLakes: true);

            Assert.False(grid.Sea[1]);
            Assert.True(grid.NearWater(1));
            Assert.False(grid.NearWater(2));
        }
    }
}
