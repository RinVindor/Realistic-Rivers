using System;
using System.Linq;
using System.Threading;
using RealisticRivers.Core;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Planning a whole tile on hand-made ground, without the game.</summary>
    public class TilePlanningTests
    {
        private const int SeaLevel = 110;
        private const int MapSize = 8192;
        private const int Coast = 3200;
        private const int ValleyZ = 2048;
        private const int Seed = 12345;

        /// <summary>
        /// Land that falls towards a coast at x = <see cref="Coast"/>, with the sea beyond it, and a valley along
        /// z = <see cref="ValleyZ"/> that every slope drains into. A little position-seeded roughness keeps flats from
        /// being perfectly level.
        /// </summary>
        internal sealed class CoastValley : IGround
        {
            public CoastValley(bool erodible = false)
            {
                Erodible = erodible;
            }

            public int SeaLevel => TilePlanningTests.SeaLevel;

            public int MapSizeX => MapSize;

            public int MapSizeZ => MapSize;

            public bool Erodible { get; }

            public int Prepared { get; private set; }

            public GroundColumn At(int x, int z)
            {
                if (x >= Coast)
                {
                    return new GroundColumn(SeaLevel - 20, true, 200);
                }

                double inland = (Coast - x) * 0.02;
                double valleySide = Math.Abs(z - ValleyZ) * 0.03;
                double rough = ValueNoise.Sample(Seed, x, z, 256) * 3;
                return new GroundColumn(SeaLevel + 2 + (int)(inland + valleySide + rough), false, 200);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
                Prepared++;
            }

            public bool StaysWet(int groundY, int rain)
            {
                return groundY < SeaLevel - 1;
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                layers.Fill(1f);
            }
        }

        private static WorldRiverSettings Settings()
        {
            var world = new WorldRiverSettings { TileSize = 4096, Halo = 1024, CellSize = 64 };
            world.Validate();
            return world;
        }

        internal static RiverTile Plan(IGround ground, WorldRiverSettings world = null)
        {
            return RiverTilePlanner.Build(ground, world ?? Settings(), Seed, 0, 0, 2, CancellationToken.None);
        }

        [Fact]
        public void TheValleyRiverRunsToTheCoast()
        {
            RiverTile tile = Plan(new CoastValley());

            Assert.True(tile.ChainCount > 0, "no rivers planned");
            int largest = Enumerable.Range(0, tile.ChainCount).Where(c => !tile.ChainIsDistributary[c])
                .OrderByDescending(c => tile.AreaKm2[tile.ChainEnd(c) - 1]).First();
            int mouth = tile.ChainEnd(largest) - 1;
            Assert.True(tile.X[mouth] >= Coast - 64, $"the largest river ends at x {tile.X[mouth]:0}, short of the coast at {Coast}");
            Assert.True(Math.Abs(tile.Z[mouth] - ValleyZ) < 512, $"the largest river reaches the coast at z {tile.Z[mouth]:0}, far from the valley at {ValleyZ}");
        }

        [Fact]
        public void WaterNeverRisesDownstream()
        {
            RiverTile tile = Plan(new CoastValley());

            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                for (int p = tile.ChainStart[chain] + 1; p < tile.ChainEnd(chain); p++)
                {
                    Assert.True(tile.WaterY[p] <= tile.WaterY[p - 1], $"water rises from y {tile.WaterY[p - 1]} to {tile.WaterY[p]} on chain {chain}");
                }
            }
        }

        [Fact]
        public void TheSameGroundGivesTheSamePlan()
        {
            RiverTile first = Plan(new CoastValley());
            RiverTile second = Plan(new CoastValley());

            Assert.Equal(first.X, second.X);
            Assert.Equal(first.Z, second.Z);
            Assert.Equal(first.WaterY, second.WaterY);
            Assert.Equal(first.ChainStart, second.ChainStart);
        }

        [Fact]
        public void TheGroundIsPreparedBeforeItIsRead()
        {
            var ground = new CoastValley();
            Plan(ground);

            Assert.True(ground.Prepared > 0);
        }

        [Fact]
        public void OnlyErodibleGroundIsCut()
        {
            RiverTile plain = Plan(new CoastValley(erodible: false));
            RiverTile eroded = Plan(new CoastValley(erodible: true));

            Assert.All(plain.Grid.Cut, cut => Assert.Equal(0f, cut));
            Assert.Contains(eroded.Grid.Cut, cut => cut > 0f);
        }
    }
}
