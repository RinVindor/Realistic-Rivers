using System;
using System.Threading;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>A tile whose plan fails once must still get its rivers in the same session.</summary>
    public class TileCacheFailureTests
    {
        private sealed class FaultyGround : IGround
        {
            private readonly IGround land = new TilePlanningTests.CoastValley();
            private int faultsLeft;

            public FaultyGround(int faults)
            {
                faultsLeft = faults;
            }

            public int SeaLevel => land.SeaLevel;

            public int MapSizeX => land.MapSizeX;

            public int MapSizeZ => land.MapSizeZ;

            public bool Erodible => land.Erodible;

            public GroundColumn At(int x, int z)
            {
                return land.At(x, z);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
                if (Interlocked.Decrement(ref faultsLeft) >= 0)
                {
                    throw new InvalidOperationException("no land");
                }
            }

            public bool StaysWet(int groundY, int rain)
            {
                return land.StaysWet(groundY, rain);
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                land.FillErodibility(x, z, surfaceY, layers);
            }
        }

        private static TileCache Cache(int faults)
        {
            var world = new WorldRiverSettings { TileSize = 4096, Halo = 1024, CellSize = 64 };
            world.Validate();
            return new TileCache(new FaultyGround(faults), world, 12345, 2, 4, CancellationToken.None);
        }

        [Fact]
        public void AOneOffFailureStillGivesTheTileItsRivers()
        {
            TileCache tiles = Cache(1);
            Assert.NotNull(tiles.Get(0, 0));
            Assert.NotNull(tiles.Get(1, 0));
        }

        [Fact]
        public void ALastingFailureIsThrownAndCountsAsNotReady()
        {
            TileCache tiles = Cache(int.MaxValue);
            Assert.Throws<InvalidOperationException>(() => tiles.Get(1, 0));
            Assert.Equal(0, tiles.Counts().Ready);
        }

        [Fact]
        public void ListsOnlyTheTilesNotPlannedYet()
        {
            TileCache tiles = Cache(0);
            Assert.Equal(new[] { (0, 0), (1, 0) }, tiles.Unplanned(4000, 1000, 4200, 1031));
            Assert.Equal((0, 0), tiles.Counts());
            tiles.Get(0, 0);
            Assert.Equal(new[] { (1, 0) }, tiles.Unplanned(4000, 1000, 4200, 1031));
            Assert.Empty(tiles.Unplanned(1000, 1000, 1031, 1031));
        }

        [Fact]
        public void AFailedTileStaysUnplanned()
        {
            TileCache tiles = Cache(int.MaxValue);
            Assert.Throws<InvalidOperationException>(() => tiles.Get(1, 0));
            Assert.Contains((1, 0), tiles.Unplanned(5000, 1000, 5031, 1031));
        }
    }
}
