using System;
using RealisticRivers.Core;
using RealisticRivers.Landscape;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Deeper seas and rivers (<see cref="WorldRiverSettings.DeepWater"/>) and the low spawn (<see cref="SpawnFinder"/>).</summary>
    public class DeepWaterTests
    {
        [Fact]
        public void DeepShelfDeepensTheSeaWithoutMovingTheCoast()
        {
            const int seed = 4242;
            var wide = new Continents(new Plates(seed, 1), seed, 0.6, 1, null);
            var deep = new Continents(new Plates(seed, 1), seed, 0.6, 1, null, deepShelf: true);
            int seaPoints = 0, deeper = 0;
            double shallowWide = 0, shallowDeep = 0;
            for (int i = 0; i < 4000; i++)
            {
                double x = 400000 + (i % 80) * 2011;
                double z = 400000 + (i / 80) * 1997;
                int w = wide.OceanValueAt(x, z);
                int d = deep.OceanValueAt(x, z);

                // The open sea, and so the land and the coasts, are where they were.
                Assert.Equal(w, wide.SeaValueAt(x, z));
                Assert.Equal(w, deep.SeaValueAt(x, z));
                Assert.Equal(w == 0, d == 0);
                if (w > 0)
                {
                    seaPoints++;
                    Assert.True(d >= w);
                    deeper += d > w ? 1 : 0;
                    if (w < 30)
                    {
                        shallowWide += w;
                        shallowDeep += d;
                    }
                }
            }

            Assert.True(seaPoints > 100);
            Assert.True(deeper > seaPoints / 3, $"{deeper} of {seaPoints} deeper");
            Assert.True(shallowDeep > 2 * shallowWide, $"near-shore values {shallowDeep} vs {shallowWide}");
        }

        [Fact]
        public void FullChannelsAreAboutTwiceTheMeanDepth()
        {
            double q = RiverHydraulics.Discharge(1000);
            Assert.Equal(Math.Max(1, (int)Math.Round(RiverHydraulics.Depth(q))), RiverHydraulics.ChannelDepth(q, false));
            Assert.Equal((int)Math.Round(2 * RiverHydraulics.Depth(q)), RiverHydraulics.ChannelDepth(q, true));
            Assert.Equal(1, RiverHydraulics.ChannelDepth(RiverHydraulics.Discharge(0.5), true));
        }

        [Fact]
        public void OldWorldsKeepShallowWaterAndTheirSpawn()
        {
            var old = new WorldRiverSettings { Version = 42 };
            WorldRiverSettings.Migrate(old);
            Assert.False(old.DeepWater);
            Assert.False(old.LowSpawn);
            var fresh = new WorldRiverSettings();
            Assert.True(fresh.DeepWater);
            Assert.True(fresh.LowSpawn);
        }

        /// <summary>A ridge 120 blocks up along the middle, falling to a plain 6 blocks above sea level 2 km east, then the sea.</summary>
        private sealed class RidgeAndPlain : IGround
        {
            public int SeaLevel => 100;

            public int MapSizeX => 20000;

            public int MapSizeZ => 20000;

            public bool Erodible => false;

            public GroundColumn At(int x, int z)
            {
                int east = x - 10000;
                if (east > 3500)
                {
                    return new GroundColumn(SeaLevel - 10, true, 100);
                }

                double height = east < 0 ? 120 + Math.Abs(z - 10000) * 0.001 : Math.Max(6, 120 - east * 0.06);
                return new GroundColumn(SeaLevel + (int)height, false, 100);
            }

            public void Prepare(int minX, int minZ, int maxX, int maxZ)
            {
            }

            public bool StaysWet(int groundY, int rain)
            {
                return false;
            }

            public void FillErodibility(int x, int z, int surfaceY, Span<float> layers)
            {
            }
        }

        [Fact]
        public void SpawnMovesOffTheRidgeToTheNearestWarmPlain()
        {
            var ground = new RidgeAndPlain();
            SpawnFinder.Spot? spot = SpawnFinder.Find(ground, 10000, 10000, (x, z) => 10, null, 2);

            Assert.NotNull(spot);
            int height = spot.Value.Ground - ground.SeaLevel;
            Assert.InRange(height, SpawnFinder.MinHeight, 8);
            Assert.InRange(spot.Value.X - 10000, 1500, 2500);
            Assert.InRange(Math.Abs(spot.Value.Z - 10000), 0, 200);
            Assert.True(spot.Value.Temperature > 8);
        }

        [Fact]
        public void NoSpawnWhereThereIsOnlySea()
        {
            var ground = new RidgeAndPlain();
            Assert.Null(SpawnFinder.Find(ground, 18000, 10000, (x, z) => 10, null, 2, radius: 2000));
        }
    }
}
