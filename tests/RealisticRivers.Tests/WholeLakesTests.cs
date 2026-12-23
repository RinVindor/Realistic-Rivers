using System;
using RealisticRivers.Core;
using RealisticRivers.Gen;
using RealisticRivers.Planner;
using Xunit;

namespace RealisticRivers.Tests
{
    /// <summary>Rivers know the whole of a lake on high land, also where the ocean map reaches in under it.</summary>
    public class WholeLakesTests
    {
        private const int SeaLevel = 110;
        private const int LakeTop = 188;

        /// <summary>
        /// A valley falling along x to the sea at 3200, with a lake 78 blocks above the sea and 50 deep across it. The
        /// ocean map is 5 blocks deep under everything beyond x = 1500, half the lake included.
        /// </summary>
        private sealed class LakeOverTheOceanMap : IGround
        {
            private readonly bool wholeLakes;

            public LakeOverTheOceanMap(bool wholeLakes)
            {
                this.wholeLakes = wholeLakes;
            }

            public int SeaLevel => WholeLakesTests.SeaLevel;

            public int MapSizeX => 8192;

            public int MapSizeZ => 8192;

            public bool Erodible => false;

            public static (int Ground, int LakeTop) Land(int x, int z)
            {
                double along = x < 2300 ? 190 + (2300 - x) * 0.02 : 190 - (x - 2300) * (78.0 / 900);
                double height = along + Math.Abs(z - 2048) * 0.03 + ValueNoise.Sample(5, x, z, 256) * 2;
                double dx = (x - 1450) / 750.0;
                double dz = (z - 2048) / 600.0;
                double r2 = dx * dx + dz * dz;
                return r2 < 1 ? ((int)Math.Min(height, WholeLakesTests.LakeTop - 50 * (1 - r2)), WholeLakesTests.LakeTop) : ((int)height, (int)height);
            }

            public GroundColumn At(int x, int z)
            {
                if (x >= 3200)
                {
                    return new GroundColumn(SeaLevel - 20, true, 200);
                }

                (int ground, int lakeTop) = Land(x, z);
                return GroundColumn.OnOwnLand(ground, lakeTop, x > 1500 ? 5 : 0, false, false, 200, SeaLevel, wholeLakes);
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
                layers.Fill(1f);
            }
        }

        /// <summary>Lake columns the planned rivers fill into banks, and lake columns they cut a channel under.</summary>
        private static (int Banks, int Cut) Damage(bool wholeLakes)
        {
            RiverTile tile = TilePlanningTests.Plan(new LakeOverTheOceanMap(wholeLakes));
            // The safeguard for rivers under lakes stays off, so only the plan itself is judged.
            var rules = new ColumnRules { SeaLevel = SeaLevel, TopY = 380, Seed = 1, BankedLakes = true, RaisedLakes = true, OpenIntoWater = true, OpenSeaMouths = true, MarshFlow = true };
            int banks = 0;
            int cut = 0;
            for (int z = 1440; z < 2660; z += 4)
            {
                for (int x = 690; x < 2210; x += 4)
                {
                    (int ground, int lakeTop) = LakeOverTheOceanMap.Land(x, z);
                    if (lakeTop <= ground)
                    {
                        continue;
                    }

                    ColumnOutcome outcome = ColumnOutcome.At(tile, new ColumnRead { X = x, Z = z, GroundY = ground, RainY = lakeTop, FreezesAt = _ => false }, rules);
                    banks += outcome.Change == ColumnChange.LakeBank ? 1 : 0;
                    cut += outcome.Change == ColumnChange.Carve && outcome.WaterTop < lakeTop - 3 ? 1 : 0;
                }
            }

            return (banks, cut);
        }

        [Fact]
        public void RiversCrossALakeOverTheOceanMapAtItsSurface()
        {
            (int banksBefore, int cutBefore) = Damage(false);
            (int banks, int cut) = Damage(true);

            // Before, strips of filled land lined channels cut far under the lake.
            Assert.True(banksBefore > 1000 && cutBefore > 100, $"{banksBefore} banks, {cutBefore} cut columns without whole lakes");
            Assert.Equal(0, cut);
            Assert.True(banks * 50 < banksBefore, $"{banks} bank columns left of {banksBefore}");
        }

        [Fact]
        public void OnlyGroundUnderTheSeaIsSalt()
        {
            GroundColumn high = GroundColumn.OnOwnLand(180, 200, 9, false, false, 100, SeaLevel, true);
            Assert.False(high.SaltWater);
            Assert.Equal(200, high.LakeTop);

            GroundColumn sea = GroundColumn.OnOwnLand(100, 120, 9, false, false, 100, SeaLevel, true);
            Assert.True(sea.SaltWater);
            Assert.False(sea.InLake);

            GroundColumn fjord = GroundColumn.OnOwnLand(90, 90, 0, true, false, 100, SeaLevel, true);
            Assert.True(fjord.SaltWater);

            GroundColumn locked = GroundColumn.OnOwnLand(180, 200, 9, false, false, 100, SeaLevel, false);
            Assert.True(locked.SaltWater);
            Assert.False(locked.InLake);
        }
    }
}
