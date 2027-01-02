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
        internal const int ValleyZ = 2048;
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

        internal static WorldRiverSettings Settings(Action<WorldRiverSettings> change = null)
        {
            var world = new WorldRiverSettings { TileSize = 4096, Halo = 1024, CellSize = 64 };
            change?.Invoke(world);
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

        /// <summary>The coast valley with a closed basin's floor across the valley inland: rivers end there.</summary>
        private sealed class ClosedBasinValley : IGround
        {
            internal const int LakeHalf = 100;

            /// <summary>Whether a salt lake stands in the middle of the floor.</summary>
            public bool Lake { get; init; }

            internal const int BasinX = 1600;
            internal const int BasinHalf = 300;
            private readonly CoastValley valley = new CoastValley();

            public int SeaLevel => valley.SeaLevel;

            public int MapSizeX => valley.MapSizeX;

            public int MapSizeZ => valley.MapSizeZ;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                GroundColumn column = valley.At(x, z);
                bool closed = Math.Abs(x - BasinX) < BasinHalf && Math.Abs(z - ValleyZ) < BasinHalf;
                bool lake = Lake && Math.Abs(x - BasinX) < LakeHalf && Math.Abs(z - ValleyZ) < LakeHalf;
                return closed ? new GroundColumn(column.Height, false, 200, column.Height + (lake ? 2 : 0), true) : column;
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain)
            {
                return valley.StaysWet(groundY, rain);
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
                layers.Fill(1f);
            }
        }

        [Fact]
        public void RiversEndInAClosedBasin()
        {
            RiverTile tile = Plan(new ClosedBasinValley());

            // No river runs on through the basin: a river that reaches its floor ends there, and some do.
            int ending = 0;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                for (int p = tile.ChainStart[chain]; p < tile.ChainEnd(chain); p++)
                {
                    bool inside = Math.Abs(tile.X[p] - ClosedBasinValley.BasinX) < ClosedBasinValley.BasinHalf - 64
                        && Math.Abs(tile.Z[p] - ValleyZ) < ClosedBasinValley.BasinHalf - 64;
                    if (inside)
                    {
                        Assert.True(p >= tile.ChainEnd(chain) - 3, $"chain {chain} runs on through the basin at x {tile.X[p]:0}, z {tile.Z[p]:0}");
                        break;
                    }
                }

                int end = tile.ChainEnd(chain) - 1;
                if (Math.Abs(tile.X[end] - ClosedBasinValley.BasinX) <= ClosedBasinValley.BasinHalf + 32
                    && Math.Abs(tile.Z[end] - ValleyZ) <= ClosedBasinValley.BasinHalf + 32)
                {
                    ending++;
                }
            }

            Assert.True(ending > 0, "no river ends in the basin");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RiversCrossTheFloorToASaltLake(bool reach)
        {
            WorldRiverSettings world = Settings();
            world.RiversReachSaltLakes = reach;
            RiverTile tile = Plan(new ClosedBasinValley { Lake = true }, world);

            double Nearest(int p)
            {
                return Math.Max(Math.Abs(tile.X[p] - ClosedBasinValley.BasinX), Math.Abs(tile.Z[p] - ValleyZ));
            }

            int atLake = 0;
            int atFloor = 0;
            for (int chain = 0; chain < tile.ChainCount; chain++)
            {
                double end = Nearest(tile.ChainEnd(chain) - 1);
                atLake += end <= ClosedBasinValley.LakeHalf + 8 ? 1 : 0;
                atFloor += end > ClosedBasinValley.BasinHalf - 64 && end <= ClosedBasinValley.BasinHalf + 32 ? 1 : 0;
            }

            Assert.Equal(reach, atLake > 0);
            Assert.True(reach || atFloor > 0, "no river ends where the floor begins");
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
